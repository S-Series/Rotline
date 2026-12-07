using UnityEngine;

public readonly struct AttackEffectContext
{
    public readonly AttackSnapshot Attack;
    public readonly Transform Owner;
    public readonly LayerMask EnemyLayers;

    public readonly float ProjectileSpeedMultiplier;
    public readonly System.Action<AttackProjectile> RegisterProjectile;
    public readonly System.Func<AttackSnapshot, AttackExecutionRuntime.ExternalAttack> CreateProjectileAttack;

    public AttackEffectContext(
        AttackSnapshot attack,
        Transform owner,
        LayerMask enemyLayers,
        float projectileSpeedMultiplier,
        System.Action<AttackProjectile> registerProjectile = null,
        System.Func<AttackSnapshot, AttackExecutionRuntime.ExternalAttack> createProjectileAttack = null)
    {
        Attack = attack;
        Owner = owner;
        EnemyLayers = enemyLayers;

        ProjectileSpeedMultiplier =
            projectileSpeedMultiplier;
        RegisterProjectile = registerProjectile;
        CreateProjectileAttack = createProjectileAttack;
    }
}


public abstract class AttackEffectDefinition : ScriptableObject
{
    public abstract void OnAttack(
        in AttackEffectContext context
    );
}
