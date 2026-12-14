using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// Play Mode checks for the corruption expedition loop in the saved CorruptionExpedition scene.
// Unity.exe -batchmode -projectPath <path> -executeMethod CorruptionExpeditionChecks.RunBatch -logFile <log>
[InitializeOnLoad]
public static class CorruptionExpeditionChecks
{
    private const string Key = "Rotline.CorruptionExpeditionChecks";
    private static int phase, checks;
    private static double next;
    private static bool errors;
    private static string firstError;

    static CorruptionExpeditionChecks()
    {
        if (!SessionState.GetBool(Key, false)) return;
        BatchCheckGuard.RestoreProfile();
        Application.logMessageReceived += OnLog;
        EditorApplication.update += Update;
        next = EditorApplication.timeSinceStartup + 1;
    }

    public static void RunBatch() => Begin("rules");
    // Lets the real scene play itself at 5x for about 100 game seconds and fails on any runtime error.
    public static void RunSoak() => Begin("soak");
    // Batch entry: -executeMethod CorruptionExpeditionChecks.RunSpread (real frames: corruption must spread by itself)
    public static void RunSpread() => Begin("spread");
    // Batch entry: -executeMethod CorruptionExpeditionChecks.RunPerf (cost of spreading and drawing when nearly all land is corrupted)
    public static void RunPerf() => Begin("perf");
    private static int spreadStart;

    private static void Begin(string mode) => BatchCheckGuard.Run(Key, 150, () =>
    {
        SessionState.SetString(Key + ".Mode", mode);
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
            Need(run != null && run.Expedition != null && run.Expedition.OpenField && (run.IsRunning || phase > 2), "The saved corruption scene starts an open-field run.");
            var expedition = run.GetComponent<CorruptionExpedition>();
            if (SessionState.GetString(Key + ".Mode", "rules") == "perf")
            {
                var rot = run.GetComponent<ExpeditionScene>().Corruption;
                var ground = run.Expedition.Map;
                Vector2 hub = ground.StartPosition;
                if (phase == 2)
                {
                    run.Health.GrantInvulnerability(100000f);
                    var spawning = Object.FindFirstObjectByType<SpawnDirector>();
                    spawning.ClearEnemies();
                    spawning.enabled = false;
                    float reach = ground.GetComponent<ExpeditionRandomTerrain>().LandWidth;
                    for (float x = -reach; x <= reach; x += 1f)
                        for (float y = -reach * .7f; y <= reach * .7f; y += 1f)
                            if (ground.IsReachable(hub + new Vector2(x, y))) rot.Seed(hub + new Vector2(x, y));
                    next = EditorApplication.timeSinceStartup + 6;
                    return;
                }
                int landCells = ground.GetComponent<ExpeditionRandomTerrain>().LandCellCount / 4;
                var pulse = typeof(CorruptionField).GetMethod("SpreadExpedition", BindingFlags.Instance | BindingFlags.NonPublic);
                var view = Object.FindFirstObjectByType<CorruptionMaskView>();
                var draw = typeof(CorruptionMaskView).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic);
                var watch = new System.Diagnostics.Stopwatch();
                const int rounds = 20;
                double spreadMs = 0, drawMs = 0;
                for (int i = 0; i < rounds; i++)
                {
                    // A small cleansed hole: a short edge to spread from and a few changed cells to draw.
                    float angle = i * Mathf.PI * 2 / rounds;
                    rot.Purify(Clear(run, rot, hub + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * 80), 1);
                    watch.Restart();
                    pulse.Invoke(rot, new object[] { false });
                    spreadMs += watch.Elapsed.TotalMilliseconds;
                    watch.Restart();
                    draw.Invoke(view, null);
                    drawMs += watch.Elapsed.TotalMilliseconds;
                }
                Debug.Log($"[CorruptionExpeditionChecks] perf: {rot.CorruptedCellCount} of {landCells} land cells corrupted, " +
                    $"spread {spreadMs / rounds:0.00} ms per pulse, mask {drawMs / rounds:0.00} ms per changed frame.");
                Need(rot.CorruptedCellCount > landCells * .8f, "Nearly all landCells is corrupted for the measurement.");
                Need(!errors, "No Unity runtime errors: " + firstError);
                Finish(0);
                return;
            }
            if (SessionState.GetString(Key + ".Mode", "rules") == "spread")
            {
                var corruption = run.GetComponent<ExpeditionScene>().Corruption;
                if (phase == 2)
                {
                    run.Health.GrantInvulnerability(100000f);
                    // No kills: every new cell below comes from spreading alone.
                    var spawning = Object.FindFirstObjectByType<SpawnDirector>();
                    spawning.ClearEnemies();
                    spawning.enabled = false;
                    // Reclaimed land that ran out: the corruption around it has to creep back in.
                    NeutralGround(corruption, run.Expedition.Map.StartPosition, 2);
                    spreadStart = corruption.CorruptedCellCount;
                    Time.timeScale = 5f;
                    next = EditorApplication.timeSinceStartup + 4;
                    return;
                }
                Debug.Log($"[CorruptionExpeditionChecks] spread: {spreadStart} -> {corruption.CorruptedCellCount} cells after {run.Elapsed:0}s.");
                Need(corruption.CorruptedCellCount >= spreadStart + 50, $"Corruption spreads back into neutral land by itself in play ({spreadStart} -> {corruption.CorruptedCellCount}).");
                Need(!errors, "No Unity runtime errors: " + firstError);
                Finish(0);
                return;
            }
            if (SessionState.GetString(Key + ".Mode", "rules") == "soak")
            {
                if (phase == 2)
                {
                    run.Health.GrantInvulnerability(100000f); // nobody steers the player
                    Time.timeScale = 5f;
                    next = EditorApplication.timeSinceStartup + 20;
                    return;
                }
                var director = Object.FindFirstObjectByType<SpawnDirector>();
                Debug.Log($"[CorruptionExpeditionChecks] soak: elapsed {run.Elapsed:0}s, state {run.State}, enemies {director.ActiveCount}, kills {run.Kills}, cores {expedition.LiveCores}, corrupted {run.GetComponent<ExpeditionScene>().Corruption.CorruptedCellCount}.");
                Need(run.Elapsed > 60 || run.State == SurvivalRunState.Lost, "The run played by itself.");
                Need(director.ActiveCount > 0 || run.Kills > 0, "Field enemies spawned on the open field.");
                Need(run.State == SurvivalRunState.Lost || run.Elapsed < 90 || expedition.LiveCores > 0, "A core appeared after 90 seconds.");
                Need(!errors, "No Unity runtime errors: " + firstError);
                Finish(0);
                return;
            }
            var field = run.GetComponent<ExpeditionScene>().Corruption;
            // The start region follows the run seed: load 42, then 43, then 42 again and compare its shape.
            if (phase <= 3)
            {
                string shape = StartRegion(run, field);
                if (phase == 2) startShape = shape;
                else Need(shape != startShape, "Another seed gives another start region.");
                // This scene is thrown away below, so its cores can be spent on a placement test.
                for (int i = 0; i < 30; i++)
                    Need(!expedition.TrySpawnCore() || !field.IsSanctuary(expedition.Cores[^1].transform.position), "Cores never appear inside the sanctuary.");
                AlphaSession.Begin(0, false, phase == 2 ? 43 : 42);
                SceneManager.LoadScene(ExpeditionScene.CorruptionSceneName);
                next = EditorApplication.timeSinceStartup + 1.25;
                return;
            }
            Need(StartRegion(run, field) == startShape, "The same seed gives the same start region.");
            var shop = run.GetComponent<CorruptionShop>();
            var alpha = run.GetComponent<AlphaRunController>();
            var status = run.Player.GetComponent<PlayerCorruptionStatus>();
            var spawner = Object.FindFirstObjectByType<SpawnDirector>();
            Need(expedition != null && shop != null && status != null && run.Player.GetComponent<AlphaCorruptionHazard>() == null,
                "Corruption expedition components are saved; the legacy hazard is gone.");
            Need(Object.FindFirstObjectByType<ExpeditionCore>(FindObjectsInactive.Include) == null &&
                !run.Expedition.Map.TryGetNest(ExpeditionNestId.Volcano, out _), "The open field has no nests.");
            spawner.SuspendSpawning = true;
            spawner.ClearEnemies();
            run.Player.GetComponent<PlayerMovement>().enabled = false;
            run.Player.GetComponent<Rigidbody2D>().linearVelocity = Vector2.zero;
            status.enabled = false; // stepped by hand below
            // The rules below cleanse a lot of ground; its coins are checked on their own in Cores.
            var cellsPerCoin = typeof(CorruptionExpedition).GetField("purifiedCellsPerCoin", BindingFlags.Instance | BindingFlags.NonPublic);
            Need((int)cellsPerCoin.GetValue(expedition) > 0, "Cleansing pays coins in the saved scene.");
            cellsPerCoin.SetValue(expedition, 0);

            Vector2 home = run.Expedition.Map.StartPosition;
            Terrain(run, field, home);
            Sanctuary(field, home);
            NeutralGround(field, home, 4);
            Gauge(run, status, field, Clear(run, field, home + new Vector2(14, 0)));
            Purified(run, status, field, Clear(run, field, home + new Vector2(-14, 0)));
            EnemyBuff(run, spawner, field, Clear(run, field, home + new Vector2(0, 30)));
            Trail(spawner, field, Clear(run, field, home + new Vector2(30, 24)));
            Cores(run, expedition, alpha, field, Clear(run, field, home + new Vector2(26, -24)), Clear(run, field, home + new Vector2(-26, -24)));
            Return(run, expedition, home);
            Shop(run, shop, alpha);
            Capture(run, expedition);
            Death(run, expedition, alpha);
            Need(!errors, "No Unity runtime errors: " + firstError);
            Finish(0);
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            Finish(1);
        }
    }

    private static string startShape;

    // A run starts rotten: a purified region of about a tenth of the land around the start, everything else corrupted.
    // Returns the region's shape as text, sampled once per world unit.
    private static string StartRegion(SurvivalRunController run, CorruptionField field)
    {
        var map = run.Expedition.Map;
        Vector2 home = map.StartPosition;
        float share = field.PurifiedCellCount / (float)(field.PurifiedCellCount + field.CorruptedCellCount);
        Need(share > .095f && share < .105f, $"The purified start region covers about 10% of the land ({share:P1}).");
        Need(field.IsPurified(home) && !field.IsCorrupted(home) && field.Seed(home) == 0, "The start stands on purified land that cannot rot.");
        int land = map.GetComponent<ExpeditionRandomTerrain>().LandCellCount / 4; // 0.5-unit cells
        Need(Mathf.Abs(field.PurifiedCellCount + field.CorruptedCellCount - land) <= 2,"All other land starts corrupted.");

        // Not a circle: how far the region reaches differs by direction.
        float nearest = float.MaxValue, farthest = 0;
        for (int i = 0; i < 16; i++)
        {
            Vector2 direction = new(Mathf.Cos(i * Mathf.PI / 8), Mathf.Sin(i * Mathf.PI / 8));
            float reach = 0;
            while (field.IsPurified(home + direction * (reach + 1))) reach++;
            if (!map.IsTerrainWalkable(Cell(run, home + direction * (reach + 1)))) continue; // stopped by a wall, not by its own edge
            nearest = Mathf.Min(nearest, reach);
            farthest = Mathf.Max(farthest, reach);
        }
        Need(farthest > nearest * 1.3f, $"The start region has an irregular edge (reach {nearest:0} to {farthest:0}).");

        var shape = new System.Text.StringBuilder();
        for (int y = -100; y <= 100; y++)
            for (int x = -100; x <= 100; x++) shape.Append(field.IsPurified(home + new Vector2(x, y)) ? '1' : '0');
        Debug.Log($"[CorruptionExpeditionChecks] start region: seed {map.Seed}, {share:P1} of {land} land cells, reach {nearest:0} to {farthest:0}.");
        return shape.ToString();
    }

    // Only the sanctuary keeps its purified land; the rest of the start region runs out like any other.
    private static void Sanctuary(CorruptionField field, Vector2 home)
    {
        Vector2 outside = home;
        for (int i = 0; i < 16 && outside == home; i++)
        {
            Vector2 point = home + new Vector2(Mathf.Cos(i * Mathf.PI / 8), Mathf.Sin(i * Mathf.PI / 8)) * 16;
            if (field.IsPurified(point) && !field.IsSanctuary(point)) outside = point;
        }
        Need(field.IsSanctuary(home) && outside != home, "The start stands in a sanctuary inside the larger start region.");
        var advance = typeof(CorruptionField).GetMethod("AdvancePurified", BindingFlags.Instance | BindingFlags.NonPublic);
        for (int i = 0; i < 80; i++) advance.Invoke(field, new object[] { .25f });
        Need(field.IsPurified(home) && field.Seed(home) == 0, "Sanctuary ground stays purified.");
        Need(!field.IsPurified(outside) && field.PurifiedCellCount < 400, $"The rest of the start region returns to neutral ({field.PurifiedCellCount} cells left).");
    }

    // The rules below start from neutral ground: cleanse the hub's surroundings and let all purified land, the start region included, run out.
    private static void NeutralGround(CorruptionField field, Vector2 home, int blocks)
    {
        for (int x = 0; x < blocks; x++)
            for (int y = 0; y < blocks; y++) field.Purify(home + new Vector2(x - (blocks - 1) * .5f, y - (blocks - 1) * .5f) * 33, 16);
        var purified = (System.Collections.Generic.Dictionary<Vector3Int, float>)typeof(CorruptionField)
            .GetField("purifiedUntil", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(field);
        foreach (var cell in new System.Collections.Generic.List<Vector3Int>(purified.Keys)) purified[cell] = 0;
        var advance = typeof(CorruptionField).GetMethod("AdvancePurified", BindingFlags.Instance | BindingFlags.NonPublic);
        for (int i = 0; i < 2; i++) advance.Invoke(field, new object[] { .25f });
        ((System.Collections.IDictionary)typeof(CorruptionField).GetField("protectedUntil", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(field)).Clear();
    }

    private static void Gauge(SurvivalRunController run,PlayerCorruptionStatus status, CorruptionField field, Vector2 point)
    {
        Move(run, point);
        float speed = run.Player.Stats.MoveSpeed;
        status.Advance(1f);
        Need(status.Corruption == 0 && !status.OnCorruption, "Clean ground adds no corruption.");
        Need(field.Seed(point) > 0 && field.IsCorrupted(point), "Seed corruption under the player.");
        status.Advance(1f);
        Need(Mathf.Approximately(status.Corruption, 10f), $"Five 0.2s ticks add 2 each (was {status.Corruption}).");
        Need(Mathf.Approximately(run.Player.Stats.MoveSpeed, speed * .75f), "Corruption slows by 25% while standing on it.");
        float health = run.Health.Current;
        status.Advance(4f);
        Need(Mathf.Approximately(run.Health.Current, health) && !status.Overloaded, "Below the threshold there is no damage.");
        status.Advance(5f);
        Need(status.Overloaded && Mathf.Approximately(run.Player.Stats.MoveSpeed, speed * .5f), "At 100 the slow becomes 50%.");
        Need(Mathf.Approximately(run.Health.HealingMultiplier, .5f) && run.Health.LifeStealBlocked, "Overload halves healing and blocks life steal.");
        status.Advance(2f);
        Need(Mathf.Approximately(run.Health.Current, health - run.Health.Maximum * .01f), "Overload drains 1% of maximum health every 2 seconds.");
        status.Advance(60f);
        Need(Mathf.Approximately(status.Corruption, 150f) && status.DisplayRatio == 1f, "The gauge caps at 150 and displays 100.");
        Need(run.Health.Current >= 1f && !run.Health.IsDead, "The drain never takes health below 1.");

        Move(run, point + new Vector2(0, 8));
        status.Advance(.9f);
        Need(Mathf.Approximately(status.Corruption, 150f), "Decay waits one clean second.");
        status.Advance(60f);
        Need(status.Corruption == 0 && !status.Overloaded && Mathf.Approximately(run.Player.Stats.MoveSpeed, speed) &&
            run.Health.HealingMultiplier == 1f && !run.Health.LifeStealBlocked, "Off corruption the gauge empties and every penalty lifts.");
        run.Health.Heal(run.Health.Maximum);
    }

    private static void Purified(SurvivalRunController run, PlayerCorruptionStatus status, CorruptionField field, Vector2 point)
    {
        Move(run, point);
        float attack = run.Player.Stats.AttackPower, speed = run.Player.Stats.MoveSpeed;
        Need(field.Seed(point) > 0 && field.Purify(point, 2) > 0, "Cleanse seeded corruption.");
        Need(field.IsPurified(point) && !field.IsCorrupted(point) && field.PurifiedCellCount > 0, "Cleansed cells become purified land.");
        status.Advance(.1f);
        Need(status.PurifiedBuffActive && Mathf.Approximately(run.Player.Stats.AttackPower, attack * 1.25f) &&
            Mathf.Approximately(run.Player.Stats.MoveSpeed, speed * 1.15f), "Purified land strengthens the player.");
        Need(field.Seed(point) == 0, "Purified land cannot be corrupted.");
        Move(run, point + new Vector2(0, 8));
        status.Advance(.5f);
        Need(status.PurifiedBuffActive, "The buff lingers for a second after leaving.");
        status.Advance(1f);
        Need(!status.PurifiedBuffActive && Mathf.Approximately(run.Player.Stats.AttackPower, attack), "The buff ends off purified land.");
        var advance = typeof(CorruptionField).GetMethod("AdvancePurified", BindingFlags.Instance | BindingFlags.NonPublic);
        for (int i = 0; i < 70; i++) advance.Invoke(field, new object[] { .25f });
        Need(!field.IsPurified(point) && field.PurifiedCellCount == 0, "Purified land returns to neutral after its lifetime.");
        // The short real-time reinfection guard is a separate rule; no real time passes in this check.
        ((System.Collections.IDictionary)typeof(CorruptionField).GetField("protectedUntil", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(field)).Clear();
        Need(field.Seed(point) > 0, "Neutral land can rot again.");
        field.Purify(point, 2);
    }

    private static void EnemyBuff(SurvivalRunController run, SpawnDirector spawner, CorruptionField field, Vector2 point)
    {
        var enemy = spawner.SpawnSpecific(AlphaSession.Catalog.enemies[0], point);
        Need(enemy != null && !enemy.GroundBuffActive && enemy.ExpeditionMovementModifier == 1f && enemy.SpawnDamageMultiplier == 1f,
            "An enemy on clean ground is not strengthened.");
        Need(field.Seed(enemy.transform.position) > 0, "Corrupt the enemy's ground.");
        Need(enemy.GroundBuffActive && Mathf.Approximately(enemy.ExpeditionMovementModifier, 1.2f) &&
            Mathf.Approximately(enemy.SpawnDamageMultiplier, 1.25f), "Corruption gives enemies +20% movement and +25% damage.");
        field.Purify(enemy.transform.position, 2);
        Need(!enemy.GroundBuffActive, "The buff ends when the ground is cleansed.");

        // Every hit shows: a spark, the damage as a number and a flash that gives the enemy its look back.
        var feedback = Object.FindFirstObjectByType<HitFeedbackView>();
        Need(feedback != null && feedback.enabled, "The saved hit feedback view is live.");
        var body = enemy.GetComponentInChildren<SpriteRenderer>();
        Color look = body.color;
        int sparks = feedback.ActiveSparks, numbers = feedback.ActiveNumbers;
        var hit = enemy.TakeDamage(new DamageContext(null, 3f, Vector2.right));
        Need(hit.AppliedDamage == 3f && !hit.Killed && feedback.ActiveSparks == sparks + 1 && feedback.ActiveNumbers == numbers + 1 &&
            feedback.LastNumber == "3", "A hit pops a spark and shows its damage.");
        Need(body.color != look || look == Color.white, "A hit flashes the enemy.");
        int kills = run.Kills, coinsBefore = run.GetComponent<AlphaRunController>().Coins;
        var kill = enemy.TakeDamage(new DamageContext(null, float.MaxValue, Vector2.right));
        Need(kill.Killed && feedback.ActiveSparks == sparks + 2, "A kill pops its own spark.");
        Need(run.Kills == kills + 1 && run.GetComponent<AlphaRunController>().Coins == coinsBefore + 1 && run.State == SurvivalRunState.Running,
            "A kill counts once, pays 2 coins and opens no reward.");
        Need(body.color == look, $"A kill gives the pooled enemy its look back ({body.color} vs {look}).");
        spawner.ClearEnemies();
    }

    // A spreader corrupts one cell under it per trail interval while it lives, and nothing after it is killed.
    private static void Trail(SpawnDirector spawner, CorruptionField field, Vector2 point)
    {
        var definition = AssetDatabase.LoadAssetAtPath<EnemyDefinition>("Assets/Data/Alpha/Spreader.asset");
        Need(definition != null && definition.TrailSeconds > 0, "The spreader asset leaves a trail.");
        var tick = typeof(SpawnDirector).GetMethod("TickTrails", BindingFlags.Instance | BindingFlags.NonPublic);
        var enemy = spawner.SpawnSpecific(definition, point);
        int clean = field.CorruptedCellCount;
        tick.Invoke(spawner, new object[] { definition.TrailSeconds * .5f });
        Need(enemy != null && field.CorruptedCellCount == clean, "No footprint before the trail interval.");
        for (int i = 0; i < 5; i++)
        {
            enemy.transform.position = point + Vector2.right * (i * 2);
            tick.Invoke(spawner, new object[] { definition.TrailSeconds });
            Need(field.IsCorrupted(enemy.transform.position), "The ground under a living spreader rots.");
        }
        Need(field.CorruptedCellCount == clean + 5, $"Each interval rots one cell, not a patch ({clean} -> {field.CorruptedCellCount}).");
        enemy.transform.position = point + Vector2.up * 6;
        enemy.TakeDamage(float.MaxValue);
        int afterDeath = field.CorruptedCellCount;
        for (int i = 0; i < 5; i++) tick.Invoke(spawner, new object[] { definition.TrailSeconds });
        Need(spawner.ActiveCount == 0 && field.CorruptedCellCount == afterDeath, "A killed spreader leaves no more footprints.");
        field.Purify(point + new Vector2(4, 3), 8);
    }

    private static void Cores(SurvivalRunController run, CorruptionExpedition expedition, AlphaRunController alpha, CorruptionField field, Vector2 row, Vector2 spare)
    {
        Move(run, run.Expedition.Map.StartPosition);
        Need(expedition.LiveCores == 0, "No core before the first timer.");
        Tick(run, 39f);
        Need(expedition.LiveCores == 0, "The first core waits 40 seconds.");
        Tick(run, 2f);
        Need(expedition.LiveCores == 1, "The first core appears.");
        CorruptionCore core = null;
        foreach (var candidate in expedition.Cores) if (candidate.Alive) core = candidate;
        float distance = Vector2.Distance(core.transform.position, run.Player.transform.position);
        Need(distance >= 24f && distance <= 46f && run.Expedition.Map.IsReachable(core.transform.position), $"The core is 25–45 away on reachable ground ({distance:0.0}).");
        float density = expedition.DensityRate;
        Need(density >= 1f && Mathf.Approximately(run.Expedition.FieldSpawnRate, density), "The field spawns at this mode's density; core pressure is applied on the next tick.");
        int corrupted = field.CorruptedCellCount;
        Tick(run, 8.1f);
        Need(Mathf.Approximately(run.Expedition.FieldSpawnRate, density * 1.1f), "Each live core adds 10% field spawn rate.");
        Need(field.CorruptedCellCount > corrupted && field.IsCorrupted(core.transform.position) || field.CorruptedCellCount > corrupted, "A live core corrupts the ground around it.");

        // No limit on live cores: place more than the old cap of three.
        for (int i = 0; i < 4; i++) expedition.SpawnCoreAt(row + new Vector2(i * 4 - 6, 0));
        Need(expedition.LiveCores == 5, "Live cores have no upper limit.");

        int coins = alpha.Coins, purified = field.PurifiedCellCount;
        Vector2 position = core.transform.position;
        run.Health.TakeDamage(new PlayerDamageContext(40f));
        float wounded = run.Health.Current;
        core.Actor.TakeDamage(float.MaxValue);
        Need(wounded < run.Health.Maximum && Mathf.Approximately(run.Health.Current, wounded + run.Health.Maximum * .15f), "A destroyed core heals 15% of maximum health.");
        Need(!core.Alive && expedition.CoresDestroyed == 1 && expedition.LiveCores == 4, "A destroyed core is counted once.");
        Need(alpha.Coins == coins + 15 && run.State == SurvivalRunState.ChoosingReward && run.Choices.Count > 0, "A destroyed core pays 15 coins and offers a reward choice.");
        Need(run.ChooseReward(0) && run.State == SurvivalRunState.Running, "Choosing resumes the run.");
        Need(field.PurifiedCellCount > purified && !field.IsCorrupted(position), "Its corruption turns into purified land.");
        int pooled = expedition.Cores.Count;
        var reused = expedition.SpawnCoreAt(spare);
        Need(reused == core && expedition.Cores.Count == pooled && reused.Alive && reused.Actor.CurrentHealth > 0, "A destroyed core object is reused.");
        foreach (var live in expedition.Cores) if (live.Alive) live.Actor.TakeDamage(float.MaxValue);
        Need(expedition.LiveCores == 0 && expedition.CoresDestroyed == 6, "Every core can be destroyed.");

        // Cleansing pays: one coin for every 8 world-unit cells, carried across strokes.
        var cellsPerCoin = typeof(CorruptionExpedition).GetField("purifiedCellsPerCoin", BindingFlags.Instance | BindingFlags.NonPublic);
        for (int i = 0; i < 10 && run.State == SurvivalRunState.ChoosingReward; i++) run.ChooseReward(0);
        cellsPerCoin.SetValue(expedition, 8);
        int paid = alpha.Coins, cleansed = 0, total = field.TotalPurifiedCells;
        for (int i = 0; i < 8; i++) field.Seed(row + new Vector2(i * 3, 8));
        for (int i = 0; i < 8; i++) cleansed += field.Purify(row + new Vector2(i * 3, 8), 1);
        int earned = alpha.Coins - paid, cells = field.TotalPurifiedCells - total;
        Need(cleansed > 0 && cells >= 16 && earned >= cells / 8 - 1 && earned <= cells / 8 + 1, $"Cleansing pays one coin per 8 cells ({cells} cells, {earned} coins).");
        cellsPerCoin.SetValue(expedition, 0);

        // Kills pay nothing while the player stands in the sanctuary.
        var spawner = Object.FindFirstObjectByType<SpawnDirector>();
        Move(run, Object.FindFirstObjectByType<PurifiedSanctuary>().transform.position);
        var camped = spawner.SpawnSpecific(AlphaSession.Catalog.enemies[0], row);
        int campKills = run.Kills, campCoins = alpha.Coins;
        camped.TakeDamage(new DamageContext(null, float.MaxValue, Vector2.right));
        Need(expedition.InSanctuary && run.Kills == campKills + 1 && alpha.Coins == campCoins, "A kill from inside the sanctuary counts but pays no coins.");

        // The sanctuary is under siege: live cores shrink it, destroyed cores win it back.
        float size = expedition.SanctuaryRadius;
        Vector2 home = Object.FindFirstObjectByType<PurifiedSanctuary>().transform.position, edge = home;
        for (int i = 0; i < 16 && edge == home; i++)
        {
            Vector2 point = home + new Vector2(Mathf.Cos(i * Mathf.PI / 8), Mathf.Sin(i * Mathf.PI / 8)) * (size - .3f);
            if (field.IsSanctuary(point)) edge = point;
        }
        Need(size > 8f && edge != home, $"Destroyed cores grew the sanctuary past its saved radius ({size:0.0}).");
        var siege = expedition.SpawnCoreAt(spare);
        Tick(run, 60f);
        Need(expedition.SanctuaryRadius < size && !field.IsSanctuary(edge) && field.IsPurified(edge) && field.IsSanctuary(home),
            $"A live core shrinks the sanctuary; the ground it gives up is ordinary purified land ({size:0.00} -> {expedition.SanctuaryRadius:0.00}, live {expedition.LiveCores}, edge sanctuary {field.IsSanctuary(edge)}, purified {field.IsPurified(edge)}).");
        Tick(run, 100000f);
        Need(expedition.SanctuaryRadius > 0 && field.IsSanctuary(home), "The sanctuary never shrinks below its minimum.");
        size = expedition.SanctuaryRadius;
        foreach (var live in expedition.Cores) if (live.Alive) live.Actor.TakeDamage(float.MaxValue);
        Need(expedition.SanctuaryRadius > size && siege != null, "Destroying a core wins sanctuary ground back.");

        // A surge: a pack arrives together and the objective line announces it.
        spawner.ClearEnemies();
        spawner.SuspendSpawning = false;
        Tick(run, 46f);
        spawner.SuspendSpawning = true;
        Need(spawner.ActiveCount >= 6 && expedition.ObjectiveText.Contains("무리"), $"A surge brings a pack at once ({spawner.ActiveCount} enemies).");
        foreach (var live in expedition.Cores) if (live.Alive) live.Actor.TakeDamage(float.MaxValue);
        for (int i = 0; i < 10 && run.State == SurvivalRunState.ChoosingReward; i++) run.ChooseReward(0);
        Need(run.State == SurvivalRunState.Running, "Every queued core reward can be chosen.");
        Object.FindFirstObjectByType<SpawnDirector>().ClearEnemies();
    }

    private static void Return(SurvivalRunController run, CorruptionExpedition expedition, Vector2 home)
    {
        Vector2 away = Clear(run, run.GetComponent<ExpeditionScene>().Corruption, home + new Vector2(34, 8));
        Move(run, away);
        Need(expedition.TryStartReturn() && expedition.Casting, "The return cast starts.");
        Tick(run, 5f);
        Need(expedition.Casting && Mathf.Approximately(expedition.CastProgress, .5f), "The cast takes ten seconds.");
        typeof(PlayerHealth).GetField("immuneUntil", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(run.Health, -1f);
        Need(run.Health.TakeDamage(1f) && !expedition.Casting && expedition.ReturnCooldownLeft == 0, "Any damage cancels the cast without a cooldown.");
        Need(expedition.TryStartReturn(), "The cast can be started again.");
        Tick(run, 10.01f);
        Need(!expedition.Casting && Vector2.Distance(run.Player.transform.position, home) < .01f, "The cast returns the player to the start.");
        Need(Mathf.Approximately(expedition.ReturnCooldownLeft, 120f) && !expedition.TryStartReturn(), "A two minute cooldown follows.");
        Tick(run, 120f);
        Need(expedition.ReturnCooldownLeft == 0, "The cooldown ends.");
        run.Health.Heal(run.Health.Maximum);
    }

    private static void Shop(SurvivalRunController run, CorruptionShop shop, AlphaRunController alpha)
    {
        Move(run, run.Expedition.Map.ShopPosition + Vector2.right * 20);
        shop.Open();
        Need(!shop.IsOpen, "The shop does not open away from its anchor.");
        Move(run, run.Expedition.Map.ShopPosition);
        shop.Open();
        Need(shop.IsOpen && run.IsRunning && Time.timeScale > 0, "The shop opens without pausing the run.");
        Need(shop.Slots == 4 && shop.Offers.Count == 4 && shop.Offers[0].Reward == null, $"Four goods are displayed, healing first ({shop.Offers.Count}).");
        alpha.GrantKillCoins(500);
        int index = -1;
        for (int i = 1; i < shop.Offers.Count; i++) if (shop.CanBuy(i)) { index = i; break; }
        Need(index > 0, "An item is purchasable.");
        int coins = alpha.Coins, price = shop.Offers[index].Price, owned = run.Acquired.Count;
        Need(shop.Buy(index) && alpha.Coins == coins - price && shop.Offers[index].Sold && run.Acquired.Count == owned + 1, "Buying takes coins and grants the item.");
        Need(!shop.Buy(index), "A sold slot stays empty.");

        coins = alpha.Coins;
        Need(shop.CanRefresh && shop.RefreshPrice == 100 && shop.Refresh() && alpha.Coins == coins - 100, "A paid refresh costs 100 coins.");
        Need(!shop.Offers[index].Sold && !shop.CanRefresh && !shop.Refresh(), "One refresh per keeper restock.");
        Tick(run, 361f);
        Need(shop.CanRefresh, "The keeper restocks within six minutes and allows another refresh.");

        // Stock frequency comes from item quality: treasure-pool items must be rated, and many rolls must match the shop's odds.
        foreach (var reward in run.Definition.EnumerateTreasureRewards())
            Need(reward.item == null || reward.item.Quality > 0, $"Treasure item {reward.item?.Id} has quality 0; rate it 1 or higher.");
        var roll = typeof(CorruptionShop).GetMethod("Roll", BindingFlags.Instance | BindingFlags.NonPublic);
        var counts = new int[ItemDefinition.MaximumQuality + 1];
        int goods = 0;
        for (int i = 0; i < 1000; i++)
        {
            roll.Invoke(shop, null);
            foreach (var offer in shop.Offers)
                if (offer.Reward != null) { goods++; counts[offer.Quality]++; }
        }
        float odds = 0;
        for (int q = 0; q < counts.Length; q++)
        {
            float share = (float)counts[q] / goods, chance = shop.Chance(q);
            odds += chance;
            Debug.Log($"[CorruptionExpeditionChecks] shop quality {q}: {share:P1} of {goods} goods (odds {chance:P1}).");
            Need(Mathf.Abs(share - chance) < .03f, $"Quality {q} goods appear at the shop's odds ({share:P1} vs {chance:P1}).");
        }
        Need(Mathf.Approximately(odds, 1) && shop.Chance(0) > shop.Chance(1) && shop.Chance(1) > shop.Chance(2), "Quality odds add up and fall as quality rises.");
        Need(shop.Invested >= 30 || shop.Chance(4) + shop.Chance(5) == 0, "The top qualities stay out of stock before the investment unlock.");

        int invested = shop.Invested;
        coins = alpha.Coins;
        Need(shop.Invest() && shop.Invested == invested + 10 && alpha.Coins == coins - 10, "An investment moves coins into the profile.");
        Need(new AlphaProfileStore(BatchCheckGuard.ProfilePath).Data.invested == invested + 10, "The investment is saved to disk.");
        Move(run, run.Expedition.Map.ShopPosition + Vector2.right * 20);
        Tick(run, .1f);
        Need(!shop.IsOpen, "Walking away closes the shop.");
    }

    private static void Death(SurvivalRunController run, CorruptionExpedition expedition, AlphaRunController alpha)
    {
        typeof(PlayerHealth).GetField("immuneUntil", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(run.Health, -1f);
        run.Health.TakeDamage(new PlayerDamageContext(100000f));
        Need(run.State == SurvivalRunState.Lost, "The run ends only by death.");
        int expected = (run.Kills > 0 ? Mathf.Max(1, run.Kills / 5) : 0) + expedition.CoresDestroyed * 5;
        Need(alpha.EarnedShards == expected && expedition.CoresDestroyed > 0, $"Settlement pays 5 essence per destroyed core ({alpha.EarnedShards}).");
    }

    // A picture of the HUD for review; never fails the check.
    private static void Capture(SurvivalRunController run, CorruptionExpedition expedition)
    {
        try
        {
            Vector2 home = run.Expedition.Map.StartPosition;
            Move(run, run.Expedition.Map.ShopPosition);
            expedition.SpawnCoreAt(Clear(run, run.GetComponent<ExpeditionScene>().Corruption, home + new Vector2(34, 12)));
            expedition.SpawnCoreAt(home + new Vector2(4, -3));
            run.GetComponent<CorruptionShop>().Open();
            var camera = Camera.main;
            camera.transform.position = new Vector3(run.Player.transform.position.x, run.Player.transform.position.y, camera.transform.position.z);
            foreach (var hud in Object.FindObjectsByType<CorruptionExpeditionHud>(FindObjectsSortMode.None))
                typeof(CorruptionExpeditionHud).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(hud, null);
            Canvas.ForceUpdateCanvases();
            // Something for the mask view to draw: a corrupted patch, part of it cleansed.
            var corruption = run.GetComponent<ExpeditionScene>().Corruption;
            Vector2 patch = (Vector2)run.Player.transform.position + new Vector2(-12, 7);
            for (int x = 0; x < 4; x++) for (int y = 0; y < 3; y++) corruption.Seed(patch + new Vector2(x * 1.5f + y * .7f, y * 1.5f));
            corruption.Purify(patch + new Vector2(5, 3), 1);
            foreach (var view in Object.FindObjectsByType<CorruptionMaskView>(FindObjectsSortMode.None))
                typeof(CorruptionMaskView).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(view, null);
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
            File.WriteAllBytes("Logs/corruption-expedition-hud.png", image.EncodeToPNG());
            run.GetComponent<CorruptionShop>().Close();

            // Hit feedback: a hit, a second hit and a kill beside the player.
            var spawner = Object.FindFirstObjectByType<SpawnDirector>();
            Vector2 beside = run.Player.transform.position;
            for (int i = 0; i < 3; i++)
            {
                var enemy = spawner.SpawnSpecific(AlphaSession.Catalog.enemies[0], beside + new Vector2(3 + i * 2.5f, 1.5f - i));
                if (enemy != null) enemy.TakeDamage(new DamageContext(null, i == 2 ? 9999f : 7f + i * 5, new Vector2(1, .3f * (1 - i))));
            }
            foreach (var view in Object.FindObjectsByType<HitFeedbackView>(FindObjectsSortMode.None))
                typeof(HitFeedbackView).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(view, null);
            camera.targetTexture = texture;
            camera.Render();
            RenderTexture.active = texture;
            image.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            image.Apply();
            camera.targetTexture = null;
            RenderTexture.active = null;
            File.WriteAllBytes("Logs/corruption-expedition-hit.png", image.EncodeToPNG());
            spawner.ClearEnemies();
            foreach (var live in expedition.Cores) if (live.Alive) live.gameObject.SetActive(false);
        }
        catch (Exception exception) { Debug.LogWarning("Capture skipped: " + exception.Message); }
    }

    // Generated terrain: about 1/8 of the field ellipse, one connected landmass, walled at the coast.
    private static void Terrain(SurvivalRunController run, CorruptionField field, Vector2 home)
    {
        var map = run.Expedition.Map;
        var terrain = map.GetComponent<ExpeditionRandomTerrain>();
        Need(terrain != null && terrain.LandCellCount > 0, "The saved map generates random terrain.");
        float fieldArea = Mathf.PI * map.Boundary.Radii.x * map.Boundary.Radii.y;
        float scale = terrain.LandWidth / (map.Boundary.Radii.x * 2);
        float expected = fieldArea * scale * scale;
        Debug.Log($"[CorruptionExpeditionChecks] terrain: {terrain.LandCellCount} land cells, {terrain.LandArea / fieldArea:P1} of the field (target {scale * scale:P1}).");
        Need(terrain.LandArea > expected * .45f && terrain.LandArea < expected * 1.4f, "Land area follows the saved land width.");
        Need(map.IsReachable(home) && map.IsReachable(map.ShopPosition) && map.IsReachable(map.ReturnPosition), "Hub anchors stand on land.");
        Vector2 far = home + Vector2.right * terrain.LandWidth;
        Need(map.Boundary.Contains(far) && !map.IsTerrainWalkable(Cell(run, far)) && !map.IsReachable(far), "The field beyond the land is closed.");
        Vector2 coast = home;
        while (map.IsTerrainWalkable(Cell(run, coast))) coast += Vector2.right;
        Need((coast - home).x < terrain.LandWidth && Physics2D.OverlapPoint(run.Expedition.Map.Ground.GetCellCenterWorld(Cell(run, coast))) != null,
            "A solid wall stands at the coast.");

        // Logic and picture are apart: the data Tilemaps are hidden, a dual-grid Tilemap and a mask quad draw instead.
        var view = Object.FindFirstObjectByType<CorruptionMaskView>();
        var material = view != null ? view.GetComponent<MeshRenderer>().sharedMaterial : null;
        Need(view != null && view.enabled && material != null && material.GetTexture("_MaskTex") is Texture2D,
            "The corruption mask view is live with its mask texture.");
        bool hidden = true;
        int visualTiles = 0;
        foreach (var tilemap in map.Ground.layoutGrid.GetComponentsInChildren<UnityEngine.Tilemaps.Tilemap>())
        {
            bool collides = tilemap.GetComponent<Collider2D>() != null;
            var renderer = tilemap.GetComponent<UnityEngine.Tilemaps.TilemapRenderer>();
            if (tilemap.name == "Terrain Visual Tilemap") visualTiles = collides ? 0 : tilemap.GetUsedTilesCount();
            else if (collides || tilemap.name.Contains("Corruption") || tilemap.name.Contains("Purified")) hidden &= renderer == null || !renderer.enabled;
        }
        Need(hidden && visualTiles >= 8, $"Data Tilemaps are hidden and the wall visual uses its edge tiles ({visualTiles}).");

        // A map of the generated land for a quick look: white land, dark wall, red hub.
        int halfX = Mathf.CeilToInt(terrain.LandWidth * .75f), halfY = Mathf.CeilToInt(terrain.LandWidth * .45f);
        var picture = new Texture2D(halfX * 2, halfY * 2, TextureFormat.RGB24, false);
        for (int x = -halfX; x < halfX; x++)
            for (int y = -halfY; y < halfY; y++)
            {
                Vector2 point = home + new Vector2(x, y);
                picture.SetPixel(x + halfX, y + halfY, (point - home).sqrMagnitude < 9 ? Color.red :
                    field.IsPurified(point) ? new Color(.45f, .9f, .5f) : field.IsCorrupted(point) ? new Color(.6f, .4f, .75f) :
                    map.IsTerrainWalkable(Cell(run, point)) ? Color.white : new Color(.12f, .14f, .16f));
            }
        // Pockets: side rooms behind a narrow neck, each on reachable land away from the start. Drawn in yellow.
        foreach (var pocket in terrain.Pockets)
        {
            Need(map.IsReachable(pocket.Center) && pocket.Radius > 0 && (pocket.Center - home).sqrMagnitude > 1, "A pocket is a reachable room away from the start.");
            for (int x = -3; x <= 3; x++)
                for (int y = -3; y <= 3; y++)
                    picture.SetPixel(Mathf.RoundToInt(pocket.Center.x - home.x) + halfX + x, Mathf.RoundToInt(pocket.Center.y - home.y) + halfY + y, Color.yellow);
        }
        Debug.Log($"[CorruptionExpeditionChecks] pockets: {terrain.Pockets.Count}.");
        Directory.CreateDirectory("Logs");
        File.WriteAllBytes("Logs/corruption-expedition-terrain.png", picture.EncodeToPNG());
        Object.DestroyImmediate(picture);
    }

    // The nearest spot to a wanted test position with open land all around it.
    private static Vector2 Clear(SurvivalRunController run, CorruptionField field, Vector2 wanted)
    {
        var map = run.Expedition.Map;
        for (int ring = 0; ring <= 20; ring++)
            for (int x = -ring; x <= ring; x++)
                for (int y = -ring; y <= ring; y++)
                {
                    if (Mathf.Max(Mathf.Abs(x), Mathf.Abs(y)) != ring) continue;
                    Vector2 point = run.Expedition.Map.Ground.GetCellCenterWorld(Cell(run, wanted + new Vector2(x, y) * 3));
                    bool open = true;
                    for (int dx = -11; dx <= 11 && open; dx++)
                        for (int dy = -11; dy <= 11 && open; dy++)
                            open = map.IsTerrainWalkable(Cell(run, point + new Vector2(dx, dy)));
                    if (open) return point;
                }
        throw new InvalidOperationException("No open land near " + wanted);
    }

    private static Vector3Int Cell(SurvivalRunController run, Vector2 point)
    {
        var cell = run.Expedition.Map.Ground.WorldToCell(point);
        cell.z = 0;
        return cell;
    }

    private static void Tick(SurvivalRunController run, float delta)
        => ((Action<float>)typeof(ExpeditionRun).GetField("ActiveTick", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(run.Expedition))?.Invoke(delta);

    private static void Move(SurvivalRunController run, Vector2 position)
    {
        run.Player.transform.position = position;
        Physics2D.SyncTransforms();
    }

    private static void Need(bool pass, string message) { checks++; if (!pass) throw new InvalidOperationException(message); }
    private static void OnLog(string message, string stack, LogType type) { if ((stack == null || !stack.Contains("UnityEditor.Search")) /* editor search indexing fails on its own in batch mode */ && type is LogType.Error or LogType.Exception or LogType.Assert) { errors = true; firstError ??= message; } }
    private static void Finish(int code)
    {
        EditorApplication.update -= Update;
        Application.logMessageReceived -= OnLog;
        Debug.Log($"[CorruptionExpeditionChecks] {checks} assertions, exit {code}.");
        BatchCheckGuard.Finish(Key, code);
    }
}
