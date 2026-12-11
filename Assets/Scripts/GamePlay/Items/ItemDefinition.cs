using System;
using UnityEngine;

public enum ItemRarity { Common, Rare, Legendary }

[Serializable]
public struct ItemStatModifier
{
    public StatKey stat;
    public ModifierType type;
    public float amount;
}

[CreateAssetMenu(fileName = "Item", menuName = "Game/Items/Stat Item")]
public sealed class ItemDefinition : ScriptableObject
{
    [SerializeField] private string id;
    [SerializeField] private string displayName;
    [SerializeField, TextArea] private string description;
    [SerializeField] private ItemRarity rarity;
    // Power tier, 0 weakest. Shops roll stock and set prices by it; tier names live in UI only.
    [SerializeField, Range(0, MaximumQuality)] private int quality;
    [SerializeField] private Sprite icon;
    [SerializeField] private ItemStatModifier[] modifiers = Array.Empty<ItemStatModifier>();
    [SerializeField, Min(0)] private int maximumStacks; // Zero keeps legacy stat items unlimited.
    [SerializeField] private AttackRecipeModifier[] attackModifiers = Array.Empty<AttackRecipeModifier>();
    [SerializeField] private CombatEffectDefinition[] combatEffects = Array.Empty<CombatEffectDefinition>();
    [SerializeField] private AttackEffectDefinition[] attackEffects = Array.Empty<AttackEffectDefinition>();
    [SerializeField] private ItemAcquisitionGrantDefinition[] acquisitionGrants = Array.Empty<ItemAcquisitionGrantDefinition>();
    internal ItemAcquisitionGrantDefinition[] CopyAcquisitionGrants() => (ItemAcquisitionGrantDefinition[])(acquisitionGrants ?? Array.Empty<ItemAcquisitionGrantDefinition>()).Clone();

    public string Id => id;
    public string DisplayName => displayName;
    public string Description => description;
    public const int MaximumQuality = 5;
    public ItemRarity Rarity => rarity;
    public int Quality => Mathf.Clamp(quality, 0, MaximumQuality);
    public Sprite Icon => icon;
    public int MaximumStacks => Mathf.Max(0, maximumStacks);
    internal ItemStatModifier[] CopyModifiers() => (ItemStatModifier[])(modifiers ?? Array.Empty<ItemStatModifier>()).Clone();
    internal AttackRecipeModifier[] CopyAttackModifiers() => (AttackRecipeModifier[])(attackModifiers ?? Array.Empty<AttackRecipeModifier>()).Clone();
    internal CombatEffectDefinition[] CopyCombatEffects() => (CombatEffectDefinition[])(combatEffects ?? Array.Empty<CombatEffectDefinition>()).Clone();
    internal AttackEffectDefinition[] CopyAttackEffects() => (AttackEffectDefinition[])(attackEffects ?? Array.Empty<AttackEffectDefinition>()).Clone();

    // A separate scope per acquisition: no acquired state is stored on the asset.
    public ModifierScope Apply(PlayerStats stats)
    {
        using var change = stats.BeginChange();
        var scope = new ModifierScope(stats);
        foreach (var modifier in CopyModifiers()) scope.AddModifier(modifier.stat, modifier.type, modifier.amount);
        change.Commit();
        return scope;
    }
}
