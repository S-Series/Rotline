using System;
using System.Collections.Generic;
using UnityEngine;

public abstract class CombatEffectDefinition : ScriptableObject
{
    // Assets are immutable configuration; each owner gets a separate runtime.
    public abstract CombatEffectRuntime CreateRuntime();
}

public abstract class CombatEffectRuntime : IDisposable
{
    public virtual void OnActivated(CombatEffectOwner context) { }
    public virtual void OnContributionsChanged(CombatEffectOwner context) { }
    public virtual void OnDeactivated() { }
    public virtual void OnAttack(CombatEvent context) { }
    public virtual void OnEmit(CombatEvent context) { }
    public virtual float ModifyDamage(CombatEvent context, float damage) => damage;
    public virtual void OnHit(CombatEvent context) { }
    public virtual void OnKill(CombatEvent context) { }
    public virtual void OnExpire(CombatEvent context) { }
    public virtual void Dispose() { }
}

public readonly struct CombatEffectOwner
{
    public readonly Transform Owner;
    // Number of owned contributions. Unique effects opt in to using this value.
    public readonly int Contributions;
    public CombatEffectOwner(Transform owner, int contributions) { Owner = owner; Contributions = contributions; }
}

public sealed class CombatEffectStateStore : IDisposable
{
    private readonly Dictionary<CombatEffectDefinition, CombatEffectRuntime> states = new();
    private readonly Dictionary<CombatEffectDefinition, int> active = new();
    private readonly HashSet<CombatEffectDefinition> activated = new();
    private bool disposed;
    public double Time { get; private set; }
    public void Advance(float deltaTime) { if (!disposed) Time += deltaTime; }
    public PreparedSources PrepareSources(Transform owner, IReadOnlyDictionary<CombatEffectDefinition, int> contributions) => new(this, owner, contributions);
    public IReadOnlyDictionary<CombatEffectDefinition, int> Snapshot(IReadOnlyList<CombatEffectDefinition> definitions,
        IReadOnlyDictionary<CombatEffectDefinition, int> inherited = null)
    {
        var counts = new Dictionary<CombatEffectDefinition, int>();
        if (definitions != null) foreach (var definition in definitions)
            if (definition != null) counts[definition] = inherited != null && inherited.TryGetValue(definition, out int old)
                ? old : active.TryGetValue(definition, out int count) ? count : 1;
        return new System.Collections.ObjectModel.ReadOnlyDictionary<CombatEffectDefinition, int>(counts);
    }
    public sealed class PreparedSources : IDisposable
    {
        private CombatEffectStateStore store;
        private readonly Transform owner;
        private readonly Dictionary<CombatEffectDefinition, int> next = new();
        private readonly Dictionary<CombatEffectDefinition, CombatEffectRuntime> created = new();
        internal PreparedSources(CombatEffectStateStore store, Transform owner, IReadOnlyDictionary<CombatEffectDefinition, int> contributions)
        {
            if (store.disposed) throw new ObjectDisposedException(nameof(CombatEffectStateStore));
            this.store = store; this.owner = owner;
            try
            {
                foreach (var pair in contributions)
                    if (pair.Key != null && pair.Value > 0)
                    {
                        next.Add(pair.Key, pair.Value);
                        if (!store.states.ContainsKey(pair.Key)) created.Add(pair.Key,
                            pair.Key.CreateRuntime() ?? throw new InvalidOperationException("Effect returned no runtime."));
                    }
            }
            catch { Dispose(); throw; }
        }
        public void Commit()
        {
            if (store == null) throw new ObjectDisposedException(nameof(PreparedSources));
            var target = store; store = null;
            foreach (var pair in created) target.states.Add(pair.Key, pair.Value);
            created.Clear();
            var previous = new Dictionary<CombatEffectDefinition, int>(target.active);
            target.active.Clear(); foreach (var pair in next) target.active.Add(pair.Key, pair.Value);
            foreach (var pair in previous)
            {
                if (target.disposed) break;
                if (!next.ContainsKey(pair.Key) && target.activated.Remove(pair.Key)) Safe(target.states[pair.Key].OnDeactivated);
            }
            foreach (var pair in next)
            {
                if (target.disposed) break;
                var runtime = target.states[pair.Key];
                var context = new CombatEffectOwner(owner, pair.Value);
                if (!previous.TryGetValue(pair.Key, out int old))
                {
                    target.activated.Add(pair.Key);
                    try { runtime.OnActivated(context); }
                    catch (Exception error)
                    {
                        target.activated.Remove(pair.Key);
                        Safe(runtime.OnDeactivated);
                        Debug.LogException(error);
                    }
                }
                else if (old != pair.Value) Safe(() => runtime.OnContributionsChanged(context));
            }
        }
        public void Dispose()
        {
            foreach (var runtime in created.Values) Safe(runtime.Dispose);
            created.Clear(); store = null;
        }
    }
    private static void Safe(Action action) { try { action(); } catch (Exception error) { Debug.LogException(error); } }
    public CombatEffectRuntime[] Bind(IReadOnlyList<CombatEffectDefinition> definitions)
    {
        if (disposed) throw new ObjectDisposedException(nameof(CombatEffectStateStore));
        var result = new List<CombatEffectRuntime>();
        var seen = new HashSet<CombatEffectDefinition>();
        if (definitions != null) foreach (var definition in definitions)
        {
            if (definition == null || !seen.Add(definition)) continue;
            if (!states.TryGetValue(definition, out var runtime))
            {
                runtime = definition.CreateRuntime() ?? throw new InvalidOperationException("Effect returned no runtime.");
                states.Add(definition, runtime);
            }
            result.Add(runtime);
        }
        return result.ToArray();
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var definition in new List<CombatEffectDefinition>(activated)) Safe(states[definition].OnDeactivated);
        activated.Clear();
        active.Clear();
        foreach (var runtime in states.Values)
        {
            try { runtime.Dispose(); }
            catch (Exception error) { Debug.LogException(error); }
        }
        states.Clear();
    }
}

public readonly struct CombatEvent
{
    public readonly Transform Owner;
    public readonly AttackSnapshot Attack;
    public readonly EnemyActor Target;
    public readonly uint TargetVersion;
    public readonly Vector2 Position;
    public readonly DamageResult Result;
    public readonly long AttackId;
    public readonly long RootAttackId;
    public readonly int ChainDepth;
    public readonly double Time;
    public readonly AttackBodySample BodySample;
    public readonly CombatEventOrigin OriginKind;
    public readonly AttackBranchKind BodyKind;
    public readonly IReadOnlyDictionary<CombatEffectDefinition, int> EffectContributions;
    public int Contributions(CombatEffectDefinition effect) => effect != null && EffectContributions != null &&
        EffectContributions.TryGetValue(effect, out int count) ? count : 0;
    private readonly Func<AttackRecipe, Vector2, float, bool> spawn;
    private readonly Func<AttackExecutionPermit> retain;
    internal CombatEvent(Transform owner, AttackSnapshot attack, EnemyActor target, uint targetVersion,
        Vector2 position, DamageResult result, long attackId, long rootAttackId, int depth, double time,
        Func<AttackRecipe, Vector2, float, bool> spawn,
        IReadOnlyDictionary<CombatEffectDefinition, int> contributions = null, AttackBodySample bodySample = default,
        CombatEventOrigin originKind=CombatEventOrigin.Primary,AttackBranchKind bodyKind=AttackBranchKind.Standard,
        Func<AttackExecutionPermit> retain=null)
    {
        Owner = owner; Attack = attack; Target = target; TargetVersion = targetVersion; Position = position;
        Result = result; AttackId = attackId; RootAttackId = rootAttackId; ChainDepth = depth; Time = time;
        this.spawn = spawn;
        this.retain = retain;
        EffectContributions = contributions;
        BodySample = bodySample;
        OriginKind=originKind;BodyKind=bodyKind;
    }
    // Queued, never recursive. False means cancellation or a chain/capacity limit rejected it.
    public bool SpawnChild(AttackRecipe recipe, Vector2 direction, float damageScale = 1f) =>
        spawn != null && spawn(recipe, direction, damageScale);
    // Call during OnHit/OnKill/etc. Keep this authority, never the dispatch-scoped callback.
    public AttackExecutionPermit RetainAuthority() => retain?.Invoke();
}
