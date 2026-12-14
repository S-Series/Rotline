using System;
using UnityEngine;

[RequireComponent(typeof(EnemyMovementMotor))]
public sealed class EnemyActor : MonoBehaviour
{
    private EnemyDefinition definition;

    private EnemyMovementMotor movementMotor;
    private IEnemyMovementRuntime movementRuntime;

    private float currentHealth;
    private bool isDead;
    private PlayerHealth targetHealth;
    private float contactMultiplier = 1f;
    private bool stationaryTarget;
    public bool GrantsCombatKillEffects { get; private set; } = true;
    private Collider2D bodyCollider;
    private Collider2D targetCollider;
    private float knockbackUntil;
    private Vector2 knockbackVelocity;

    public EnemyDefinition Definition => definition;
    public float CurrentHealth => currentHealth;
    public float MaximumHealth { get; private set; }
    public bool IsDead => isDead;
    public float SpawnDamageMultiplier => contactMultiplier * (GroundBuffActive ? groundDamage : 1f);
    // Ground rules (corruption) can strengthen whoever stands on them. Cleared on every spawn.
    private Func<Vector2, bool> buffGround;
    private float groundMovement = 1f, groundDamage = 1f;
    public bool GroundBuffActive => buffGround != null && !isDead && buffGround(transform.position);
    internal void SetGroundBuff(Func<Vector2, bool> ground, float movement, float damage)
    {
        buffGround = ground;
        groundMovement = Mathf.Max(1f, movement);
        groundDamage = Mathf.Max(1f, damage);
    }
    // Opt-in wind-up before a melee hit (attack telegraphs). Cleared on every spawn; without it contact hurts at once.
    // The enemy stops, winds up, then hits whoever is still inside StrikeRadius, and rests before the next wind-up.
    private float windUpSeconds, strikeRestSeconds, strikePadding, windUpElapsed = -1f, strikeRest;
    public bool WindingUp => windUpElapsed >= 0f && !isDead;
    public float WindUpProgress => WindingUp ? Mathf.Clamp01(windUpElapsed / windUpSeconds) : 0f;
    public float StrikeRadius { get; private set; }
    public float LastStrikeTime { get; private set; } = float.NegativeInfinity;
    public Vector2 LastStrikePosition { get; private set; }
    internal void SetMeleeWindUp(float windUp, float rest, float padding)
    {
        if (definition != null && definition.Explodes) return; // its fuse is the wind-up
        windUpSeconds = Mathf.Max(0f, windUp);
        strikeRestSeconds = Mathf.Max(0f, rest);
        strikePadding = Mathf.Max(0f, padding);
    }
    private void ClearWindUp()
    {
        windUpSeconds = strikeRest = 0f;
        windUpElapsed = -1f;
        LastStrikeTime = float.NegativeInfinity;
    }
    // Self-destruct (bomber): the wind-up is its fuse and the strike is a blast that kills it. Center, radius.
    public event Action<Vector2, float> Exploded;
    public bool SelfDestructed { get; private set; }
    // Set when the movement is a dash (charger). A dash showed its lane already, so it hits on touch at once.
    public IEnemyDash Dash { get; private set; }
    private bool Dashing => Dash != null && Dash.Dashing;
    public float SpawnMovementMultiplier { get; private set; } = 1f;
    // What the spawner scaled this enemy by; split children inherit it.
    internal float SpawnHealthMultiplier { get; private set; } = 1f;
    internal float SpawnContactMultiplier => contactMultiplier;
    public int ExpeditionSpawnPhase { get; private set; }
    private ExpeditionMovementLease expeditionMovement;

    private sealed class ExpeditionMovementLease : IDisposable
    {
        internal readonly EnemyActor Actor;
        internal readonly uint Version;
        internal readonly float Factor;
        internal readonly Func<bool> Eligible;
        internal ExpeditionMovementLease(EnemyActor actor, uint version, float factor, Func<bool> eligible)
        { Actor = actor; Version = version; Factor = factor; Eligible = eligible; }
        public void Dispose() { if (ReferenceEquals(Actor.expeditionMovement, this)) Actor.expeditionMovement = null; }
    }

    public float ExpeditionMovementModifier => (expeditionMovement != null && !IsDead && isActiveAndEnabled &&
        expeditionMovement.Version == SpawnVersion && expeditionMovement.Eligible() ? expeditionMovement.Factor : 1f) *
        (GroundBuffActive ? groundMovement : 1f);

    internal IDisposable RegisterExpeditionMovement(uint version, float factor, Func<bool> eligible)
    {
        if (expeditionMovement != null || version != SpawnVersion || IsDead || !isActiveAndEnabled ||
            definition == null || !float.IsFinite(factor) || factor < 1f || eligible == null) return null;
        return expeditionMovement = new ExpeditionMovementLease(this, version, factor, eligible);
    }

    internal bool HealFromExpedition(float amount, uint version)
    {
        if (version != SpawnVersion || IsDead || !isActiveAndEnabled || definition == null || !float.IsFinite(amount) ||
            amount <= 0 || currentHealth >= MaximumHealth) return false;
        currentHealth = Mathf.Min(MaximumHealth, currentHealth + amount);
        return true;
    }

    // 사망한 적과 사망 위치를 전달한다.
    public event Action<EnemyActor, Vector2> Died;
    public event Action<EnemyActor, DamageContext, DamageResult> Damaged;
    public uint SpawnVersion { get; private set; }


    private void Awake()
    {
        movementMotor =
            GetComponent<EnemyMovementMotor>();
    }


    public void Initialize(
        EnemyDefinition definition,
        Transform target,
        NavigationService navigation)
        => Initialize(definition, target, navigation, 1f, 1f, 1f, 0);

    internal void Initialize(EnemyDefinition definition, Transform target, NavigationService navigation,
        float health, float damage, float movement, int expeditionPhase)
    {
        this.definition = definition;
        Dash = null;
        expeditionMovement = null;
        buffGround = null;
        ClearWindUp();
        SelfDestructed = false;
        targetHealth = target != null ? target.GetComponent<PlayerHealth>() : null;
        bodyCollider = GetComponent<Collider2D>();
        targetCollider = target != null ? target.GetComponent<Collider2D>() : null;
        stationaryTarget = false;
        GrantsCombatKillEffects = true;
        contactMultiplier = damage;
        SpawnHealthMultiplier = health;
        SpawnMovementMultiplier = movement;
        ExpeditionSpawnPhase = expeditionPhase;
        knockbackUntil = 0f;
        if (movementMotor == null) movementMotor = GetComponent<EnemyMovementMotor>();

        if (definition == null)
        {
            Debug.LogError(
                $"{name}: EnemyDefinition이 없습니다.",
                this
            );
            return;
        }

        if (definition.Movement == null)
        {
            Debug.LogError(
                $"{name}: MovementDefinition이 없습니다.",
                this
            );
            return;
        }

        // 풀에서 재사용할 때마다 체력과 사망 상태 초기화.
        currentHealth = MaximumHealth = Mathf.Max(0.01f, definition.MaxHealth) * health;
        isDead = false;
        SpawnVersion++;
        if (definition.Explodes) windUpSeconds = definition.FuseSeconds;
        if (AlphaSession.Active)
        {
            GetComponent<AlphaEnemyPresentation>()?.Apply(definition);
            var offense = GetComponent<AlphaEnemyOffense>();
            if (offense != null) offense.Initialize(this, targetHealth);
        }

        EnemyMovementContext context =
            new EnemyMovementContext(
                transform,
                target,
                movementMotor,
                navigation,
                definition,
                bodyCollider,
                SpawnMovementMultiplier
            );

        movementRuntime =
            definition.Movement.CreateRuntime(context);
        Dash = movementRuntime as IEnemyDash;
    }

    public void InitializeStationaryTarget(float health, bool grantsCombatKillEffects = true)
    {
        // A scene-saved target may be reused after it died (pooled corruption cores); an enemy may not become one.
        if ((SpawnVersion != 0 && !(stationaryTarget && isDead)) || !float.IsFinite(health) || health <= 0)
            throw new InvalidOperationException("A stationary target can be initialized once, or again after it died, with finite positive health.");
        isDead = false;
        movementMotor = GetComponent<EnemyMovementMotor>();
        stationaryTarget = true;
        GrantsCombatKillEffects = grantsCombatKillEffects;
        currentHealth = MaximumHealth = health;
        SpawnVersion++;
    }


    private void Update()
    {
        if (isDead)
            return;

        movementRuntime?.Tick(Time.deltaTime);
    }


    private void FixedUpdate()
    {
        if (isDead)
            return;

        movementRuntime?.FixedTick(Time.fixedDeltaTime);
        if (Time.time < knockbackUntil) movementMotor.SetVelocity(knockbackVelocity);
        // Layer collision is disabled; melee attacks use the authored range.
        if (targetHealth != null && bodyCollider != null && targetCollider != null &&
            definition != null)
        {
            float distanceSquared = ((Vector2)targetHealth.transform.position -
                (Vector2)transform.position).sqrMagnitude;
            bool inMeleeRange = definition.rangedStyle == 0 && definition.MeleeAttackRange > 0f &&
                distanceSquared <= definition.MeleeAttackRange * definition.MeleeAttackRange;
            bool touching = inMeleeRange || (distanceSquared < 9f &&
                bodyCollider.Distance(targetCollider).distance <= 0.04f);
            if (Dashing) windUpElapsed = -1f;
            if (windUpSeconds > 0f && !Dashing) TickWindUp(touching, distanceSquared, Time.fixedDeltaTime);
            else if (touching)
                targetHealth.TakeDamage(new PlayerDamageContext(definition.ContactDamage * SpawnDamageMultiplier, PlayerDamageKind.EnemyContact, this));
        }
    }

    private void TickWindUp(bool touching, float distanceSquared, float delta)
    {
        if (windUpElapsed < 0f)
        {
            strikeRest -= delta;
            if (!touching || strikeRest > 0f) return;
            windUpElapsed = 0f;
            // The blast, the melee reach, or just past the body for enemies that hurt by touch.
            StrikeRadius = definition.Explodes ? definition.ExplosionRadius : Mathf.Max(definition.rangedStyle == 0 ? definition.MeleeAttackRange : 0f,
                bodyCollider.bounds.extents.x + targetCollider.bounds.extents.x + strikePadding);
        }
        // Stand still so the shown area is the one that gets hit; knockback still pushes.
        if (Time.time >= knockbackUntil) movementMotor.Stop();
        windUpElapsed += delta;
        if (windUpElapsed < windUpSeconds) return;
        windUpElapsed = -1f;
        strikeRest = strikeRestSeconds;
        LastStrikeTime = Time.time;
        LastStrikePosition = transform.position;
        bool explodes = definition.Explodes;
        if (explodes)
        {
            SelfDestructed = true;
            Exploded?.Invoke(LastStrikePosition, StrikeRadius);
        }
        if (distanceSquared <= StrikeRadius * StrikeRadius)
            targetHealth.TakeDamage(new PlayerDamageContext(definition.ContactDamage * SpawnDamageMultiplier, PlayerDamageKind.EnemyContact, this));
        // The hit may already have killed and pooled this enemy (damage dealt back by the target).
        if (explodes && !isDead && definition != null) Die();
    }

    public void ScaleDifficulty(float healthMultiplier, float damageMultiplier)
    {
        currentHealth *= Mathf.Max(1f, healthMultiplier);
        MaximumHealth *= Mathf.Max(1f, healthMultiplier);
        contactMultiplier = Mathf.Max(1f, damageMultiplier);
    }

    private void OnCollisionStay2D(Collision2D collision) => TryContact(collision.collider);
    private void OnCollisionEnter2D(Collision2D collision) => TryContact(collision.collider);
    private void OnTriggerStay2D(Collider2D collider) => TryContact(collider);
    private void TryContact(Collider2D collider)
    {
        if (isDead || definition == null || targetHealth == null || (windUpSeconds > 0f && !Dashing)) return;
        if (collider.GetComponentInParent<PlayerHealth>() == targetHealth)
            targetHealth.TakeDamage(new PlayerDamageContext(definition.ContactDamage * SpawnDamageMultiplier, PlayerDamageKind.EnemyContact, this));
    }


    public void TakeDamage(float damage)
    {
        TakeDamage(new DamageContext(null, damage, Vector2.zero));
    }

    public DamageResult TakeDamage(DamageContext context)
    {
        float damage = context.Amount;
        if (isDead || (definition == null && !stationaryTarget))
            return default;

        if (float.IsNaN(damage) ||
            float.IsInfinity(damage) ||
            damage <= 0f)
        {
            return default;
        }

        PlayerStats sourceStats = context.Source != null ? context.Source.GetComponent<PlayerStats>() : null;
        if (sourceStats != null && context.CriticalPolicy == DamageCriticalPolicy.Live && !context.IsCritical && UnityEngine.Random.value < sourceStats.CriticalChance)
        {
            damage *= sourceStats.CriticalDamage > 0f ? Mathf.Max(1f, sourceStats.CriticalDamage) : 1.5f;
            context = new DamageContext(context.Source, damage, context.Direction, true, context.ChainDepth, context.AttackId, context.RootAttackId, context.CriticalPolicy,context.KnockbackMultiplier);
        }
        if (!float.IsFinite(damage) || damage <= 0f) return default;
        float healthBefore = currentHealth;
        float applied = Mathf.Min(currentHealth, damage);
        currentHealth =
            Mathf.Max(0f, currentHealth - damage);
        bool killed = currentHealth <= 0f;
        if (!stationaryTarget && !killed && sourceStats != null && sourceStats.KnockbackPower > 0f)
        {
            Vector2 direction = context.Direction.sqrMagnitude > 0f ? context.Direction.normalized : ((Vector2)transform.position - (Vector2)context.Source.position).normalized;
            knockbackVelocity = direction * sourceStats.KnockbackPower * context.KnockbackMultiplier;
            knockbackUntil = Time.time + 0.15f;
        }
        if (context.Source != null && context.Source.TryGetComponent<PlayerCharacter>(out var source) &&
            source.AbilityRuntime is BerserkAbilityRuntime berserk && berserk.ActiveLifeStealFraction > 0f)
            source.GetComponent<PlayerHealth>()?.LifeSteal(applied * berserk.ActiveLifeStealFraction);
        var result = new DamageResult(applied, killed, damage, healthBefore, context.IsCritical);
        // Lock death before callbacks; a listener may deal damage recursively.
        if (killed) isDead = true;
        try
        {
            Damaged?.Invoke(this, context, result);
        }
        finally
        {
            if (killed) Die();
        }
        return result;
    }


    private void Die()
    {
        isDead = true;

        Vector2 deathPosition = transform.position;

        movementMotor.Stop();

        // SpawnDirector가 이 이벤트를 받아 풀에 반환한다.
        Died?.Invoke(this, deathPosition);
    }


    public void ResetActor()
    {
        expeditionMovement = null;
        buffGround = null;
        ClearWindUp();
        SelfDestructed = false;
        movementRuntime = null;
        Dash = null;
        definition = null;
        targetHealth = null;
        stationaryTarget = false;
        GrantsCombatKillEffects = true;
        contactMultiplier = 1f;
        SpawnHealthMultiplier = 1f;
        SpawnMovementMultiplier = 1f;
        ExpeditionSpawnPhase = 0;

        currentHealth = 0f;
        isDead = false;

        // 이전 생명주기의 구독자가 다음 스폰에 남지 않도록 정리.
        Died = null;
        Damaged = null;
        Exploded = null;

        if (movementMotor != null) movementMotor.Stop();
    }


    // 공격 시스템 연결 전 임시 테스트용.
    [ContextMenu("Debug/Kill Enemy (Play Mode)")]
    private void DebugKill()
    {
        if (!Application.isPlaying ||
            definition == null ||
            isDead)
        {
            return;
        }

        TakeDamage(currentHealth);
    }
}
