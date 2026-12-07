using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

// Temporary in-memory catalogs only. Never authors content, installs systems or saves scenes.
[InitializeOnLoad]
public static class ItemCatalogChecks
{
    private const string Key = "Rotline.ItemCatalogChecks";
    private static readonly List<Object> fixtures = new();
    private static int phase, checks;
    private static double next;
    private static bool errors;
    private static SurvivalRunController run;
    private static PlayerItemInventory inventory;
    private static PlayerCombatController combat;
    private static SurvivalRunDefinition saved, fixture;
    static ItemCatalogChecks()
    {
        if (!SessionState.GetBool(Key, false)) return;
        BatchCheckGuard.RestoreProfile(); next = EditorApplication.timeSinceStartup + 3;
        Application.logMessageReceived += OnLog; EditorApplication.update += Tick;
    }
    public static void RunBatch() => BatchCheckGuard.Run(Key, 60, () =>
    { BatchCheckGuard.Gameplay(); BatchCheckGuard.Menu(); EditorApplication.isPlaying = true; });
    private static void Tick()
    {
        if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup < next) return;
        try
        {
            if (phase++ == 0)
            { AlphaSession.Begin(0, false, 1028); SceneManager.LoadScene("Gameplay"); next = EditorApplication.timeSinceStartup + 2; return; }
            run = Object.FindFirstObjectByType<SurvivalRunController>();
            inventory = run.Player.GetComponent<PlayerItemInventory>(); combat = run.Player.GetComponent<PlayerCombatController>();
            var spawner = Object.FindFirstObjectByType<SpawnDirector>(); spawner.SuspendSpawning = true; spawner.ClearEnemies();
            run.Health.GrantInvulnerability(60);
            saved = run.Definition; fixture = Object.Instantiate(saved); fixtures.Add(fixture); Set(run, "definition", fixture);
            var state = Random.state;
            try { LegacyCompatibility(); CatalogSelection(); ValidationAndDuplicates(); }
            finally { Random.state = state; }
            Need(!errors, "Catalog checks must not weaken the runtime error guard.");
            Debug.Log($"[ItemCatalogChecks] {checks} assertions passed: null/empty RNG parity, legacy nine, candidate deduplication, selection, caps and validation.");
            Exit(0);
        }
        catch (Exception exception) { Debug.LogException(exception); Exit(1); }
    }
    private static void LegacyCompatibility()
    {
        Need(saved.levelRewards.Length == 5 && saved.treasures.Length == 4, "Existing five stat and four attack rewards must remain authored.");
        Need(saved.levelRewards[2].Id == "attack-power-2" && saved.levelRewards[1].Id == "attack-speed-20", "Fixed shop indices must remain unchanged.");
        var empty = Catalog();
        foreach (var catalog in new ItemCatalog[] { null, empty })
        {
            fixture.itemCatalog = catalog;
            Need(fixture.EnumerateLevelRewards().Select(reward => reward.item).SequenceEqual(saved.levelRewards), "Null/empty catalog must retain legacy level order.");
            Need(fixture.EnumerateTreasureRewards().SequenceEqual(fixture.treasures), "Null/empty catalog must retain its legacy treasure references and order.");
            foreach (bool treasure in new[] { false, true }) for (int seed = 501; seed < 505; seed++)
            {
                Random.InitState(seed);
                var expected = LegacyDraw(treasure).Select(RewardKey).ToArray();
                float expectedNext = Random.value;
                Random.InitState(seed); run.QueueReward(treasure);
                Need(run.Choices.Select(RewardKey).SequenceEqual(expected) && Random.value == expectedNext,
                    "Existing candidate weighting, order and random draw consumption must remain identical.");
                Select(0); Clear();
            }
        }
    }
    // Frozen legacy algorithm as a compatibility oracle, separate from catalog enumeration.
    private static List<RunReward> LegacyDraw(bool treasure)
    {
        var candidates = new List<RunReward>();
        if (treasure) foreach (var reward in saved.treasures)
            if (reward != null && (!reward.requiresModularAttack || combat.HasModularAttack) && inventory.CanAcquire(reward.item, reward.attack) &&
                (reward.item != null || reward.attack != null)) candidates.Add(reward);
        if (candidates.Count < 3)
        {
            var stats = new List<RunReward>();
            foreach (var item in saved.levelRewards) if (item != null && inventory.CanAcquire(item))
                stats.Add(new RunReward { title = item.DisplayName, description = item.Description, item = item });
            while (stats.Count > 0 && candidates.Count < 3)
            { int index = Random.Range(0, stats.Count); candidates.Add(stats[index]); stats.RemoveAt(index); }
        }
        var choices = new List<RunReward>();
        while (choices.Count < 3 && candidates.Count > 0)
        { int index = Random.Range(0, candidates.Count); choices.Add(candidates[index]); candidates.RemoveAt(index); }
        return choices;
    }
    private static void CatalogSelection()
    {
        var item = Item("catalog-fixture", 1);
        Set(item, "maximumStacks", 1);
        fixture.itemCatalog = Catalog(Entry(item, ItemRewardPool.LevelUp | ItemRewardPool.Treasure));
        fixture.treasures = Array.Empty<RunReward>();
        Random.InitState(718); run.QueueReward(true);
        Need(run.Choices.Count(reward => reward.item == item) == 1, "Both-pool item must not gain a duplicate fallback ticket.");
        var beforePower = run.Player.Stats.AttackPower;
        int index = run.Choices.ToList().FindIndex(reward => reward.item == item);
        var source = Select(index);
        Need(source.Definition == item && source.LegacyAttack == null && inventory.Count(item) == 1, "Catalog selection must grant exactly one common acquisition.");
        Need(run.Player.Stats.AttackPower == beforePower + 1, "The selected catalog item's actual stat effect must be consumed.");
        run.QueueReward(true);
        Need(run.Choices.All(reward => reward.item != item), "Stack limit must filter catalog and fallback candidates.");
        var fallback = Select(0); Need(inventory.RemoveSource(fallback.SourceId), "Fallback source must remove normally.");
        Need(inventory.RemoveSource(source.SourceId) && run.Player.Stats.AttackPower == beforePower, "Catalog removal must restore its actual contribution.");
        run.QueueReward(true); source = Select(run.Choices.ToList().FindIndex(reward => reward.item == item));
        Need(source.Definition == item && inventory.RemoveSource(source.SourceId), "Removed catalog item must become selectable and removable again.");
        fixture.levelRewards = Array.Empty<ItemDefinition>();
        fixture.itemCatalog = Catalog(Entry(item, ItemRewardPool.LevelUp));
        run.QueueReward(false);
        Need(run.Choices.Count == 1 && run.Choices[0].item == item, "Level-up catalog must use the same actual reward path.");
        source = Select(0); Need(inventory.RemoveSource(source.SourceId), "Level catalog acquisition must remove normally.");
        var gated = Entry(item, ItemRewardPool.Treasure); gated.requiresModularAttack = true;
        fixture.levelRewards = saved.levelRewards; fixture.itemCatalog = Catalog(gated);
        Need(!combat.HasModularAttack, "Gate fixture needs the original no-shape sword.");
        run.QueueReward(true);
        Need(run.Choices.All(reward => reward.item != item), "Explicit shape gate must remain enforced for catalog entries.");
        Select(0); Clear();
    }
    private static void ValidationAndDuplicates()
    {
        var item = saved.levelRewards[0];
        fixture.levelRewards = saved.levelRewards;
        var plain = new RunReward { title = "existing plain", item = item };
        var mixed = new RunReward { title = "existing mixed", item = item, attack = saved.treasures[2].attack };
        fixture.treasures = new[] { plain, mixed };
        fixture.itemCatalog = Catalog(Entry(item, ItemRewardPool.LevelUp | ItemRewardPool.Treasure));
        Need(fixture.EnumerateTreasureRewards().Count() == 2 && fixture.EnumerateLevelRewards().Count() == 5,
            "Catalog reference already in a legacy pool must not add weight or alter legacy entries.");
        fixture.treasures = new[] { mixed };
        var rewards = fixture.EnumerateTreasureRewards().ToArray();
        Need(rewards.Length == 2 && rewards.Count(reward => reward.attack == null) == 1,
            "Plain and mixed item-plus-attack rewards are distinct acquisition units.");
        run.QueueReward(true);
        var source = Select(run.Choices.ToList().FindIndex(reward => reward.attack == mixed.attack));
        Need(source.Definition == item && source.LegacyAttack == mixed.attack && inventory.ItemCount == 1,
            "Mixed compatibility reward must remain exactly one acquisition after catalog integration.");
        Clear();
        var other = Item("catalog-other", 1);
        Reject(() => Catalog(Entry(other), Entry(other)).Validate(), "Duplicate catalog entry IDs must be rejected even for the same reference.");
        var alias = Item(other.Id, 2);
        Reject(() => Catalog(Entry(other), Entry(alias)).Validate(), "Different catalog assets must not share IDs.");
        var collision = Item(item.Id, 1);
        fixture.itemCatalog = Catalog(Entry(collision));
        Reject(fixture.ValidateItemCatalog, "Catalog IDs must not alias different legacy item assets.");
        var missing = Entry(other); missing.item = null;
        Reject(() => Catalog(missing).Validate(), "Missing item references must be rejected.");
        var noEffect = Item("catalog-empty-effect", 0); Set(noEffect, "modifiers", Array.Empty<ItemStatModifier>());
        Reject(() => Catalog(Entry(noEffect)).Validate(), "Names without contributions must not qualify as content.");
        var badMetadata = Entry(other); badMetadata.sourceUrl = "file:///local";
        Reject(() => Catalog(badMetadata).Validate(), "Source provenance must be an absolute web URL.");
        fixture.itemCatalog = null;
    }
    private static ItemAcquisition Select(int index)
    {
        int changes = 0; Action onChange = () => changes++;
        var previous = new HashSet<string>(inventory.Items.Select(item => item.SourceId));
        inventory.Changed += onChange;
        try { Need(index >= 0 && run.ChooseReward(index), "Actual reward choice must succeed."); }
        finally { inventory.Changed -= onChange; }
        var added = inventory.Items.Where(item => !previous.Contains(item.SourceId)).ToArray();
        Need(added.Length == 1 && changes == 1 && run.IsRunning, "Selection must commit one source and one inventory notification.");
        return added[0];
    }
    private static string RewardKey(RunReward reward) => (reward.item != null ? reward.item.Id : "") + "|" + (reward.attack != null ? reward.attack.Id : "");
    private static void Clear() { foreach (var source in inventory.Items.ToArray()) Need(inventory.RemoveSource(source.SourceId), "Remove fixture acquisition."); }
    private static ItemCatalogEntry Entry(ItemDefinition item, ItemRewardPool pool = ItemRewardPool.Treasure) => new()
    { item = item, rewardPools = pool, originalEnglishName = "Fixture", sourceUrl = "https://example.org/fixture", originalEffect = "Test contribution", adaptation = "Test attack power", verificationFamily = "stat" };
    private static ItemCatalog Catalog(params ItemCatalogEntry[] entries) { var value = New<ItemCatalog>(); Set(value, "entries", entries); return value; }
    private static ItemDefinition Item(string id, float amount)
    { var value = New<ItemDefinition>(); Set(value, "id", id); Set(value, "displayName", id); Set(value, "modifiers", new[] { new ItemStatModifier { stat = StatKey.AttackPower, type = ModifierType.BaseFlat, amount = amount } }); return value; }
    private static T New<T>() where T : ScriptableObject { var value = ScriptableObject.CreateInstance<T>(); fixtures.Add(value); return value; }
    private static void Set(object value, string field, object data) => value.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(value, data);
    private static void Reject(Action action, string message) { bool rejected = false; try { action(); } catch (ArgumentException) { rejected = true; } Need(rejected, message); }
    private static void Need(bool value, string message) { checks++; if (!value) throw new InvalidOperationException(message); }
    private static void OnLog(string message, string trace, LogType type) { if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) errors = true; }
    private static void Exit(int code)
    {
        EditorApplication.update -= Tick; Application.logMessageReceived -= OnLog;
        if (run != null && saved != null) Set(run, "definition", saved);
        foreach (var value in fixtures) if (value != null) Object.DestroyImmediate(value);
        fixtures.Clear(); BatchCheckGuard.Finish(Key, code);
    }
}
