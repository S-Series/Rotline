using System;
using System.Collections.Generic;

// One owned acquisition. Capture contributions so removal never re-reads edited asset arrays.
public sealed class ItemAcquisition
{
    public string SourceId { get; } = Guid.NewGuid().ToString("N");
    public ItemDefinition Definition { get; }
    public AttackRecipeModifier LegacyAttack { get; }
    public AttackEffectDefinition LegacyEffect { get; }
    public string DefinitionKey { get; }
    public string DisplayName { get; }
    public string Description { get; }
    public bool IsActive { get; internal set; }
    public IReadOnlyList<AttackRecipeModifier> AttackModifiers { get; }
    public IReadOnlyList<CombatEffectDefinition> CombatEffects { get; }
    public IReadOnlyList<AttackEffectDefinition> AttackEffects { get; }
    public IReadOnlyList<ItemAcquisitionGrantDefinition> AcquisitionGrants { get; }
    internal readonly ItemStatModifier[] Modifiers;
    internal ModifierScope Scope;

    internal ItemAcquisition(ItemDefinition definition, AttackRecipeModifier attack, AttackEffectDefinition effect = null)
    {
        Definition = definition; LegacyAttack = attack; LegacyEffect = effect;
        // Legacy effect assets have no serialized ID; their session identity stays distinct from pickup IDs.
        DefinitionKey = definition != null ? "item:" + definition.Id : attack != null ? "attack:" + attack.Id : "effect-session:" + effect.GetInstanceID();
        DisplayName = definition != null ? definition.DisplayName : attack != null ? attack.name : effect.name;
        Description = definition != null ? definition.Description : "";
        Modifiers = definition != null ? definition.CopyModifiers() : Array.Empty<ItemStatModifier>();
        AcquisitionGrants = Array.AsReadOnly(definition != null ? definition.CopyAcquisitionGrants() : Array.Empty<ItemAcquisitionGrantDefinition>());
        var attacks = new List<AttackRecipeModifier>(definition != null ? definition.CopyAttackModifiers() : Array.Empty<AttackRecipeModifier>());
        if (attack != null) attacks.Add(attack);
        AttackModifiers = attacks.AsReadOnly();
        CombatEffects = Array.AsReadOnly(definition != null ? definition.CopyCombatEffects() : Array.Empty<CombatEffectDefinition>());
        var effects = new List<AttackEffectDefinition>(definition != null ? definition.CopyAttackEffects() : Array.Empty<AttackEffectDefinition>());
        if (effect != null) effects.Add(effect);
        AttackEffects = effects.AsReadOnly();
    }
}
