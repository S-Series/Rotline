using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

[InitializeOnLoad]
public static class ExpeditionMechanicChecks
{
    private const string Key = "Rotline.ExpeditionMechanicChecks";
    private static int phase, checks;
    private static double next;
    private static bool errors, checkingRestart;

    static ExpeditionMechanicChecks()
    {
        if (!SessionState.GetBool(Key, false)) return;
        BatchCheckGuard.RestoreProfile();
        Application.logMessageReceived += OnLog;
        EditorApplication.update += Update;
        next = EditorApplication.timeSinceStartup + 1;
    }

    public static void RunVolcano() => Begin("volcano");
    public static void RunMaze() => Begin("maze");
    public static void RunFlood() => Begin("flood");
    public static void RunColony() => Begin("colony");
    public static void RunIntegrated() => Begin("integrated");
    public static void RunShop() => Begin("shop");
    public static void RunSettlement() => Begin("settlement");
    public static void RunReturn() => Begin("return");
    public static void RunSpawn() => Begin("spawn");

    private static void Begin(string mode) => BatchCheckGuard.Run(Key, 110, () =>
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
                SceneManager.LoadScene(ExpeditionScene.SceneName);
                next = EditorApplication.timeSinceStartup + 1.25;
                return;
            }

            var run = Object.FindFirstObjectByType<SurvivalRunController>();
            Need(run != null && run.IsRunning && run.Expedition.Map.Boundary.Bounds.size == new Vector2(1000, 600), "Load actual saved large expedition.");
            if (checkingRestart)
            {
                VerifyFreshRun(run);
                Need(!errors, "No Unity runtime errors after restart.");
                Finish(0);
                return;
            }
            Object.FindFirstObjectByType<SpawnDirector>().SuspendSpawning = true;
            run.Player.GetComponent<AlphaCorruptionHazard>().enabled = false;
            run.Player.GetComponent<PlayerMovement>().enabled = false;
            run.Player.GetComponent<Rigidbody2D>().linearVelocity = Vector2.zero;
            switch (SessionState.GetString(Key + ".Mode", "volcano"))
            {
                case "volcano": Volcano(run); break;
                case "maze": Maze(run); break;
                case "flood": Flood(run); break;
                case "colony": Colony(run); break;
                case "shop": Shop(run); break;
                case "settlement": Settlement(run); break;
                case "return": ReturnHold(run); break;
                case "spawn": FieldSpawn(run); break;
                case "integrated":
                    EndAndRestart(run);
                    return;
                default: throw new InvalidOperationException("Unsupported mechanic check mode.");
            }
            Need(!errors, "No Unity runtime errors.");
            Finish(0);
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            Finish(1);
        }
    }

    private static void EndAndRestart(SurvivalRunController run)
    {
        var maze = Object.FindFirstObjectByType<ExpeditionMaze>();
        var volcano = Object.FindFirstObjectByType<ExpeditionVolcano>();
        var flood = Object.FindFirstObjectByType<ExpeditionFlood>();
        var colony = Object.FindFirstObjectByType<ExpeditionColony>();
        Need(maze.IsBound && volcano.IsBound && flood.IsBound && colony.IsBound, "Four saved mechanics coexist in one real run.");

        var spawner = Object.FindFirstObjectByType<SpawnDirector>();
        spawner.ClearEnemies();
        var shots = AlphaHostileShots.Instance;
        shots.Clear();
        var ranged = colony.GetOrgan(ExpeditionColonyRole.Ranged);
        var movement = colony.GetOrgan(ExpeditionColonyRole.Movement);
        var definition = AlphaSession.Catalog.enemies[0];
        Vector2 nearRanged = NearOrgan(spawner, definition, ranged);
        Spawn(spawner, definition, nearRanged, ExpeditionNestId.Colony);
        var ally = Spawn(spawner, definition, NearOrgan(spawner, definition, movement), ExpeditionNestId.Colony);
        Move(run, nearRanged);
        Tick(run, 2.3f);
        Need(shots.ActiveCount == 1 && ally.ExpeditionMovementModifier > 1, "Active colony supplies a real projectile and an owned movement effect.");
        var packet = shots.CaptureShots().Single();
        Move(run, packet.Position);
        PlayerDamageResult taken = default;
        run.Health.DamageResolved += result => taken = result;
        ResetImmunity(run);
        typeof(AlphaHostileShots).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(shots, null);
        Need(taken.Context.RequestId == packet.Damage.RequestId && taken.Damage > 0, "The support projectile hits through the standard hostile-shot resolver.");
        Move(run, nearRanged);
        Tick(run, 2.3f);
        Need(shots.ActiveCount == 1, "Keep a ranged support projectile in flight for terminal cleanup.");

        // Start the meteor first: it keeps falling after the player leaves, while maze stacks decay outside the maze.
        AwaitMeteorWarning(run, volcano);
        Need(run.Expedition.Map.TryGetNest(ExpeditionNestId.Maze, out var mazeNest), "Find live maze for terminal test.");
        Move(run, mazeNest.Entry);
        Tick(run, 2.01f);
        Need(maze.Stacks > 0, "Maze has a live damage stack before death.");
        Need(volcano.Phase is ExpeditionMeteorPhase.Warning or ExpeditionMeteorPhase.Falling, "Meteor is pending when the run ends.");
        var field = run.GetComponent<ExpeditionScene>().Corruption;
        Need(run.Expedition.Map.TryGetNest(ExpeditionNestId.Flood, out var floodNest), "Find live flood for terminal test.");
        var channel = floodNest.PatternRoot.GetComponentInChildren<ExpeditionPatternSockets>().FloodChannel;
        Vector2 protectedPoint = default;
        foreach (var cell in channel.cellBounds.allPositionsWithin)
        {
            Vector2 point = channel.GetCellCenterWorld(cell);
            if (!channel.HasTile(cell) || !flood.IsChannelCell(point)) continue;
            protectedPoint = point;
            field.Seed(point);
            field.ApplyPurification(point, 10, 0);
            break;
        }
        Need(flood.IsFloodProtected(protectedPoint), "Flood owns a real purified-cell lease before death.");
        ResetImmunity(run);
        run.Health.TakeDamage(new PlayerDamageContext(100000, PlayerDamageKind.Environment));
        Need(run.State == SurvivalRunState.Lost && run.EndReason == SurvivalEndReason.Death, "Death uses the real finalized run state.");
        Need(!maze.IsBound && !volcano.IsBound && !flood.IsBound && !colony.IsBound && maze.Stacks == 0 &&
            volcano.Phase == ExpeditionMeteorPhase.Idle && flood.Phase == ExpeditionFloodPhase.Dry && colony.MovementRecipients == 0 &&
            !flood.IsFloodProtected(protectedPoint) && ally.ExpeditionMovementModifier == 1 && shots.ActiveCount == 0,
            "A terminal run releases every mechanic's transient state.");
        checkingRestart = true;
        run.Restart();
        next = EditorApplication.timeSinceStartup + 1.3;
    }

    private static void VerifyFreshRun(SurvivalRunController run)
    {
        var volcano = Object.FindFirstObjectByType<ExpeditionVolcano>();
        var maze = Object.FindFirstObjectByType<ExpeditionMaze>();
        var flood = Object.FindFirstObjectByType<ExpeditionFlood>();
        var colony = Object.FindFirstObjectByType<ExpeditionColony>();
        Need(volcano.IsBound && maze.IsBound && flood.IsBound && colony.IsBound && run.Expedition.CollectedCount == 0,
            "All four mechanics independently bind a fresh saved scene on restart.");
        Need(volcano.ResolvedStrikes == 0 && maze.Stacks == 0 && flood.PulseCount == 0 && colony.SupportShots == 0 &&
            Enum.GetValues(typeof(ExpeditionColonyRole)).Cast<ExpeditionColonyRole>().All(role => colony.GetOrgan(role).IsLive),
            "Restart has zero inherited hazards, stacks or projectiles and all fresh support organs.");
    }

    private static void Shop(SurvivalRunController run)
    {
        var alpha = run.GetComponent<AlphaRunController>();
        var map = run.Expedition.Map;
        Need(alpha != null && map.ShopAnchor != null, "Saved hub shop anchor and run controller exist.");
        Need(map.TryGetNest(ExpeditionNestId.Maze, out var far), "Pick a point far from the hub.");
        alpha.GrantKillCoins(100);
        ResetImmunity(run);
        run.Health.TakeDamage(new PlayerDamageContext(run.Health.Maximum * .8f));
        Need(run.IsRunning && run.Health.Maximum - run.Health.Current > 30, "Player stays hurt after one shop heal.");

        Move(run, far.Entry);
        Interact(run);
        Need(!run.Expedition.NearShop && run.State == SurvivalRunState.Running, "Interacting away from the shop opens nothing.");
        Move(run, map.ShopPosition);
        Interact(run);
        Need(run.Expedition.NearShop && run.State == SurvivalRunState.SystemMenu, "F at the saved shop anchor opens the shop page.");
        int coins = alpha.Coins, price = alpha.OfferPrice(0);
        Need(price > 0 && alpha.Buy(0) && alpha.Coins == coins - price, "A shop purchase spends coins.");
        Need(!alpha.CanBuy(0) && !alpha.Buy(0) && alpha.Coins == coins - price, "Each offer sells once per phase.");
        alpha.ClosePage();
        Need(run.State == SurvivalRunState.Running, "Closing the shop resumes the run.");

        Advance(run, run.Expedition.SecondsToPhase + .01f);
        Need(run.Expedition.Phase == 2 && run.IsRunning, "Active time reaches the next phase.");
        Hit(run, 10);
        Interact(run);
        Need(run.State == SurvivalRunState.SystemMenu && alpha.CanBuy(0) && alpha.Buy(0), "A phase change restocks the shop.");
        alpha.ClosePage();
    }

    private static void Settlement(SurvivalRunController run)
    {
        var alpha = run.GetComponent<AlphaRunController>();
        var profile = AlphaSession.Profile;
        int shards = profile.Data.shards;
        Need(run.Expedition.Map.TryGetNest(ExpeditionNestId.Maze, out var nest), "Pick a saved nest to clear.");
        KillCore(run, ExpeditionNestId.Maze);
        Move(run, nest.SafeDrop);
        Interact(run);
        Need(run.Expedition.CollectedCount == 1, "The dropped core piece is collected.");
        ResetImmunity(run);
        run.Health.TakeDamage(new PlayerDamageContext(100000, PlayerDamageKind.Environment));
        int expected = (run.Kills > 0 ? Mathf.Max(1, run.Kills / 5) : 0) + 5;
        Need(run.State == SurvivalRunState.Lost && alpha.EarnedShards == expected && profile.Data.shards == shards + expected,
            "A failed expedition pays five shards for its collected core on top of kills.");
        Need(profile.Data.bestCores == 1 && profile.Data.fastestExpeditionWin == 0, "The profile records cores but no win time for a loss.");
    }
    private static void ReturnHold(SurvivalRunController run)
    {
        var expedition = run.Expedition;
        var map = expedition.Map;
        var settings = (ExpeditionRunSettings)Read(expedition, "settings");
        var spawner = Object.FindFirstObjectByType<SpawnDirector>();
        Vector2 anchor = map.ReturnAnchor.position;
        Move(run, anchor);
        Interact(run);
        Need(!expedition.Returning, "The hold cannot start before every core piece is collected.");
        foreach (ExpeditionNestId id in Enum.GetValues(typeof(ExpeditionNestId)))
        {
            Need(map.TryGetNest(id, out var nest), "Selected nest exists.");
            KillCore(run, id);
            Move(run, nest.SafeDrop);
            Interact(run);
        }
        Need(run.IsRunning && expedition.CollectedCount == expedition.RequiredCount, "All four core pieces are collected.");

        Move(run, anchor + Vector2.right * (settings.returnRadius + 1));
        Interact(run);
        Need(!expedition.Returning, "The hold starts only inside the return zone.");
        Move(run, anchor);
        Interact(run);
        Need(expedition.Returning && expedition.ReturnProgress == 0, "F at the saved return anchor starts the hold.");

        Move(run, anchor + Vector2.right * (settings.returnRadius - .5f));
        Advance(run, 5);
        Hit(run, 5);
        Need(expedition.Returning && Mathf.Approximately(expedition.ReturnSecondsLeft, settings.returnSeconds - 5),
            "Moving inside the zone and taking damage keep the hold.");
        run.TogglePause();
        Advance(run, 20);
        run.TogglePause();
        Need(run.IsRunning && expedition.Returning && Mathf.Approximately(expedition.ReturnSecondsLeft, settings.returnSeconds - 5),
            "A pause neither advances nor resets the hold.");

        // Park the field spawn timer so the rate can be read without spawning anything.
        spawner.SuspendSpawning = false;
        Set(spawner, "spawnTimer", 100f);
        Advance(run, 1);
        Need(Mathf.Approximately((float)Read(spawner, "spawnTimer"), 100 - settings.returnSpawnRate) && settings.returnSpawnRate > 1,
            "Field spawning runs at the return rate while holding.");

        Move(run, anchor + Vector2.right * (settings.returnRadius + 1));
        Advance(run, 1);
        Need(run.IsRunning && !expedition.Returning && expedition.ReturnProgress == 0 &&
            Mathf.Approximately((float)Read(spawner, "spawnTimer"), 99 - settings.returnSpawnRate),
            "Leaving the zone resets the hold and restores the normal spawn rate.");
        spawner.SuspendSpawning = true;
        Move(run, anchor);
        Advance(run, 5);
        Need(!expedition.Returning, "Re-entering the zone does not resume the hold without F.");

        Interact(run);
        Advance(run, settings.returnSeconds - 1);
        Need(run.IsRunning && expedition.Returning, "The run continues until the full hold time has passed.");
        Advance(run, 1.01f);
        var profile = AlphaSession.Profile.Data;
        Need(run.State == SurvivalRunState.Won && !expedition.Returning, "Holding the zone for the full time wins the expedition.");
        Need(profile.wins == 1 && profile.bestCores == expedition.RequiredCount && profile.fastestExpeditionWin > 0,
            "The win settles with all cores and records its time.");
    }
    // Field enemies appear past the screen edge on reachable ground and are recycled once left behind.
    private static void FieldSpawn(SurvivalRunController run)
    {
        var map = run.Expedition.Map;
        var spawner = Object.FindFirstObjectByType<SpawnDirector>();
        var live = (System.Collections.Generic.HashSet<EnemyActor>)Read(spawner, "roamers");
        float margin = (float)Read(spawner, "spawnMargin"), band = (float)Read(spawner, "spawnBand");
        float soft = (float)Read(spawner, "softDespawnDistance"), hard = (float)Read(spawner, "hardDespawnDistance");
        Need(soft > margin + band && hard > soft, "Despawn radii lie beyond the spawn ring.");

        spawner.ClearEnemies();
        Rect screen = Follow(run);
        spawner.SuspendSpawning = false;
        for (int i = 0; i < 20; i++) Advance(run, 2.1f);
        spawner.SuspendSpawning = true;
        var roamers = live.ToArray();
        var points = roamers.Select(x => (Vector2)x.transform.position).ToArray();
        Need(roamers.Length >= 10, "The field keeps spawning around the starting hub.");
        Need(points.All(x => Off(screen, x) >= margin - .01f && Off(screen, x) <= (margin + band) * 1.5f),
            "Every field spawn lands in the ring beyond the screen edge.");
        Need(points.All(x => map.IsReachable(x) && !map.TryLocateNest(x, out _)), "Field spawns use reachable ground outside the nests.");

        int kills = run.Kills, others = spawner.ActiveCount - roamers.Length;
        int nearest = Array.IndexOf(points, points.OrderByDescending(x => x.x).First());
        Move(run, points[nearest] + Vector2.right * (screen.width * .5f + soft + 1));
        screen = Follow(run);
        Set(spawner, "softDespawnChance", 0f);
        Advance(run, 1.1f);
        Need(roamers[nearest].gameObject.activeSelf && roamers.Any(x => !x.gameObject.activeSelf) &&
            Enumerable.Range(0, roamers.Length).All(i => roamers[i].gameObject.activeSelf == (Off(screen, points[i]) <= hard)),
            "Only roamers past the far radius despawn at once.");
        Set(spawner, "softDespawnChance", 1f);
        Advance(run, 1.1f);
        Need(roamers.All(x => !x.gameObject.activeSelf) && live.Count == 0, "Off-screen roamers past the near radius despawn by chance.");
        Need(run.Kills == kills && spawner.ActiveCount - live.Count >= others, "Despawning is not a kill and leaves nest enemies alone.");
    }

    // The follow camera only moves in LateUpdate, so snap it for single-frame checks.
    private static Rect Follow(SurvivalRunController run)
    {
        var camera = Camera.main;
        Vector3 position = run.Player.transform.position;
        position.z = camera.transform.position.z;
        camera.transform.position = position;
        Vector2 half = new(camera.orthographicSize * camera.aspect, camera.orthographicSize);
        return new Rect((Vector2)position - half, half * 2);
    }

    private static float Off(Rect screen, Vector2 point)
        => Vector2.Max(Vector2.zero, Vector2.Max(screen.min - point, point - screen.max)).magnitude;

    private static void Interact(SurvivalRunController run)
        => typeof(ExpeditionRun).GetMethod("OnInteract", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(run.Expedition, null);

    private static void Colony(SurvivalRunController run)
    {
        var colony = Object.FindFirstObjectByType<ExpeditionColony>();
        Need(colony != null && colony.IsBound, "Saved colony mechanic is ready.");
        var healing = colony.GetOrgan(ExpeditionColonyRole.Healing);
        var movement = colony.GetOrgan(ExpeditionColonyRole.Movement);
        var ranged = colony.GetOrgan(ExpeditionColonyRole.Ranged);
        Need(healing.IsLive && movement.IsLive && ranged.IsLive && healing != movement && healing != ranged && movement != ranged,
            "Independent seeded roles bind three actual saved targets.");
        var spawner = Object.FindFirstObjectByType<SpawnDirector>();
        spawner.ClearEnemies();
        var shots = AlphaHostileShots.Instance;
        shots.Clear();
        var definition = AlphaSession.Catalog.enemies[0];
        Vector2 nearHealing = NearOrgan(spawner, definition, healing);
        Vector2 nearMovement = NearOrgan(spawner, definition, movement);
        Vector2 nearRanged = NearOrgan(spawner, definition, ranged);
        var healAlly = Spawn(spawner, definition, nearHealing, ExpeditionNestId.Colony);
        var movingAlly = Spawn(spawner, definition, nearMovement, ExpeditionNestId.Colony);
        var foreign = Spawn(spawner, definition, nearHealing, ExpeditionNestId.Volcano);
        var rangedAlly = Spawn(spawner, definition, nearRanged, ExpeditionNestId.Colony);
        Move(run, nearRanged);
        healAlly.TakeDamage(7);
        foreign.TakeDamage(7);
        float allyBefore = healAlly.CurrentHealth, foreignBefore = foreign.CurrentHealth;
        uint version = movingAlly.SpawnVersion;
        Physics2D.SyncTransforms();
        Tick(run, 2.5f);
        Need(healAlly.CurrentHealth > allyBefore && colony.HealingPulses == 1 && foreign.CurrentHealth == foreignBefore,
            "Healing pulse restores a nearby ally from its own nest only.");
        Need(movingAlly.ExpeditionMovementModifier > 1 && movingAlly.SpawnMovementMultiplier == 1.22f &&
            foreign.ExpeditionMovementModifier == 1, "A temporary movement factor preserves the phase snapshot and excludes the other nest.");
        Need(colony.SupportShots == 1 && shots.CaptureShots().Any(x => x.Damage.Kind == PlayerDamageKind.EnemyProjectile &&
            x.Damage.SourceInstanceId == ranged.Actor.GetInstanceID() && x.Damage.SourceSpawnVersion == ranged.Version), "Real hostile shots retain the ranged organ's source and generation.");
        int rangedSource = ranged.Actor.GetInstanceID();
        var oldShot = shots.CaptureShots().Single(x => x.Damage.SourceInstanceId == rangedSource);
        shots.Fire(nearRanged, Vector2.left, 1, 1, rangedAlly);
        ranged.gameObject.SetActive(false);
        Need(!ranged.IsLive && healing.IsLive && movement.IsLive && shots.CaptureShots().All(x => x.Damage.SourceInstanceId != rangedSource) &&
            shots.CaptureShots().Any(x => x.Damage.SourceInstanceId == rangedAlly.GetInstanceID()),
            "Disabling the ranged organ retires only its source-specific in-flight shots.");
        Tick(run, 2.3f);
        Need(colony.SupportShots == 1, "A disabled organ cannot emit new shots.");
        ranged.gameObject.SetActive(true);
        Tick(run, 2.3f);
        Need(colony.SupportShots == 2 && shots.CaptureShots().Any(x => x.Damage.SourceInstanceId == rangedSource &&
            (x.ShotId != oldShot.ShotId || x.Generation != oldShot.Generation)) &&
            shots.CaptureShots().All(x => x.ShotId != oldShot.ShotId || x.Generation != oldShot.Generation),
            "Reactivation may emit a new projectile but cannot recover the retired pool generation.");
        var nav = Object.FindFirstObjectByType<NavigationService>();
        var context = new EnemyMovementContext(movingAlly.transform, run.Player.transform, movingAlly.GetComponent<EnemyMovementMotor>(), nav,
            movingAlly.Definition, movingAlly.GetComponent<Collider2D>(), movingAlly.SpawnMovementMultiplier);
        float baseSpeed = definition.MoveSpeed * movingAlly.SpawnMovementMultiplier;
        Need(context.MoveSpeed > baseSpeed, "Enemy movement's real speed accessor uses the temporary effect.");
        movingAlly.transform.position = run.Expedition.Map.StartPosition;
        Need(movingAlly.ExpeditionMovementModifier == 1 && Mathf.Approximately(context.MoveSpeed, baseSpeed), "Leaving range immediately suppresses the boost.");
        Physics2D.SyncTransforms();
        Tick(run, .21f);
        movingAlly.transform.position = nearMovement;
        Physics2D.SyncTransforms();
        Tick(run, .21f);
        Need(movingAlly.ExpeditionMovementModifier > 1, "Returning to the region acquires a new live lease.");

        bool guardedAtDeath = false;
        movingAlly.Damaged += (actor, _, result) =>
        {
            if (result.Killed) guardedAtDeath = actor.IsDead && actor.ExpeditionMovementModifier == 1;
        };
        movingAlly.TakeDamage(float.MaxValue);
        Need(guardedAtDeath && !spawner.TryGetSpawnNest(movingAlly, version, out _), "Lethal Damaged callbacks and pool return cannot retain a movement grant.");
        var reused = Spawn(spawner, definition, nearMovement, ExpeditionNestId.Volcano);
        Need(reused == movingAlly && reused.SpawnVersion != version && reused.ExpeditionMovementModifier == 1, "Real pool storage reused with a new generation and no inherited lease.");
        var currentAlly = Spawn(spawner, definition, nearMovement, ExpeditionNestId.Colony);
        Physics2D.SyncTransforms();
        Tick(run, .21f);
        Need(currentAlly.ExpeditionMovementModifier > 1 && reused.ExpeditionMovementModifier == 1, "Near same-nest fresh generation alone receives the boost.");

        int shotCount = colony.SupportShots;
        run.TogglePause();
        Tick(run, 10);
        Need(colony.SupportShots == shotCount, "Pause grants no new support shots.");
        run.TogglePause();
        int kills = run.Kills, collected = run.Expedition.CollectedCount;
        var probe = ScriptableObject.CreateInstance<ExpeditionMechanicKillProbe>();
        using var effects = new CombatEffectStateStore();
        using var execution = new AttackExecutionRuntime(run.Player.transform, 1 << 7, effects);
        var recipe = new AttackRecipe();
        recipe.effects.Add(probe);
        var shot = new AttackSnapshot(Vector2.right, 10000, 10, 1);
        DamageResult Attack(EnemyActor target) => execution.Hit(execution.CreateAttack(recipe, shot), target, criticalPolicy: DamageCriticalPolicy.Never);
        Need(Attack(movement.Actor).Killed && probe.Hits == 1 && probe.Kills == 0, "Organ uses real combat hit dispatch without ordinary kill effects.");
        Need(!movement.IsLive && colony.MovementRecipients == 0 && currentAlly.ExpeditionMovementModifier == 1 && healing.IsLive && ranged.IsLive,
            "Destroying movement organ immediately releases its own leases while other organs remain.");
        Need(run.Kills == kills && run.Expedition.CollectedCount == collected && run.Expedition.IsCoreAlive(ExpeditionNestId.Colony),
            "Stationary organ death grants no ordinary kill, quest item or core progress.");
        shots.Fire(nearRanged, Vector2.left, 1, 1, rangedAlly);
        ranged.Actor.TakeDamage(float.MaxValue);
        Need(!ranged.IsLive && shots.CaptureShots().All(x => x.Damage.SourceInstanceId != ranged.Actor.GetInstanceID()) &&
            shots.CaptureShots().Any(x => x.Damage.SourceInstanceId == rangedAlly.GetInstanceID()), "Ranged organ death retires its shots only.");
        healAlly.TakeDamage(6); allyBefore = healAlly.CurrentHealth;
        shotCount = colony.SupportShots;
        Tick(run, 5);
        Need(healAlly.CurrentHealth > allyBefore && colony.SupportShots == shotCount, "Healing continues independently after ranged and movement destruction.");
        Need(Attack(foreign).Killed && probe.Kills == 1, "Pooled enemy still dispatches ordinary kill after its checkout is returned.");
        Need(run.Expedition.Map.TryGetNest(ExpeditionNestId.Colony, out var nest), "Read the selected colony core.");
        var core = nest.CoreAnchor.GetComponentInChildren<ExpeditionCore>().Actor;
        Need(Attack(core).Killed && probe.Kills == 2 && !run.Expedition.IsCoreAlive(ExpeditionNestId.Colony), "Core retains its existing combat kill contract.");
        Need(colony.GetOrgan(ExpeditionColonyRole.Healing) == null && healAlly.isActiveAndEnabled && run.Expedition.IsCoreAlive(ExpeditionNestId.Volcano),
            "Direct core destruction stops remaining support and leaves surviving enemies and other nests.");
        Object.Destroy(probe);
    }

    private static EnemyActor Spawn(SpawnDirector spawner, EnemyDefinition definition, Vector2 point, ExpeditionNestId nest)
    {
        var method = typeof(SpawnDirector).GetMethod("SpawnFromPool", BindingFlags.Instance | BindingFlags.NonPublic);
        var actor = (EnemyActor)method.Invoke(spawner, new object[] { definition, point, 1f, 1f, 1.22f, 2, nest });
        Need(actor != null && spawner.TryGetSpawnNest(actor, actor.SpawnVersion, out var acquired) && acquired == nest, "Use actual pooled nest checkout metadata.");
        return actor;
    }

    private static Vector2 NearOrgan(SpawnDirector spawner, EnemyDefinition definition, ExpeditionColonyOrgan organ)
    {
        Vector2 anchor = organ.transform.position;
        foreach (var dir in new[] { Vector2.right, Vector2.left, Vector2.up, Vector2.down })
        {
            Vector2 point = anchor + dir * 1.35f;
            if (spawner.CanFitExpeditionEnemy(definition, point) && Physics2D.Linecast(anchor, point, 1 << 8).collider == null) return point;
        }
        throw new InvalidOperationException($"No active test space near {organ.Role} organ.");
    }

    private static void Flood(SurvivalRunController run)
    {
        var flood = Object.FindFirstObjectByType<ExpeditionFlood>();
        Need(flood != null && flood.IsBound && flood.ChannelCellCount > 0, "Flood binds saved channel cells and dry waypoints.");
        var map = run.Expedition.Map;
        Need(map.TryGetNest(ExpeditionNestId.Flood, out var nest), "Get the real flood pattern.");
        var sockets = nest.PatternRoot.GetComponentInChildren<ExpeditionPatternSockets>();
        var channel = sockets.FloodChannel;
        var field = run.GetComponent<ExpeditionScene>().Corruption;
        Set(field, "protectionSeconds", 0f); // Isolate the flood-specific active-time lease from the global protection.
        Vector2 point = default;
        foreach (var cell in channel.cellBounds.allPositionsWithin)
            if (channel.HasTile(cell) && flood.IsChannelCell(channel.GetCellCenterWorld(cell))) { point = channel.GetCellCenterWorld(cell); break; }
        Need(flood.IsChannelCell(point), "Channel cell maps to the real purification grid.");
        Advance(run, 6);
        Need(flood.Phase == ExpeditionFloodPhase.Warning && flood.PulseCount == 0, "Forecast is visible before any flood pulse.");
        run.TogglePause();
        float before = run.Expedition.ActiveSeconds;
        Advance(run, 20);
        Need(before == run.Expedition.ActiveSeconds && flood.Phase == ExpeditionFloodPhase.Warning, "Wall-clock pause cannot advance flooding.");
        run.TogglePause();
        Advance(run, 2);
        Need(flood.Phase == ExpeditionFloodPhase.Flooded && flood.IsFlooded(point) && field.IsCorrupted(point), "Active flood seeds real corruption into its saved channel cells.");
        Need(field.ApplyPurification(point, 10, 0) == 1 && flood.IsFloodProtected(point) && field.IsProtected(point) && !flood.IsFlooded(point),
            "Real purification suppresses the same flood cell and normal re-seeding.");
        int pulse = flood.PulseCount;
        Advance(run, .7f);
        field.Seed(point);
        Need(flood.PulseCount > pulse && !field.IsCorrupted(point), "Flood pulse and ordinary seed honor the exact protected cell.");
        var navigation = Object.FindFirstObjectByType<NavigationService>();
        foreach (var waypoint in sockets.FloodBypass)
            Need(navigation.IsWalkable(waypoint.position) && !flood.IsFlooded(waypoint.position) &&
                Physics2D.OverlapBox(waypoint.position, new Vector2(.84f, .84f), 0, 1 << 8) == null, "Saved dry bypass remains open during flooding.");
        run.OpenSystemMenu();
        Advance(run, 30);
        Need(flood.IsFloodProtected(point), "Protection does not expire while a menu pauses active play.");
        run.CloseSystemMenu();
        Advance(run, 5.4f);
        Need(!flood.IsFloodProtected(point) && field.Seed(point) > 0 && field.IsCorrupted(point), "The exact cell allows recontamination once its active-time lease expires.");
        pulse = flood.PulseCount;
        KillCore(run, ExpeditionNestId.Flood);
        Advance(run, 10);
        Need(flood.Phase == ExpeditionFloodPhase.Dry && flood.PulseCount == pulse && field.IsCorrupted(point) && run.Expedition.IsCoreAlive(ExpeditionNestId.Colony),
            "Flood core destruction cancels new flooding while retaining existing corruption and other nests.");
        flood.enabled = false;
        Need(!flood.IsBound && !flood.IsFloodProtected(point) && Read(field, "expeditionFlood") == null, "Disable clears protected-cell ownership and the field binding.");
    }

    private static void Advance(SurvivalRunController run, float delta)
        => typeof(SurvivalRunController).GetMethod("TickActive", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(run, new object[] { delta });

    private static void Maze(SurvivalRunController run)
    {
        var maze = Object.FindFirstObjectByType<ExpeditionMaze>();
        Need(maze != null && maze.IsBound && maze.Stacks == 0, "Saved maze mechanic bound without stacks.");
        float movement = run.Player.Stats.MoveSpeed;
        Need(run.Expedition.Map.TryGetNest(ExpeditionNestId.Maze, out var nest), "Read the actual maze region.");
        Move(run, nest.Entry);
        Tick(run, 1);
        Need(maze.Stacks == 0, "One active second does not award an early stack.");
        run.OpenSystemMenu();
        Tick(run, 30);
        Need(maze.Stacks == 0 && !maze.IsAccumulating, "Menu time adds no stacks.");
        run.CloseSystemMenu();
        Tick(run, 3.01f);
        Need(maze.Stacks == 2 && Mathf.Approximately(maze.IncomingDamageMultiplier, 1.4f), "Four active seconds add two stacks.");
        float original = Hit(run, 5);
        Need(Mathf.Abs(original - 7) < .01f && run.Player.Stats.MoveSpeed == movement, "Real incoming hit is amplified and speed is unchanged.");

        var wafer = AssetDatabase.LoadAssetAtPath<ItemDefinition>("Assets/Data/Isaac/Items/isaac-wafer.asset");
        var inventory = run.Player.GetComponent<PlayerItemInventory>();
        Need(wafer != null && inventory.AddItem(wafer), "Acquire saved Wafer.");
        Need(Mathf.Abs(Hit(run, 5) - 6) < .01f, "Wafer still caps the amplified packet.");
        Move(run, run.Expedition.Map.StartPosition);
        Tick(run, 1.51f);
        Need(maze.Stacks == 1, "Leaving the maze removes stacks gradually.");
        Move(run, nest.Entry);
        Tick(run, 15);
        Need(maze.Stacks == maze.MaximumStacks, "Long residence respects the configured maximum.");
        KillCore(run, ExpeditionNestId.Maze);
        Tick(run, 1.51f);
        Need(maze.Stacks == maze.MaximumStacks - 1 && !maze.IsAccumulating && run.Expedition.IsCoreAlive(ExpeditionNestId.Volcano),
            "Destroying the maze core starts decay and leaves the other core live.");
        maze.enabled = false;
        Need(maze.Stacks == 0 && !maze.IsBound && Mathf.Abs(Hit(run, 8) - 6) < .01f && Mathf.Abs(Hit(run, 5) - 5) < .01f,
            "Disable clears only the maze damage hook; the real Wafer remains active.");
    }

    private static float Hit(SurvivalRunController run, float amount)
    {
        run.Health.Heal(float.MaxValue);
        ResetImmunity(run);
        return run.Health.TakeDamage(new PlayerDamageContext(amount)).Damage;
    }

    private static void Volcano(SurvivalRunController run)
    {
        var volcano = Object.FindFirstObjectByType<ExpeditionVolcano>();
        Need(volcano != null && volcano.IsBound, "Saved volcano mechanic bound its selected pattern.");
        var warning = (Transform)Read(volcano, "warning");
        var meteor = (Transform)Read(volcano, "meteor");
        var impact = (Transform)Read(volcano, "impact");
        AwaitMeteorWarning(run, volcano);
        Need(volcano.Phase == ExpeditionMeteorPhase.Warning && warning.gameObject.activeInHierarchy && !meteor.gameObject.activeSelf, "Warning is visible before the meteor falls.");
        Move(run, volcano.StrikePosition);
        float before = run.Health.Current;
        run.TogglePause();
        float delay = volcano.SecondsRemaining;
        Tick(run, 5);
        Need(volcano.Phase == ExpeditionMeteorPhase.Warning && volcano.SecondsRemaining == delay && run.Health.Current == before, "Pause freezes the warning and damage.");
        run.TogglePause();
        Tick(run, 2);
        Need(volcano.Phase == ExpeditionMeteorPhase.Falling && meteor.gameObject.activeInHierarchy && !impact.gameObject.activeSelf && before == run.Health.Current, "Falling has its own visual and does not hit early.");
        var field = run.GetComponent<ExpeditionScene>().Corruption;
        PlayerDamageResult resolved = default;
        int packets = 0;
        run.Health.DamageResolved += result => { resolved = result; packets++; };
        ResetImmunity(run);
        Tick(run, 1);
        Need(volcano.Phase == ExpeditionMeteorPhase.Impact && impact.gameObject.activeInHierarchy && !warning.gameObject.activeSelf && !meteor.gameObject.activeSelf, "Impact uses the saved indicator.");
        Need(run.Health.Current < before && packets == 1 && resolved.Context.ExplosionId != null &&
            resolved.Context.Tags == (PlayerDamageTags.Explosion | PlayerDamageTags.FallingProjectile), "One real typed explosion damage packet.");
        Need(field.IsCorrupted(volcano.StrikePosition), "Real impact seeds the selected ground cell.");
        Tick(run, 1);
        Need(packets == 1, "Impact display expiry does not hit again.");

        var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>("Assets/Data/Isaac/Items/isaac-pyromaniac.asset");
        Need(item != null && run.Player.GetComponent<PlayerItemInventory>().AddItem(item), "Acquire real Pyromaniac from its saved item.");
        run.Health.Heal(float.MaxValue);
        ResetImmunity(run);
        run.Health.TakeDamage(new PlayerDamageContext(12));
        before = run.Health.Current;
        Tick(run, 5);
        Move(run, volcano.StrikePosition);
        Tick(run, 2);
        ResetImmunity(run);
        Tick(run, 1);
        Need(run.Health.Current > before && resolved.Status == PlayerDamageStatus.Blocked, "Existing explosion conversion heals from a meteor exactly once.");
        Tick(run, 1);
        Tick(run, 5);
        Need(volcano.Phase == ExpeditionMeteorPhase.Warning, "Repeated strikes start while the volcano core lives.");
        int resolvedCount = volcano.ResolvedStrikes;
        KillCore(run, ExpeditionNestId.Volcano);
        Tick(run, 15);
        Need(volcano.Phase == ExpeditionMeteorPhase.Idle && !warning.gameObject.activeSelf && volcano.ResolvedStrikes == resolvedCount, "Destroying the volcano core cancels its pending strike.");
        Need(run.Expedition.IsCoreAlive(ExpeditionNestId.Maze) && field.IsCorrupted(volcano.StrikePosition) ||
            run.Expedition.IsCoreAlive(ExpeditionNestId.Maze) && field.CorruptedCellCount > 0, "Another core and existing corruption survive the cancellation.");
        volcano.enabled = false;
        Need(!volcano.IsBound && !impact.gameObject.activeSelf, "Disable releases subscriptions and visuals.");
    }

    // A generated volcano only starts a meteor in the room the player stands in; saved patterns strike anywhere.
    private static void AwaitMeteorWarning(SurvivalRunController run, ExpeditionVolcano volcano)
    {
        Need(run.Expedition.Map.TryGetNest(ExpeditionNestId.Volcano, out var nest), "Find the live volcano.");
        if (!nest.PatternRoot.TryGetComponent<VolcanoRuntimeTerrain>(out var terrain) || !terrain.HasNestLayout)
        {
            Tick(run, 5);
            return;
        }
        foreach (var socket in terrain.MeteorSockets)
        {
            Move(run, socket.Position);
            Tick(run, 5);
            if (volcano.Phase != ExpeditionMeteorPhase.Idle) return;
        }
    }

    private static void Tick(SurvivalRunController run, float delta)
        => ((Action<float>)Read(run.Expedition, "ActiveTick"))?.Invoke(delta);

    private static void KillCore(SurvivalRunController run, ExpeditionNestId id)
    {
        Need(run.Expedition.Map.TryGetNest(id, out var nest), "Selected core exists.");
        nest.CoreAnchor.GetComponentInChildren<ExpeditionCore>().Actor.TakeDamage(float.MaxValue);
        Need(!run.Expedition.IsCoreAlive(id), "Real stationary core reaches its destroyed state.");
    }

    private static void Move(SurvivalRunController run, Vector2 position)
    {
        run.Player.transform.position = position;
        Physics2D.SyncTransforms();
    }

    private static void ResetImmunity(SurvivalRunController run) => Set(run.Health, "immuneUntil", -1f);

    private static object Read(object value, string name)
        => value.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(value);

    private static void Set(object value, string name, object item)
        => value.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(value, item);

    private static void Need(bool pass, string message) { checks++; if (!pass) throw new InvalidOperationException(message); }
    private static void OnLog(string message, string stack, LogType type) { if (type is LogType.Error or LogType.Exception or LogType.Assert) errors = true; }
    private static void Finish(int code)
    {
        EditorApplication.update -= Update;
        Application.logMessageReceived -= OnLog;
        Debug.Log($"[ExpeditionMechanicChecks] {SessionState.GetString(Key + ".Mode", "volcano")} {checks} assertions, exit {code}.");
        BatchCheckGuard.Finish(Key, code);
    }
}

public sealed class ExpeditionMechanicKillProbe : CombatEffectDefinition
{
    public int Hits { get; private set; }
    public int Kills { get; private set; }
    public override CombatEffectRuntime CreateRuntime() => new Probe(this);

    private sealed class Probe : CombatEffectRuntime
    {
        private readonly ExpeditionMechanicKillProbe owner;
        internal Probe(ExpeditionMechanicKillProbe owner) => this.owner = owner;
        public override void OnHit(CombatEvent context) => owner.Hits++;
        public override void OnKill(CombatEvent context) => owner.Kills++;
    }
}
