using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

// Controlled integration fixtures in an isolated batch Editor; never saves scene or item assets.
[InitializeOnLoad]
public static class ItemCombatChecks
{
    const string Key = "Rotline.ItemCombatChecks";
    static readonly Stack<IEnumerator> steps = new();
    static readonly List<Object> fixtures = new();
    static SurvivalRunController run;
    static PlayerItemInventory inventory;
    static PlayerCombatController combat;
    static SpawnDirector spawner;
    static EnemyDefinition targetDefinition;
    static bool started, errors;
    static int assertions;
    static double next;
    static ItemCombatChecks()
    {
        if (!SessionState.GetBool(Key, false)) return;
        BatchCheckGuard.RestoreProfile();
        next = EditorApplication.timeSinceStartup + 3;
        Application.logMessageReceived += OnLog;
        EditorApplication.update += Tick;
    }
    public static void RunBatch() => BatchCheckGuard.Run(Key, 90, () =>
    { BatchCheckGuard.Gameplay(); EditorApplication.isPlaying = true; });
    static void OnLog(string message, string trace, LogType type)
    { if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert) errors = true; }
    static void Tick()
    {
        if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup < next) return;
        try
        {
            if (!started) { Prepare(); steps.Push(Cases()); started = true; }
            if (steps.Count == 0) { Need(!errors, "No game errors may be logged."); Finish(0); return; }
            var top = steps.Peek();
            if (!top.MoveNext()) { (steps.Pop() as IDisposable)?.Dispose(); return; }
            if (top.Current is IEnumerator child) steps.Push(child);
        }
        catch (Exception exception) { Debug.LogException(exception); Finish(1); }
    }
    static void Prepare()
    {
        run = Object.FindFirstObjectByType<SurvivalRunController>();
        inventory = run.Player.GetComponent<PlayerItemInventory>();
        combat = run.Player.GetComponent<PlayerCombatController>();
        spawner = Object.FindFirstObjectByType<SpawnDirector>();
        spawner.SuspendSpawning = true; spawner.ClearEnemies();
        run.Player.GetComponent<PlayerMovement>().enabled = false;
        run.Player.GetComponent<Rigidbody2D>().linearVelocity = Vector2.zero;
        run.Player.GetComponent<PlayerModeController>().SetMode(PlayerMode.Purification);
        run.Player.GetComponent<AlphaCorruptionHazard>().enabled = false;
        targetDefinition = Object.Instantiate(Asset<EnemyDefinition>("Assets/Data/Enemies/Def/EnemySlime.asset"));
        fixtures.Add(targetDefinition);
        JsonUtility.FromJsonOverwrite("{\"maxHealth\":100,\"contactDamage\":0,\"moveSpeed\":0,\"meleeAttackRange\":0}", targetDefinition);
        Clear();
    }
    static IEnumerator Cases()
    {
        LegacyComposition();
        SharedLifecycle();
        yield return Projectile();
        CallbackRemoval();
        ProcLimits();
        Clear();
    }
    static void LegacyComposition()
    {
        var ring = Asset<AttackRecipeModifier>("Assets/Data/CombatExamples/Item_ChargedRing.asset");
        var multi = Asset<AttackRecipeModifier>("Assets/Data/CombatExamples/Item_Multishot.asset");
        var orbit = Asset<AttackRecipeModifier>("Assets/Data/CombatExamples/Item_Orbit.asset");
        var radius = New<AttackRecipeModifier>(); JsonUtility.FromJsonOverwrite("{\"id\":\"radius-check\",\"priority\":500,\"radiusMultiplier\":2}", radius);
        var probe = New<ItemCombatProbe>();
        Need(inventory.TryAcquire(Item("retained-effects", new[] { multi, orbit, radius }, probe), null, out var retained), "Acquire combined retained source.");
        Need(inventory.TryAcquire(null, ring, out var shape), "Acquire ring conversion.");
        Need(Runtime is ModularWeaponAttackRuntime, "Ring must initially use the modular runner.");
        Need(inventory.RemoveSource(shape.SourceId), "Remove the last shape source.");
        Need(Runtime is ComposedWeaponAttackRuntime && combat.CountAttackItem(multi) == 1, "Restore existing sword while retaining multishot ownership.");
        var state = probe.Created[0];
        Ready(); Runtime.PrimaryStarted(Vector2.right); Runtime.Tick(.04f);
        var boxes = run.Player.GetComponentsInChildren<AttackHitbox>();
        Need(boxes.Length >= 3 && ((ComposedWeaponAttackRuntime)Runtime).ActiveBodyCount == 3, "Retained multishot must produce three sword bodies.");
        int active = 0; float maxOffset = 0;
        foreach (var box in boxes) if (box.IsActive)
        {
            active++;
            Near(box.transform.localScale.x, run.Player.Stats.AttackRange * 2, "Radius multiplier must scale existing sword range relative to its base radius.");
            maxOffset = Mathf.Max(maxOffset, Vector2.Distance(box.transform.position, run.Player.transform.position));
        }
        Need(active == 3 && maxOffset > .5f, "Retained orbit must move the existing sword hitboxes.");
        Need(state.Attacks == 1 && state.Emits == 3, "One logical swing must activate once and emit once per blade.");
        Runtime.Tick(1);
        Need(!Runtime.IsAttacking && state.Expires == 3, "Each blade must expire once; recovery remains independent.");
        Need(inventory.RemoveSource(retained.SourceId), "Retained mixed source must remove cleanly.");
        Ready(); Runtime.PrimaryStarted(Vector2.right); Runtime.Tick(.04f);
        int restored = 0;
        foreach (var box in run.Player.GetComponentsInChildren<AttackHitbox>()) if (box.IsActive) restored++;
        Need(restored == 1, "Removing the retained source must restore one ordinary sword.");
        Runtime.CancelAttack();
    }
    static void SharedLifecycle()
    {
        var probe = New<ItemCombatProbe>();
        var item = Item("shared-effect", null, probe);
        Need(inventory.TryAcquire(item, null, out var a) && inventory.TryAcquire(item, null, out _), "Acquire two shared-effect sources.");
        var b = inventory.Items[inventory.Items.Count - 1];
        var state = probe.Created[0];
        Need(probe.Created.Count == 1 && state.Activations == 1 && state.ContributionChanges == 1 && state.Owned == 2,
            "Unique runtime must activate once and receive two contributions without cloning.");
        probe.Pulse(); Need(state.Pulses == 1, "Unique passive subscription must run once.");
        Ready(); Runtime.PrimaryStarted(Vector2.right); Runtime.Tick(.04f);
        Need(state.Attacks == 1 && state.LastContributions == 2, "Attack context must report two contributions while invoking the effect once.");
        Need(inventory.RemoveSource(a.SourceId), "Remove one shared source during a swing.");
        Need(state.Deactivations == 0 && state.Owned == 1 && Runtime.IsAttacking, "Two-to-one unique contribution must retain subscription, state and current swing.");
        probe.Pulse(); Need(state.Pulses == 2, "Remaining source must keep one passive subscription.");
        Runtime.Tick(1);
        Ready(); Runtime.PrimaryStarted(Vector2.right); Runtime.Tick(.04f);
        Need(state.Attacks == 2 && state.LastContributions == 1, "Next attack must snapshot the remaining contribution count.");
        Need(inventory.RemoveSource(b.SourceId) && state.Deactivations == 1, "Final removal must deactivate once.");
        probe.Pulse(); Need(state.Pulses == 2, "Final removal must release external subscriptions.");
        Need(inventory.TryAcquire(item, null, out var again) && probe.Created.Count == 1 && state.Activations == 2 && state.Attacks == 2,
            "Reacquisition must reactivate the same counter state.");
        probe.Pulse(); Need(state.Pulses == 3, "Reactivation must not duplicate subscriptions.");
        inventory.enabled = false;
        probe.Pulse();
        Need(state.Deactivations == 2 && state.Pulses == 3, "Inventory disable must release the active passive subscription.");
        inventory.enabled = true;
        probe.Pulse();
        Need(probe.Created.Count == 1 && state.Activations == 3 && state.Pulses == 4 && state.Attacks == 2,
            "Inventory re-enable must restore one subscription and preserve effect counters.");
        Ready(); Runtime.PrimaryStarted(Vector2.right); Runtime.Tick(.04f);
        Need(state.Attacks == 3 && state.LastContributions == 1,
            "Reacquisition and re-enable must invoke the retained effect once on the next attack.");
        Need(inventory.RemoveSource(again.SourceId) && state.Deactivations == 3, "Final removal after re-enable must deactivate exactly once.");
        // Factory failure happens before commit and cannot replace the live runtime or its subscription.
        var bad = New<ItemCombatProbe>(); bad.ThrowOnCreate = true;
        var previous = Runtime;
        Need(!inventory.AddItem(Item("invalid-runtime", null, bad)) && ReferenceEquals(previous, Runtime), "Failed effect preparation must preserve the existing weapon.");
    }
    static IEnumerator Projectile()
    {
        var probe = New<ItemCombatProbe>(); probe.Scale = 2;
        var limited = Object.Instantiate(Asset<WeaponAttackDefinition>("Assets/Data/Attack_Sword_Default..asset"));
        fixtures.Add(limited);
        Set(limited, "recipe", new AttackRecipe { maxChildAttacks = 2, maxChainDepth = 2 });
        combat.EquipWeapon(limited);
        bool firstChild = false, extraChild = false;
        var child = new AttackRecipe { shape = New<BeamShapeDefinition>(), lifetime = 2 };
        probe.HitAction = context =>
        {
            firstChild = context.SpawnChild(child, Vector2.up);
            extraChild = context.SpawnChild(child, Vector2.down);
        };
        var wave = New<ProjectileOnAttackEffectDefinition>();
        Set(wave, "projectilePrefab", Asset<GameObject>("Assets/Prefabs/Projectile_SwordWave.prefab").GetComponent<AttackProjectile>());
        Set(wave, "rangeMultiplier", 3f); Set(wave, "damageMultiplier", 1f); Set(wave, "baseSpeed", 8f);
        var item = Item("shared-wave", null, probe);
        Set(item, "attackEffects", new AttackEffectDefinition[] { wave });
        Need(inventory.TryAcquire(item, null, out var source), "Acquire common-hit legacy wave.");
        var target = Target(6, 15);
        var state = probe.Created[0];
        Ready(); Runtime.PrimaryStarted(Vector2.right); Runtime.Tick(.6f);
        Need(!Runtime.IsAttacking && Object.FindObjectsByType<AttackProjectile>(FindObjectsSortMode.None).Length == 1,
            "Wave must survive after the parent sword has completed.");
        yield return Wait(1);
        Need(state.Hits == 1 && state.Kills == 1 && state.Applied == 15 && state.LastHitId != state.RootId && state.LastRoot == state.RootId,
            "Legacy wave must apply ModifyDamage, Hit and Kill once with the shared root and a distinct attack ID.");
        Need(state.LastDepth == 1 && state.LastContributions == 1 && target.CurrentHealth == 0,
            "Wave must retain child depth, contribution snapshot and actual damage.");
        Need(firstChild && !extraChild && ((ComposedWeaponAttackRuntime)Runtime).ActiveBodyCount == 1,
            "Legacy wave and its queued hit proc must share the two-child root budget.");
        // Cancel a second wave before impact, then prove no fallback damage occurs.
        target = Target(6, 100);
        Ready(); Runtime.PrimaryStarted(Vector2.right); Runtime.Tick(.04f);
        float before = target.CurrentHealth;
        float recovery = Runtime.NextAttackTime;
        Need(inventory.RemoveSource(source.SourceId), "Remove the wave source during flight.");
        Need(Runtime.NextAttackTime >= recovery, "Source removal must preserve recovery.");
        Need(!Runtime.RequestAttack(Vector2.right), "A replacement weapon must not bypass the previous attack recovery.");
        yield return Wait(1);
        Need(target.CurrentHealth == before && state.Hits == 1, "Canceled wave must never fall back to raw damage or dispatch a stale hit.");
        Need(Runtime.RequestAttack(Vector2.right), "Ordinary attacks must work after the preserved recovery.");
        Runtime.CancelAttack(); spawner.ClearEnemies();
    }
    static void CallbackRemoval()
    {
        var probe = New<ItemCombatProbe>();
        var beam = Asset<AttackRecipeModifier>("Assets/Data/CombatExamples/Item_ChargedBeam.asset");
        Need(inventory.TryAcquire(Item("callback-kept", null, probe), null, out var kept), "Acquire retained callback source.");
        Need(inventory.TryAcquire(Item("callback-conversion", new[] { beam }, probe), null, out var removed), "Acquire removable conversion sharing the effect.");
        var state = probe.Created[0];
        bool removedInHit = false;
        probe.HitAction = _ => { if (!removedInHit) removedInHit = inventory.RemoveSource(removed.SourceId); };
        var target = Target(2.5f, 100);
        Ready(); Runtime.PrimaryStarted(Vector2.right); Runtime.Tick(.5f); Runtime.PrimaryReleased(Vector2.right);
        var old = Runtime;
        old.Tick(.02f);
        Need(removedInHit && old.IsDisposed && Runtime is ComposedWeaponAttackRuntime && combat.ItemEffectStacks[probe] == 1,
            "Hit callback removal must cancel the old runner and retain the remaining shared effect.");
        Need(state.Deactivations == 0 && state.LastContributions == 2, "Callback removal must not deactivate the shared runtime or mutate the event snapshot.");
        float before = target.CurrentHealth; old.Tick(1);
        Need(target.CurrentHealth == before, "Disposed attack must not apply another hit.");
        probe.HitAction = null;
        Ready(); Runtime.PrimaryStarted(Vector2.right); Runtime.Tick(.2f);
        Need(state.LastContributions == 1 && target.CurrentHealth < before, "Restored sword must use the remaining shared effect on the next hit.");
        Need(inventory.RemoveSource(kept.SourceId), "Callback fixture must release its last source.");
        spawner.ClearEnemies();
    }
    static void ProcLimits()
    {
        var probe = New<ItemCombatProbe>();
        var recipe = new AttackRecipe { shape = New<BeamShapeDefinition>(), effects = new List<CombatEffectDefinition> { probe }, maxChainDepth = 2, maxChildAttacks = 3 };
        probe.EmitAction = evt => { evt.SpawnChild(recipe, Vector2.right); evt.SpawnChild(recipe, Vector2.left); };
        using var store = new CombatEffectStateStore();
        using var execution = new AttackExecutionRuntime(run.Player.transform, 1 << 30, store);
        var context = execution.CreateAttack(recipe, new AttackSnapshot(Vector2.right, 10, 3, 1));
        execution.Emit(context, run.Player.transform.position);
        Need(execution.ActiveBodyCount == 4, "Recursive emit procs must remain bounded by the one shared child budget.");
        execution.Cancel();
        Need(execution.ActiveBodyCount == 0 && execution.PendingCount == 0, "Cancellation must clear every proc descendant.");
    }
    static EnemyActor Target(float distance, float health)
    {
        spawner.ClearEnemies();
        var target = spawner.SpawnSpecific(targetDefinition, (Vector2)run.Player.transform.position + Vector2.right * distance);
        Set(target, "currentHealth", health);
        Physics2D.SyncTransforms(); return target;
    }
    static void Ready()
    {
        Runtime.CancelAttack();
        Set(Runtime, "nextAttackTime", 0f); Set(combat, "nextAttackTime", 0f);
        Set(combat, "currentAttackEffects", ((List<AttackEffectDefinition>)Field(combat, "equippedEffects")).ToArray());
    }
    static WeaponAttackRuntime Runtime => (WeaponAttackRuntime)Field(combat, "weaponRuntime");
    static void Clear()
    {
        spawner.ClearEnemies();
        foreach (var source in new List<ItemAcquisition>(inventory.Items)) Need(inventory.RemoveSource(source.SourceId), "Clear fixture source.");
        combat.EquipWeapon(Asset<WeaponAttackDefinition>("Assets/Data/Attack_Sword_Default..asset"));
    }
    static IEnumerator Wait(float seconds) { float until = Time.time + seconds; while (Time.time < until) yield return null; }
    static ItemDefinition Item(string id, AttackRecipeModifier[] attacks, CombatEffectDefinition effect)
    {
        var item = New<ItemDefinition>(); JsonUtility.FromJsonOverwrite("{\"id\":\"" + id + "\",\"displayName\":\"" + id + "\"}", item);
        Set(item, "attackModifiers", attacks ?? Array.Empty<AttackRecipeModifier>());
        Set(item, "combatEffects", effect == null ? Array.Empty<CombatEffectDefinition>() : new[] { effect }); return item;
    }
    static T New<T>() where T : ScriptableObject { var value = ScriptableObject.CreateInstance<T>(); fixtures.Add(value); return value; }
    static T Asset<T>(string path) where T : Object { var value = AssetDatabase.LoadAssetAtPath<T>(path); Need(value != null, "Missing saved asset " + path); return value; }
    static FieldInfo Find(object value, string name)
    { for (var type = value.GetType(); type != null; type = type.BaseType) { var field = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public); if (field != null) return field; } throw new MissingFieldException(name); }
    static object Field(object value, string name) => Find(value, name).GetValue(value);
    static void Set(object value, string name, object field) => Find(value, name).SetValue(value, field);
    static void Near(float actual, float expected, string message) => Need(Mathf.Abs(actual - expected) < .001f, message + $" ({actual}/{expected})");
    static void Need(bool condition, string message) { assertions++; if (!condition) throw new InvalidOperationException(message); }
    static void Finish(int code)
    {
        EditorApplication.update -= Tick; Application.logMessageReceived -= OnLog;
        spawner?.ClearEnemies();
        foreach (var fixture in fixtures) if (fixture != null) Object.DestroyImmediate(fixture);
        Debug.Log($"[ItemCombat] {assertions} assertions; exit {code}: retained sword composition, shared lifecycle/counts, wave Hit/Kill, callback removal, recovery and bounded procs.");
        BatchCheckGuard.Finish(Key, code);
    }
}

public sealed class ItemCombatProbe : CombatEffectDefinition
{
    public readonly List<Runtime> Created = new();
    public bool ThrowOnCreate;
    public float Scale = 1;
    public Action<CombatEvent> HitAction, EmitAction;
    event Action pulse;
    public void Pulse() => pulse?.Invoke();
    public override CombatEffectRuntime CreateRuntime()
    { if (ThrowOnCreate) throw new InvalidOperationException("Effect preparation failure fixture."); var value = new Runtime(this); Created.Add(value); return value; }
    public sealed class Runtime : CombatEffectRuntime
    {
        readonly ItemCombatProbe definition;
        bool subscribed;
        public int Activations, Deactivations, ContributionChanges, Owned, Pulses, Attacks, Emits, Hits, Kills, Expires, LastContributions, LastDepth;
        public float Applied;
        public long RootId, LastRoot, LastHitId;
        public Runtime(ItemCombatProbe definition) { this.definition = definition; }
        public override void OnActivated(CombatEffectOwner context) { Activations++; Owned = context.Contributions; if (!subscribed) { subscribed = true; definition.pulse += OnPulse; } }
        public override void OnContributionsChanged(CombatEffectOwner context) { ContributionChanges++; Owned = context.Contributions; }
        public override void OnDeactivated() { if (!subscribed) return; Deactivations++; subscribed = false; definition.pulse -= OnPulse; }
        void OnPulse() => Pulses++;
        public override void OnAttack(CombatEvent context) { Attacks++; RootId = context.RootAttackId; LastContributions = context.Contributions(definition); }
        public override void OnEmit(CombatEvent context) { Emits++; definition.EmitAction?.Invoke(context); }
        public override float ModifyDamage(CombatEvent context, float damage) => damage * definition.Scale;
        public override void OnHit(CombatEvent context)
        { Hits++; Applied = context.Result.AppliedDamage; LastContributions = context.Contributions(definition); LastRoot = context.RootAttackId; LastHitId = context.AttackId; LastDepth = context.ChainDepth; definition.HitAction?.Invoke(context); }
        public override void OnKill(CombatEvent context) => Kills++;
        public override void OnExpire(CombatEvent context) => Expires++;
        public override void Dispose() => OnDeactivated();
    }
}
