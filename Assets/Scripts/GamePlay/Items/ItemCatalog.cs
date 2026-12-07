using System;
using System.Collections.Generic;
using UnityEngine;

[Flags]
public enum ItemRewardPool { LevelUp = 1, Treasure = 2 }

[Serializable]
public sealed class ItemCatalogEntry
{
    public ItemDefinition item;
    public ItemRewardPool rewardPools = ItemRewardPool.Treasure;
    public bool requiresModularAttack;
    public string originalEnglishName;
    public string sourceUrl;
    [TextArea] public string originalEffect;
    [TextArea] public string adaptation;
    public string verificationFamily;

    internal RunReward Reward() => new()
    {
        title = item.DisplayName, description = item.Description, item = item,
        requiresModularAttack = requiresModularAttack
    };
}

// Optional authored content and provenance. No run state, random draws or installation behavior.
[CreateAssetMenu(menuName = "Game/Items/Item Catalog")]
public sealed class ItemCatalog : ScriptableObject
{
    [SerializeField] private ItemCatalogEntry[] entries = Array.Empty<ItemCatalogEntry>();
    public IReadOnlyList<ItemCatalogEntry> Entries => Array.AsReadOnly(entries ?? Array.Empty<ItemCatalogEntry>());
    public void Validate()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in Entries)
        {
            if (entry == null || entry.item == null) throw new ArgumentException("Catalog entry needs an item reference.");
            if (string.IsNullOrWhiteSpace(entry.item.Id) || !ids.Add(entry.item.Id))
                throw new ArgumentException("Catalog item IDs must be non-empty and unique: " + entry.item.Id);
            if (entry.rewardPools == 0 || (entry.rewardPools & ~(ItemRewardPool.LevelUp | ItemRewardPool.Treasure)) != 0)
                throw new ArgumentException("Catalog entry needs a supported reward pool: " + entry.item.Id);
            if (string.IsNullOrWhiteSpace(entry.originalEnglishName) || string.IsNullOrWhiteSpace(entry.originalEffect) ||
                string.IsNullOrWhiteSpace(entry.adaptation) || string.IsNullOrWhiteSpace(entry.verificationFamily) ||
                !Uri.TryCreate(entry.sourceUrl, UriKind.Absolute, out var uri) || (uri.Scheme != "https" && uri.Scheme != "http"))
                throw new ArgumentException("Catalog provenance, adaptation and verification family are required: " + entry.item.Id);
            if (entry.item.CopyModifiers().Length + entry.item.CopyAttackModifiers().Length +
                entry.item.CopyCombatEffects().Length + entry.item.CopyAttackEffects().Length + entry.item.CopyAcquisitionGrants().Length == 0)
                throw new ArgumentException("Catalog item has no authored contributions: " + entry.item.Id);
            foreach (var attack in entry.item.CopyAttackModifiers()) if (attack == null)
                throw new ArgumentException("Catalog item has a missing attack modifier: " + entry.item.Id);
            foreach (var effect in entry.item.CopyCombatEffects()) if (effect == null)
                throw new ArgumentException("Catalog item has a missing combat effect: " + entry.item.Id);
            foreach (var effect in entry.item.CopyAttackEffects()) if (effect == null)
                throw new ArgumentException("Catalog item has a missing legacy effect: " + entry.item.Id);
            var grantKinds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var grant in entry.item.CopyAcquisitionGrants())
                if (grant == null || string.IsNullOrWhiteSpace(grant.GrantKind) || !grantKinds.Add(grant.GrantKind))
                    throw new ArgumentException("Catalog grant kinds must be non-empty and unique: " + entry.item.Id);
        }
    }
}
