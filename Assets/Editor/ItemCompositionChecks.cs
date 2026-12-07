using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// In-memory fixtures in an isolated batch Editor. No authored assets or scenes are saved.
[InitializeOnLoad]
public static class ItemCompositionChecks
{
    private const string Key = "Rotline.ItemCompositionChecks";
    private static double next;
    private static int phase, assertions;
    private static bool errors;
    private static int cleanupExternalA;
    private static float originalSpeed;
    private static readonly List<Object> fixtures = new();
    static ItemCompositionChecks()
    {
        if (!SessionState.GetBool(Key, false)) return;
        BatchCheckGuard.RestoreProfile();
        next = EditorApplication.timeSinceStartup + 3;
        Application.logMessageReceived += OnLog;
        EditorApplication.update += Tick;
    }
    public static void RunBatch()
    {
        BatchCheckGuard.Run(Key, 80, () =>
        {
            BatchCheckGuard.Gameplay();
            var player = Object.FindFirstObjectByType<PlayerCharacter>();
            Set(player.GetComponent<PlayerItemInventory>(), "startingItems", new List<ItemDefinition> { Asset<ItemDefinition>("Items/Item_AttackPower2") });
            Set(player.GetComponent<PlayerCombatController>(), "startingAttackItems", new List<AttackRecipeModifier> { Asset<AttackRecipeModifier>("CombatExamples/Item_Multishot") });
            EditorApplication.isPlaying = true;
        });
    }
    private static void Tick()
    {
        if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup < next) return;
        try
        {
            var run = Object.FindFirstObjectByType<SurvivalRunController>();
            var inventory = run.Player.GetComponent<PlayerItemInventory>();
            var combat = run.Player.GetComponent<PlayerCombatController>();
            if (phase == 0)
            {
                Need(inventory.ItemCount == 2 && inventory.Count(Asset<ItemDefinition>("Items/Item_AttackPower2")) == 1 &&
                    combat.CountAttackItem(Asset<AttackRecipeModifier>("CombatExamples/Item_Multishot")) == 1,
                    "Saved legacy starting lists must enter the unified inventory after Awake.");
                AlphaSession.Begin(0, false, 6789);
                SceneManager.LoadScene("Gameplay");
                phase++; next = EditorApplication.timeSinceStartup + 2;
                return;
            }
            if (phase == 1)
            {
                RunCases(run, inventory, combat);
                foreach (var source in new List<ItemAcquisition>(inventory.Items)) Need(inventory.RemoveSource(source.SourceId), "Fixture sources must be removable.");
                originalSpeed = run.Player.Stats.MoveSpeed;
                Need(inventory.AddItem(Item("destroy-cleanup", new[] { Mod(StatKey.MoveSpeed, -3e38f) })), "Destroyed-owner cleanup fixture must acquire.");
                cleanupExternalA = run.Player.Stats.AddModifier(StatKey.MoveSpeed, ModifierType.BaseFlat, 2e38f);
                int externalB = run.Player.Stats.AddModifier(StatKey.MoveSpeed, ModifierType.BaseFlat, 2e38f);
                Object.DestroyImmediate(inventory);
                Need(((System.Collections.ICollection)Field(run.Player.Stats, "retainedCleanup")).Count == 1,
                    "PlayerStats must retain failed cleanup when only the inventory component is destroyed.");
                Need(run.Player.Stats.RemoveModifier(StatKey.MoveSpeed, externalB), "External compensation fixture must normalize.");
                phase++; next = EditorApplication.timeSinceStartup + 3;
                return;
            }
            if (phase == 2)
            {
                Need(((System.Collections.ICollection)Field(run.Player.Stats, "retainedCleanup")).Count == 0,
                    "Destroyed-owner cleanup must retry automatically without an inventory component.");
                Need(run.Player.Stats.RemoveModifier(StatKey.MoveSpeed, cleanupExternalA), "Unrelated handles must survive retained cleanup.");
                Near(run.Player.Stats.MoveSpeed, originalSpeed, "Retained cleanup must remove the orphaned modifier.");
                AlphaSession.Profile.Data.power = 2;
                Need(AlphaSession.Profile.Save(), "Isolated meta progress must save.");
                run.Restart();
                phase++; next = EditorApplication.timeSinceStartup + 2;
                return;
            }
            Need(run.IsRunning && inventory.ItemCount == 2 && inventory.Count(Asset<ItemDefinition>("Items/Item_AttackPower2")) == 1 &&
                combat.CountAttackItem(Asset<AttackRecipeModifier>("CombatExamples/Item_Multishot")) == 1,
                "Restart must clear earned sources and recreate only the two injected starting sources.");
            Near(run.Player.Stats.AttackPower, run.Player.Definition.BaseStats.AttackPower + 4, "Restart must apply saved permanent power and the injected stat item once each.");
            var lethal = Item("terminal-health", new[] { Mod(StatKey.MaxHealth, -10000) });
            var terminalChoices = (List<RunReward>)Field(run, "choices"); terminalChoices.Clear();
            terminalChoices.Add(new RunReward { title = "terminal item", item = lethal });
            typeof(SurvivalRunController).GetMethod("SetState", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(run, new object[] { SurvivalRunState.ChoosingReward });
            Need(run.ChooseReward(0) && run.State == SurvivalRunState.Lost, "A committed lethal item must not resume a terminal run through reward advancement.");
            Need(!errors, "No runtime errors may be ignored by the item integration checks.");
            Debug.Log($"[ItemCompositionChecks] {assertions} assertions passed: mixed ownership, stacks, rollback, cleanup retry, notifications, legacy paths and restart.");
            Exit(0);
        }
        catch (Exception exception) { Debug.LogException(exception); Exit(1); }
    }
    private static void RunCases(SurvivalRunController run, PlayerItemInventory inventory, PlayerCombatController combat)
    {
        Need(inventory.ItemCount == 2, "The Editor's temporary Play scene reload retains the injected starting-list fixture.");
        foreach (var source in new List<ItemAcquisition>(inventory.Items)) Need(inventory.RemoveSource(source.SourceId), "Starting sources must support removal through the common API.");
        run.TogglePause();
        combat.EquipWeapon(Asset<WeaponAttackDefinition>("CombatExamples/Weapon_Projectile"));
        var stats = run.Player.Stats;
        float range = stats.AttackRange;
        int permanent = stats.AddModifier(StatKey.AttackPower, ModifierType.BaseFlat, 4);
        using var ability = new ModifierScope(stats);
        ability.AddModifier(StatKey.DamageReduction, ModifierType.BaseFlat, 0.05f);
        float power = stats.AttackPower, defense = stats.DamageReduction, xp = stats.ExperienceGainRate;
        var multi = Asset<AttackRecipeModifier>("CombatExamples/Item_Multishot");
        var effect = New<ItemCompositionProbeEffect>();
        var item = Item("mixed", new[] { Mod(StatKey.AttackPower, 3), Mod(StatKey.DamageReduction, 0.1f),
            Mod(StatKey.ExperienceGainRate, 50, ModifierType.BasePercent) }, multi, effect);
        int changes = 0;
        Action observer = () => changes++;
        inventory.Changed += observer;
        Need(inventory.TryAcquire(item, null, out var first), "First mixed acquisition must succeed.");
        Need(inventory.TryAcquire(item, null, out var second), "Second mixed acquisition must succeed.");
        Need(first.SourceId != second.SourceId && first.DefinitionKey == second.DefinitionKey && changes == 2, "Instance IDs and definition aggregation keys must differ in purpose.");
        Near(stats.AttackPower, power + 6, "Both stat contributions must apply.");
        Near(stats.DamageReduction, defense + 0.2f, "Defense must compose with an unrelated ability scope.");
        Near(stats.ExperienceGainRate, xp * 2, "Experience modifiers must retain BasePercent summation.");
        Need(combat.CountAttackItem(multi) == 2 && combat.ItemEffectStacks[effect] == 2, "Attack and effect contribution counts must reach the controller.");
        Fire(combat);
        Need(effect.Created == 1 && effect.Last.Attacks == 1, "Shared effect state must execute once, without stack amplification.");
        Runtime(combat).NextAttackTime = Time.time + 9;
        float cooldown = Runtime(combat).NextAttackTime;
        Need(inventory.RemoveSource(first.SourceId), "One source must remove its whole mixed acquisition.");
        Near(stats.AttackPower, power + 3, "Removing one copy must retain the other copy.");
        Need(combat.CountAttackItem(multi) == 1 && combat.ItemEffectStacks[effect] == 1 && Runtime(combat).NextAttackTime >= cooldown,
            "Source removal must preserve the remaining effect and attack cooldown.");
        Fire(combat);
        Need(effect.Created == 1 && effect.Last.Attacks == 2, "Remaining source must retain one shared runtime and its counter.");
        Need(inventory.RemoveSource(second.SourceId), "The final mixed source must be removable.");
        Near(stats.AttackPower, power, "Item removal must preserve permanent power.");
        Near(stats.DamageReduction, defense, "Item removal must preserve ability defense.");
        Near(stats.AttackRange, range, "Runtime replacement must preserve exactly one weapon range contribution.");
        Need(!combat.ItemEffectStacks.ContainsKey(effect), "Final source removal must remove the active effect contribution.");

        var statsOnly = Item("stats-only", new[] { Mod(StatKey.AttackPower, 2) });
        var attacking = Runtime(combat); Fire(combat);
        Need(inventory.TryAcquire(statsOnly, null, out var statSource) && ReferenceEquals(attacking, Runtime(combat)) && attacking.IsAttacking,
            "Stat-only acquisition must preserve the active attack snapshot/runtime.");
        Need(inventory.RemoveSource(statSource.SourceId) && ReferenceEquals(attacking, Runtime(combat)), "Stat-only removal must not rebuild combat.");
        attacking.CancelAttack();

        var legacy = New<ProjectileOnAttackEffectDefinition>();
        var legacyItem = Item("legacy-effect-item", new[] { Mod(StatKey.AttackPower, 2) });
        Set(legacyItem, "attackEffects", new AttackEffectDefinition[] { legacy });
        Need(inventory.AddItem(legacyItem) && ((AttackEffectDefinition[])Field(combat, "effectSnapshot")).Length == 1,
            "Composite items must also own legacy attack-effect contributions.");
        Need(combat.UnequipEffect(legacy) && inventory.Count(legacyItem) == 0,
            "Legacy effect removal must remove its whole acquisition, including stats.");
        Near(stats.AttackPower, power, "Legacy effect removal must not leave its companion stat modifier.");
        Need(combat.EquipEffect(legacy) && !combat.EquipEffect(legacy) && combat.UnequipEffect(legacy),
            "Standalone legacy effect APIs must retain their unique and removable behavior.");

        float health = run.Health.Current, maximum = run.Health.Maximum;
        int healthEvents = 0;
        Action<StatKey> statObserver = key => { if (key == StatKey.MaxHealth) healthEvents++; };
        stats.StatChanged += statObserver;
        var invalid = Item("invalid", new[] { Mod(StatKey.MaxHealth, -20), Mod((StatKey)9999, 1) });
        int beforeFailure = changes;
        Need(!inventory.AddItem(invalid) && inventory.ItemCount == 0 && changes == beforeFailure, "Invalid composite stats must fail without an acquisition event.");
        Near(run.Health.Current, health, "Rejected item must not consume health.");
        Near(run.Health.Maximum, maximum, "Rejected item must not change maximum health.");
        Need(healthEvents == 0, "Rejected preparation must not publish transient stat notifications.");
        var balanced = Item("balanced", new[] { Mod(StatKey.MaxHealth, -200), Mod(StatKey.MaxHealth, 200) });
        Need(inventory.AddItem(balanced) && inventory.RemoveItem(balanced), "Balanced multi-modifier item must add/remove normally.");
        Near(run.Health.Current, health, "Intermediate maximum-health values must not clamp or kill the player.");
        stats.StatChanged -= statObserver;

        var brokenModifier = New<AttackRecipeModifier>(); Set(brokenModifier, "id", "broken-trigger");
        Set(brokenModifier, "triggerModule", New<ItemCompositionBrokenTrigger>());
        var broken = Item("broken-runtime", new[] { Mod(StatKey.AttackPower, 8) }, brokenModifier);
        var retained = Runtime(combat);
        Need(!inventory.AddItem(broken) && ReferenceEquals(retained, Runtime(combat)) && !retained.IsDisposed,
            "Candidate construction failure must retain the old runtime and source list.");
        Near(stats.AttackPower, power, "Runtime construction failure must roll back stat contributions.");
        Near(stats.AttackRange, range, "Failed candidate must not leak a weapon range scope.");

        var compensation = Item("compensation", new[] { Mod(StatKey.MoveSpeed, -3e38f), Mod(StatKey.AttackSpeed, 0.25f) });
        Need(inventory.TryAcquire(compensation, null, out var retrySource), "Cleanup retry fixture must acquire normally.");
        int a = stats.AddModifier(StatKey.MoveSpeed, ModifierType.BaseFlat, 2e38f);
        int b = stats.AddModifier(StatKey.MoveSpeed, ModifierType.BaseFlat, 2e38f);
        float speed = stats.MoveSpeed, attackSpeed = stats.AttackSpeed;
        Need(!inventory.RemoveSource(retrySource.SourceId) && inventory.Count(compensation) == 1 && retrySource.IsActive,
            "Invalid final removal must keep source ownership available for retry.");
        Need(stats.MoveSpeed == speed && stats.AttackSpeed == attackSpeed, "Failed scope removal must restore every contribution.");
        inventory.enabled = false;
        Need(inventory.CleanupPending && retrySource.IsActive, "Failed disable cleanup must retain its active source.");
        Need(stats.RemoveModifier(StatKey.MoveSpeed, b) && inventory.RetryPendingCleanup() && !retrySource.IsActive && !inventory.CleanupPending,
            "Cleanup must be retryable after an external source normalizes the result.");
        inventory.enabled = true;
        Need(retrySource.IsActive && inventory.RemoveSource(retrySource.SourceId), "Re-enable must restore and remove the same acquisition exactly once.");
        Need(stats.RemoveModifier(StatKey.MoveSpeed, a), "Unrelated source handles must survive rollback.");

        var rewardItem = Item("reward-mixed", new[] { Mod(StatKey.AttackPower, 2) });
        var choices = (List<RunReward>)Field(run, "choices"); choices.Clear();
        choices.Add(new RunReward { title = "mixed reward", item = rewardItem, attack = multi });
        typeof(SurvivalRunController).GetMethod("SetState", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(run, new object[] { SurvivalRunState.ChoosingReward });
        int rewardChanges = changes;
        Need(run.ChooseReward(0) && inventory.Count(rewardItem) == 1 && combat.CountAttackItem(multi) == 1 && changes == rewardChanges + 1,
            "Real reward selection must grant both fields as one acquisition and one committed notification.");
        Need(AlphaSession.Profile.Data.discoveries.Contains(rewardItem.Id) && AlphaSession.Profile.Data.discoveries.Contains(multi.Id),
            "Both compatibility reward definitions must enter discovery persistence.");
        run.TogglePause(); run.OpenSystemMenu();
        var alpha = run.GetComponent<AlphaRunController>();
        Set(alpha, "systemPage", "shop"); Set(alpha, "<Coins>k__BackingField", 12);
        Need(alpha.Buy(1) && inventory.Count(run.Definition.levelRewards[2]) == 1 && !alpha.Buy(1),
            "The actual shop must grant through the unified API and retain its once-per-visit rule.");
        inventory.Changed -= observer;
        Need(stats.RemoveModifier(StatKey.AttackPower, permanent), "Permanent source handle must remain independently removable.");
    }
    private static void Fire(PlayerCombatController combat)
    {
        var runtime = Runtime(combat); runtime.CancelAttack();
        // NextAttackTime's public setter deliberately cannot shorten recovery. Only this fixture
        // resets the clock after separately asserting that loadout commits preserve it.
        typeof(WeaponAttackRuntime).GetField("nextAttackTime", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(runtime, Time.time);
        Need(runtime.RequestAttack(Vector2.right), "Fixture attack must activate.");
    }
    private static WeaponAttackRuntime Runtime(PlayerCombatController combat) => (WeaponAttackRuntime)Field(combat, "weaponRuntime");
    private static ItemStatModifier Mod(StatKey stat, float amount, ModifierType type = ModifierType.BaseFlat) => new() { stat = stat, type = type, amount = amount };
    private static ItemDefinition Item(string id, ItemStatModifier[] modifiers, AttackRecipeModifier attack = null, CombatEffectDefinition effect = null)
    { var item = New<ItemDefinition>(); Set(item, "id", id); Set(item, "displayName", id); Set(item, "modifiers", modifiers); if (attack != null) Set(item, "attackModifiers", new[] { attack }); if (effect != null) Set(item, "combatEffects", new[] { effect }); return item; }
    private static T New<T>() where T : ScriptableObject { var asset = ScriptableObject.CreateInstance<T>(); fixtures.Add(asset); return asset; }
    private static T Asset<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>("Assets/Data/" + path + ".asset");
    private static object Field(object owner, string name) => owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(owner);
    private static void Set(object owner, string name, object value) => owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(owner, value);
    private static void Near(float actual, float expected, string message) => Need(Mathf.Abs(actual - expected) < 0.0001f, message + $" ({actual} vs {expected})");
    private static void Need(bool value, string message) { assertions++; if (!value) throw new InvalidOperationException(message); }
    private static void OnLog(string message, string stack, LogType type) { if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) errors = true; }
    private static void Exit(int code)
    {
        EditorApplication.update -= Tick; Application.logMessageReceived -= OnLog;
        foreach (var fixture in fixtures) if (fixture != null) Object.DestroyImmediate(fixture);
        fixtures.Clear();
        BatchCheckGuard.Finish(Key, code);
    }
}

public sealed class ItemCompositionProbeEffect : CombatEffectDefinition
{
    public int Created;
    public Counter Last;
    public override CombatEffectRuntime CreateRuntime() { Created++; return Last = new Counter(); }
    public sealed class Counter : CombatEffectRuntime
    { public int Attacks; public override void OnAttack(CombatEvent context) { Attacks++; } }
}
public sealed class ItemCompositionBrokenTrigger : AttackTriggerDefinition
{
    public override AttackTriggerRuntime CreateRuntime(AttackRecipe recipe, Func<AttackActivation, bool> fire, Action stop) => null;
}
