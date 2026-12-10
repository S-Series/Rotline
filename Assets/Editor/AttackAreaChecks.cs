using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// Play Mode check for the attack area view in the saved CorruptionExpedition scene: the player attacks by itself
// with the sword and then with the projectile weapon, and the view must draw the real swing arc and a trail.
// Unity.exe -batchmode -projectPath <path> -executeMethod AttackAreaChecks.RunBatch -logFile <log>
[InitializeOnLoad]
public static class AttackAreaChecks
{
    private const string Key = "Rotline.AttackAreaChecks";
    private const string Sword = "Assets/Data/Attack_Sword_Default..asset";
    private const string Projectile = "Assets/Data/CombatExamples/Weapon_Projectile.asset";
    private static int phase, checks;
    private static double next;
    private static bool errors, captured;
    private static string firstError;
    private static AttackAreaView view;
    private static float widestSwing, longestReach;
    private static int mostVertices, mostTraces, mostTrailPoints;

    static AttackAreaChecks()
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
        if (!EditorApplication.isPlaying) return;
        try
        {
            Watch();
            if (EditorApplication.timeSinceStartup < next) return;
            if (phase++ == 0)
            {
                AlphaSession.Begin(0, false, 42);
                SceneManager.LoadScene(ExpeditionScene.CorruptionSceneName);
                next = EditorApplication.timeSinceStartup + 1.25;
                return;
            }

            var run = Object.FindFirstObjectByType<SurvivalRunController>();
            var combat = run.Player.GetComponent<PlayerCombatController>();
            if (phase == 2)
            {
                view = Object.FindFirstObjectByType<AttackAreaView>();
                Need(view != null && view.isActiveAndEnabled, "The saved scene has a live attack area view.");
                var renderer = view.GetComponent<MeshRenderer>();
                Need(renderer.sharedMaterial != null && renderer.sortingLayerName == "Play Field", "Its renderer has a saved material and sorting layer.");
                Need(run.IsRunning && run.Player.GetComponent<PlayerModeController>().IsMode(PlayerMode.Combat), "The run starts in combat mode.");
                var spawner = Object.FindFirstObjectByType<SpawnDirector>();
                spawner.SuspendSpawning = true;
                spawner.ClearEnemies();
                run.Health.GrantInvulnerability(100000f);
                Equip(combat, Sword);
                next = EditorApplication.timeSinceStartup + 2.5;
                return;
            }
            if (phase == 3)
            {
                var weapon = AssetDatabase.LoadAssetAtPath<WeaponAttackDefinition>(Sword);
                float sweep = new SerializedObject(weapon.Motion).FindProperty("sweepAngle").floatValue;
                float wedge = WedgeDegrees(weapon.HitboxPrefab.GetComponent<PolygonCollider2D>());
                float range = run.Player.Stats.AttackRange;
                Debug.Log($"[AttackAreaChecks] swing: drawn {widestSwing:0.0} degrees to {longestReach:0.00}; hitbox sweeps {sweep} + {wedge:0.0} degrees to {range:0.00}; most vertices {mostVertices}.");
                Need(mostTraces > 0 && mostVertices >= 4, "A sword swing is drawn.");
                Need(Mathf.Abs(widestSwing - (sweep + wedge)) < 1f, "The drawn arc is as wide as the hitbox sweep.");
                Need(Mathf.Abs(longestReach - range) < range * .02f, "The drawn arc reaches as far as the attack range.");
                Equip(combat, Projectile);
                Reset();
                next = EditorApplication.timeSinceStartup + 2.5;
                return;
            }
            if (phase == 4)
            {
                Debug.Log($"[AttackAreaChecks] trail: most traces {mostTraces}, most trail points {mostTrailPoints}.");
                Need(mostTrailPoints >= 4, "A projectile leaves a trail.");
                combat.enabled = false; // ends every attack
                next = EditorApplication.timeSinceStartup + 1;
                return;
            }
            Need(view.ActiveTraces == 0 && view.VertexCount == 0, $"Everything fades once attacks stop ({view.ActiveTraces} traces left).");
            Need(!errors, "No Unity runtime errors: " + firstError);
            Finish(0);
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            Finish(1);
        }
    }

    // Every frame: remember the most the view showed, and take one picture of each weapon for review.
    private static void Watch()
    {
        if (view == null) return;
        mostTraces = Mathf.Max(mostTraces, view.ActiveTraces);
        mostVertices = Mathf.Max(mostVertices, view.VertexCount);
        mostTrailPoints = Mathf.Max(mostTrailPoints, view.TrailPoints);
        bool sword = phase == 2; // the sword plays until the third step runs
        if (sword)
        {
            widestSwing = Mathf.Max(widestSwing, view.LastSwingDegrees);
            longestReach = Mathf.Max(longestReach, view.LastSwingReach);
        }
        if (captured || phase > 3 || (sword ? view.LastSwingDegrees < 100f || view.VertexCount < 20 : view.TrailPoints < 30)) return;
        captured = true;
        Capture(sword ? "swing" : "trail");
    }

    private static void Reset()
    {
        mostTraces = mostVertices = mostTrailPoints = 0;
        captured = false;
    }

    private static void Equip(PlayerCombatController combat, string path)
    {
        var weapon = AssetDatabase.LoadAssetAtPath<WeaponAttackDefinition>(path);
        Need(weapon != null, "Saved weapon " + path);
        combat.EquipWeapon(weapon);
    }

    private static float WedgeDegrees(PolygonCollider2D collider)
    {
        float from = 0f, to = 0f;
        foreach (var point in collider.GetPath(0))
        {
            if (point.sqrMagnitude < .0001f) continue;
            float angle = Mathf.Atan2(point.y, point.x) * Mathf.Rad2Deg;
            from = Mathf.Min(from, angle);
            to = Mathf.Max(to, angle);
        }
        return to - from;
    }

    // A picture for review; never fails the check.
    private static void Capture(string name)
    {
        try
        {
            var camera = Camera.main;
            view.Refresh();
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
            File.WriteAllBytes($"Logs/attack-area-{name}.png", image.EncodeToPNG());
        }
        catch (Exception exception) { Debug.LogWarning("Capture skipped: " + exception.Message); }
    }

    private static void Need(bool condition, string message)
    {
        checks++;
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void OnLog(string message, string stack, LogType type)
    {
        if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
        errors = true;
        firstError ??= message;
    }

    private static void Finish(int code)
    {
        EditorApplication.update -= Update;
        Application.logMessageReceived -= OnLog;
        if (code == 0) Debug.Log($"[AttackAreaChecks] {checks} assertions passed.");
        BatchCheckGuard.Finish(Key, code);
    }
}
