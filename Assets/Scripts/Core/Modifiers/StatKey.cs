public enum StatKey
{
    // Survival
    MaxHealth,

    // Movement
    MoveSpeed,
    Acceleration,
    Deceleration,

    // Combat
    AttackPower,
    AttackSpeed,

    // Purification
    PurificationPower,
    PurificationRange,

    // Values are saved in item assets. 8 (experience gain) and 19 (pickup range) are retired.

    // Additional Survival
    HealthRegen = 9,
    DamageReduction,

    // Resource
    MaxResource,
    ResourceRegen,

    // Additional Combat
    AttackRange,
    ProjectileSpeedMultiplier,
    KnockbackPower,
    CriticalChance,
    CriticalDamage,

    // Additional Purification
    PurificationEfficiency,

    // Special
    Luck = 20
}