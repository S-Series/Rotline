using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

// Shared by melee and shaped attacks: scheduling, proc dispatch, ownership and chain budgets.
public sealed partial class AttackExecutionRuntime : IDisposable
{
    internal enum CoreFamily { Parasite, Haemolacria, CricketsBody, Ladder, Aura, Poison, Burn }
    public const int Capacity = 256;
    private static long nextId;
    private readonly Transform owner;
    private readonly LayerMask layers;
    private readonly CombatEffectStateStore effects;
    private readonly List<Scheduled> pending = new();
    private readonly List<LiveBody> bodies = new();
    private readonly List<ExternalAttack> external = new();
    private int generation;
    private int dispatchDepth;
    private AttackContext dispatchContext;
    private bool disposed;
    private double clock;
    public int ActiveBodyCount => bodies.Count + external.Count;
    public int PendingCount => pending.Count;
    public int SuppressedBodyCount { get; private set; }
    public string LastSuppressionReason { get; private set; }

    private sealed class Chain
    {
        public long Root;
        public int Remaining;
        public int MaxDepth;
        public double Expires;
        public readonly List<AttackEmissionPacket> AcceptedPackets = new();
        public readonly Dictionary<CoreFamily,int> CoreCredits = new();
    }
    public sealed class AttackContext
    {
        internal AttackRecipe Recipe;
        internal AttackSnapshot Shot;
        internal CombatEffectRuntime[] Effects;
        internal long Id;
        internal int Depth;
        internal int Generation;
        internal bool Finished;
        internal object ChainState;
        internal IReadOnlyDictionary<CombatEffectDefinition, int> Contributions;
        internal AttackBodySample Motion;
        internal bool HasMotion;
        internal bool HasCarry, CarryCritical;
        internal float CarryDamage;
        internal CombatEventOrigin OriginKind;
        internal Vector2 AcceptedOrigin;
        internal bool PermitBound;
        internal AttackExecutionRuntime Execution;
        public long AttackId => Id;
    }
    private sealed class Scheduled
    {
        public double Due;
        public AttackContext Context;
        public Vector2 Origin;
        public bool Channel;
        public float AimOffset;
    }
    private sealed class LiveBody
    {
        public AttackBodyRuntime Body;
        public AttackContext Context;
        public double Born;
        public float AimOffset;
    }
    public AttackExecutionRuntime(Transform owner, LayerMask layers, CombatEffectStateStore effects)
    { this.owner = owner; this.layers = layers; this.effects = effects; }

    public AttackContext CreateAttack(AttackRecipe recipe, AttackSnapshot shot)
    {
        if (disposed) throw new ObjectDisposedException(nameof(AttackExecutionRuntime));
        var context = CreateContext(recipe, shot, null, 0);
        var chain = (Chain)context.ChainState;
        chain.Root = context.Id;
        ReserveCoreCredits(chain, recipe);
        return context;
    }
    private AttackContext CreateContext(AttackRecipe recipe, AttackSnapshot shot, Chain chain, int depth,
        IReadOnlyDictionary<CombatEffectDefinition, int> inherited = null)
    {
        return new AttackContext { Execution=this, Recipe = recipe.Copy(), Shot = shot, Id = Interlocked.Increment(ref nextId),
            Effects = effects.Bind(recipe.effects), Contributions = effects.Snapshot(recipe.effects, inherited), Depth = depth, Generation = generation,
            AcceptedOrigin=owner.position,
            ChainState = chain ?? new Chain { Remaining = recipe.maxChildAttacks, MaxDepth = recipe.maxChainDepth, Expires = clock + 12 } };
    }
    private bool Alive(AttackContext context) => !disposed && context != null && context.Execution==this && !context.Finished && context.Generation == generation &&
        (!context.PermitBound || clock <= ((Chain)context.ChainState).Expires);

    // Adapter bodies and legacy projectile visuals share the same damage/proc contract and root budget.
    public ExternalAttack CreateExternal(AttackContext parent, AttackSnapshot shot, bool descendant = true)
    {
        if (!Alive(parent) || pending.Count + ActiveBodyCount >= Capacity || !Finite(shot.Damage) || shot.Damage <= 0f) return null;
        var chain = (Chain)parent.ChainState;
        if (descendant && (parent.Depth >= chain.MaxDepth || chain.Remaining <= 0)) return null;
        var context = CreateContext(parent.Recipe, shot, chain, parent.Depth + (descendant ? 1 : 0), parent.Contributions);
        if (descendant) chain.Remaining--;
        var handle = new ExternalAttack(this, context);
        external.Add(handle);
        if (!descendant) chain.AcceptedPackets.Add(new AttackEmissionPacket(parent.Recipe, shot));
        return handle;
    }
    public sealed class ExternalAttack
    {
        private readonly AttackExecutionRuntime execution;
        private readonly AttackContext context;
        private readonly HashSet<(EnemyActor, uint)> hits = new();
        private Action cancelView;
        private bool ended, emitted;
        internal AttackContext ContextForEngine=>context;
        public long AttackId=>context.Id;
        public long RootAttackId=>execution.RootId(context);
        internal ExternalAttack(AttackExecutionRuntime execution, AttackContext context) { this.execution = execution; this.context = context; }
        public bool IsAlive => !ended && execution.Alive(context);
        public void UpdateMotion(float age, Vector2 position)
        {
            if (!IsAlive) return;
            var previous = context.Motion;
            context.Motion = new AttackBodySample(age, previous.TravelDistance +
                (context.HasMotion ? Vector2.Distance(previous.Position, position) : 0f), position,
                context.HasMotion ? previous.Origin : position);
            context.HasMotion = true;
        }
        public void BindCancel(Action cancel) { if (IsAlive) cancelView = cancel; else cancel(); }
        public void SetMotion(AttackBodySample sample){if(IsAlive){context.Motion=sample;context.HasMotion=true;}}
        public void Emit(Vector2 position)
        {
            if (!IsAlive || emitted) return;
            emitted = true;
            execution.Dispatch(context, position, null, 0, default, (effect, evt) => effect.OnEmit(evt));
        }
        public DamageResult Hit(EnemyActor target, bool once = false)
        {
            if (!IsAlive || target == null || (once && !hits.Add((target, target.SpawnVersion)))) return default;
            return execution.Hit(context, target);
        }
        public DamageResult HitWithDamage(EnemyActor target,float damage,DamageCriticalPolicy criticalPolicy=DamageCriticalPolicy.Live)=>
            IsAlive?execution.Hit(context,target,damage,criticalPolicy):default;
        public void End(Vector2 position, bool natural = false)
        {
            if (ended) return;
            ended = true; cancelView = null;
            execution.external.Remove(this);
            if (natural) execution.Complete(context, position); else context.Finished = true;
        }
        internal void Cancel()
        {
            if (ended) return;
            ended = true; context.Finished = true;
            var cancel = cancelView; cancelView = null;
            cancel?.Invoke();
        }
    }

    public void Activate(AttackContext context, Vector2 origin)
    { Dispatch(context, origin, null, 0, default, (effect, evt) => effect.OnAttack(evt)); }

    public void EmitLayers(AttackContext parent, Vector2 origin, float rangeOverride = 0f)
    {
        if (!Alive(parent)) return;
        foreach (var layer in parent.Recipe.bodyLayers)
        {
            var sourceShot = parent.Shot;
            if (rangeOverride > 0f) sourceShot = new AttackSnapshot(sourceShot.Direction, sourceShot.Damage,
                rangeOverride, sourceShot.Duration, sourceShot.Charge, sourceShot.ProjectileSpeedMultiplier);
            var branch = layer.Build(parent.Recipe, sourceShot);
            var fan = new List<AttackEmission>(); AttackEmissionDefinition.Fan(branch, fan);
            foreach (var entry in fan)
            {
                var chain = (Chain)parent.ChainState;
                if (parent.Depth >= chain.MaxDepth || chain.Remaining <= 0 || pending.Count + ActiveBodyCount >= Capacity)
                { SuppressedBodyCount++; LastSuppressionReason = "Shared depth/child/capacity limit"; continue; }
                Vector2 direction = Quaternion.Euler(0, 0, entry.Angle) * sourceShot.Direction;
                var shot = new AttackSnapshot(direction, sourceShot.Damage * branch.damageMultiplier,
                    sourceShot.Range, branch.lifetime, sourceShot.Charge, sourceShot.ProjectileSpeedMultiplier);
                var context = CreateContext(branch, shot, chain, parent.Depth + 1, parent.Contributions);
                chain.Remaining--;
                pending.Add(new Scheduled { Due = clock, Context = context, Origin = origin, AimOffset = entry.Angle });
                chain.AcceptedPackets.Add(new AttackEmissionPacket(branch, shot));
            }
        }
        FlushDue();
    }

    public void Emit(AttackContext context, Vector2 origin, bool channel = false)
    {
        if (!Alive(context)) return;
        var schedule = new List<AttackEmission>();
        if (context.Recipe.emission != null) context.Recipe.emission.Build(context.Recipe, context.Shot, schedule);
        else AttackEmissionDefinition.Fan(context.Recipe, schedule);
        if (schedule.Count == 0 || schedule.Count > Capacity) throw new InvalidOperationException("Emission schedule must have 1..256 entries.");
        // Validate the whole schedule before mutating the queue.
        foreach (var entry in schedule)
            if (!Finite(entry.Delay) || entry.Delay < 0f || !Finite(entry.Angle) || !Finite(entry.Offset.x) || !Finite(entry.Offset.y))
                throw new ArgumentException("Invalid emission schedule.");
        if (schedule.Count + pending.Count + ActiveBodyCount > Capacity) return;
        foreach (var entry in schedule)
        {
            var rotation = Quaternion.Euler(0, 0, entry.Angle);
            Vector2 aim = rotation * context.Shot.Direction;
            var shot = new AttackSnapshot(aim, context.Shot.Damage, context.Shot.Range,
                context.Shot.Duration, context.Shot.Charge, context.Shot.ProjectileSpeedMultiplier);
            var child = CreateContext(context.Recipe, shot, (Chain)context.ChainState, context.Depth, context.Contributions);
            float yaw = Mathf.Atan2(context.Shot.Direction.y, context.Shot.Direction.x) * Mathf.Rad2Deg;
            pending.Add(new Scheduled { Due = clock + entry.Delay, Context = child,
                Origin = origin + (Vector2)(Quaternion.Euler(0, 0, yaw) * entry.Offset), Channel = channel, AimOffset = entry.Angle });
            ((Chain)context.ChainState).AcceptedPackets.Add(new AttackEmissionPacket(context.Recipe, shot,
                (Vector2)(Quaternion.Euler(0, 0, yaw) * entry.Offset), entry.Delay));
        }
        FlushDue();
    }

    private void FlushDue()
    {
        // Callbacks can enqueue descendants, but work per tick remains bounded.
        int count = 0;
        while (!disposed && pending.Count > 0 && count++ < Capacity)
        {
            int index = -1;
            double earliest = double.PositiveInfinity;
            for (int i = 0; i < pending.Count; i++)
                if (pending[i].Due <= clock && pending[i].Due < earliest) { index = i; earliest = pending[i].Due; }
            if (index < 0) return;
            var entry = pending[index];
            pending.RemoveAt(index);
            if (!Alive(entry.Context)) continue;
            var body = new AttackBodyRuntime(entry.Context.Recipe, entry.Context.Shot, entry.Context.Shot.Direction,
                owner, layers, entry.Origin, target => Hit(entry.Context, target), entry.Channel,
                motion => { entry.Context.Motion = motion; entry.Context.HasMotion = true; });
            bodies.Add(new LiveBody { Body = body, Context = entry.Context, Born = entry.Due, AimOffset = entry.AimOffset });
            Dispatch(entry.Context, entry.Origin, null, 0, default, (effect, evt) => effect.OnEmit(evt));
        }
    }

    public void Tick(float deltaTime)
    {
        if (disposed) return;
        clock += deltaTime;
        TickBranches();
        FlushDue();
        int epoch = generation;
        for (int i = bodies.Count - 1; i >= 0; i--)
        {
            var entry = bodies[i];
            float elapsed = (float)Math.Max(0d, clock - entry.Born);
            float dt = Mathf.Max(0f, elapsed - entry.Body.Age);
            bool alive = dt <= 0f || entry.Body.Tick(dt);
            if (disposed || epoch != generation) return;
            if (!alive)
            {
                Vector2 position = entry.Body.Position;
                entry.Body.Dispose();
                bodies.RemoveAt(i);
                if (entry.Body.ExpiredNaturally) Complete(entry.Context, position);
                else entry.Context.Finished = true;
                if (disposed || epoch != generation) return;
            }
        }
    }

    public DamageResult Hit(AttackContext context, EnemyActor target,float? damageOverride=null,DamageCriticalPolicy criticalPolicy=DamageCriticalPolicy.Live)
    {
        if (!Alive(context) || target == null || target.IsDead || !target.isActiveAndEnabled) return default;
        uint version = target.SpawnVersion;
        bool grantsKillEffects = target.GrantsCombatKillEffects;
        Vector2 position = target.transform.position;
        bool carrying = context.HasCarry;
        float damage = carrying ? context.CarryDamage : damageOverride??context.Shot.Damage;
        if (!carrying)
        {
            float distance = context.Recipe.shape != null && context.Recipe.shape.DamageUsesHitPointDistance
                ? Vector2.Distance(context.HasMotion ? context.Motion.Origin : (Vector2)owner.position, position)
                : context.Motion.TravelDistance;
            damage += context.Recipe.distanceDamagePerUnit * distance;
            if (context.Recipe.ageDamageSeconds > 0f)
                damage *= context.Recipe.initialAgeDamageMultiplier * Mathf.Clamp01(1f - context.Motion.Age / context.Recipe.ageDamageSeconds);
        }
        var before = Event(context, position, target, version, default);
        foreach (var effect in carrying ? System.Array.Empty<CombatEffectRuntime>() : context.Effects)
        {
            damage = effect.ModifyDamage(before, damage);
            if (!Alive(context) || target == null || target.SpawnVersion != version || target.IsDead || !target.isActiveAndEnabled) return default;
        }
        var chain = (Chain)context.ChainState;
        if (!Finite(damage) || damage <= 0f) return default;
        var result = target.TakeDamage(new DamageContext(owner, damage, context.Shot.Direction,
            carrying && context.CarryCritical, context.Depth, context.Id, chain.Root,
            carrying ? DamageCriticalPolicy.Resolved : criticalPolicy,context.Recipe.knockbackMultiplier));
        if (context.Recipe.overkillCarry)
        {
            context.HasCarry = result.Killed && result.ResolvedDamage > result.HealthBefore;
            context.CarryDamage = Mathf.Max(0f, result.ResolvedDamage - result.HealthBefore);
            context.CarryCritical = result.WasCritical;
        }
        if (result.AppliedDamage > 0f)
        {
            Dispatch(context, position, target, version, result, (effect, evt) => effect.OnHit(evt));
            if (result.Killed && grantsKillEffects) Dispatch(context, position, target, version, result, (effect, evt) => effect.OnKill(evt));
        }
        return result;
    }
    public void Complete(AttackContext context, Vector2 position)
    {
        if (!Alive(context)) return;
        try { Dispatch(context, position, null, 0, default, (effect, evt) => effect.OnExpire(evt)); }
        finally { context.Finished = true; }
    }
    private CombatEvent Event(AttackContext context, Vector2 position, EnemyActor target, uint version, DamageResult result)
    {
        var chain = (Chain)context.ChainState;
        return new CombatEvent(owner, context.Shot, target, version, position, result, context.Id, chain.Root,
            context.Depth, effects.Time, (recipe, direction, scale) => QueueChild(context, recipe, direction, position, scale), context.Contributions, context.Motion,context.OriginKind,context.Recipe.advancedBody?.kind??AttackBranchKind.Standard,
            () => dispatchDepth > 0 && dispatchContext == context ? RetainPermit(context) : null);
    }
    private void Dispatch(AttackContext context, Vector2 position, EnemyActor target, uint version,
        DamageResult result, Action<CombatEffectRuntime, CombatEvent> callback)
    {
        if (!Alive(context)) return;
        var evt = Event(context, position, target, version, result);
        var previous = dispatchContext;
        dispatchContext = context;
        dispatchDepth++;
        try { foreach (var effect in context.Effects) { if (!Alive(context)) break; callback(effect, evt); } }
        finally { dispatchDepth--; dispatchContext = previous; }
    }
    private bool QueueChild(AttackContext parent, AttackRecipe recipe, Vector2 direction, Vector2 position, float scale)
    {
        if (dispatchDepth == 0 || dispatchContext != parent || !Alive(parent) || recipe == null || recipe.shape == null ||
            !Finite(direction.x) || !Finite(direction.y) || direction.sqrMagnitude < 0.0001f || !Finite(scale) || scale <= 0f) return false;
        var chain = (Chain)parent.ChainState;
        if (parent.Depth >= chain.MaxDepth || chain.Remaining <= 0 || pending.Count + ActiveBodyCount >= Capacity) return false;
        recipe = recipe.Copy();
        recipe.Validate();
        float damage = parent.Shot.Damage * scale * recipe.damageMultiplier;
        if (!Finite(damage) || damage <= 0f) return false;
        var shot = new AttackSnapshot(direction.normalized, damage, parent.Shot.Range,
            recipe.lifetime, parent.Shot.Charge, parent.Shot.ProjectileSpeedMultiplier);
        var child = CreateContext(recipe, shot, chain, parent.Depth + 1, parent.Contributions);
        chain.Remaining--;
        pending.Add(new Scheduled { Due = clock, Context = child, Origin = position });
        return true;
    }
    public void Cancel()
    {
        generation++;
        CancelBranches();
        pending.Clear();
        foreach (var entry in bodies) entry.Body.Dispose();
        bodies.Clear();
        var captured = external.ToArray(); external.Clear();
        foreach (var handle in captured) handle.Cancel();
    }
    public void SetChannelAim(Vector2 aim)
    {
        if (!Finite(aim.x) || !Finite(aim.y) || aim.sqrMagnitude < 0.0001f) return;
        foreach (var entry in bodies)
        {
            if (!entry.Body.IsChannel) continue;
            Vector2 direction = Quaternion.Euler(0, 0, entry.AimOffset) * aim.normalized;
            entry.Body.SetAim(direction);
            var shot = entry.Context.Shot;
            entry.Context.Shot = new AttackSnapshot(direction, shot.Damage, shot.Range, shot.Duration,
                shot.Charge, shot.ProjectileSpeedMultiplier);
        }
        foreach (var entry in pending)
        {
            if (!entry.Channel) continue;
            Vector2 direction = Quaternion.Euler(0, 0, entry.AimOffset) * aim.normalized;
            var shot = entry.Context.Shot;
            entry.Context.Shot = new AttackSnapshot(direction, shot.Damage, shot.Range, shot.Duration,
                shot.Charge, shot.ProjectileSpeedMultiplier);
        }
    }
    public void Dispose() { if (disposed) return; disposed = true; Cancel(); }
    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}
