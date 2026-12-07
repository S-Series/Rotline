using System;
using System.Collections.Generic;
using UnityEngine;

// The grant ledger owns this state through receipt.OwnerState. This is not another acquisition ledger.
public sealed class IsaacPassiveState
{
    public readonly ItemAcquisitionContext Context;
    public readonly IsaacPassiveKind Kind;
    internal readonly IsaacPassiveRuntime Runtime;
    internal readonly PlayerStats Stats;
    internal readonly PlayerHealth Health;
    internal readonly List<IDisposable> Tokens = new();
    internal readonly HashSet<string> ConvertedExplosions = new();
    internal readonly HashSet<long> PendingConversions = new();
    internal readonly Dictionary<long, Vector2> PendingCounters = new();
    internal int MoveHandle = -1, GrowthHandle = -1, CatHandle = -1, CatCorrectionHandle = -1;
    internal int MantleUsedEncounter = int.MinValue, Floor;
    internal float CatOffset, CatCorrection;
    internal CombatEffectStateStore CounterEffects;
    internal AttackExecutionRuntime Counters;
    public int RemainingLives { get; internal set; }
    public float ProtectionHealth { get; internal set; }
    public int GrowthHits { get; internal set; }
    public bool Active { get; private set; }
    public bool Removed { get; private set; }
    internal IsaacPassiveState(in ItemAcquisitionContext context, IsaacPassiveKind kind, IsaacPassiveRuntime runtime)
    { Context = context; Kind = kind; Runtime = runtime; Stats = context.Owner.GetComponent<PlayerStats>(); Health = context.Owner.GetComponent<PlayerHealth>(); }
    public void SetOwnership(ItemOwnershipChange change)
    {
        if (change == ItemOwnershipChange.Activated)
        {
            if (Removed) return;
            Active = true;
            if (Runtime != null && Runtime.isActiveAndEnabled) Runtime.Bind(this);
        }
        else
        {
            Active = false; Unbind();
            if (change == ItemOwnershipChange.Removed)
            {
                Removed = true; RemainingLives = 0; ProtectionHealth = 0;
                PendingConversions.Clear(); PendingCounters.Clear();
                if (Runtime != null) Runtime.Forget(this);
            }
        }
    }
    internal void Unbind()
    {
        foreach (var token in Tokens) token.Dispose(); Tokens.Clear();
        Counters?.Dispose(); Counters = null; CounterEffects?.Dispose(); CounterEffects = null;
        RemoveStat(StatKey.MoveSpeed, ref MoveHandle);
        RemoveStat(StatKey.AttackPower, ref GrowthHandle);
        if (Stats != null && (CatHandle >= 0 || CatCorrectionHandle >= 0))
        {
            using var change = Stats.BeginChange();
            if (CatHandle >= 0) Stats.RemoveModifier(StatKey.MaxHealth, CatHandle);
            if (CatCorrectionHandle >= 0) Stats.RemoveModifier(StatKey.MaxHealth, CatCorrectionHandle);
            CatHandle = CatCorrectionHandle = -1;
            change.Commit();
        }
    }
    private void RemoveStat(StatKey key, ref int handle)
    {
        if (handle < 0) return;
        if (Stats != null) Stats.RemoveModifier(key, handle);
        handle = -1;
    }
}

// Authored once on the saved player. Owns no UI, item assets, or grant receipts.
[DefaultExecutionOrder(-50)]
public sealed partial class IsaacPassiveRuntime : MonoBehaviour
{
    [SerializeField] private ProjectileShapeDefinition counterShape;
    [SerializeField] private LinearTrajectoryDefinition counterTrajectory;
    [SerializeField] private GameObject counterPrefab;
    [SerializeField] private LayerMask enemyLayers = 1 << 7;
    private readonly List<IsaacPassiveState> states = new();
    private PlayerHealth health;
    private PlayerStats stats;
    private PlayerCombatController combat;
    private PlayerActionController actions;
    private SurvivalRunController run;
    private AlphaRunController alpha;
    private NavigationService navigation;
    private InputReader input;
    private Vector2 lastPosition;
    private float stillSeconds;
    private bool statue, encounterDamaged, ended;
    private int encounter = 1, floor = 1;
    public int Encounter => encounter;
    public int Floor => floor;
    public bool IsStatue { get { CheckMotion(); return statue && Has(IsaacPassiveKind.GnawedLeaf); } }
    public bool SuppressMainActions => IsStatue;
    public float EnemyTimeFactor => Has(IsaacPassiveKind.StopWatch) ? .8f : 1f;
    public float LiveProjectileTimeFactor => Has(IsaacPassiveKind.StopWatch) ? .8f : 1f;
    public bool CrownActive => Has(IsaacPassiveKind.CrownOfLight) && !encounterDamaged && health != null && !health.IsDead && health.Current >= health.Maximum;
    public float OutgoingDamageMultiplier => (CrownActive ? 2f : 1f) * CompanionOwnerDamageMultiplier;
    public float SnapshotProjectileSpeedMultiplier => CrownActive ? .7f : 1f;
    public string CounterValidationError => counterShape == null || counterTrajectory == null || counterPrefab == null ? "Host Hat needs authored counter shape, trajectory and prefab." : null;
    public int ActiveCounterBodies { get { int n = 0; foreach (var state in states) n += state.Counters?.ActiveBodyCount ?? 0; return n; } }
    private void Awake()
    {
        health = GetComponent<PlayerHealth>(); stats = GetComponent<PlayerStats>();
        combat = GetComponent<PlayerCombatController>(); actions = GetComponent<PlayerActionController>(); lastPosition = transform.position;
        CompanionAwake();
    }
    private void OnEnable()
    {
        health.Damaged += OnDamaged; health.DamageResolved += OnResolved; health.Revived += OnRevived;
        foreach (var state in states.ToArray()) if (state.Active) Bind(state);
        CompanionEnable();
    }
    private void Start()
    {
        run = FindFirstObjectByType<SurvivalRunController>(); alpha = FindFirstObjectByType<AlphaRunController>();
        navigation = FindFirstObjectByType<NavigationService>(); input = AppRoot.Instance.Input;
        if (run != null) run.StateChanged += OnRunState;
        SyncEpochs();
        CompanionStart();
    }
    private bool Usable(IsaacPassiveState state) => isActiveAndEnabled && !ended && state.Active && !state.Removed &&
        (state.Context.Acquisition == null || state.Context.Acquisition.IsActive);
    public bool Has(IsaacPassiveKind kind)
    { foreach (var state in states) if (state.Kind == kind && Usable(state)) return true; return false; }
    public IsaacPassiveState FindState(string sourceId)
    { foreach (var state in states) if (state.Context.SourceId == sourceId) return state; return null; }
    internal IsaacPassiveState CreateState(in ItemAcquisitionContext context, IsaacPassiveKind kind)
    {
        var state = new IsaacPassiveState(context, kind, this); states.Add(state); return state;
    }
    internal void InitializeGrant(IsaacPassiveState state)
    {
        state.Floor = floor;
        if (state.Kind == IsaacPassiveKind.CrownOfLight) state.ProtectionHealth = 24;
        if (state.Kind == IsaacPassiveKind.DeadCat)
        {
            state.RemainingLives = 9;
            ResetCatCapacity(state);
            health.Heal(Mathf.Max(0, 12 - health.Current));
            if (state.Context.Acquisition == null || !state.Context.Acquisition.IsActive || !isActiveAndEnabled) state.Unbind();
        }
    }
    internal void Forget(IsaacPassiveState state) => states.Remove(state);
    private IDisposable Defense(IsaacPassiveState state, PlayerDefenseStage stage,
        Func<PlayerDamageAttempt, PlayerDefenseDecision> callback, int priority = 0) =>
        health.RegisterDefense(state.Context.SourceId, stage,
            attempt => Usable(state) ? callback(attempt) : PlayerDefenseDecision.Allow(attempt.Damage), priority);
    internal void Bind(IsaacPassiveState state)
    {
        if (!Usable(state)) return;
        if (state.Tokens.Count == 0)
        {
            var id = state.Context.SourceId;
            switch (state.Kind)
            {
                case IsaacPassiveKind.HolyMantle:
                    state.Tokens.Add(Defense(state, PlayerDefenseStage.FirstHitBlock, a => {
                        SyncEpochs(); if (state.MantleUsedEncounter == encounter) return PlayerDefenseDecision.Allow(a.Damage);
                        state.MantleUsedEncounter = encounter; return PlayerDefenseDecision.Block(1);
                    })); break;
                case IsaacPassiveKind.Wafer:
                    state.Tokens.Add(Defense(state, PlayerDefenseStage.DamageLimit, a => PlayerDefenseDecision.Allow(Mathf.Min(6, a.Damage)))); break;
                case IsaacPassiveKind.Pyromaniac:
                    state.Tokens.Add(Defense(state, PlayerDefenseStage.ImmunityOrConversion, a => {
                        if ((a.Context.Tags & PlayerDamageTags.Explosion) != 0)
                        {
                            string key = a.Context.ExplosionId ?? "request:" + a.Context.RequestId;
                            if (state.ConvertedExplosions.Add(key)) state.PendingConversions.Add(a.Context.RequestId);
                            return PlayerDefenseDecision.Block();
                        }
                        return (a.Context.Tags & PlayerDamageTags.GroundFire) != 0 ? PlayerDefenseDecision.Block() : PlayerDefenseDecision.Allow(a.Damage);
                    }, 0)); break;
                case IsaacPassiveKind.HostHat:
                    state.Tokens.Add(Defense(state, PlayerDefenseStage.ImmunityOrConversion, a =>
                        (a.Context.Tags & (PlayerDamageTags.Explosion | PlayerDamageTags.FallingProjectile)) != 0 ? PlayerDefenseDecision.Block() : PlayerDefenseDecision.Allow(a.Damage), 10));
                    state.Tokens.Add(Defense(state, PlayerDefenseStage.ChanceBlock, a => {
                        if (!OrdinaryProjectile(a.Context) || UnityEngine.Random.value >= .2f) return PlayerDefenseDecision.Allow(a.Damage);
                        Vector2 direction = a.Context.Source is Component source ? (Vector2)source.transform.position - (Vector2)transform.position : AimDirection();
                        state.PendingCounters[a.Context.RequestId] = direction.sqrMagnitude > .001f ? direction.normalized : Vector2.right;
                        return PlayerDefenseDecision.Block();
                    }, 10)); break;
                case IsaacPassiveKind.Infamy:
                    state.Tokens.Add(Defense(state, PlayerDefenseStage.ChanceBlock, a => OrdinaryProjectile(a.Context) && UnityEngine.Random.value < .5f ? PlayerDefenseDecision.Block() : PlayerDefenseDecision.Allow(a.Damage), 0)); break;
                case IsaacPassiveKind.GnawedLeaf:
                    state.Tokens.Add(Defense(state, PlayerDefenseStage.ImmunityOrConversion,
                        a => IsStatue ? PlayerDefenseDecision.Block() : PlayerDefenseDecision.Allow(a.Damage), 20)); break;
                case IsaacPassiveKind.DeadCat:
                    state.Tokens.Add(health.RegisterLethal(id, a => {
                        if (!Usable(state) || state.RemainingLives <= 0) return PlayerLethalDecision.Continue;
                        state.RemainingLives--; ResetCatCapacity(state);
                        return PlayerLethalDecision.Revive(12, 3);
                    })); break;
                case IsaacPassiveKind.CrownOfLight:
                    state.Tokens.Add(Defense(state, PlayerDefenseStage.ProtectionHealth, a => {
                        float absorbed = Mathf.Min(state.ProtectionHealth, a.Damage); state.ProtectionHealth -= absorbed;
                        return PlayerDefenseDecision.Absorb(a.Damage - absorbed, absorbed);
                    })); break;
            }
        }
        if (state.Kind == IsaacPassiveKind.StopWatch && state.MoveHandle < 0)
            state.MoveHandle = stats.AddModifier(StatKey.MoveSpeed, ModifierType.BaseFlat, .3f);
        if (state.Kind == IsaacPassiveKind.BloodyLust) RestoreGrowth(state);
        if (state.Kind == IsaacPassiveKind.DeadCat && state.CatHandle < 0 && state.CatCorrectionHandle < 0 &&
            (state.CatOffset != 0 || state.CatCorrection != 0))
        {
            using var change = stats.BeginChange();
            if (state.CatOffset != 0) state.CatHandle = stats.AddModifier(StatKey.MaxHealth, ModifierType.FinalFlat, state.CatOffset);
            if (state.CatCorrection != 0) state.CatCorrectionHandle = stats.AddModifier(StatKey.MaxHealth, ModifierType.FinalFlat, state.CatCorrection);
            change.Commit();
        }
    }
    private static bool OrdinaryProjectile(PlayerDamageContext context) => context.Kind == PlayerDamageKind.EnemyProjectile &&
        (context.Tags & (PlayerDamageTags.Explosion | PlayerDamageTags.Laser | PlayerDamageTags.FallingProjectile)) == 0;
    private void ResetCatCapacity(IsaacPassiveState state)
    {
        using var transaction = stats.BeginChange();
        if (state.CatHandle >= 0) stats.RemoveModifier(StatKey.MaxHealth, state.CatHandle);
        if (state.CatCorrectionHandle >= 0) stats.RemoveModifier(StatKey.MaxHealth, state.CatCorrectionHandle);
        // The established formula adds FinalFlat AFTER every percentage. BaseFlat is scaled by
        // FinalPercent and cannot express a final capacity target. Keep external modifiers intact.
        float offset = 12 - stats.MaxHealth;
        int handle = offset == 0 ? -1 : stats.AddModifier(StatKey.MaxHealth, ModifierType.FinalFlat, offset);
        float correction = 12 - stats.MaxHealth;
        if (stats.MaxHealth <= 0)
        {
            // A separate external modifier may have clamped the unmodified result below zero.
            // Probe within this transaction to recover its final-flat offset; no transient HP event escapes.
            float probe = 12; bool found = false;
            for (int i = 0; i < 48; i++, probe *= 2)
            {
                int probeHandle = stats.AddModifier(StatKey.MaxHealth, ModifierType.FinalFlat, probe);
                float lifted = stats.MaxHealth; stats.RemoveModifier(StatKey.MaxHealth, probeHandle);
                if (lifted <= 0) continue;
                correction = (float)((double)probe + 12 - lifted); found = true; break;
            }
            if (!found) throw new InvalidOperationException("Cannot resolve Dead Cat final capacity from clamped stats.");
        }
        int correctionHandle = correction == 0 ? -1 : stats.AddModifier(StatKey.MaxHealth, ModifierType.FinalFlat, correction);
        if (stats.MaxHealth != 12) throw new InvalidOperationException("Dead Cat capacity must resolve to exactly12.");
        // Stage handle ownership before committed observers can deactivate/remove this source.
        state.CatOffset = offset; state.CatHandle = handle;
        state.CatCorrection = correction; state.CatCorrectionHandle = correctionHandle;
        transaction.Commit();
    }
    private void RestoreGrowth(IsaacPassiveState state)
    {
        float amount = 0; for (int i = 0; i < state.GrowthHits; i++) amount += .5f + .2f * i;
        using var transaction = stats.BeginChange();
        if (state.GrowthHandle >= 0) stats.RemoveModifier(StatKey.AttackPower, state.GrowthHandle);
        state.GrowthHandle = amount == 0 ? -1 : stats.AddModifier(StatKey.AttackPower, ModifierType.BaseFlat, amount);
        transaction.Commit();
    }
    private void OnDamaged(PlayerDamageResult result)
    {
        SyncEpochs(); encounterDamaged = true;
        foreach (var state in states.ToArray()) if (Usable(state) && state.Kind == IsaacPassiveKind.BloodyLust && state.GrowthHits < 6)
        { state.GrowthHits++; RestoreGrowth(state); }
    }
    private void OnResolved(PlayerDamageResult result)
    {
        foreach (var state in states.ToArray())
        {
            if (!Usable(state) || result.DefenseSourceId != state.Context.SourceId) continue;
            if (state.PendingConversions.Remove(result.Context.RequestId)) health.Heal(6);
            if (state.PendingCounters.Remove(result.Context.RequestId, out var direction)) FireCounters(state, direction);
        }
    }
    private Vector2 AimDirection()
    {
        if (input != null && Camera.main != null) return (Vector2)Camera.main.ScreenToWorldPoint(input.AimPosition) - (Vector2)transform.position;
        return Vector2.right;
    }
    private void FireCounters(IsaacPassiveState state, Vector2 direction)
    {
        state.CounterEffects ??= new CombatEffectStateStore();
        state.Counters ??= new AttackExecutionRuntime(transform, enemyLayers, state.CounterEffects);
        float range = Mathf.Max(3, stats.AttackRange);
        var recipe = new AttackRecipe { shape = counterShape, trajectory = counterTrajectory, visualPrefab = counterPrefab,
            speed = 8, radius = .15f, lifetime = Mathf.Min(6, range / 8),
            projectileCount = 3, spreadDegrees = 30, unlimitedTargets = false, maxChildAttacks = 64, maxChainDepth = 4,
            effects = CompanionKillEffects() };
        var shot = new AttackSnapshot(direction, combat != null ? combat.CapturePassiveAttackDamage() : stats.AttackPower * OutgoingDamageMultiplier, range, recipe.lifetime,
            projectileSpeedMultiplier: stats.ProjectileSpeedMultiplier * SnapshotProjectileSpeedMultiplier);
        var root = state.Counters.CreateAttack(recipe, shot);
        // A reactive root emits three bodies without OnAttack or item-proc recursion.
        state.Counters.Emit(root, transform.position); state.Counters.Tick(0);
    }
    private void OnRevived(PlayerRevival revival)
    {
        var state = FindState(revival.SourceId);
        if (state == null || state.Kind != IsaacPassiveKind.DeadCat) return;
        actions?.CancelPrimary(); combat?.CancelCombat();
        if (TryGetComponent<Rigidbody2D>(out var body)) body.linearVelocity = Vector2.zero;
        Vector2 origin = transform.position, chosen = origin; bool found = false;
        for (int ring = 1; ring <= 8 && !found; ring++) for (int i = 0; i < 16; i++)
        {
            Vector2 point = origin + new Vector2(Mathf.Cos(i * Mathf.PI / 8), Mathf.Sin(i * Mathf.PI / 8)) * ring * .5f;
            if (navigation != null && navigation.IsWalkable(point) && Physics2D.OverlapCircle(point, .6f, enemyLayers) == null &&
                Physics2D.OverlapCircle(point, .3f, 1 << 8) == null)
            { chosen = point; found = true; break; }
        }
        transform.position = chosen; lastPosition = chosen; stillSeconds = 0; statue = false; Physics2D.SyncTransforms();
    }
    private void Update() => Tick(Time.deltaTime);
    public void Tick(float deltaTime)
    {
        SyncEpochs();
        if (!isActiveAndEnabled || !float.IsFinite(deltaTime) || deltaTime <= 0 || Time.timeScale <= 0 || (run != null && !run.IsRunning)) return;
        CheckMotion();
        if (Has(IsaacPassiveKind.GnawedLeaf) && combat != null && combat.IsUserCharging)
        { stillSeconds = 0; statue = false; }
        else if (Has(IsaacPassiveKind.GnawedLeaf) && !statue && (input == null || input.Move.sqrMagnitude <= .0001f))
        {
            stillSeconds += deltaTime;
            if (stillSeconds >= 1) { statue = true; actions?.CancelPrimary(); combat?.CancelCombat(); }
        }
        lastPosition = transform.position;
        foreach (var state in states.ToArray()) if (Usable(state)) state.Counters?.Tick(deltaTime);
        TickCompanions(deltaTime);
    }
    private void CheckMotion()
    {
        bool moved = ((Vector2)transform.position - lastPosition).sqrMagnitude > .000001f || (input != null && input.Move.sqrMagnitude > .0001f);
        if (moved) { stillSeconds = 0; statue = false; }
        if (!Has(IsaacPassiveKind.GnawedLeaf)) { stillSeconds = 0; statue = false; }
    }
    public void NotifyValidChargeStart() { statue = false; stillSeconds = 0; }
    private void SyncEpochs()
    {
        int nextEncounter = AlphaSession.Active && AlphaSession.Expedition && alpha != null ? alpha.Room + 1 : run != null ? run.Stage : 1;
        int nextFloor = AlphaSession.Active && AlphaSession.Expedition ? 1 : nextEncounter;
        if (encounter != nextEncounter) { encounter = nextEncounter; encounterDamaged = false; }
        if (floor != nextFloor)
        {
            floor = nextFloor;
            foreach (var state in states.ToArray()) if (state.Kind == IsaacPassiveKind.BloodyLust)
            { state.GrowthHits = 0; state.Floor = floor; if (Usable(state)) RestoreGrowth(state); }
        }
    }
    public int Price(int basePrice) => Has(IsaacPassiveKind.SteamSale) ? Mathf.Max(1, Mathf.FloorToInt(basePrice * .5f)) : basePrice;
    public int KillRewardCopies() => !Has(IsaacPassiveKind.ContractFromBelow) ? 1 : UnityEngine.Random.value < 2f / 3f ? 2 : 0;
    private void OnRunState()
    {
        if (run.State != SurvivalRunState.Won && run.State != SurvivalRunState.Lost) return;
        ended = true; foreach (var state in states.ToArray()) state.Unbind();
        CompanionEnd();
    }
    private void OnDisable()
    {
        health.Damaged -= OnDamaged; health.DamageResolved -= OnResolved; health.Revived -= OnRevived;
        foreach (var state in states.ToArray()) state.Unbind();
        CompanionDisable();
        statue = false; stillSeconds = 0;
    }
    private void OnDestroy()
    {
        if (run != null) run.StateChanged -= OnRunState;
        CompanionDestroy();
        foreach (var state in states.ToArray()) state.SetOwnership(ItemOwnershipChange.Removed);
    }
}

