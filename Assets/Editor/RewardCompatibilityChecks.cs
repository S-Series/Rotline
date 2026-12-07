using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

// Real reward/inventory operations with in-memory definitions in an isolated batch Editor.
[InitializeOnLoad]
public static class RewardCompatibilityChecks
{
    const string Key = "Rotline.RewardCompatibilityChecks";
    static readonly List<Object> fixtures = new();
    static SurvivalRunController run;
    static PlayerCombatController combat;
    static PlayerItemInventory inventory;
    static SurvivalRunDefinition saved, fixture;
    static AttackRecipeModifier multi, orbit;
    static bool errors;
    static int assertions;
    static double next;
    static RewardCompatibilityChecks()
    {
        if (!SessionState.GetBool(Key, false)) return;
        BatchCheckGuard.RestoreProfile(); next = EditorApplication.timeSinceStartup + 3;
        Application.logMessageReceived += OnLog; EditorApplication.update += Tick;
    }
    public static void RunBatch() => Start(false);
    public static void RunQueryBatch() => Start(true);
    static void Start(bool queryOnly) => BatchCheckGuard.Run(Key, 75, () =>
    {
        SessionState.SetBool(Key + ".QueryOnly", queryOnly);
        BatchCheckGuard.Gameplay(); EditorApplication.isPlaying = true;
    });
    static void OnLog(string message, string trace, LogType type)
    { if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) errors = true; }
    static void Tick()
    {
        if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup < next) return;
        EditorApplication.update -= Tick;
        try
        {
            Prepare();
            if (!SessionState.GetBool(Key + ".QueryOnly", false)) Rewards();
            QueriesAndUnsupportedRewards();
            Need(!errors, "Reward compatibility checks must not log game errors.");
            Finish(0);
        }
        catch (Exception exception) { Debug.LogException(exception); Finish(1); }
    }
    static void Prepare()
    {
        run = Object.FindFirstObjectByType<SurvivalRunController>();
        inventory = run.Player.GetComponent<PlayerItemInventory>(); combat = run.Player.GetComponent<PlayerCombatController>();
        var spawner = Object.FindFirstObjectByType<SpawnDirector>(); spawner.SuspendSpawning = true; spawner.ClearEnemies();
        run.Player.GetComponent<PlayerModeController>().SetMode(PlayerMode.Purification);
        run.Player.GetComponent<PlayerMovement>().enabled = false;
        run.Player.GetComponent<Rigidbody2D>().linearVelocity = Vector2.zero;
        Clear();
        saved = Asset<SurvivalRunDefinition>("Assets/Data/Runs/SurvivalRun.asset");
        fixture = Object.Instantiate(saved); fixtures.Add(fixture); Set(run, "definition", fixture);
        multi = Asset<AttackRecipeModifier>("Assets/Data/CombatExamples/Item_Multishot.asset");
        orbit = Asset<AttackRecipeModifier>("Assets/Data/CombatExamples/Item_Orbit.asset");
    }
    static void Rewards()
    {
        RunReward multiReward = null, orbitReward = null;
        foreach (var reward in saved.treasures)
        { if (reward.attack == multi) multiReward = reward; if (reward.attack == orbit) orbitReward = reward; }
        Need(multiReward != null && orbitReward != null && !multiReward.requiresModularAttack && !orbitReward.requiresModularAttack,
            "Only the supported saved multishot and orbit rewards must be eligible without a shape.");
        var owned = new List<ItemAcquisition>();
        for (int i = 1; i <= multi.MaximumStacks; i++)
        {
            var source = Select(multiReward, true);
            owned.Add(source);
            Need(source.LegacyAttack == multi && source.DefinitionKey == "attack:" + multi.Id,
                "The real reward must enter the common source inventory.");
            Need(inventory.CountDefinition(source.DefinitionKey) == i && combat.CountAttackItem(multi) == i,
                "Real repeated reward selections must increment the shared stack count.");
            Sword(1 + i * 2, false);
        }
        Need(!inventory.CanAcquire(null, multi), "Maximum stack must prevent another acquisition.");
        Select(multiReward, false);
        Need(inventory.RemoveSource(owned[1].SourceId) && combat.CountAttackItem(multi) == 2, "Partial source removal must free one stack.");
        Sword(5, false);
        Need(inventory.CanAcquire(null, multi), "Partial removal must make the reward eligible again.");
        Clear();
        var orbitSource = Select(orbitReward, true);
        Sword(1, true);
        Need(!inventory.CanAcquire(null, orbit), "Owned one-stack orbit must leave the candidate pool.");
        Select(orbitReward, false);
        Need(inventory.RemoveSource(orbitSource.SourceId), "Remove the orbit reward through the common source API.");
        Sword(1, false);
        // Preserve the meaning of unrelated explicit shape requirements.
        var strict = new RunReward { title = "Explicit shape requirement", attack = multi, requiresModularAttack = true };
        Need(inventory.CanAcquire(null, multi) && !combat.HasModularAttack, "Sword structurally supports multishot but is still a no-shape attack.");
        Select(strict, false);
        combat.EquipWeapon(Asset<WeaponAttackDefinition>("Assets/Data/CombatExamples/Weapon_Projectile.asset"));
        var strictSource = Select(strict, true);
        Need(combat.HasModularAttack && inventory.RemoveSource(strictSource.SourceId), "Explicit shape requirement must pass for a shaped weapon.");
        Clear();
    }
    static void QueriesAndUnsupportedRewards()
    {
        var channel = New<AttackRecipeModifier>(); JsonUtility.FromJsonOverwrite("{\"id\":\"channel-check\",\"replaceTrigger\":true,\"trigger\":3}", channel);
        var scheduled = New<AttackRecipeModifier>(); JsonUtility.FromJsonOverwrite("{\"id\":\"scheduled-check\"}", scheduled);
        Set(scheduled, "emission", New<BurstEmissionDefinition>());
        var module = New<StandardTriggerDefinition>(); Set(module, "mode", AttackTrigger.Channel);
        var moduleChannel = New<AttackRecipeModifier>(); JsonUtility.FromJsonOverwrite("{\"id\":\"module-channel-check\"}", moduleChannel);
        Set(moduleChannel, "triggerModule", module);
        var effect = New<RewardCompatibilityEffect>();
        var item = New<ItemDefinition>(); JsonUtility.FromJsonOverwrite("{\"id\":\"query-effects\"}", item);
        Set(item, "combatEffects", new CombatEffectDefinition[] { effect });
        var mixed = New<ItemDefinition>(); JsonUtility.FromJsonOverwrite("{\"id\":\"embedded-channel\"}", mixed);
        Set(mixed, "attackModifiers", new[] { channel });
        Need(!inventory.CanAcquire(null, channel), "A no-shape Channel must be rejected by the actual recipe resolver.");
        Need(!inventory.CanAcquire(null, scheduled), "A no-shape scheduled emission must be rejected.");
        Need(!inventory.CanAcquire(null, moduleChannel), "A no-shape Channel trigger module must also be rejected.");
        Need(!inventory.CanAcquire(mixed), "Compatibility must include modifiers embedded in a mixed item.");
        var beam = Asset<AttackRecipeModifier>("Assets/Data/CombatExamples/Item_ChargedBeam.asset");
        Need(inventory.CanAcquire(mixed, beam), "An additional shaping contribution must be resolved together with the item.");

        // A runtime factory spy proves CanAcquire never calls CreateRuntime.
        var sword = Asset<WeaponAttackDefinition>("Assets/Data/Attack_Sword_Default..asset");
        var spy = New<RewardCompatibilityWeapon>();
        Set(spy, "hitboxPrefab", sword.HitboxPrefab); Set(spy, "motion", sword.Motion);
        combat.EquipWeapon(spy);
        Ready(); Runtime.PrimaryStarted(Vector2.right);
        SnapshotQueries(item, mixed, beam, channel, scheduled, effect, spy);

        foreach (var unsupported in new[] { channel, scheduled, moduleChannel })
            Select(new RunReward { title = "Unsupported recipe", attack = unsupported }, false);
        Need(!inventory.TryAcquire(mixed, null, out _), "Actual acquisition must reject the same unsupported mixed recipe.");
        Need(Runtime is ComposedWeaponAttackRuntime, "Rejected acquisition must preserve the current sword.");

        combat.EquipWeapon(Asset<WeaponAttackDefinition>("Assets/Data/CombatExamples/Weapon_ChargedBeam.asset"));
        Need(inventory.CanAcquire(null, channel) && inventory.CanAcquire(null, scheduled) && inventory.CanAcquire(null, moduleChannel),
            "Supported shaped Channel and emission combinations must not be globally filtered out.");
        Ready(); Runtime.PrimaryStarted(Vector2.right); Runtime.Tick(.2f);
        Need(Runtime.IsCharging, "Arrange a live charge for the read-only query check.");
        SnapshotQueries(item, mixed, beam, null, null, effect, null);
        Need(Runtime.IsCharging, "Candidate lookup must not cancel a live charge.");
        Runtime.CancelAttack();
        var accepted = Select(new RunReward { title = "Supported shaped channel", attack = channel }, true);
        Need(inventory.RemoveSource(accepted.SourceId), "Supported shaped reward must still use common removal.");
        Clear();
    }
    static void SnapshotQueries(ItemDefinition item, ItemDefinition mixed, AttackRecipeModifier beam,
        AttackRecipeModifier channel, AttackRecipeModifier scheduled, RewardCompatibilityEffect effect, RewardCompatibilityWeapon spy)
    {
        var runtime = Runtime;
        float health = run.Health.Current, power = run.Player.Stats.AttackPower, range = run.Player.Stats.AttackRange, cooldown = runtime.NextAttackTime;
        bool attacking = runtime.IsAttacking, charging = runtime.IsCharging;
        int count = inventory.ItemCount, objects = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
        string error = inventory.Error;
        var ids = new List<string>(); foreach (var source in inventory.Items) ids.Add(source.SourceId);
        int inventoryEvents = 0, statEvents = 0, healthEvents = 0, factories = spy != null ? spy.Created : 0;
        Action changed = () => inventoryEvents++;
        Action healthChanged = () => healthEvents++;
        Action<StatKey> statChanged = _ => statEvents++;
        inventory.Changed += changed; run.Health.Changed += healthChanged; run.Player.Stats.StatChanged += statChanged;
        try
        {
            for (int i = 0; i < 8; i++)
            {
                Need(inventory.CanAcquire(null, multi) && inventory.CanAcquire(null, orbit) && inventory.CanAcquire(item), "Supported lookup must remain eligible across repeated queries.");
                Need(inventory.CanAcquire(mixed, beam), "Combined future contributions must use the common resolver.");
                if (channel != null) Need(!inventory.CanAcquire(null, channel) && !inventory.CanAcquire(null, scheduled), "Unsupported queries must remain rejected without state changes.");
            }
        }
        finally { inventory.Changed -= changed; run.Health.Changed -= healthChanged; run.Player.Stats.StatChanged -= statChanged; }
        Need(ReferenceEquals(runtime, Runtime) && runtime.NextAttackTime == cooldown && runtime.IsAttacking == attacking && runtime.IsCharging == charging,
            "Query must preserve runtime identity, recovery, current attack and charge.");
        Need(run.Health.Current == health && run.Player.Stats.AttackPower == power && run.Player.Stats.AttackRange == range,
            "Query must preserve health and stat values.");
        Need(inventory.ItemCount == count && inventory.Error == error && inventoryEvents == 0 && statEvents == 0 && healthEvents == 0,
            "Query must not mutate inventory, error or notifications.");
        for (int i = 0; i < ids.Count; i++) Need(inventory.Items[i].SourceId == ids[i], "Query must preserve owned source identities.");
        Need(effect.Created == 0 && effect.Activated == 0 && (spy == null || spy.Created == factories), "Query must never instantiate runtimes or activate effects.");
        Need(Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length == objects,
            "Query must not create or destroy attack/scene objects.");
    }
    static ItemAcquisition Select(RunReward reward, bool expected)
    {
        fixture.treasures = new[] { reward };
        var before = new HashSet<string>(); foreach (var source in inventory.Items) before.Add(source.SourceId);
        run.QueueReward(true);
        Need(run.State == SurvivalRunState.ChoosingReward, "Actual treasure request must show the authored reward selection.");
        int index = -1;
        for (int i = 0; i < run.Choices.Count; i++) if (ReferenceEquals(run.Choices[i], reward)) index = i;
        Need((index >= 0) == expected, "Candidate eligibility must match support and explicit shape/stack requirements: " + reward.title);
        Need(run.ChooseReward(expected ? index : 0) && run.IsRunning, "Actual selection must grant one source and resume the run.");
        ItemAcquisition added = null;
        foreach (var source in inventory.Items) if (!before.Contains(source.SourceId)) { Need(added == null, "Selection must create exactly one source."); added = source; }
        Need(added != null, "Selected reward must be owned through the common inventory.");
        if (!expected) Need(inventory.RemoveSource(added.SourceId), "Remove the fallback stat source from this fixture.");
        return added;
    }
    static void Sword(int count, bool hasOrbit)
    {
        Need(Runtime is ComposedWeaponAttackRuntime && !combat.HasModularAttack, "Supported reward must retain the original no-shape sword runner.");
        Ready(); Runtime.PrimaryStarted(Vector2.right); Runtime.Tick(.04f);
        int active = 0; float offset = 0;
        foreach (var box in run.Player.GetComponentsInChildren<AttackHitbox>()) if (box.IsActive)
        { active++; offset = Mathf.Max(offset, Vector2.Distance(box.transform.position, run.Player.transform.position)); }
        Need(active == count && ((ComposedWeaponAttackRuntime)Runtime).ActiveBodyCount == count, "Selected/removed rewards must change the real sword body count.");
        Need(hasOrbit ? offset > .5f : offset < .001f, "Selected/removed orbit must affect real sword positions.");
        Runtime.CancelAttack();
    }
    static void Clear()
    {
        foreach (var source in new List<ItemAcquisition>(inventory.Items)) Need(inventory.RemoveSource(source.SourceId), "Remove fixture source.");
        combat.EquipWeapon(Asset<WeaponAttackDefinition>("Assets/Data/Attack_Sword_Default..asset"));
    }
    static WeaponAttackRuntime Runtime => (WeaponAttackRuntime)Field(combat, "weaponRuntime");
    static void Ready() { Runtime.CancelAttack(); Set(Runtime, "nextAttackTime", 0f); Set(combat, "nextAttackTime", 0f); }
    static T New<T>() where T : ScriptableObject { var value = ScriptableObject.CreateInstance<T>(); fixtures.Add(value); return value; }
    static T Asset<T>(string path) where T : Object { var value = AssetDatabase.LoadAssetAtPath<T>(path); Need(value != null, "Missing saved asset " + path); return value; }
    static FieldInfo Find(object value, string name)
    { for (var type = value.GetType(); type != null; type = type.BaseType) { var field = type.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance); if (field != null) return field; } throw new MissingFieldException(name); }
    static void Set(object value, string name, object data) => Find(value, name).SetValue(value, data);
    static object Field(object value, string name) => Find(value, name).GetValue(value);
    static void Need(bool condition, string message) { assertions++; if (!condition) throw new InvalidOperationException(message); }
    static void Finish(int code)
    {
        Application.logMessageReceived -= OnLog;
        if (run != null && saved != null) Set(run, "definition", saved);
        foreach (var value in fixtures) if (value != null) Object.DestroyImmediate(value);
        Debug.Log($"[RewardCompatibility] {assertions} assertions; exit {code}: saved rewards, real selection/acquisition/removal, stack/shape restrictions, unsupported recipes and read-only queries.");
        BatchCheckGuard.Finish(Key, code);
    }
}

public sealed class RewardCompatibilityWeapon : WeaponAttackDefinition
{
    public int Created;
    public override WeaponAttackRuntime CreateRuntime(PlayerStats stats, Transform owner, LayerMask layers,
        AttackRecipe resolvedRecipe = null, CombatEffectStateStore effects = null)
    { Created++; return base.CreateRuntime(stats, owner, layers, resolvedRecipe, effects); }
}
public sealed class RewardCompatibilityEffect : CombatEffectDefinition
{
    public int Created, Activated;
    public override CombatEffectRuntime CreateRuntime() { Created++; return new Runtime(this); }
    sealed class Runtime : CombatEffectRuntime
    {
        readonly RewardCompatibilityEffect definition;
        public Runtime(RewardCompatibilityEffect definition) { this.definition = definition; }
        public override void OnActivated(CombatEffectOwner context) => definition.Activated++;
    }
}
