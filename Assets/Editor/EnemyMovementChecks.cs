using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

// Isolated Play Mode regression fixtures. Uses saved tuning; never installs or saves assets/scenes.
[InitializeOnLoad]
public static class EnemyMovementChecks
{
    private const string Key = "Rotline.EnemyMovementChecks";
    private static readonly Stack<IEnumerator> steps = new();
    private static readonly List<GameObject> fixtures = new();
    private static readonly List<string> observations = new();
    private static SurvivalRunController run;
    private static SpawnDirector spawner;
    private static NavigationService navigation;
    private static EnemyDefinition slime, charger, splitter, spreader;
    private static Vector2 center;
    private static bool started, gameErrors;
    private static int assertions;
    private static double next;

    static EnemyMovementChecks()
    {
        if (!SessionState.GetBool(Key, false)) return;
        BatchCheckGuard.RestoreProfile();
        next = EditorApplication.timeSinceStartup + 3;
        Application.logMessageReceived += OnLog;
        EditorApplication.update += Tick;
    }

    public static void RunApproachBatch() => Start("Approach");
    public static void RunSeparationBatch() => Start("Separation");
    public static void RunWallBatch() => Start("Wall");
    public static void RunChargeBatch() => Start("Charge");
    public static void RunSplitBatch() => Start("Split");
    public static void RunWanderBatch() => Start("Wander");
    public static void RunBatch() => Start("All");

    private static void Start(string mode)
    {
        BatchCheckGuard.Run(Key, 90, () =>
        {
            SessionState.SetString(Key + ".Mode", mode);
            BatchCheckGuard.Gameplay();
            EditorApplication.isPlaying = true;
        });
    }

    private static void OnLog(string message, string trace, LogType type)
    {
        if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) gameErrors = true;
    }

    private static void Tick()
    {
        if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup < next) return;
        try
        {
            if (!started)
            {
                Prepare();
                started = true;
                steps.Push(Scenario());
            }
            if (steps.Count == 0) { Finish(0); return; }
            var step = steps.Peek();
            if (!step.MoveNext()) { (steps.Pop() as IDisposable)?.Dispose(); return; }
            if (step.Current is IEnumerator child) steps.Push(child);
        }
        catch (Exception exception) { Debug.LogException(exception); Finish(1); }
    }

    private static void Prepare()
    {
        run = Object.FindFirstObjectByType<SurvivalRunController>();
        spawner = Object.FindFirstObjectByType<SpawnDirector>();
        navigation = Object.FindFirstObjectByType<NavigationService>();
        slime = AssetDatabase.LoadAssetAtPath<EnemyDefinition>("Assets/Data/Enemies/Def/EnemySlime.asset");
        charger = AssetDatabase.LoadAssetAtPath<EnemyDefinition>("Assets/Data/Alpha/Charger.asset");
        splitter = AssetDatabase.LoadAssetAtPath<EnemyDefinition>("Assets/Data/Alpha/Splitter.asset");
        spreader = AssetDatabase.LoadAssetAtPath<EnemyDefinition>("Assets/Data/Alpha/Spreader.asset");
        Require(run != null && run.IsRunning && spawner != null && navigation != null && slime != null && charger != null && splitter != null && spreader != null,
            "Saved Gameplay must initialize a running scene and the slime, charger, splitter and spreader assets.");
        spawner.SuspendSpawning = true; spawner.ClearEnemies();
        run.Player.GetComponent<PlayerCombatController>().enabled = false;
        run.Player.GetComponent<PlayerMovement>().enabled = false;
        run.Player.GetComponent<AlphaCorruptionHazard>().enabled = false;
        run.Player.GetComponent<Rigidbody2D>().linearVelocity = Vector2.zero;
        var ground = (Tilemap)typeof(NavigationService).GetField("groundTilemap", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(navigation);
        bool found = false;
        Physics2D.SyncTransforms();
        foreach (var cell in ground.cellBounds.allPositionsWithin)
        {
            center = ground.GetCellCenterWorld(cell);
            bool clear = true;
            // Leave collider clearance around the target and the whole approach corridor.
            for (float x = -2; x <= 3.5f && clear; x += .25f)
                for (float y = -2; y <= 2 && clear; y += .5f)
                {
                    Vector2 point = center + new Vector2(x, y);
                    clear = navigation.IsWalkable(point) && Physics2D.OverlapBox(point, Vector2.one * 1.1f, 0, 1 << 8) == null;
                }
            if (clear) { found = true; break; }
        }
        Require(found, "Need a clear authored area for natural movement fixtures.");
        run.Player.GetComponent<Rigidbody2D>().position = center;
        Physics2D.SyncTransforms();
        navigation.SetTarget(run.Player.transform);
        Require(Physics2D.GetIgnoreLayerCollision(7, 7) && Physics2D.GetIgnoreLayerCollision(7, 6) &&
            !Physics2D.GetIgnoreLayerCollision(7, 8), "Preserve enemy/enemy, enemy/player and enemy/world collision policy.");
        Observe($"Fixtures use original Slime band={slime.MinimumDistance:R}..{slime.MaximumDistance:R}, attack={slime.MeleeAttackRange:R}, speed={slime.MoveSpeed:R}; target={center}.");
    }

    private static IEnumerator Scenario()
    {
        string mode = SessionState.GetString(Key + ".Mode", "All");
        if (mode == "All" || mode == "Approach")
        {
            yield return Approach("edge approach", slime.MaximumDistance + .004f, true);
            yield return Approach("far approach", 3, true);
            yield return Approach("edge retreat", slime.MinimumDistance - .004f, false);
            float preferred = (slime.MinimumDistance + slime.MaximumDistance) * .5f;
            var enemy = Spawn(preferred);
            Vector2 before = enemy.GetComponent<EnemyMovementMotor>().Position;
            yield return Wait(1);
            Require(Vector2.Distance(before, enemy.GetComponent<EnemyMovementMotor>().Position) < .001f &&
                enemy.GetComponent<EnemyMovementMotor>().Velocity.sqrMagnitude < .000001f,
                "A lone enemy inside its band must remain still, without orbiting.");
            Observe("Inside band: stopped without orbiting.");
            spawner.ClearEnemies();
        }
        if (mode == "All" || mode == "Wall") yield return AroundWall();
        if (mode == "All" || mode == "Charge")
        {
            yield return Charge(false);
            yield return Charge(true);
        }
        if (mode == "All" || mode == "Split") Split();
        if (mode == "All" || mode == "Wander") yield return Wander();
        if (mode == "All" || mode == "Separation")
        {
            Separation();
            yield return Crowd();
        }
        Require(!gameErrors, "Movement fixtures must not log runtime errors.");
    }

    private static EnemyActor Spawn(float distance)
    {
        spawner.ClearEnemies();
        return spawner.SpawnSpecific(slime, center + Vector2.right * distance);
    }

    private static IEnumerator Approach(string name, float distance, bool requireAttack)
    {
        var enemy = Spawn(distance);
        float before = run.Health.Current;
        yield return Wait(1.5f);
        float actual = Vector2.Distance(enemy.GetComponent<EnemyMovementMotor>().Position, center);
        Observe($"{name}: start={distance:R}, final={actual:R}, health={before:R}->{run.Health.Current:R}.");
        Require(actual >= slime.MinimumDistance - .0001f && actual <= slime.MaximumDistance + .0001f,
            $"{name} must enter the saved band; distance={actual:R}.");
        if (requireAttack)
        {
            Require(run.Health.Current < before, name + " must cause natural EnemyActor melee damage after arriving.");
            Require(enemy.GetComponent<Collider2D>().Distance(run.Player.GetComponent<Collider2D>()).distance > .04f,
                "Arrival damage must come from melee range, not overlapping colliders.");
        }
        Require(enemy.GetComponent<EnemyMovementMotor>().Velocity.sqrMagnitude < .000001f,
            name + " must stop after entering its band.");
        spawner.ClearEnemies();
    }

    // A three-cell wall stands between the enemy and the target, so only a detour arrives.
    private static IEnumerator AroundWall()
    {
        var obstacles = (Tilemap)typeof(NavigationService).GetField("obstacleTilemap", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(navigation);
        TileBase wall = null;
        foreach (var cell in obstacles.cellBounds.allPositionsWithin)
            if ((wall = obstacles.GetTile(cell)) != null) break;
        Require(wall != null, "Saved Gameplay needs one obstacle tile to borrow for the wall fixture.");
        Vector3Int middle = obstacles.WorldToCell(center) + Vector3Int.right * 2;
        for (int y = -1; y <= 1; y++) obstacles.SetTile(middle + Vector3Int.up * y, wall);
        navigation.RefreshGrid();
        yield return Wait(.2f);

        spawner.ClearEnemies();
        var enemy = spawner.SpawnSpecific(slime, center + Vector2.right * 3.5f);
        var motor = enemy.GetComponent<EnemyMovementMotor>();
        float begun = Time.time;
        while (Time.time < begun + 8 && Vector2.Distance(motor.Position, center) > slime.MaximumDistance)
            yield return null;
        float distance = Vector2.Distance(motor.Position, center), elapsed = Time.time - begun;
        Observe($"Around wall: arrived in {elapsed:R}s, distance={distance:R}.");
        Require(distance <= slime.MaximumDistance + .0001f, $"An enemy behind a wall must walk around it; distance={distance:R}.");
        Require(elapsed <= 6, $"The detour must not stall beside the wall; took {elapsed:R}s.");

        spawner.ClearEnemies();
        for (int y = -1; y <= 1; y++) obstacles.SetTile(middle + Vector3Int.up * y, null);
        navigation.RefreshGrid();
        yield return Wait(.2f);
    }

    // A charger in range aims, then dashes through where the target stood. Standing still gets hit;
    // stepping aside once the aim locks does not.
    private static IEnumerator Charge(bool dodge)
    {
        var body = run.Player.GetComponent<Rigidbody2D>();
        spawner.ClearEnemies();
        var enemy = spawner.SpawnSpecific(charger, center + Vector2.right * 3.4f);
        var motor = enemy.GetComponent<EnemyMovementMotor>();
        Require(enemy.Dash != null, "The charger asset must use the charge movement.");
        float before = run.Health.Current, begun = Time.time;
        while (Time.time < begun + 2 && !enemy.Dash.AimLocked) yield return null;
        Require(enemy.Dash.AimLocked && motor.Velocity.sqrMagnitude < .000001f, "A charger in range must stand still and lock its aim.");
        Require(Vector2.Dot(enemy.Dash.Aim, Vector2.left) > .99f, $"The aim must point at the target; aim={enemy.Dash.Aim}.");
        Require(run.Health.Current >= before, "Aiming must not hurt.");
        if (dodge) { body.position = center + Vector2.up * 2; Physics2D.SyncTransforms(); }
        while (Time.time < begun + 3 && !enemy.Dash.Dashing) yield return null;
        Require(enemy.Dash.Dashing, "The dash must follow the aim.");
        Vector2 start = motor.Position;
        while (Time.time < begun + 5 && enemy.Dash.Dashing) yield return null;
        Vector2 travelled = motor.Position - start;
        Observe($"Charge ({(dodge ? "dodged" : "stood still")}): travelled={travelled}, health={before:R}->{run.Health.Current:R}.");
        Require(!enemy.Dash.Dashing && travelled.x < -3 && Mathf.Abs(travelled.y) < .2f,
            $"The dash must keep its locked line past the target; travelled={travelled}.");
        Require(dodge ? run.Health.Current >= before : run.Health.Current < before,
            dodge ? "Stepping aside after the lock must dodge the dash." : "A dash through the target must hurt it.");
        spawner.ClearEnemies();
        body.position = center;
        Physics2D.SyncTransforms();
    }

    // A killed splitter leaves its children where it died; they do not split again, and clearing the field splits nothing.
    private static void Split()
    {
        var child = splitter.SplitInto;
        Require(child != null && child.SplitInto == null && splitter.SplitCount == 2, "The splitter asset splits into two enemies that do not split.");
        int kills = 0;
        void Count(Vector2 position) => kills++;
        spawner.EnemyKilled += Count;
        spawner.ClearEnemies();
        Vector2 spot = center + Vector2.right * 3;
        var parent = spawner.SpawnSpecific(splitter, spot);
        parent.TakeDamage(parent.CurrentHealth);

        var children = new List<EnemyActor>();
        foreach (var enemy in Object.FindObjectsByType<EnemyActor>(FindObjectsSortMode.None))
            if (enemy.Definition == child && !enemy.IsDead) children.Add(enemy);
        Require(spawner.ActiveCount == 2 && children.Count == 2, $"A killed splitter leaves two children; active={spawner.ActiveCount}, children={children.Count}.");
        foreach (var enemy in children)
            Require(Vector2.Distance(enemy.transform.position, spot) <= 1 && enemy.CurrentHealth == enemy.MaximumHealth,
                $"A child starts at full health beside the death position; at {(Vector2)enemy.transform.position}.");
        Require(Vector2.Distance(children[0].transform.position, children[1].transform.position) > .5f, "The children start apart.");
        foreach (var enemy in children) enemy.TakeDamage(enemy.CurrentHealth);
        Require(spawner.ActiveCount == 0 && kills == 3, $"Children do not split and every death is a kill; active={spawner.ActiveCount}, kills={kills}.");

        spawner.SpawnSpecific(splitter, spot);
        spawner.ClearEnemies();
        Require(spawner.ActiveCount == 0 && kills == 3, "Clearing the field does not split.");
        spawner.EnemyKilled -= Count;
        Observe($"Split: {splitter.name} -> {splitter.SplitCount} x {child.name}, {kills} kills.");
    }

    // A spreader roams by itself while the target is far and runs from a target inside its minimum distance.
    private static IEnumerator Wander()
    {
        Require(spreader.Movement is WanderMovementDefinition && spreader.MinimumDistance > 3.5f, "The spreader asset wanders and keeps away.");
        spawner.ClearEnemies();
        // Any open spot outside the distance it runs from.
        Vector2 far = center;
        for (int i = 0; i < 24 && far == center; i++)
        {
            Vector2 point = center + new Vector2(Mathf.Cos(i * Mathf.PI / 12), Mathf.Sin(i * Mathf.PI / 12)) * (spreader.MinimumDistance + 1.5f);
            if (navigation.IsWalkable(point) && Physics2D.OverlapBox(point, Vector2.one * 1.1f, 0, 1 << 8) == null) far = point;
        }
        Require(far != center, "Need open ground outside the spreader's minimum distance.");
        var enemy = spawner.SpawnSpecific(spreader, far);
        var motor = enemy.GetComponent<EnemyMovementMotor>();
        float health = run.Health.Current, travelled = 0;
        Vector2 last = motor.Position;
        float until = Time.time + 3;
        bool onGround = true;
        while (Time.time < until && onGround)
        {
            yield return null;
            travelled += Vector2.Distance(last, motor.Position);
            last = motor.Position;
            onGround = navigation.IsWalkable(last);
        }
        Observe($"Wander: travelled {travelled:R} in 3s from {far} to {last}.");
        Require(onGround, $"A wandering enemy must stay on walkable ground; at {last}.");
        Require(travelled > spreader.MoveSpeed, $"A spreader must roam by itself while the target is far; travelled={travelled:R}.");

        spawner.ClearEnemies();
        enemy = spawner.SpawnSpecific(spreader, center + Vector2.right * 3);
        motor = enemy.GetComponent<EnemyMovementMotor>();
        float before = Vector2.Distance(motor.Position, center);
        yield return Wait(1);
        float after = Vector2.Distance(motor.Position, center);
        Observe($"Flee: distance {before:R}->{after:R} in 1s.");
        Require(after > before + spreader.MoveSpeed * .5f, $"A spreader must run from a target inside its minimum distance; {before:R}->{after:R}.");
        Require(navigation.IsWalkable(motor.Position) && run.Health.Current >= health, "A fleeing spreader stays on walkable ground and does not hurt.");
        spawner.ClearEnemies();
    }

    private static void Separation()
    {
        var self = Fixture("Separation self", new Vector2(1000, 1000));
        var other = Fixture("Separation other", new Vector2(1000.3f, 1000));
        var steering = new EnemySteering(self.transform, self.GetComponent<Collider2D>(), null, .9f, .45f);
        Vector2 origin = self.transform.position;
        Physics2D.SyncTransforms();
        Vector2 inside = steering.Direction(origin, Vector2.zero, false);
        Require(inside.x < 0 && inside.magnitude <= .35001f, "Inside-radius separation must repel gently.");
        other.transform.position = origin + Vector2.right * .9f;
        Physics2D.SyncTransforms();
        Require(steering.Direction(origin, Vector2.zero, false).sqrMagnitude < .000001f,
            "A neighbour centered on the radius must not attract.");
        other.transform.position = origin + Vector2.right * 1.1f;
        Physics2D.SyncTransforms();
        bool captured = Array.IndexOf(Physics2D.OverlapCircleAll(origin, .9f, 1 << 7), other.GetComponent<Collider2D>()) >= 0;
        Require(captured, "Outside-center fixture must still be captured by its collider edge.");
        Vector2 outside = steering.Direction(origin, Vector2.zero, false);
        Observe($"Separation: inside={inside}, outside-center captured={captured}, outside steering={outside}.");
        Require(outside.sqrMagnitude < .000001f, "Collider-only overlap outside the center radius must not attract.");
        other.transform.position = origin;
        Physics2D.SyncTransforms();
        Vector2 overlap = steering.Direction(origin, Vector2.zero, false);
        var reverse = new EnemySteering(other.transform, other.GetComponent<Collider2D>(), null, .9f, .45f)
            .Direction(origin, Vector2.zero, false);
        Require(float.IsFinite(overlap.x) && float.IsFinite(overlap.y) && overlap.sqrMagnitude > 0 && overlap.magnitude <= .35001f,
            "Complete overlap must produce a finite, nonzero bounded correction.");
        Require(Vector2.Dot(overlap, reverse) < 0, "The two overlapping fixture enemies must separate in opposite directions.");
        for (int i = 0; i < 30; i++)
            Fixture("Dense separation neighbour", origin + new Vector2(Mathf.Cos(i * .2f), Mathf.Sin(i * .2f)) * .3f);
        Physics2D.SyncTransforms();
        Vector2 dense = steering.Direction(origin, Vector2.zero, false);
        Require(float.IsFinite(dense.x) && float.IsFinite(dense.y) && dense.magnitude <= .35001f,
            "A crowd above the 24-collider query capacity must keep finite bounded steering.");
        Observe($"Complete overlap={overlap}/{reverse}; dense bounded correction={dense}.");
    }

    private static GameObject Fixture(string name, Vector2 position)
    {
        var obj = new GameObject(name, typeof(BoxCollider2D));
        obj.layer = 7; obj.transform.position = position;
        obj.GetComponent<BoxCollider2D>().size = Vector2.one * .7f;
        fixtures.Add(obj);
        return obj;
    }

    private static IEnumerator Crowd()
    {
        spawner.ClearEnemies();
        var enemies = new List<EnemyActor>();
        for (int i = 0; i < 4; i++)
        {
            float angle = (i - 1.5f) * .12f;
            enemies.Add(spawner.SpawnSpecific(slime, center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * 1.25f));
        }
        float before = AverageSpacing(enemies);
        yield return Wait(2);
        float after = AverageSpacing(enemies);
        Require(after > before + .05f, "Nearby real enemies must spread without physical collision.");
        foreach (var enemy in enemies)
        {
            float distance = Vector2.Distance(center, enemy.GetComponent<EnemyMovementMotor>().Position);
            Require(distance >= slime.MinimumDistance - .06f && distance <= slime.MaximumDistance + .06f,
                $"Crowd must stay near its distance band; distance={distance:R}.");
        }
        Observe($"Natural four-enemy crowd: mean spacing {before:R}->{after:R}; all near saved band.");
        spawner.ClearEnemies();
    }

    private static float AverageSpacing(List<EnemyActor> enemies)
    {
        float total = 0; int pairs = 0;
        for (int i = 0; i < enemies.Count; i++)
            for (int j = i + 1; j < enemies.Count; j++)
            { total += Vector2.Distance(enemies[i].transform.position, enemies[j].transform.position); pairs++; }
        return total / pairs;
    }

    private static IEnumerator Wait(float seconds)
    {
        float until = Time.time + seconds;
        while (Time.time < until) yield return null;
    }

    private static void Observe(string message) { observations.Add(message); Debug.Log("[EnemyMovement] " + message); }
    private static void Require(bool condition, string message)
    { assertions++; if (!condition) throw new InvalidOperationException(message); }
    private static void Finish(int code)
    {
        EditorApplication.update -= Tick;
        Application.logMessageReceived -= OnLog;
        foreach (var fixture in fixtures) if (fixture != null) Object.DestroyImmediate(fixture);
        Debug.Log($"[EnemyMovement] {SessionState.GetString(Key + ".Mode", "All")}: {assertions} assertions, exit {code}.");
        BatchCheckGuard.Finish(Key, code);
    }
}
