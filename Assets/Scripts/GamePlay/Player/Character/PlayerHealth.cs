using System;
using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(PlayerCharacter))]
public sealed class PlayerHealth : MonoBehaviour
{
    [SerializeField, Min(0f)] private float invulnerabilitySeconds = 0.7f;
    private PlayerStats stats;
    private float immuneUntil;
    private bool processing, evaluating, deathCommitted, pendingMaximum, destroyed;
    private long registrationOrder;
    private readonly List<Registration<Func<PlayerDamageAttempt, PlayerDefenseDecision>>> defenses = new();
    private readonly List<Registration<Func<PlayerLethalAttempt, PlayerLethalDecision>>> lethal = new();
    private readonly HashSet<long> resolvedRequests = new();
    private readonly Queue<long> requestOrder = new();
    public float Current { get; private set; }
    public float Maximum => stats == null ? 0f : stats.MaxHealth;
    public bool IsDead => Current <= 0f || deathCommitted;
    public event Action Died;
    public event Action Changed;
    public event Action<PlayerHealthChange> HealthChanged;
    // One notification for actual HP/protection-pool loss, including a lethal hit subsequently revived.
    public event Action<PlayerDamageResult> Damaged;
    // Includes blocks/conversions and full mitigation; excludes rejected requests.
    public event Action<PlayerDamageResult> DamageResolved;
    public event Action<PlayerRevival> Revived;
    public event Action<PlayerHealthHookFault> HookFaulted;

    private sealed class Registration<T> : IDisposable
    {
        public string SourceId;
        public int Stage, Priority;
        public long Order;
        public T Callback;
        public bool Active = true;
        public List<Registration<T>> Owner;
        public void Dispose() { Active = false; Owner?.Remove(this); Owner = null; Callback = default; }
    }
    // Main-thread API. Lower stage/priority runs first; ties retain registration order.
    // A handle removes only its own registration, even with duplicate SourceIds.
    public IDisposable RegisterDefense(string sourceId, PlayerDefenseStage stage,
        Func<PlayerDamageAttempt, PlayerDefenseDecision> callback, int priority = 0)
    {
        if (!Enum.IsDefined(typeof(PlayerDefenseStage), stage)) throw new ArgumentOutOfRangeException(nameof(stage));
        return Register(defenses, sourceId, callback, (int)stage, priority);
    }
    public IDisposable RegisterLethal(string sourceId, Func<PlayerLethalAttempt, PlayerLethalDecision> callback, int priority = 0)
        => Register(lethal, sourceId, callback, 0, priority);
    private IDisposable Register<T>(List<Registration<T>> list, string sourceId, T callback, int stage, int priority)
    {
        if (destroyed) throw new ObjectDisposedException(nameof(PlayerHealth));
        if (string.IsNullOrWhiteSpace(sourceId)) throw new ArgumentException("A source ownership ID is required.", nameof(sourceId));
        if (callback == null) throw new ArgumentNullException(nameof(callback));
        var entry = new Registration<T> { SourceId = sourceId, Callback = callback, Stage = stage,
            Priority = priority, Order = registrationOrder++, Owner = list };
        list.Add(entry);
        list.Sort((a, b) => { int c = a.Stage.CompareTo(b.Stage); if (c == 0) c = a.Priority.CompareTo(b.Priority); return c == 0 ? a.Order.CompareTo(b.Order) : c; });
        return entry;
    }
    private void Start()
    {
        stats = GetComponent<PlayerStats>(); Current = Maximum;
        stats.StatChanged += OnStatChanged;
        NotifyChange(PlayerHealthChangeKind.Initialization, 0);
    }
    private void Update()
    {
        FlushMaximum();
        if (stats != null && !IsDead && Time.deltaTime > 0f &&
            !(GetComponent<PlayerCharacter>().AbilityRuntime is BerserkAbilityRuntime berserk && berserk.BlocksHealthRegeneration))
            Heal(stats.HealthRegen * Time.deltaTime);
    }
    public void GrantInvulnerability(float seconds)
    {
        if (!evaluating && float.IsFinite(seconds)) immuneUntil = Mathf.Max(immuneUntil, Time.time + Mathf.Max(0f, seconds));
    }
    public bool TakeDamage(float amount) => TakeDamage(new PlayerDamageContext(amount)).Status == PlayerDamageStatus.Applied;

    // Hooks return decisions. Direct Heal/GrantInvulnerability are suppressed during evaluation.
    // Recursive damage is rejected through the whole transaction, including all notifications.
    public PlayerDamageResult TakeDamage(PlayerDamageContext context)
    {
        PlayerDamageStatus? rejection = processing ? PlayerDamageStatus.Reentrant :
            stats == null || destroyed ? PlayerDamageStatus.NotReady : IsDead ? PlayerDamageStatus.Dead :
            Time.timeScale == 0f ? PlayerDamageStatus.Paused : Time.time < immuneUntil ? PlayerDamageStatus.Invulnerable :
            context.RequestId == 0 || !float.IsFinite(context.Amount) || context.Amount <= 0 ? PlayerDamageStatus.Invalid :
            resolvedRequests.Contains(context.RequestId) ? PlayerDamageStatus.Duplicate : null;
        if (rejection.HasValue) return new PlayerDamageResult(context, rejection.Value, Current, Current, Current);
        processing = true;
        // Both lists are snapshotted at entry. New hooks begin with the next hit.
        var defenseSnapshot = defenses.ToArray(); var lethalSnapshot = lethal.ToArray();
        float before = Current, damage = context.Amount, absorbed = 0;
        try
        {
            resolvedRequests.Add(context.RequestId); requestOrder.Enqueue(context.RequestId);
            if (requestOrder.Count > 256) resolvedRequests.Remove(requestOrder.Dequeue());
            string blocker = null;
            bool reduced = false, blocked = false;
            evaluating = true;
            try
            {
                foreach (var hook in defenseSnapshot)
                {
                    if (!reduced && hook.Stage >= (int)PlayerDefenseStage.DamageLimit)
                    { damage *= 1f - Mathf.Clamp01(stats.DamageReduction); reduced = true; }
                    if (damage <= 0) break;
                    if (!hook.Active) continue;
                    try
                    {
                        var decision = hook.Callback(new PlayerDamageAttempt(context, before, Maximum, damage));
                        if (!float.IsFinite(decision.Damage) || decision.Damage < 0 ||
                            !float.IsFinite(decision.InvulnerabilitySeconds) || decision.InvulnerabilitySeconds < 0 ||
                            !float.IsFinite(decision.AbsorbedDamage) || decision.AbsorbedDamage < 0 ||
                            (decision.AbsorbedDamage > 0 && (hook.Stage != (int)PlayerDefenseStage.ProtectionHealth ||
                                decision.AbsorbedDamage > damage || decision.Damage > damage - decision.AbsorbedDamage)) ||
                            (decision.Blocked && hook.Stage == (int)PlayerDefenseStage.ProtectionHealth))
                            throw new InvalidOperationException("Defense returned a non-finite or negative decision.");
                        if (decision.Blocked)
                        {
                            blocked = true; blocker = hook.SourceId;
                            immuneUntil = Mathf.Max(immuneUntil, Time.time + decision.InvulnerabilitySeconds); break;
                        }
                        damage = decision.Damage; absorbed += decision.AbsorbedDamage;
                    }
                    catch (Exception exception) { Fault(hook.SourceId, exception); }
                }
                if (!reduced && !blocked) damage *= 1f - Mathf.Clamp01(stats.DamageReduction);
            }
            finally { evaluating = false; }
            if (blocked || (damage <= 0 && absorbed <= 0))
            {
                var stopped = new PlayerDamageResult(context, blocked ? PlayerDamageStatus.Blocked : PlayerDamageStatus.Mitigated,
                    before, before, Current, defenseSourceId: blocker);
                Emit(DamageResolved, stopped); return stopped;
            }
            float afterDamage = Mathf.Max(0, before - damage);
            float after = Mathf.Min(afterDamage, Maximum);
            bool wasLethal = after <= 0;
            var attempt = new PlayerLethalAttempt(PlayerLethalCause.Damage,
                new PlayerDamageAttempt(context, before, Maximum, damage));
            string revival = wasLethal ? Mediate(attempt, lethalSnapshot, ref after) : null;
            Current = after;
            if (revival == null && wasLethal) deathCommitted = true;
            immuneUntil = Mathf.Max(immuneUntil, Time.time + invulnerabilitySeconds);
            var result = new PlayerDamageResult(context, PlayerDamageStatus.Applied, before, afterDamage, after,
                wasLethal, revival != null, revivalSourceId: revival, absorbedDamage: absorbed);
            // A revival's committed HP/maximum already includes changes made by its mediation hooks.
            // Consume them before notifications, so a later observer's new maximum change stays pending.
            if (revival != null) pendingMaximum = false;
            if (revival != null) Emit(Revived, new PlayerRevival(attempt, revival, after));
            if (damage > 0 || revival != null)
                NotifyChange(revival == null ? PlayerHealthChangeKind.Damage : PlayerHealthChangeKind.Revival, before);
            if (result.Damage > 0) Emit(Damaged, result);
            Emit(DamageResolved, result);
            if (result.Died) Emit(Died);
            return result;
        }
        finally { processing = false; FlushMaximum(); }
    }
    private string Mediate(PlayerLethalAttempt attempt,
        Registration<Func<PlayerLethalAttempt, PlayerLethalDecision>>[] snapshot, ref float after)
    {
        evaluating = true;
        try
        {
            foreach (var hook in snapshot)
            {
                if (!hook.Active) continue;
                try
                {
                    var decision = hook.Callback(attempt);
                    if (!float.IsFinite(decision.Health) || decision.Health < 0 ||
                        !float.IsFinite(decision.InvulnerabilitySeconds) || decision.InvulnerabilitySeconds < 0)
                        throw new InvalidOperationException("Lethal hook returned a non-finite or negative decision.");
                    float restored = Mathf.Min(decision.Health, Maximum);
                    if (restored <= 0) continue;
                    after = restored;
                    immuneUntil = Mathf.Max(immuneUntil, Time.time + decision.InvulnerabilitySeconds);
                    return hook.SourceId;
                }
                catch (Exception exception) { Fault(hook.SourceId, exception); }
            }
            return null;
        }
        finally { evaluating = false; }
    }
    // Status effects (heavy corruption) scale every heal and can switch life steal off.
    public float HealingMultiplier { get; set; } = 1f;
    public bool LifeStealBlocked { get; set; }
    public void LifeSteal(float amount) { if (!LifeStealBlocked) Heal(amount); }
    // Status loss that ignores defenses and invulnerability and never takes health below the floor.
    public void Drain(float amount, float floor)
    {
        if (processing || stats == null || IsDead || !float.IsFinite(amount) || amount <= 0f || Current <= floor) return;
        float before = Current; Current = Mathf.Max(floor, Current - amount);
        NotifyChange(PlayerHealthChangeKind.Damage, before);
    }
    public void Heal(float amount)
    {
        amount *= Mathf.Max(0f, HealingMultiplier);
        if (evaluating || stats == null || IsDead || !float.IsFinite(amount) || amount <= 0f) return;
        float next = Mathf.Min(Maximum, Current + amount);
        if (next <= Current) return;
        float before = Current; Current = next;
        NotifyChange(PlayerHealthChangeKind.Healing, before);
    }
    private void OnStatChanged(StatKey key)
    {
        if (key != StatKey.MaxHealth) return;
        pendingMaximum = true; FlushMaximum();
    }
    private void FlushMaximum()
    {
        if (!pendingMaximum || processing || stats == null || destroyed) return;
        processing = true; pendingMaximum = false;
        try
        {
            float before = Current, after = Mathf.Min(Current, Maximum);
            bool dies = !IsDead && after <= 0;
            var attempt = new PlayerLethalAttempt(PlayerLethalCause.MaximumHealthChange,
                new PlayerDamageAttempt(default, before, Maximum, 0));
            string revival = dies ? Mediate(attempt, lethal.ToArray(), ref after) : null;
            Current = after;
            if (dies && revival == null) deathCommitted = true;
            // Mediation may change maximum (e.g. restoring a revival's base HP). The committed
            // snapshot already reconciles those changes; only later observer changes need a flush.
            pendingMaximum = false;
            if (revival != null) Emit(Revived, new PlayerRevival(attempt, revival, after));
            NotifyChange(revival == null ? PlayerHealthChangeKind.MaximumHealth : PlayerHealthChangeKind.Revival, before);
            if (dies && revival == null) Emit(Died);
        }
        // If an observer changes maximum again, reconcile next Update without recursive notifications.
        finally { processing = false; }
    }
    private void NotifyChange(PlayerHealthChangeKind kind, float before)
    { Emit(HealthChanged, new PlayerHealthChange(kind, before, Current, Maximum)); Emit(Changed); }
    private void Fault(string source, Exception exception)
    {
        if (HookFaulted == null) Debug.LogException(exception, this);
        else Emit(HookFaulted, new PlayerHealthHookFault(source, exception));
    }
    private void Emit(Action callbacks)
    {
        if (callbacks == null || destroyed) return;
        foreach (Action callback in callbacks.GetInvocationList())
            try { callback(); } catch (Exception exception) { Debug.LogException(exception, this); }
    }
    private void Emit<T>(Action<T> callbacks, T value)
    {
        if (callbacks == null || destroyed) return;
        foreach (Action<T> callback in callbacks.GetInvocationList())
            try { callback(value); } catch (Exception exception) { Debug.LogException(exception, this); }
    }
    private void OnDestroy()
    {
        destroyed = true;
        if (stats != null) stats.StatChanged -= OnStatChanged;
        foreach (var hook in defenses.ToArray()) hook.Dispose();
        foreach (var hook in lethal.ToArray()) hook.Dispose();
        Died = null; Changed = null; HealthChanged = null; Damaged = null;
        DamageResolved = null; Revived = null; HookFaulted = null;
    }
}
