using System;
using System.Threading;
using UnityEngine;

public enum PlayerDamageKind { General, EnemyContact, EnemyProjectile, Environment, ItemSelfDamage }
[Flags] public enum PlayerDamageTags { None = 0, Explosion = 1, Laser = 2, FallingProjectile = 4, GroundFire = 8 }

// Immutable request: retain it at projectile launch. IDs remain valid when a pooled source is reused.
public readonly struct PlayerDamageContext
{
    private static long nextRequest;
    private readonly UnityEngine.Object source;
    private readonly EnemyActor enemy;
    public long RequestId { get; }
    public string ExplosionId { get; }
    public string SourceId { get; }
    public int SourceInstanceId { get; }
    public uint SourceSpawnVersion { get; }
    public float Amount { get; }
    public PlayerDamageKind Kind { get; }
    public PlayerDamageTags Tags { get; }
    public UnityEngine.Object Source => source == null || (enemy != null &&
        (enemy.SpawnVersion != SourceSpawnVersion || enemy.Definition == null)) ? null : source;
    public PlayerDamageContext(float amount, PlayerDamageKind kind = PlayerDamageKind.General,
        UnityEngine.Object source = null, string sourceId = null,
        PlayerDamageTags tags = PlayerDamageTags.None, string explosionId = null)
    {
        RequestId = Interlocked.Increment(ref nextRequest);
        Amount = amount; Kind = kind; Tags = tags; SourceId = sourceId; ExplosionId = explosionId;
        this.source = source; enemy = source as EnemyActor;
        SourceInstanceId = source == null ? 0 : source.GetInstanceID();
        SourceSpawnVersion = enemy == null ? 0 : enemy.SpawnVersion;
    }
}

// FirstHitBlock sees the final positive amount after baseline reduction and all DamageLimit hooks.
public enum PlayerDefenseStage { ImmunityOrConversion, ChanceBlock, DamageLimit, FirstHitBlock, ProtectionHealth }
public readonly struct PlayerDamageAttempt
{
    public PlayerDamageContext Context { get; }
    public float HealthBefore { get; }
    public float Maximum { get; }
    public float Damage { get; }
    public PlayerDamageAttempt(PlayerDamageContext context, float health, float maximum, float damage)
    { Context = context; HealthBefore = health; Maximum = maximum; Damage = damage; }
}
public readonly struct PlayerDefenseDecision
{
    public bool Blocked { get; }
    public float Damage { get; }
    public float InvulnerabilitySeconds { get; }
    public float AbsorbedDamage { get; }
    private PlayerDefenseDecision(bool blocked, float damage, float immunity, float absorbed = 0)
    { Blocked = blocked; Damage = damage; InvulnerabilitySeconds = immunity; AbsorbedDamage = absorbed; }
    public static PlayerDefenseDecision Allow(float damage) => new(false, damage, 0);
    public static PlayerDefenseDecision Block(float invulnerabilitySeconds = 0) => new(true, 0, invulnerabilitySeconds);
    // Only ProtectionHealth may absorb damage. It reports actual loss of an externally owned pool.
    public static PlayerDefenseDecision Absorb(float remainingDamage, float absorbedDamage) => new(false, remainingDamage, 0, absorbedDamage);
}
public enum PlayerLethalCause { Damage, MaximumHealthChange }
public readonly struct PlayerLethalAttempt
{
    public PlayerLethalCause Cause { get; }
    public PlayerDamageAttempt Damage { get; }
    public PlayerLethalAttempt(PlayerLethalCause cause, PlayerDamageAttempt damage) { Cause = cause; Damage = damage; }
}
public readonly struct PlayerLethalDecision
{
    public float Health { get; }
    public float InvulnerabilitySeconds { get; }
    private PlayerLethalDecision(float health, float immunity) { Health = health; InvulnerabilitySeconds = immunity; }
    public static PlayerLethalDecision Continue => default;
    public static PlayerLethalDecision Revive(float health, float invulnerabilitySeconds = 0) => new(health, invulnerabilitySeconds);
}
public enum PlayerDamageStatus { Applied, Blocked, Mitigated, NotReady, Dead, Paused, Invulnerable, Invalid, Reentrant, Duplicate }
public readonly struct PlayerDamageResult
{
    public PlayerDamageContext Context { get; }
    public PlayerDamageStatus Status { get; }
    public float HealthBefore { get; }
    public float HealthAfterDamage { get; }
    public float HealthAfter { get; }
    public float HealthDamage => Mathf.Max(0, HealthBefore - HealthAfterDamage);
    public float AbsorbedDamage { get; }
    public float Damage => HealthDamage + AbsorbedDamage;
    public bool WasLethal { get; }
    public bool Revived { get; }
    public bool Died => Status == PlayerDamageStatus.Applied && WasLethal && !Revived;
    public string DefenseSourceId { get; }
    public string RevivalSourceId { get; }
    public PlayerDamageResult(PlayerDamageContext context, PlayerDamageStatus status, float before, float afterDamage,
        float after, bool lethal = false, bool revived = false, string defenseSourceId = null, string revivalSourceId = null,
        float absorbedDamage = 0)
    {
        Context = context; Status = status; HealthBefore = before; HealthAfterDamage = afterDamage; HealthAfter = after;
        WasLethal = lethal; Revived = revived; DefenseSourceId = defenseSourceId; RevivalSourceId = revivalSourceId;
        AbsorbedDamage = absorbedDamage;
    }
}
public enum PlayerHealthChangeKind { Initialization, Damage, Healing, MaximumHealth, Revival }
public readonly struct PlayerHealthChange
{
    public PlayerHealthChangeKind Kind { get; }
    public float Before { get; }
    public float After { get; }
    public float Maximum { get; }
    public PlayerHealthChange(PlayerHealthChangeKind kind, float before, float after, float maximum)
    { Kind = kind; Before = before; After = after; Maximum = maximum; }
}
public readonly struct PlayerRevival
{
    public PlayerLethalAttempt Attempt { get; }
    public string SourceId { get; }
    public float Health { get; }
    public PlayerRevival(PlayerLethalAttempt attempt, string sourceId, float health)
    { Attempt = attempt; SourceId = sourceId; Health = health; }
}
public readonly struct PlayerHealthHookFault
{
    public string SourceId { get; }
    public Exception Exception { get; }
    public PlayerHealthHookFault(string sourceId, Exception exception) { SourceId = sourceId; Exception = exception; }
}
