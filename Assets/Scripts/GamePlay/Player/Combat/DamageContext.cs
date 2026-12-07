using UnityEngine;
public enum DamageCriticalPolicy { Live, Never, Resolved }

public readonly struct DamageContext
{
    public readonly Transform Source;
    public readonly float Amount;
    public readonly Vector2 Direction;
    public readonly bool IsCritical;
    public readonly int ChainDepth;
    public readonly long AttackId;
    public readonly long RootAttackId;
    public readonly DamageCriticalPolicy CriticalPolicy;
    public readonly float KnockbackMultiplier;

    public DamageContext(Transform source, float amount, Vector2 direction,
        bool isCritical = false, int chainDepth = 0, long attackId = 0, long rootAttackId = 0,
        DamageCriticalPolicy criticalPolicy = DamageCriticalPolicy.Live,float knockbackMultiplier=1f)
    {
        Source = source;
        Amount = amount;
        Direction = direction;
        IsCritical = isCritical;
        ChainDepth = chainDepth;
        AttackId = attackId;
        RootAttackId = rootAttackId;
        CriticalPolicy = criticalPolicy;
        KnockbackMultiplier=knockbackMultiplier;
    }
}

public readonly struct DamageResult
{
    public readonly float AppliedDamage;
    public readonly bool Killed;
    public readonly float ResolvedDamage;
    public readonly float HealthBefore;
    public readonly bool WasCritical;
    public DamageResult(float appliedDamage, bool killed)
    {
        AppliedDamage = appliedDamage;
        Killed = killed;
        ResolvedDamage = appliedDamage; HealthBefore = appliedDamage; WasCritical = false;
    }
    public DamageResult(float appliedDamage, bool killed, float resolvedDamage, float healthBefore, bool wasCritical)
    { AppliedDamage = appliedDamage; Killed = killed; ResolvedDamage = resolvedDamage; HealthBefore = healthBefore; WasCritical = wasCritical; }
}
