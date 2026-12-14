using System;
using System.Collections;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// Play Mode checks for the enemy attack telegraphs in the saved CorruptionExpedition scene.
// Unity.exe -batchmode -projectPath <path> -executeMethod EnemyAttackTelegraphChecks.RunBatch -logFile <log>
[InitializeOnLoad]
public static class EnemyAttackTelegraphChecks
{
    private const string Key = "Rotline.EnemyAttackTelegraphChecks";
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int phase, checks;
    private static double next;
    private static bool errors;
    private static string firstError;

    static EnemyAttackTelegraphChecks()
    {
        if (!SessionState.GetBool(Key, false)) return;
        BatchCheckGuard.RestoreProfile();
        Application.logMessageReceived += OnLog;
        EditorApplication.update += Update;
        next = EditorApplication.timeSinceStartup + 1;
    }

    public static void RunBatch() => BatchCheckGuard.Run(Key, 150, () =>
    {
        BatchCheckGuard.Menu();
        EditorApplication.isPlaying = true;
    });

    private static void Update()
    {
        if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup < next) return;
        try
        {
            if (phase++ == 0)
            {
                AlphaSession.Begin(0, false, 42);
                SceneManager.LoadScene(ExpeditionScene.CorruptionSceneName);
                next = EditorApplication.timeSinceStartup + 1.25;
                return;
            }

            var run = Object.FindFirstObjectByType<SurvivalRunController>();
            var telegraphs = Object.FindFirstObjectByType<EnemyAttackTelegraphs>();
            var spawner = Object.FindFirstObjectByType<SpawnDirector>();
            Need(run != null && run.IsRunning && telegraphs != null && telegraphs.enabled, "The saved scene runs with live attack telegraphs.");
            spawner.SuspendSpawning = true;
            spawner.ClearEnemies();
            run.Player.GetComponent<PlayerMovement>().enabled = false;
            run.Player.GetComponent<Rigidbody2D>().linearVelocity = Vector2.zero;
            var status = run.Player.GetComponent<PlayerCorruptionStatus>();
            if (status != null) status.enabled = false;

            EnemyDefinition melee = null, toucher = null, shooter = null;
            foreach (var enemy in AlphaSession.Catalog.enemies)
            {
                if (enemy.rangedStyle == 1) shooter ??= enemy;
                else if (enemy.rangedStyle == 0 && enemy.MeleeAttackRange > 0) melee ??= enemy;
                else if (enemy.rangedStyle == 0) toucher ??= enemy;
            }
            Need(melee != null && toucher != null && shooter != null, "The catalog has a melee, a touch and an aiming enemy.");

            Vector2 home = Open(run, run.Expedition.Map.StartPosition + new Vector2(0, 14));
            Melee(run, spawner, telegraphs, melee, home);
            Touch(run, spawner, toucher, home);
            Aimed(run, spawner, telegraphs, shooter, home);
            Bomber(run, spawner, telegraphs, home);
            Mortar(run, spawner, telegraphs, home);
            Capture(run, spawner, telegraphs, melee, shooter, home);
            Need(!errors, "No Unity runtime errors: " + firstError);
            Finish(0);
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            Finish(1);
        }
    }

    private static void Melee(SurvivalRunController run, SpawnDirector spawner, EnemyAttackTelegraphs telegraphs, EnemyDefinition definition, Vector2 home)
    {
        float windUp = Saved(telegraphs, "meleeWindUpSeconds"), rest = Saved(telegraphs, "meleeRestSeconds");
        Move(run, home);
        var enemy = Spawn(spawner, definition, home + Vector2.right * (definition.MeleeAttackRange * .7f));
        Vulnerable(run);
        float health = run.Health.Current;

        Step(enemy, 1);
        Need(enemy.WindingUp && run.Health.Current == health, "An enemy in reach winds up instead of hitting at once.");
        Need(Mathf.Approximately(enemy.StrikeRadius, definition.MeleeAttackRange), $"The warned area is the melee reach ({enemy.StrikeRadius}).");
        Draw(telegraphs);
        Need(telegraphs.ActiveMeleeWarnings == 1 && telegraphs.ActiveStrikeFlashes == 0, "The wind-up shows one area warning.");
        Step(enemy, Steps(windUp) - 3);
        Need(enemy.WindingUp && enemy.WindUpProgress > .5f && run.Health.Current == health, "No damage during the wind-up.");
        Need(enemy.GetComponent<Rigidbody2D>().linearVelocity == Vector2.zero, "The enemy stands still while it winds up.");

        // Dodge: leave the area before the hit lands.
        Move(run, home + Vector2.left * 4);
        Step(enemy, 4);
        Need(!enemy.WindingUp && run.Health.Current == health, "Leaving the warned area avoids the hit.");
        Draw(telegraphs);
        Need(telegraphs.ActiveMeleeWarnings == 0 && telegraphs.ActiveStrikeFlashes == 1, "The landed strike flashes and the warning is gone.");

        // Rest, then a hit that is not dodged.
        Move(run, home);
        Step(enemy, 1);
        Need(!enemy.WindingUp, "The enemy rests after a strike.");
        Step(enemy, Steps(rest));
        Need(enemy.WindingUp, "After the rest it winds up again.");
        Step(enemy, Steps(windUp) + 1);
        Need(!enemy.WindingUp && run.Health.Current < health, "Staying in the warned area takes the hit.");

        // A pooled enemy starts clean.
        Step(enemy, Steps(rest) + 1);
        Need(enemy.WindingUp, "Wind up once more before the enemy is recycled.");
        spawner.ClearEnemies();
        Draw(telegraphs);
        Need(telegraphs.ActiveMeleeWarnings == 0 && telegraphs.ActiveStrikeFlashes == 0, "Warnings go away with their enemies.");
        var reused = Spawn(spawner, definition, home + Vector2.right * 20);
        Need(!reused.WindingUp, "A reused enemy does not keep a wind-up.");
        spawner.ClearEnemies();
        run.Health.Heal(run.Health.Maximum);
    }

    private static void Touch(SurvivalRunController run, SpawnDirector spawner, EnemyDefinition definition, Vector2 home)
    {
        Move(run, home);
        var enemy = Spawn(spawner, definition, home + Vector2.right * .3f);
        Vulnerable(run);
        float health = run.Health.Current;
        Step(enemy, 1);
        float body = enemy.GetComponent<Collider2D>().bounds.extents.x;
        Need(enemy.WindingUp && enemy.StrikeRadius > body && run.Health.Current == health,
            $"A touching enemy winds up and warns just past its body ({enemy.StrikeRadius} vs {body}).");
        spawner.ClearEnemies();
    }

    private static void Aimed(SurvivalRunController run, SpawnDirector spawner, EnemyAttackTelegraphs telegraphs, EnemyDefinition definition, Vector2 home)
    {
        float warn = Saved(telegraphs, "aimWarnSeconds"), lockSeconds = Saved(telegraphs, "aimLockSeconds");
        Move(run, home);
        var enemy = Spawn(spawner, definition, home + Vector2.left * 6);
        var offense = enemy.GetComponent<AlphaEnemyOffense>();
        var remaining = typeof(AlphaEnemyOffense).GetField("remaining", Hidden);
        var update = typeof(AlphaEnemyOffense).GetMethod("Update", Hidden);
        Need(Mathf.Approximately(offense.AimLockSeconds, lockSeconds) && lockSeconds < warn, "An aiming enemy gets the saved aim lock.");
        Draw(telegraphs);
        Need(telegraphs.ActiveAimLines == 0, "No aim line long before a shot.");

        remaining.SetValue(offense, (warn + lockSeconds) * .5f);
        Draw(telegraphs);
        Need(telegraphs.ActiveAimLines == 1 && !offense.AimLocked && Vector2.Dot(offense.Aim, Vector2.right) > .99f, "The aim line tracks the player before the shot.");

        // A slow batch frame must not skip the lock: give it a wide window for one update.
        remaining.SetValue(offense, 5f);
        offense.AimLockSeconds = 10f;
        update.Invoke(offense, null);
        offense.AimLockSeconds = lockSeconds;
        Vector2 aim = offense.Aim;
        Need(offense.AimLocked, "The aim freezes shortly before the shot.");
        Move(run, home + Vector2.up * 6);
        Need(offense.Aim == aim, "A frozen aim no longer follows the player.");

        var shots = AlphaHostileShots.Instance;
        shots.Clear();
        remaining.SetValue(offense, .0001f);
        update.Invoke(offense, null);
        Need(shots.ActiveCount == 1 && !offense.AimLocked, "The shot leaves and the aim is free again.");
        var active = (IList)typeof(AlphaHostileShots).GetField("active", Hidden).GetValue(shots);
        var shot = active[0];
        var velocity = (Vector2)shot.GetType().GetField("velocity").GetValue(shot);
        Need(Vector2.Dot(velocity.normalized, aim) > .999f, "The shot flies along the frozen aim, so stepping aside dodges it.");
        shots.Clear();
        spawner.ClearEnemies();
    }

    // A bomber in reach burns a fuse, then blows itself up: step out of the blast, or kill it first.
    private static void Bomber(SurvivalRunController run, SpawnDirector spawner, EnemyAttackTelegraphs telegraphs, Vector2 home)
    {
        var definition = AssetDatabase.LoadAssetAtPath<EnemyDefinition>("Assets/Data/Alpha/Bomber.asset");
        Need(definition != null && definition.Explodes && definition.ExplosionRadius > definition.MeleeAttackRange,
            "The bomber asset explodes wider than the reach that lights its fuse.");
        Vector2 beside = home + Vector2.right * (definition.MeleeAttackRange * .7f);
        int fuse = Steps(definition.FuseSeconds), kills = 0;
        void Count(Vector2 position) => kills++;
        spawner.EnemyKilled += Count;

        // Dodge: leave the blast radius before the fuse ends.
        Move(run, home);
        var enemy = Spawn(spawner, definition, beside);
        Vulnerable(run);
        float health = run.Health.Current;
        Step(enemy, 1);
        Need(enemy.WindingUp && run.Health.Current == health, "A bomber in reach lights its fuse instead of hitting at once.");
        Need(Mathf.Approximately(enemy.StrikeRadius, definition.ExplosionRadius), $"The warned area is the blast radius ({enemy.StrikeRadius}).");
        Draw(telegraphs);
        Need(telegraphs.ActiveMeleeWarnings == 1, "The fuse shows one area warning.");
        Step(enemy, fuse - 3);
        Need(enemy.WindingUp && run.Health.Current == health, "No damage during the fuse.");
        Move(run, home + Vector2.left * 6);
        Step(enemy, 4);
        Need(run.Health.Current == health, "Leaving the blast radius avoids the explosion.");
        Need(spawner.ActiveCount == 0 && kills == 0, "The bomber dies in its own blast, which is not a kill.");
        Draw(telegraphs);
        Need(telegraphs.ActiveMeleeWarnings == 0 && telegraphs.ActiveStrikeFlashes == 1, "The blast flashes although the bomber is gone.");

        // Staying inside the radius takes the blast.
        Move(run, home);
        enemy = Spawn(spawner, definition, beside);
        Vulnerable(run);
        Step(enemy, fuse + 2);
        Need(run.Health.Current < health && spawner.ActiveCount == 0 && kills == 0, "Staying in the blast radius takes the hit.");

        // Killing it during the fuse prevents the blast and counts as a kill.
        enemy = Spawn(spawner, definition, beside);
        Vulnerable(run);
        health = run.Health.Current;
        Step(enemy, 5);
        Need(enemy.WindingUp, "The next bomber lights its fuse.");
        enemy.TakeDamage(enemy.CurrentHealth);
        Need(spawner.ActiveCount == 0 && kills == 1, "A bomber killed during its fuse is a kill.");
        Step(enemy, fuse + 2);
        Need(run.Health.Current == health, "A bomber killed during its fuse does not explode.");

        spawner.EnemyKilled -= Count;
        spawner.ClearEnemies();
        run.Health.Heal(run.Health.Maximum);
        // Time stands still inside this check, so drop the blast flashes by hand.
        telegraphs.enabled = false;
        telegraphs.enabled = true;
    }

    // A mortar lobs a shell at where the player stands: step out of the landing spot. The shell outlives its mortar.
    private static void Mortar(SurvivalRunController run, SpawnDirector spawner, EnemyAttackTelegraphs telegraphs, Vector2 home)
    {
        var definition = AssetDatabase.LoadAssetAtPath<EnemyDefinition>("Assets/Data/Alpha/Mortar.asset");
        Need(definition != null && definition.rangedStyle == 3, "The mortar asset lobs shells.");
        var shots = AlphaHostileShots.Instance;
        var fly = typeof(AlphaHostileShots).GetMethod("TickShells", Hidden);
        var remaining = typeof(AlphaEnemyOffense).GetField("remaining", Hidden);
        var update = typeof(AlphaEnemyOffense).GetMethod("Update", Hidden);
        shots.Clear();
        Move(run, home);
        var enemy = Spawn(spawner, definition, home + Vector2.left * 7);
        var offense = enemy.GetComponent<AlphaEnemyOffense>();
        void Lob() { Vulnerable(run); remaining.SetValue(offense, .0001f); update.Invoke(offense, null); }

        // Dodge: leave the landing spot during the flight.
        float health = run.Health.Current;
        Lob();
        Need(shots.Shells.Count == 1 && Vector2.Distance(shots.Shells[0].Center, home) < .01f && run.Health.Current == health,
            "A mortar in range lobs one shell at where the player stands.");
        float flight = shots.Shells[0].Flight, radius = shots.Shells[0].Radius;
        Draw(telegraphs);
        Need(telegraphs.ActiveMeleeWarnings == 1 && telegraphs.ActiveStrikeFlashes == 0, "The landing spot shows one area warning.");
        fly.Invoke(shots, new object[] { flight - .1f });
        Need(shots.Shells.Count == 1 && shots.Shells[0].Progress > .5f && run.Health.Current == health, "No damage while the shell flies.");
        Move(run, home + Vector2.right * (radius + 1));
        fly.Invoke(shots, new object[] { .2f });
        Need(shots.Shells.Count == 0 && run.Health.Current == health, "Leaving the landing spot avoids the shell.");
        Draw(telegraphs);
        Need(telegraphs.ActiveMeleeWarnings == 0 && telegraphs.ActiveStrikeFlashes == 1, "The landing flashes and the warning is gone.");

        // Staying takes the hit.
        Move(run, home);
        Lob();
        fly.Invoke(shots, new object[] { flight + .1f });
        Need(run.Health.Current < health, "Staying on the landing spot takes the hit.");

        // A shell in the air lands although its mortar died.
        health = run.Health.Current;
        Lob();
        enemy.TakeDamage(enemy.CurrentHealth);
        Need(spawner.ActiveCount == 0 && shots.Shells.Count == 1, "Killing the mortar leaves its shell in the air.");
        fly.Invoke(shots, new object[] { flight + .1f });
        Need(run.Health.Current < health, "That shell still lands.");

        // Out of range it holds its fire; clearing the shots drops shells in flight.
        health = run.Health.Current;
        enemy = Spawn(spawner, definition, home + Vector2.left * 10);
        offense = enemy.GetComponent<AlphaEnemyOffense>();
        Move(run, home + Vector2.right * 10);
        Lob();
        Need(shots.Shells.Count == 0, "A mortar far away does not fire.");
        Move(run, home);
        Lob();
        Need(shots.Shells.Count == 1, "It fires once the player is in range.");
        shots.Clear();
        fly.Invoke(shots, new object[] { flight + .1f });
        Need(shots.Shells.Count == 0 && run.Health.Current == health, "Nothing is pending after the shots are cleared.");

        Move(run, home);
        spawner.ClearEnemies();
        run.Health.Heal(run.Health.Maximum);
        telegraphs.enabled = false;
        telegraphs.enabled = true;
    }

    // A picture for review; never fails the check.
    private static void Capture(SurvivalRunController run, SpawnDirector spawner, EnemyAttackTelegraphs telegraphs, EnemyDefinition melee, EnemyDefinition shooter, Vector2 home)
    {
        try
        {
            Move(run, home);
            var remaining = typeof(AlphaEnemyOffense).GetField("remaining", Hidden);
            var early = Spawn(spawner, melee, home + new Vector2(1f, .4f));
            Step(early, 6);
            var late = Spawn(spawner, melee, home + new Vector2(-.9f, -.6f));
            Step(late, Steps(Saved(telegraphs, "meleeWindUpSeconds")) - 3);
            var tracking = Spawn(spawner, shooter, home + new Vector2(-6, 3));
            remaining.SetValue(tracking.GetComponent<AlphaEnemyOffense>(), .4f);
            var locked = Spawn(spawner, shooter, home + new Vector2(5, -3));
            var offense = locked.GetComponent<AlphaEnemyOffense>();
            remaining.SetValue(offense, 5f);
            offense.AimLockSeconds = 10f;
            typeof(AlphaEnemyOffense).GetMethod("Update", Hidden).Invoke(offense, null);
            remaining.SetValue(offense, .1f);
            Draw(telegraphs);

            var camera = Camera.main;
            camera.transform.position = new Vector3(home.x, home.y, camera.transform.position.z);
            var texture = new RenderTexture(1280, 720, 24);
            camera.targetTexture = texture;
            camera.Render();
            RenderTexture.active = texture;
            var image = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            image.Apply();
            camera.targetTexture = null;
            RenderTexture.active = null;
            Directory.CreateDirectory("Logs");
            File.WriteAllBytes("Logs/enemy-attack-telegraphs.png", image.EncodeToPNG());
            spawner.ClearEnemies();
            AlphaHostileShots.Instance.Clear();
        }
        catch (Exception exception) { Debug.LogWarning("Capture skipped: " + exception.Message); }
    }

    private static EnemyActor Spawn(SpawnDirector spawner, EnemyDefinition definition, Vector2 position)
    {
        var enemy = spawner.SpawnSpecific(definition, position);
        Need(enemy != null, $"Spawn {definition.name}.");
        Physics2D.SyncTransforms();
        return enemy;
    }

    private static void Step(EnemyActor enemy, int count)
    {
        var fixedUpdate = typeof(EnemyActor).GetMethod("FixedUpdate", Hidden);
        for (int i = 0; i < count; i++) fixedUpdate.Invoke(enemy, null);
    }

    private static int Steps(float seconds) => Mathf.CeilToInt(seconds / Time.fixedDeltaTime);
    private static void Draw(EnemyAttackTelegraphs telegraphs) => typeof(EnemyAttackTelegraphs).GetMethod("LateUpdate", Hidden).Invoke(telegraphs, null);
    private static float Saved(Object owner, string field) => new SerializedObject(owner).FindProperty(field).floatValue;
    private static void Vulnerable(SurvivalRunController run) => typeof(PlayerHealth).GetField("immuneUntil", Hidden).SetValue(run.Health, -1f);

    // The nearest spot to a wanted position with open land all around it.
    private static Vector2 Open(SurvivalRunController run, Vector2 wanted)
    {
        var map = run.Expedition.Map;
        for (int ring = 0; ring <= 20; ring++)
            for (int x = -ring; x <= ring; x++)
                for (int y = -ring; y <= ring; y++)
                {
                    if (Mathf.Max(Mathf.Abs(x), Mathf.Abs(y)) != ring) continue;
                    Vector2 point = map.Ground.GetCellCenterWorld(Cell(map, wanted + new Vector2(x, y) * 3));
                    bool open = true;
                    for (int dx = -11; dx <= 11 && open; dx++)
                        for (int dy = -11; dy <= 11 && open; dy++)
                            open = map.IsTerrainWalkable(Cell(map, point + new Vector2(dx, dy)));
                    if (open) return point;
                }
        throw new InvalidOperationException("No open land near " + wanted);
    }

    private static Vector3Int Cell(ExpeditionMap map, Vector2 point)
    {
        var cell = map.Ground.WorldToCell(point);
        cell.z = 0;
        return cell;
    }

    private static void Move(SurvivalRunController run, Vector2 position)
    {
        run.Player.transform.position = position;
        Physics2D.SyncTransforms();
    }

    private static void Need(bool pass, string message) { checks++; if (!pass) throw new InvalidOperationException(message); }
    private static void OnLog(string message, string stack, LogType type)
    {
        if ((stack == null || !stack.Contains("UnityEditor.Search")) && type is LogType.Error or LogType.Exception or LogType.Assert) { errors = true; firstError ??= message; }
    }

    private static void Finish(int code)
    {
        EditorApplication.update -= Update;
        Application.logMessageReceived -= OnLog;
        Debug.Log($"[EnemyAttackTelegraphChecks] {checks} assertions, exit {code}.");
        BatchCheckGuard.Finish(Key, code);
    }
}
