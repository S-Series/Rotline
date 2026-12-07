using System;
using UnityEngine;

public enum IsaacBatch1Kind
{
    DoubleShot, MutantSpider, SpoonBender, DeathsTouch, Coal,
    Proptosis, Polyphemus, SacredHeart, MagicMushroom, CricketsHead
}

// Typed consumers, not catalog metadata. Resolve collects all sources before applying the canonical stages.
[CreateAssetMenu(menuName = "Game/Items/Isaac/Batch 1 Attack Contribution")]
public sealed class IsaacItemAttackModifier : AttackRecipeModifier
{
    [SerializeField] private IsaacBatch1Kind kind;
    [SerializeField] private ProjectileShapeDefinition waveShape;
    [SerializeField] private ScytheShapeDefinition scytheShape;
    [SerializeField] private LinearTrajectoryDefinition linearTrajectory;
    [SerializeField] private HomingTrajectoryDefinition homingTrajectory;
    [SerializeField] private GameObject wavePrefab;
    public IsaacBatch1Kind Kind => kind;
    public override void Apply(AttackRecipe recipe, int stacks)
    {
        if (!Enum.IsDefined(typeof(IsaacBatch1Kind), kind)) throw new ArgumentException("Unknown Isaac contribution.");
        stacks = Mathf.Clamp(stacks, 0, MaximumStacks);
        if (stacks == 0) return;
        base.Apply(recipe, stacks);
        recipe.isaac ??= new IsaacAttackContributions();
        recipe.isaac.Add(kind, stacks);
        if (waveShape != null) recipe.isaac.WaveShape = waveShape;
        if (scytheShape != null) recipe.isaac.ScytheShape = scytheShape;
        if (linearTrajectory != null) recipe.isaac.Linear = linearTrajectory;
        if (homingTrajectory != null) recipe.isaac.Homing = homingTrajectory;
        if (wavePrefab != null) recipe.isaac.WavePrefab = wavePrefab;
    }
}

[Serializable]
public sealed class IsaacAttackContributions
{
    public int DoubleShot, MutantSpider, SpoonBender, DeathsTouch, Coal;
    public int Proptosis, Polyphemus, SacredHeart, MagicMushroom, CricketsHead;
    public ProjectileShapeDefinition WaveShape;
    public ScytheShapeDefinition ScytheShape;
    public LinearTrajectoryDefinition Linear;
    public HomingTrajectoryDefinition Homing;
    public GameObject WavePrefab;
    public IsaacAttackContributions Copy() => (IsaacAttackContributions)MemberwiseClone();
    public void Add(IsaacBatch1Kind kind, int count)
    {
        switch (kind)
        {
            case IsaacBatch1Kind.DoubleShot: DoubleShot += count; break;
            case IsaacBatch1Kind.MutantSpider: MutantSpider += count; break;
            case IsaacBatch1Kind.SpoonBender: SpoonBender += count; break;
            case IsaacBatch1Kind.DeathsTouch: DeathsTouch += count; break;
            case IsaacBatch1Kind.Coal: Coal += count; break;
            case IsaacBatch1Kind.Proptosis: Proptosis += count; break;
            case IsaacBatch1Kind.Polyphemus: Polyphemus += count; break;
            case IsaacBatch1Kind.SacredHeart: SacredHeart += count; break;
            case IsaacBatch1Kind.MagicMushroom: MagicMushroom += count; break;
            case IsaacBatch1Kind.CricketsHead: CricketsHead += count; break;
        }
    }
    public void Resolve(AttackRecipe recipe)
    {
        recipe.flatDamageBonus += (DeathsTouch > 0 ? 1.5f : 0f) + (Proptosis > 0 ? .5f : 0f) +
            (Polyphemus > 0 ? 4f : 0f) + (MagicMushroom > 0 ? .3f : 0f) + (CricketsHead > 0 ? .5f : 0f);
        // Shared group once; independent multipliers multiply; Sacred Heart's +1 is AFTER multiplication.
        if (MagicMushroom > 0 || CricketsHead > 0) recipe.damageMultiplier *= 1.5f;
        if (DoubleShot > 0) recipe.damageMultiplier *= .8f;
        if (Polyphemus > 0) { recipe.damageMultiplier *= 2f; recipe.attackSpeedMultiplier *= .42f; recipe.radius *= 2f; }
        if (SacredHeart > 0)
        {
            recipe.damageMultiplier *= 2.3f;
            recipe.postDamageBonus += 1f;
            recipe.attackSpeedMultiplier *= .8f;
            recipe.projectileSpeedMultiplier *= .75f;
        }
        recipe.projectileCount = Mathf.Clamp(recipe.projectileCount + DoubleShot + 3 * MutantSpider, 1, 32);
        if (MutantSpider > 0)
        {
            recipe.attackSpeedMultiplier *= Mathf.Pow(.42f, MutantSpider);
            recipe.spreadDegrees = Mathf.Max(recipe.spreadDegrees, 45f);
        }
        if (DeathsTouch > 0) { recipe.attackSpeedMultiplier *= .9f; recipe.radius *= 2f; }
        if (Proptosis > 0) { recipe.radius *= 2f; recipe.ageDamageSeconds = .8f; recipe.initialAgeDamageMultiplier = 3f; }
        if (Coal > 0) recipe.distanceDamagePerUnit = .5f;
        bool homing = SpoonBender > 0 || SacredHeart > 0;
        bool needsWave = homing || DeathsTouch > 0 || Polyphemus > 0;
        if (recipe.shape is ProjectileShapeDefinition || recipe.shape is ScytheShapeDefinition)
        {
            if (homing) recipe.trajectory = Homing != null ? Homing : throw new ArgumentException("Homing asset required.");
            if (DeathsTouch > 0)
            {
                recipe.shape = ScytheShape != null ? ScytheShape : throw new ArgumentException("Scythe shape required.");
                recipe.unlimitedTargets = true;
            }
            recipe.overkillCarry = Polyphemus > 0 && !recipe.unlimitedTargets && recipe.pierceCount == 0;
        }
        else if (needsWave)
        {
            var shape = DeathsTouch > 0 ? (AttackShapeDefinition)ScytheShape : WaveShape;
            var trajectory = homing ? (AttackTrajectoryDefinition)Homing : Linear;
            if (shape == null || trajectory == null || WavePrefab == null)
                throw new ArgumentException("An authored wave shape, trajectory and prefab are required.");
            // Keep the authored sword/primary shape. A single sibling fan preserves the projectile-only core.
            recipe.bodyLayers.Add(new AttackBodyLayer {
                shape = shape, trajectory = trajectory, visualPrefab = WavePrefab,
                radius = recipe.radius, speed = 8f, maximumLifetime = 6f,
                unlimitedTargets = DeathsTouch > 0, overkillCarry = Polyphemus > 0 && DeathsTouch == 0
            });
        }
    }
}

