using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public sealed class RunReward
{
    public string title;
    [TextArea] public string description;
    public ItemDefinition item;
    public AttackRecipeModifier attack;
    public bool requiresModularAttack;
}

[CreateAssetMenu(menuName = "Game/Run/Survival Run")]
public sealed class SurvivalRunDefinition : ScriptableObject
{
    [Min(10f)] public float durationSeconds = 600f;
    [Min(1f)] public float stageSeconds = 60f;
    [Min(1)] public int maximumEnemies = 160;
    [Min(1)] public int treasureEveryKills = 25;
    [Min(0f)] public float experiencePerKill = 1f;
    [Range(0f, 1f)] public float healingDropChance = 0.05f;
    [Min(0f)] public float healAmount = 10f;
    public ItemDefinition[] levelRewards = Array.Empty<ItemDefinition>();
    public RunReward[] treasures = Array.Empty<RunReward>();
    public ItemCatalog itemCatalog;
    public bool HasCatalogItems => itemCatalog != null && itemCatalog.Entries.Count > 0;

    public void ValidateItemCatalog()
    {
        if (itemCatalog == null) return;
        itemCatalog.Validate();
        if (!HasCatalogItems) return;
        var ids = new Dictionary<string, ItemDefinition>(StringComparer.Ordinal);
        void Register(ItemDefinition item)
        {
            if (item == null) return;
            if (string.IsNullOrWhiteSpace(item.Id)) throw new ArgumentException("Reward items need an ID.");
            if (ids.TryGetValue(item.Id, out var other) && other != item)
                throw new ArgumentException("Reward/catalog ID refers to different item assets: " + item.Id);
            ids[item.Id] = item;
        }
        foreach (var item in levelRewards) Register(item);
        foreach (var reward in treasures) if (reward != null) Register(reward.item);
        foreach (var entry in itemCatalog.Entries) Register(entry.item);
    }

    public IEnumerable<RunReward> EnumerateTreasureRewards()
    {
        ValidateItemCatalog();
        // Preserve legacy entries, references, order and any intentional legacy weighting.
        foreach (var reward in treasures) yield return reward;
        if (!HasCatalogItems) yield break;
        var seen = new HashSet<ItemDefinition>();
        foreach (var reward in treasures)
            if (reward != null && reward.item != null && reward.attack == null) seen.Add(reward.item);
        foreach (var entry in itemCatalog.Entries)
            if ((entry.rewardPools & ItemRewardPool.Treasure) != 0 && seen.Add(entry.item)) yield return entry.Reward();
    }

    public IEnumerable<RunReward> EnumerateLevelRewards()
    {
        ValidateItemCatalog();
        foreach (var item in levelRewards)
            if (item != null) yield return new RunReward { title = item.DisplayName, description = item.Description, item = item };
        if (!HasCatalogItems) yield break;
        var seen = new HashSet<ItemDefinition>(levelRewards);
        foreach (var entry in itemCatalog.Entries)
            if ((entry.rewardPools & ItemRewardPool.LevelUp) != 0 && seen.Add(entry.item)) yield return entry.Reward();
    }
}
