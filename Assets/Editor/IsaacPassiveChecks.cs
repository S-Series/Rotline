using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

[InitializeOnLoad]
public static class IsaacPassiveChecks
{
    private const string Key = "Rotline.IsaacPassiveChecks";
    private static int phase, checks;
    private static double next;
    private static bool errors;
    private static SurvivalRunController run;
    private static PlayerHealth health;
    private static PlayerStats stats;
    private static PlayerItemInventory inventory;
    private static PlayerCombatController combat;
    private static IsaacPassiveRuntime passive;
    private static SpawnDirector spawner;
    private static AlphaRunController alpha;
    private static Mouse mouse;
    private static Keyboard keyboard;
    private static InputSettings.UpdateMode oldUpdateMode;
    private static InputSettings savedInputSettings;
    private static EnemyDefinition targetDefinition;
    private static WeaponAttackDefinition projectileWeapon;
    private static float lastProjectileSpeed;
    private static readonly List<Object> fixtures = new();
    private static readonly List<string> owned = new();
    private static readonly Dictionary<IsaacPassiveKind, ItemDefinition> definitions = new();
    static IsaacPassiveChecks()
    {
        if (!SessionState.GetBool(Key, false)) return;
        BatchCheckGuard.RestoreProfile(); next = EditorApplication.timeSinceStartup + 3;
        Application.logMessageReceived += OnLog; EditorApplication.update += Tick;
    }
    public static void RunBatch() => BatchCheckGuard.Run(Key, 100, () =>
    { BatchCheckGuard.Gameplay(); BatchCheckGuard.Menu(); EditorApplication.isPlaying = true; });
    private static void OnLog(string text, string trace, LogType type)
    { if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) errors = true; }
    private static void Tick()
    {
        if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup < next) return;
        try
        {
            if (phase++ == 0)
            { AlphaSession.Begin(0, false, 1212); SceneManager.LoadScene("Gameplay"); next = EditorApplication.timeSinceStartup + 2; return; }
            run = Object.FindFirstObjectByType<SurvivalRunController>(); health = run.Health; stats = run.Player.Stats;
            inventory = run.Player.GetComponent<PlayerItemInventory>(); combat = run.Player.GetComponent<PlayerCombatController>();
            passive = run.Player.GetComponent<IsaacPassiveRuntime>(); spawner = Object.FindFirstObjectByType<SpawnDirector>(); alpha = run.GetComponent<AlphaRunController>();
            Need(passive != null && passive.CounterValidationError == null && run.IsRunning, "Saved candidate service and references must exist before Play.");
            spawner.SuspendSpawning = true; spawner.ClearEnemies(); combat.enabled = false;
            run.Player.GetComponent<AlphaCorruptionHazard>().enabled = false; AlphaHostileShots.Instance.Clear();
            savedInputSettings = InputSystem.settings; InputSystem.settings = Object.Instantiate(savedInputSettings);
            oldUpdateMode = InputSystem.settings.updateMode;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually;
            mouse = InputSystem.AddDevice<Mouse>(); keyboard = InputSystem.AddDevice<Keyboard>();
            Aim((Vector2)run.Player.transform.position + Vector2.right);
            targetDefinition = Object.Instantiate(AlphaSession.Catalog.enemies[0]); fixtures.Add(targetDefinition);
            Set(targetDefinition, "maxHealth", 10000f); Set(targetDefinition, "moveSpeed", 2f); Set(targetDefinition, "separationWeight", 0f);
            var chase = ScriptableObject.CreateInstance<ChaseMovementDefinition>(); fixtures.Add(chase); Set(targetDefinition, "movement", chase);
            projectileWeapon = AssetDatabase.LoadAssetAtPath<WeaponAttackDefinition>("Assets/Data/CombatExamples/Weapon_Projectile.asset");
            int crit = stats.AddModifier(StatKey.CriticalChance, ModifierType.BaseFlat, -1);
            var random = Random.state;
            try
            {
                BuildDefinitions(); HolyMantle(); Wafer(); Pyromaniac(); HostHat(); Infamy(); StopWatch(); GnawedLeaf();
                BloodyLust(); Crown(); OrderAndOwnership(); NumericalOrder(); FaultAndRetry(); ReentrantOwnership(); SteamSale(); Contract(); DeadCatModifiers(); DeadCat();
            }
            finally { Random.state = random; stats.RemoveModifier(StatKey.CriticalChance, crit); }
            Need(!errors, "All runtime errors remain fatal to this suite.");
            Debug.Log($"[IsaacPassiveChecks] {checks} assertions passed; 12 actual single-item consumers, lifecycle, order, same-frame revival, UI prices and reward packets.");
            Exit(0);
        }
        catch (Exception error) { Debug.LogException(error); Exit(1); }
    }
    private static void BuildDefinitions()
    {
        foreach (IsaacPassiveKind kind in Enum.GetValues(typeof(IsaacPassiveKind)))
        {
            var grant = ScriptableObject.CreateInstance<IsaacPassiveGrantDefinition>(); fixtures.Add(grant); Set(grant, "kind", kind);
            var item = ScriptableObject.CreateInstance<ItemDefinition>(); fixtures.Add(item);
            var data = new SerializedObject(item); data.FindProperty("id").stringValue = "fixture-passive-" + kind;
            data.FindProperty("displayName").stringValue = kind.ToString(); data.FindProperty("maximumStacks").intValue = 1;
            var grants = data.FindProperty("acquisitionGrants"); grants.arraySize = 1; grants.GetArrayElementAtIndex(0).objectReferenceValue = grant;
            data.ApplyModifiedPropertiesWithoutUndo(); definitions.Add(kind, item);
            Need(inventory.CanAcquire(item), kind + " validates its actual grant consumer.");
        }
    }
    private static ItemAcquisition Acquire(IsaacPassiveKind kind)
    {
        Need(inventory.TryAcquire(definitions[kind], null, out var source), kind + " must commit actual acquisition: " + inventory.Error);
        owned.Add(source.SourceId);
        var receipt = inventory.GrantReceipts.Last(r => r.SourceId == source.SourceId);
        Need(receipt.Status == ItemGrantStatus.Delivered && receipt.OwnershipActive && receipt.OwnerState is IsaacPassiveState,
            kind + " uses common SourceId receipt state and activation.");
        return source;
    }
    private static void Remove(ItemAcquisition source)
    { Need(inventory.RemoveSource(source.SourceId), "Exact source removal must succeed: " + inventory.Error); owned.Remove(source.SourceId); }
    private static void Clean()
    {
        foreach (var source in owned.ToArray()) { Need(inventory.RemoveSource(source), "Cleanup owned source " + source); owned.Remove(source); }
        spawner.ClearEnemies(); AlphaHostileShots.Instance.Clear(); Reset(); health.Heal(float.MaxValue);
    }
    private static void Reenable()
    { inventory.enabled = false; Need(!inventory.CleanupPending && !inventory.GrantCleanupPending, "Disable cleanup completes."); inventory.enabled = true; }
    private static PlayerDamageResult Hit(float amount, PlayerDamageKind kind = PlayerDamageKind.General, PlayerDamageTags tags = PlayerDamageTags.None,
        string explosion = null, Object source = null)
    { Reset(); return health.TakeDamage(new PlayerDamageContext(amount, kind, source, tags: tags, explosionId: explosion)); }
    private static void HolyMantle()
    {
        var source = Acquire(IsaacPassiveKind.HolyMantle); float before = health.Current;
        Need(Hit(2).Status == PlayerDamageStatus.Blocked && health.Current == before, "Mantle blocks first actual incoming hit.");
        Reenable(); Need(Hit(2).Status == PlayerDamageStatus.Applied, "Same-source reactivation cannot refill used encounter block.");
        NextEncounter(); Need(Hit(2, PlayerDamageKind.ItemSelfDamage, PlayerDamageTags.Explosion).Status == PlayerDamageStatus.Blocked, "Next encounter refreshes Mantle and covers self explosion.");
        Remove(source); Need(Hit(1).Status == PlayerDamageStatus.Applied, "Removed Mantle no longer blocks."); Clean();
        Debug.Log("[IsaacPassiveSingle] HolyMantle PASS");
    }
    private static void Wafer()
    {
        Acquire(IsaacPassiveKind.Wafer);
        Need(Hit(20).Damage == 6 && Hit(2).Damage == 2, "Wafer preserves small damage and caps large damage at6.");
        int reduction = stats.AddModifier(StatKey.DamageReduction, ModifierType.BaseFlat, .75f);
        Need(Hit(20, PlayerDamageKind.ItemSelfDamage).Damage == 5, "Wafer caps after reduction, including self damage.");
        stats.RemoveModifier(StatKey.DamageReduction, reduction); Clean();
        Debug.Log("[IsaacPassiveSingle] Wafer PASS");
    }
    private static void Pyromaniac()
    {
        Hit(20); var source = Acquire(IsaacPassiveKind.Pyromaniac); float before = health.Current;
        Need(Hit(6, PlayerDamageKind.ItemSelfDamage, PlayerDamageTags.Explosion, "one-blast").Status == PlayerDamageStatus.Blocked && health.Current == before + 6,
            "Self explosion is converted to actual healing.");
        Hit(6, PlayerDamageKind.EnemyProjectile, PlayerDamageTags.Explosion, "one-blast");
        Need(health.Current == before + 6, "Distinct damage requests sharing ExplosionId do not heal twice.");
        Reenable(); Hit(6, PlayerDamageKind.ItemSelfDamage, PlayerDamageTags.Explosion, "one-blast");
        Need(health.Current == before + 6, "Reactivation preserves explosion dedup state.");
        Need(Hit(2, PlayerDamageKind.EnemyProjectile).Damage == 2, "Ordinary fire projectile remains a hit.");
        Need(Hit(2, PlayerDamageKind.Environment, PlayerDamageTags.GroundFire).Status == PlayerDamageStatus.Blocked, "Ground-fire immunity has a typed consumer.");
        Acquire(IsaacPassiveKind.HolyMantle); Acquire(IsaacPassiveKind.HostHat);
        float hp = health.Current; Hit(6, PlayerDamageKind.ItemSelfDamage, PlayerDamageTags.Explosion, "second-blast");
        Need(health.Current == hp + 6, "Pyromaniac conversion precedes HostHat and Mantle.");
        Remove(source); Need(Hit(1).Status == PlayerDamageStatus.Blocked, "Conversion never consumes Mantle."); Clean();
        Debug.Log("[IsaacPassiveSingle] Pyromaniac PASS");
    }
    private static void HostHat()
    {
        var source = Acquire(IsaacPassiveKind.HostHat);
        Need(Hit(6, PlayerDamageKind.ItemSelfDamage, PlayerDamageTags.Explosion, "host").Status == PlayerDamageStatus.Blocked && passive.ActiveCounterBodies == 0, "HostHat explosion immunity is not a projectile counter.");
        Need(Hit(6, PlayerDamageKind.EnemyProjectile, PlayerDamageTags.FallingProjectile).Status == PlayerDamageStatus.Blocked, "HostHat blocks falling projectiles.");
        Seed(v => v >= .2f); Need(Hit(2, PlayerDamageKind.EnemyProjectile).Damage == 2 && passive.ActiveCounterBodies == 0, "Failed20% roll applies damage and emits no counter.");
        Seed(v => v < .2f); Need(Hit(2, PlayerDamageKind.EnemyProjectile, PlayerDamageTags.Laser).Damage == 2, "Laser bypasses HostHat chance block.");
        var enemy = Spawn(1); int packets = 0; float total = 0;
        enemy.Damaged += (_, _, result) => { packets++; total += result.AppliedDamage; };
        Seed(v => v < .2f);
        Need(Hit(2, PlayerDamageKind.EnemyProjectile, source: enemy).Status == PlayerDamageStatus.Blocked && passive.ActiveCounterBodies == 3, "Successful HostHat block emits exactly three real counter bodies.");
        var state = passive.FindState(source.SourceId); var counters = (AttackExecutionRuntime)Get(state, "Counters"); counters.Tick(.3f);
        Need(packets == 3 && Mathf.Approximately(total, 3 * stats.AttackPower), $"All three counter bodies actually hit forD each without recursive multiplication. packets={packets}; total={total}; D={stats.AttackPower}; active={passive.ActiveCounterBodies}");
        Seed(v => v < .2f); Hit(2, PlayerDamageKind.EnemyProjectile); Need(passive.ActiveCounterBodies == 3, "Subsequent block may emit next bounded counter fan.");
        Remove(source); Need(passive.ActiveCounterBodies == 0, "Removing HostHat cancels owned counter entities."); Clean();
        Debug.Log("[IsaacPassiveSingle] HostHat PASS");
    }
    private static void Infamy()
    {
        Acquire(IsaacPassiveKind.Infamy); var enemy = Spawn(-2);
        Seed(v => v < .5f); Need(Hit(2, PlayerDamageKind.EnemyProjectile, source: enemy).Status == PlayerDamageStatus.Blocked, "Infamy blocks a rear ordinary projectile.");
        Seed(v => v >= .5f); Need(Hit(2, PlayerDamageKind.EnemyProjectile).Damage == 2, "Failed50% roll preserves real damage.");
        Seed(v => v < .5f); Need(Hit(2, PlayerDamageKind.EnemyProjectile, PlayerDamageTags.Laser).Damage == 2 && Hit(2, PlayerDamageKind.EnemyProjectile, PlayerDamageTags.Explosion, "infamy").Damage == 2,
            "Infamy excludes lasers and explosions.");
        Acquire(IsaacPassiveKind.HostHat); Seed(v => v < .5f);
        Need(Hit(2, PlayerDamageKind.EnemyProjectile).Status == PlayerDamageStatus.Blocked && passive.ActiveCounterBodies == 0, "Infamy success suppresses later HostHat counter roll."); Clean();
        Debug.Log("[IsaacPassiveSingle] Infamy PASS");
    }
    private static void StopWatch()
    {
        var enemy = Spawn(3); Invoke(enemy, "FixedUpdate"); float normalSpeed = enemy.GetComponent<EnemyMovementMotor>().Velocity.magnitude;
        float move = stats.MoveSpeed;
        var shape = AssetDatabase.LoadAssetAtPath<ProjectileShapeDefinition>("Assets/Data/CombatExamples/Shape_Projectile.asset");
        var path = AssetDatabase.LoadAssetAtPath<LinearTrajectoryDefinition>("Assets/Data/CombatExamples/Path_Linear.asset");
        var recipe = new AttackRecipe { shape = shape, trajectory = path, speed = 10, lifetime = 6, radius = .1f };
        Vector2 origin = run.Player.transform.position;
        using var body = new AttackBodyRuntime(recipe, new AttackSnapshot(Vector2.right, 1, 100, 6), Vector2.right, run.Player.transform, 0);
        body.Tick(.1f); Need(Mathf.Abs(body.Position.x - origin.x - 1) < .001f, "Baseline body moves at captured speed.");
        var source = Acquire(IsaacPassiveKind.StopWatch); Invoke(enemy, "FixedUpdate");
        Need(normalSpeed > 0 && Mathf.Abs(enemy.GetComponent<EnemyMovementMotor>().Velocity.magnitude / normalSpeed - .8f) < .001f && Mathf.Approximately(stats.MoveSpeed, move + .3f), "StopWatch changes actual enemy movement and player movement stat.");
        body.Tick(.1f); body.Tick(.1f);
        Need(Mathf.Abs(body.Position.x - origin.x - 2.6f) < .001f, "Already-active projectile slows without cumulative re-scaling.");
        using (var fresh = new AttackBodyRuntime(recipe, new AttackSnapshot(Vector2.right, 1, 100, 6), Vector2.right, run.Player.transform, 0))
        { fresh.Tick(.1f); Need(Mathf.Abs(fresh.Position.x - origin.x - .8f) < .001f, "New projectile uses same live slowdown."); }
        var offense = enemy.GetComponent<AlphaEnemyOffense>(); targetDefinition.rangedStyle = 1; Set(offense, "remaining", 10f); Invoke(offense, "Update");
        Need(Mathf.Abs(10 - (float)Get(offense, "remaining") - Time.deltaTime * .8f) < .00001f, "Enemy attack cooldown advances at0.8 rate."); targetDefinition.rangedStyle = 0;
        AlphaHostileShots.Instance.Fire(origin + Vector2.right * 3, Vector2.up, 1, 1);
        var active = (IList)Get(AlphaHostileShots.Instance, "active"); var shot = active[active.Count - 1]; Vector2 start = ((Transform)Get(shot, "view")).position;
        Invoke(AlphaHostileShots.Instance, "Update"); Vector2 after = ((Transform)Get(shot, "view")).position;
        Need(Mathf.Abs((after - start).magnitude - Time.deltaTime * .8f) < .0001f, "Actual hostile projectile moves at0.8 speed.");
        Reenable(); Need(Mathf.Approximately(stats.MoveSpeed, move + .3f) && Time.timeScale == 1, "Reactivation neither accumulates movement bonus nor changes global time.");
        Remove(source); body.Tick(.1f); Invoke(enemy, "FixedUpdate");
        Need(Mathf.Abs(body.Position.x - origin.x - 3.6f) < .001f && Mathf.Abs(enemy.GetComponent<EnemyMovementMotor>().Velocity.magnitude - normalSpeed) < .001f && Mathf.Approximately(stats.MoveSpeed, move), "Removal restores active projectiles, enemy motion and player stats."); Clean();
        Debug.Log("[IsaacPassiveSingle] StopWatch PASS");
    }
    private static void GnawedLeaf()
    {
        var source = Acquire(IsaacPassiveKind.GnawedLeaf); passive.NotifyValidChargeStart(); passive.Tick(.999f);
        Need(!passive.IsStatue, "Leaf is not immune before1second.");
        Time.timeScale = 0; passive.Tick(5); Need(!passive.IsStatue, "Pause does not advance statue timer."); Time.timeScale = 1;
        passive.Tick(.0011f); Need(passive.IsStatue && Hit(100).Status == PlayerDamageStatus.Blocked, "Leaf enters statue at1second and blocks actual incoming damage.");
        var savedWeapon = (WeaponAttackDefinition)Get(combat, "equippedWeapon"); combat.enabled = true; combat.EquipWeapon(projectileWeapon);
        int attacks = 0; Action<AttackSnapshot> fired = _ => attacks++; combat.AttackFeedback += fired;
        var weapon = (WeaponAttackRuntime)Get(combat, "weaponRuntime"); SetBase(weapon, "nextAttackTime", 0f);
        Invoke(combat, "OnPrimary", PlayerMode.Combat, 3); weapon.Tick(.5f);
        Need(attacks == 0 && passive.IsStatue, "Automatic primary attempts do not wake or attack from statue.");
        var mode = run.Player.GetComponent<PlayerModeController>(); mode.SetMode(PlayerMode.Purification);
        var field = Object.FindFirstObjectByType<CorruptionField>(); var purify = run.Player.GetComponent<PlayerPurificationController>();
        Vector2 target = field.CellCenter((Vector2)run.Player.transform.position + Vector2.right); field.Seed(target); Aim(target);
        Need(purify.CanPurifyAt(target) && field.HasCorruption(target, purify.RadiusCells), "Purification fixture is actually reachable and corrupted.");
        int purified = field.TotalPurifiedCells; Invoke(purify, "Update");
        Need(!purify.IsChanneling && field.TotalPurifiedCells == purified && passive.IsStatue, "Actual automatic purification is suppressed without waking statue.");
        mode.SetMode(PlayerMode.Combat);
        run.Player.transform.position += Vector3.right * .05f; Need(!passive.IsStatue, "Movement immediately exits statue.");
        Invoke(combat, "OnPrimary", PlayerMode.Combat, 3); weapon.Tick(.5f); Need(attacks == 1, $"Automatic attack resumes after movement. attacks={attacks}, statue={passive.IsStatue}");
        mode.SetMode(PlayerMode.Purification); Invoke(purify, "Update");
        Need(purify.IsChanneling || field.TotalPurifiedCells > purified,
            $"Actual automatic purification resumes after movement. mode={purify.IsPurificationMode}, reach={purify.CanReach}, power={stats.PurificationPower}, efficiency={stats.PurificationEfficiency}, statue={passive.IsStatue}, target={purify.Target}, intended={target}");
        mode.SetMode(PlayerMode.Combat);
        combat.CancelCombat(); combat.EquipWeapon(AssetDatabase.LoadAssetAtPath<WeaponAttackDefinition>("Assets/Data/CombatExamples/Weapon_ChargedBeam.asset"));
        passive.NotifyValidChargeStart(); passive.Tick(1.01f); Need(passive.IsStatue, "Leaf can enter statue again.");
        weapon = (WeaponAttackRuntime)Get(combat, "weaponRuntime"); SetBase(weapon, "nextAttackTime", 0f);
        Invoke(combat, "OnPrimary", PlayerMode.Combat, 0);
        Need(!passive.IsStatue && combat.IsCharging, "Valid charge start wakes statue and begins real charge.");
        int beforeRelease = attacks;
        for (int i = 0; i < 2; i++)
        {
            weapon.Tick(1.01f); passive.Tick(1.01f);
            Need(combat.IsUserCharging && !passive.IsStatue && attacks == beforeRelease,
                "Holding an accepted manual charge beyond1second neither re-enters statue nor cancels/fires it.");
        }
        run.Player.transform.position += Vector3.right * .05f; passive.Tick(.2f);
        Need(combat.IsUserCharging && !passive.IsStatue, "Movement during a valid charge leaves charge active and rest timer reset.");
        Invoke(combat, "OnPrimary", PlayerMode.Combat, 2);
        Need(!combat.IsCharging && weapon.IsAttacking && attacks == beforeRelease + 1,
            "Long held charge releases exactly one actual attack after Leaf wake.");
        passive.Tick(.99f); Need(!passive.IsStatue, "Rest timer starts anew after charge release.");
        passive.Tick(.02f); Need(passive.IsStatue, "Normal statue entry resumes after release and1second of rest.");
        SetBase(weapon, "nextAttackTime", 0f); Invoke(combat, "OnPrimary", PlayerMode.Combat, 0);
        Need(combat.IsUserCharging && !passive.IsStatue, "A subsequent valid charge can wake statue again.");
        combat.CancelCombat(); passive.Tick(.99f); Need(!passive.IsStatue, "Cancellation leaves a fresh rest interval.");
        passive.Tick(.02f); Need(passive.IsStatue, "Rest timer resumes normally after explicit charge cancellation.");
        combat.CancelCombat(); combat.AttackFeedback -= fired; combat.EquipWeapon(savedWeapon); combat.enabled = false;
        Remove(source); Need(!passive.SuppressMainActions && Hit(1).Damage == 1, "Removing Leaf clears immunity/action suppression."); Clean();
        Debug.Log("[IsaacPassiveSingle] GnawedLeaf PASS");
    }
    private static void BloodyLust()
    {
        float attack = stats.AttackPower; var source = Acquire(IsaacPassiveKind.BloodyLust);
        var mantle = Acquire(IsaacPassiveKind.HolyMantle); Hit(1);
        Need(stats.AttackPower == attack, "Blocked hit does not grow BloodyLust."); Remove(mantle);
        for (int i = 0; i < 7; i++) { Hit(1, PlayerDamageKind.ItemSelfDamage); }
        Need(Mathf.Approximately(stats.AttackPower, attack + 6) && passive.FindState(source.SourceId).GrowthHits == 6, "Six actual self hits grow by configured sequence; seventh adds0.");
        Reenable(); Need(Mathf.Approximately(stats.AttackPower, attack + 6), "Reactivation preserves growth without duplicate modifiers.");
        NextEncounter(); Need(stats.AttackPower == attack && passive.FindState(source.SourceId).GrowthHits == 0, "Survival floor/stage change resets growth.");
        Hit(1); Remove(source); Need(stats.AttackPower == attack, "Removing BloodyLust removes owned growth."); Clean();
        Debug.Log("[IsaacPassiveSingle] BloodyLust PASS");
    }
    private static void Crown()
    {
        NextEncounter(); var source = Acquire(IsaacPassiveKind.CrownOfLight); var state = passive.FindState(source.SourceId);
        Need(state.ProtectionHealth == 24 && passive.CrownActive, "Crown grants24 protection once and activates at full unhit HP.");
        float buffed = OutgoingHit(); Need(Mathf.Approximately(buffed, stats.AttackPower * 2) &&
            Mathf.Approximately(lastProjectileSpeed, stats.ProjectileSpeedMultiplier * .7f), "Crown changes actual outgoing damage and emitted projectile speed snapshot.");
        var applied = Hit(2);
        Need(applied.AbsorbedDamage == 2 && applied.HealthDamage == 0 && state.ProtectionHealth == 22 && !passive.CrownActive, "Protection-only damage disables Crown for encounter.");
        health.Heal(100); Need(!passive.CrownActive && Mathf.Approximately(OutgoingHit(), stats.AttackPower), "Healing cannot reactivate Crown in the damaged encounter.");
        var receipt = inventory.GrantReceipts.Last(r => r.SourceId == source.SourceId); var ledger = (ItemGrantLedger)Get(inventory, "grantLedger");
        Need(ReferenceEquals(ledger.Deliver(receipt.Context, receipt.Definition), receipt) && state.ProtectionHealth == 22, "Repeat delivery reuses receipt without replenishing shield.");
        Reenable(); Need(state.ProtectionHealth == 22 && !passive.CrownActive, "Reactivation refills neither shield nor encounter bonus.");
        var blood = Acquire(IsaacPassiveKind.BloodyLust); int appliedEvents = 0;
        Action<PlayerDamageResult> countApplied = r => appliedEvents++; health.Damaged += countApplied;
        var split = Hit(23); health.Damaged -= countApplied;
        Need(split.AbsorbedDamage == 22 && split.HealthDamage == 1 && split.Damage == 23 && appliedEvents == 1 &&
            passive.FindState(blood.SourceId).GrowthHits == 1,
            "Actual Crown+BloodyLust shield/HP split produces one applied signal and one growth increment.");
        Remove(blood); health.Heal(float.MaxValue);
        NextEncounter(); Need(passive.CrownActive && state.ProtectionHealth == 0, "Next encounter restores conditional bonus without refilling exhausted shield.");
        Remove(source); Need(state.ProtectionHealth == 0 && !passive.CrownActive && Hit(1).HealthDamage == 1, "Removal clears residual protection and all outgoing factors."); Clean();
        Debug.Log("[IsaacPassiveSingle] CrownOfLight PASS");
    }
    private static void OrderAndOwnership()
    {
        float[] results = new float[2];
        for (int order = 0; order < 2; order++)
        {
            NextEncounter();
            var a = Acquire(order == 0 ? IsaacPassiveKind.Wafer : IsaacPassiveKind.HolyMantle);
            var b = Acquire(order == 0 ? IsaacPassiveKind.HolyMantle : IsaacPassiveKind.Wafer);
            int immune = stats.AddModifier(StatKey.DamageReduction, ModifierType.BaseFlat, 1);
            Need(Hit(20).Status == PlayerDamageStatus.Mitigated, "Full reduction does not consume Mantle."); stats.RemoveModifier(StatKey.DamageReduction, immune);
            Need(Hit(20).Status == PlayerDamageStatus.Blocked, "Mantle still available after full mitigation."); results[order] = Hit(20).Damage;
            var item = definitions[IsaacPassiveKind.HolyMantle]; int receipts = inventory.GrantReceipts.Count; float hp = health.Current;
            Need(!inventory.TryAcquire(item, null, out _) && inventory.GrantReceipts.Count == receipts && health.Current == hp, "Rejected capped acquisition has no grants or health effects.");
            Remove(a); Remove(b); Clean();
        }
        Need(results[0] == 6 && results[1] == 6, "Defense numeric/order result is independent of acquisition order.");
        Debug.Log("[IsaacPassiveLifecycle] Order, caps, exact removal PASS");
    }
    private static void NumericalOrder()
    {
        var flat = ScriptableObject.CreateInstance<ItemDefinition>(); fixtures.Add(flat);
        Set(flat, "id", "fixture-flat"); Set(flat, "modifiers", new[] { new ItemStatModifier { stat = StatKey.AttackPower, type = ModifierType.BaseFlat, amount = 3 } });
        float[] actual = new float[2]; float baseline = stats.AttackPower;
        for (int order = 0; order < 2; order++)
        {
            NextEncounter(); ItemAcquisition crown, bonus;
            if (order == 0)
            { crown = Acquire(IsaacPassiveKind.CrownOfLight); Need(inventory.TryAcquire(flat, null, out bonus), "Commit flat damage source after Crown."); }
            else
            { Need(inventory.TryAcquire(flat, null, out bonus), "Commit flat damage source before Crown."); crown = Acquire(IsaacPassiveKind.CrownOfLight); }
            owned.Add(bonus.SourceId); actual[order] = OutgoingHit();
            Need(Mathf.Approximately(actual[order], (baseline + 3) * 2), "Flat bonus and Crown follow the same independent numeric stages.");
            Remove(bonus); Need(Mathf.Approximately(OutgoingHit(), baseline * 2), "Partial source removal retains Crown while removing exactly the flat bonus.");
            if (order == 0)
            {
                float retained = OutgoingHit(() => { Hit(1); Remove(crown); });
                Need(Mathf.Approximately(retained, baseline * 2) && !passive.CrownActive,
                    "An emitted projectile retains captured damage after Crown's conditional factor and source are removed.");
            }
            else Remove(crown);
            Clean();
        }
        Need(actual[0] == actual[1], "Opposite acquisition orders yield equal actual outgoing damage.");
        Debug.Log("[IsaacPassiveLifecycle] Opposite numeric orders and live source removal PASS");
    }
    private static ItemDefinition FaultItem(bool afterGrant, bool cleanup)
    {
        var inner = (IsaacPassiveGrantDefinition)((ItemAcquisitionGrantDefinition[])Get(definitions[IsaacPassiveKind.CrownOfLight], "acquisitionGrants"))[0];
        var grant = ScriptableObject.CreateInstance<IsaacPassiveFaultFixture>(); fixtures.Add(grant);
        grant.Inner = inner; grant.FailAfterGrant = afterGrant; grant.FailCleanupOnce = cleanup;
        var item = ScriptableObject.CreateInstance<ItemDefinition>(); fixtures.Add(item);
        Set(item, "id", afterGrant ? "fixture-uncertain-passive" : "fixture-cleanup-passive");
        Set(item, "acquisitionGrants", new ItemAcquisitionGrantDefinition[] { grant }); return item;
    }
    private static void FaultAndRetry()
    {
        NextEncounter();
        Need(inventory.TryAcquire(FaultItem(false, true), null, out var source), "Commit cleanup-fault fixture through real inventory."); owned.Add(source.SourceId);
        var receipt = inventory.GrantReceipts.Last(r => r.SourceId == source.SourceId);
        var state = (IsaacPassiveState)receipt.OwnerState;
        Hit(2); inventory.enabled = false;
        Need(!string.IsNullOrEmpty(receipt.Error) && state.ProtectionHealth == 22 && !state.Active,
            "Expected post-cleanup failure is recorded without replenishing its acquired shield; cleanup may already have retried automatically.");
        Need(Hit(1).HealthDamage == 1, "Disabled source cannot protect while cleanup retry is pending.");
        inventory.RetryGrantCleanup(); inventory.RetryGrantCleanup();
        Need(!inventory.GrantCleanupPending && state.ProtectionHealth == 22, "Idempotent cleanup retries finish without repaying the grant.");
        inventory.enabled = true;
        var hit = Hit(25); Need(hit.AbsorbedDamage == 22 && hit.HealthDamage == 3 && state.ProtectionHealth == 0,
            "Reactivation binds exactly the remaining shield, with one resolved damage packet.");
        Remove(source); Clean();
        var uncertain = FaultItem(true, false);
        Need(inventory.TryAcquire(uncertain, null, out source), "Postcommit grant failure does not falsely roll back acquisition."); owned.Add(source.SourceId);
        receipt = inventory.GrantReceipts.Last(r => r.SourceId == source.SourceId); state = (IsaacPassiveState)receipt.OwnerState;
        Need(receipt.Status == ItemGrantStatus.Uncertain && state.ProtectionHealth == 24 && !state.Active,
            "Mutation followed by exception records uncertain receipt without activating an incomplete source.");
        var ledger = (ItemGrantLedger)Get(inventory, "grantLedger");
        var clone = Object.Instantiate(receipt.Definition); fixtures.Add(clone);
        Need(ReferenceEquals(ledger.Deliver(receipt.Context, clone), receipt) && state.ProtectionHealth == 24,
            "Same SourceId+GrantKind with another definition instance cannot repay an uncertain grant.");
        Remove(source); Need(state.ProtectionHealth == 0, "Removed uncertain grant still revokes remaining externally owned protection."); Clean();
        Debug.Log("[IsaacPassiveLifecycle] Expected grant failure, receipt replay and cleanup retry PASS");
    }
    private static void ReentrantOwnership()
    {
        foreach (bool duringGrant in new[] { true, false })
        {
            var item = FaultItem(false, false);
            Set(item, "id", "fixture-reentrant-" + duringGrant);
            var grant = (IsaacPassiveFaultFixture)((ItemAcquisitionGrantDefinition[])Get(item, "acquisitionGrants"))[0];
            grant.RemoveDuringGrant = duringGrant; grant.RemoveDuringActivation = !duringGrant;
            Need(inventory.TryAcquire(item, null, out var source), "Committed reentrant fixture returns its acquisition identity.");
            var receipt = inventory.GrantReceipts.Last(r => r.SourceId == source.SourceId);
            var state = (IsaacPassiveState)receipt.OwnerState;
            Need(!inventory.Items.Any(s => s.SourceId == source.SourceId) && state.Removed && !state.Active &&
                state.ProtectionHealth == 0 && receipt.OwnershipRemoved && !inventory.GrantCleanupPending,
                "Removal during payout/activation cleans the actual passive receipt state and residual shield.");
            inventory.RetryGrantCleanup(); inventory.RetryGrantCleanup();
            Need(Hit(1).HealthDamage == 1 && passive.FindState(source.SourceId) == null,
                "Terminal removal and retries cannot reactivate old protection hooks.");
            Clean();
        }
        Debug.Log("[IsaacPassiveLifecycle] Actual passive removal inside grant/activation and stale retry PASS");
    }
    private static void SteamSale()
    {
        Hit(10); var source = Acquire(IsaacPassiveKind.SteamSale); int children = run.GetComponentsInChildren<Transform>(true).Length;
        Need(alpha.OfferPrice(0) == 4 && alpha.OfferPrice(1) == 6 && passive.Price(1) == 1, "Shared price query halves8/12 with minimum1.");
        Set(alpha, "<Coins>k__BackingField", 4); alpha.OpenPage("shop");
        Need(alpha.CanBuy(0), "CanBuy uses discounted4 rather than authored8.");
        var view = (AlphaSystemView)Get(alpha, "ui"); var offers = (Button[])Get(view, "shopOffers");
        Need(offers[0].GetComponentInChildren<Text>(true).text.EndsWith("동전 4"), "Saved shop label displays the same query price.");
        Need(alpha.Buy(0) && alpha.Coins == 0 && health.Current == health.Maximum && !alpha.CanBuy(0), "Buy charges exactly4 and preserves once-only purchase.");
        Remove(source); Need(alpha.OfferPrice(1) == 12 && !alpha.CanBuy(0) &&
            offers[0].GetComponentInChildren<Text>(true).text.EndsWith("동전 8"), "Removal immediately updates displayed prices without resetting purchases.");
        Need(run.GetComponentsInChildren<Transform>(true).Length == children, "Price binding does not rebuild saved UI hierarchy."); alpha.ClosePage(); Clean();
        Debug.Log("[IsaacPassiveSingle] SteamSale PASS");
    }
    private static void Contract()
    {
        var saved = run.Definition; var definition = Object.Instantiate(saved); fixtures.Add(definition);
        definition.experiencePerKill = 1; definition.healingDropChance = 1; definition.healAmount = 2; definition.treasureEveryKills = 1; Set(run, "definition", definition);
        Set(run.Experience, "firstLevelExperience", 10000f);
        Hit(10); var source = Acquire(IsaacPassiveKind.ContractFromBelow);
        var drops = (IList)Get(run.Pickups, "active"); int count = drops.Count, coins = alpha.Coins, kills = run.Kills;
        Seed(v => v < 2f / 3f); Spawn(8).TakeDamage(float.MaxValue);
        var added = drops.Cast<object>().Skip(count).ToArray();
        Need(run.Kills == kills + 1 && alpha.Coins == coins + 4 && added.Count(d => (int)Get(d, "kind") == 0) == 2 && added.Count(d => (int)Get(d, "kind") == 1) == 2 && added.Count(d => (int)Get(d, "kind") == 2) == 1,
            "Winning Contract roll doubles XP/coin/heal packet but not kill progression or treasure selection drop.");
        Remove(source); double xp = run.Experience.Current; float hp = health.Current;
        foreach (var drop in added) if ((int)Get(drop, "kind") != 2) ((Transform)Get(drop, "view")).position = run.Player.transform.position;
        Invoke(run.Pickups, "Update");
        Need(Math.Abs(run.Experience.Current - xp - 2 * stats.ExperienceGainRate) < .0001 && health.Current == hp + 4, "Already-generated drops survive item removal and actually deliver XP/healing.");
        double delivered = run.Experience.Current; Invoke(run.Pickups, "Update"); Need(run.Experience.Current == delivered && alpha.Coins == coins + 4, "Collected reward packet cannot pay twice.");
        source = Acquire(IsaacPassiveKind.ContractFromBelow); count = drops.Count; coins = alpha.Coins; kills = run.Kills;
        Seed(v => v >= 2f / 3f); Spawn(8).TakeDamage(float.MaxValue);
        added = drops.Cast<object>().Skip(count).ToArray();
        Need(run.Kills == kills + 1 && alpha.Coins == coins && added.Length == 1 && (int)Get(added[0], "kind") == 2,
            "Losing1/3 roll really removes XP/coin/healing while preserving progression treasure.");
        Remove(source); Set(run, "definition", saved); Clean();
        Debug.Log("[IsaacPassiveSingle] ContractFromBelow PASS");
    }
    private static void DeadCatModifiers()
    {
        var savedWeapon = (WeaponAttackDefinition)Get(combat, "equippedWeapon"); combat.enabled = true;
        combat.EquipWeapon(AssetDatabase.LoadAssetAtPath<WeaponAttackDefinition>("Assets/Data/CombatExamples/Weapon_ChargedBeam.asset"));
        var charge = (WeaponAttackRuntime)Get(combat, "weaponRuntime"); SetBase(charge, "nextAttackTime", 0f);
        var chargingCat = Acquire(IsaacPassiveKind.DeadCat); int shots = 0;
        Action<AttackSnapshot> emitted = _ => shots++; combat.AttackFeedback += emitted;
        Invoke(combat, "OnPrimary", PlayerMode.Combat, 0); charge.Tick(.5f);
        Need(combat.IsUserCharging, "Revival cancellation fixture has a real pending manual charge.");
        var savedByCat = Hit(float.MaxValue);
        Need(savedByCat.Revived && !combat.IsCharging && run.Player.GetComponent<Rigidbody2D>().linearVelocity == Vector2.zero,
            "Committed DeadCat revival cancels actual pending charge and stops player motion before final death.");
        Invoke(combat, "OnPrimary", PlayerMode.Combat, 2); charge.Tick(5);
        Need(shots == 0 && !charge.IsAttacking && run.IsRunning, "Release after revival cannot emit the cancelled charge late.");
        combat.AttackFeedback -= emitted; Remove(chargingCat); combat.EquipWeapon(savedWeapon); combat.enabled = false; Clean();
        foreach (ModifierType type in new[] { ModifierType.BasePercent, ModifierType.FinalPercent, ModifierType.FinalFlat })
        foreach (bool percentFirst in new[] { true, false })
        {
            float original = health.Maximum; int external = -1;
            float amount = type == ModifierType.FinalFlat ? 7.25f : type == ModifierType.FinalPercent ? 100 : 33.3f;
            if (percentFirst) external = stats.AddModifier(StatKey.MaxHealth, type, amount);
            var source = Acquire(IsaacPassiveKind.DeadCat); var state = passive.FindState(source.SourceId);
            Need(health.Maximum == 12 && health.Current == 12 && run.IsRunning,
                "DeadCat reaches exactly12 on acquisition with external " + type + " already present=" + percentFirst);
            if (!percentFirst)
            {
                external = stats.AddModifier(StatKey.MaxHealth, type, amount);
                Need(health.Maximum > 12, "Modifiers acquired after a capacity reset may increase effective maxHP.");
            }
            int extra = stats.AddModifier(StatKey.MaxHealth, ModifierType.BaseFlat, 3.25f); health.Heal(float.MaxValue);
            for (int revival = 0; revival < 2; revival++)
            {
                var hit = Hit(float.MaxValue);
                Need(hit.Revived && health.Current == 12 && health.Maximum == 12 && state.RemainingLives == 8 - revival &&
                    run.IsRunning && AlphaSession.Profile.Data.runs == 0,
                    "Repeated revival recalculates final capacity exactly12 while preserving external modifiers.");
            }
            float unconstrained = type == ModifierType.FinalFlat ? original + amount + 3.25f :
                type == ModifierType.BasePercent ? original * (1 + amount / 100) + 3.25f : (original + 3.25f) * (1 + amount / 100);
            Remove(source);
            Need(Mathf.Approximately(health.Maximum, unconstrained) && health.Current == 12,
                "Removing only DeadCat restores independently owned external maxHP factors without healing.");
            Need(stats.RemoveModifier(StatKey.MaxHealth, external) && stats.RemoveModifier(StatKey.MaxHealth, extra),
                "Both external modifier handles remain valid after acquisition, repeated revivals and removal.");
            Need(health.Maximum == original, "External modifier removal recovers original maximum exactly."); Clean();
        }
        // A lower-bound-clamped final-flat stat still needs one coherent max-health revival, not transient death.
        var cat = Acquire(IsaacPassiveKind.DeadCat); var catState = passive.FindState(cat.SourceId);
        int negative = stats.AddModifier(StatKey.MaxHealth, ModifierType.FinalFlat, -200);
        Need(health.Maximum == 12 && health.Current == 12 && catState.RemainingLives == 8 && run.IsRunning,
            "Maximum-health lethal reset resolves a clamped external stat without losing the run.");
        Need(stats.RemoveModifier(StatKey.MaxHealth, negative), "Clamped external modifier identity is preserved.");
        Remove(cat); Clean();
        Debug.Log("[IsaacPassiveEdgeRepair] Final/base percentages, final-flat, both orders, repeated revival, removal and clamped capacity PASS");
    }
    private static void DeadCat()
    {
        float baseMaximum = health.Maximum;
        int earlyGrowth = stats.AddModifier(StatKey.MaxHealth, ModifierType.BaseFlat, 12); health.Heal(float.MaxValue);
        var earlyCat = Acquire(IsaacPassiveKind.DeadCat);
        Need(health.Maximum == 12 && health.Current == 12, "HP growth acquired BEFORE DeadCat is included in its intentional capacity reset.");
        Remove(earlyCat); stats.RemoveModifier(StatKey.MaxHealth, earlyGrowth);
        Need(health.Maximum == baseMaximum && health.Current == 12, "Removing early-reset source restores capacity without healing current HP.");
        health.Heal(float.MaxValue);
        float originalMax = health.Maximum; var source = Acquire(IsaacPassiveKind.DeadCat); var state = passive.FindState(source.SourceId);
        Need(health.Current == 12 && health.Maximum == 12 && state.RemainingLives == 9, "DeadCat acquisition has actual HP disadvantage and exactly9 lives.");
        int growth = stats.AddModifier(StatKey.MaxHealth, ModifierType.BaseFlat, 12); health.Heal(100);
        Need(health.Current == 24 && health.Maximum == 24, "Later maximumHP gains remain possible.");
        var revived = Hit(float.MaxValue); Need(revived.Revived && health.Current == 12 && health.Maximum == 12 && state.RemainingLives == 8 && run.IsRunning && AlphaSession.Profile.Data.runs == 0, "Lethal hit resets max/current12 and consumes1 life before loss/settlement.");
        Reenable(); Need(state.RemainingLives == 8 && health.Current == 12 && health.Maximum == 12, "Reactivation does not reset HP or refill lives.");
        Remove(source); Need(state.RemainingLives == 0 && health.Maximum == originalMax + 12 && health.Current == 12, "Removing DeadCat restores only capacity penalty, retains currentHP loss and revokes unused lives.");
        stats.RemoveModifier(StatKey.MaxHealth, growth); health.Heal(float.MaxValue); Reset();
        source = Acquire(IsaacPassiveKind.DeadCat); state = passive.FindState(source.SourceId);
        int deaths = 0, revivals = 0; Action died = () => deaths++; Action<PlayerRevival> notice = r => { revivals++; Need(run.IsRunning && health.Current > 0, "Revival notification never observes final loss."); };
        health.Died += died; health.Revived += notice;
        for (int i = 0; i < 9; i++)
        {
            Reset(); var result = health.TakeDamage(new PlayerDamageContext(float.MaxValue));
            Need(result.Revived && !result.Died && state.RemainingLives == 8 - i && deaths == 0 && AlphaSession.Profile.Data.runs == 0, "Life " + (i + 1) + " consumed exactly once without settlement.");
            Need(health.TakeDamage(new PlayerDamageContext(float.MaxValue)).Status == PlayerDamageStatus.Invulnerable, "Same-frame extra lethal cannot consume next life.");
        }
        Need(revivals == 9, "All9 successful revivals notified once."); Reset(); health.TakeDamage(float.MaxValue);
        Need(deaths == 1 && run.State == SurvivalRunState.Lost && AlphaSession.Profile.Data.runs == 1 && AlphaSession.Profile.Data.settledRuns.Count == 1, "Tenth lethal is one final death and one real persisted settlement.");
        health.Died -= died; health.Revived -= notice;
        Debug.Log("[IsaacPassiveSingle] DeadCat PASS");
    }
    private static float OutgoingHit(Action afterAcceptance = null)
    {
        spawner.ClearEnemies(); var enemy = Spawn(1); float damage = 0;
        enemy.Damaged += (_, _, r) => damage += r.AppliedDamage;
        using (var weapon = projectileWeapon.CreateRuntime(stats, run.Player.transform, 1 << 7))
        {
            weapon.AttackActiveStarted += shot => lastProjectileSpeed = shot.ProjectileSpeedMultiplier;
            Need(weapon.RequestAttack(Vector2.right), "Actual projectile weapon accepts an attack.");
            afterAcceptance?.Invoke(); weapon.Tick(.3f);
        }
        spawner.ClearEnemies(); return damage;
    }
    private static EnemyActor Spawn(float x)
    { return spawner.SpawnSpecific(targetDefinition, (Vector2)run.Player.transform.position + Vector2.right * x); }
    private static void NextEncounter()
    { Set(run, "<Elapsed>k__BackingField", run.Elapsed + 61); passive.Tick(0); }
    private static void Seed(Func<float, bool> wanted)
    { for (int seed = 1; seed < 10000; seed++) { Random.InitState(seed); if (!wanted(Random.value)) continue; Random.InitState(seed); return; } throw new InvalidOperationException("No seed."); }
    private static void Aim(Vector2 point)
    {
        InputSystem.QueueStateEvent(mouse, new MouseState { position = Camera.main.WorldToScreenPoint(point) });
        InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.Update();
    }
    private static void Reset() => Set(health, "immuneUntil", -1f);
    private static object Get(object value, string name) => value.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(value);
    private static void Set(object value, string name, object field) => value.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(value, field);
    private static void SetBase(object value, string name, object field) => typeof(WeaponAttackRuntime).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(value, field);
    private static void Invoke(object value, string name, params object[] args) => value.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(value, args);
    private static void Need(bool condition, string message) { checks++; if (!condition) throw new InvalidOperationException(message); }
    private static void Exit(int code)
    {
        if (mouse != null) InputSystem.RemoveDevice(mouse); if (keyboard != null) InputSystem.RemoveDevice(keyboard);
        if (savedInputSettings != null) InputSystem.settings = savedInputSettings;
        else InputSystem.settings.updateMode = oldUpdateMode;
        EditorApplication.update -= Tick; Application.logMessageReceived -= OnLog; BatchCheckGuard.Finish(Key, code);
    }
}

