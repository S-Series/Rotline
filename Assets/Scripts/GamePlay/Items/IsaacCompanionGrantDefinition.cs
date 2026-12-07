using System;
using System.Collections.Generic;
using UnityEngine;

public enum IsaacCompanionKind { PsyFly=0, Infestation2=1, Incubus=2, TwistedPair=3, Succubus=4, Bffs=5, HiveMind=6 }

[CreateAssetMenu(menuName = "Game/Items/Isaac/Companion Grant")]
public sealed class IsaacCompanionGrantDefinition : ItemAcquisitionGrantDefinition
{
    [SerializeField] private IsaacCompanionKind kind;
    [SerializeField] private IsaacCompanionKillEffectDefinition onKillEffect;
    public IsaacCompanionKind Kind => kind;
    public override string GrantKind => "isaac-companion:" + kind;
    public override string ValidateOwner(Transform owner)
    {
        if (!Enum.IsDefined(typeof(IsaacCompanionKind), kind)) return "Unknown companion kind.";
        var runtime = owner != null ? owner.GetComponent<IsaacPassiveRuntime>() : null;
        if (runtime == null) return "Needs the authored IsaacPassiveRuntime.";
        if (runtime.CompanionValidationError != null) return runtime.CompanionValidationError;
        return kind == IsaacCompanionKind.Infestation2 && onKillEffect == null ? "Infestation2 needs its item-local kill relay effect." : null;
    }
    public override void ApplyCommitted(in ItemAcquisitionContext context, ItemGrantReceipt receipt)
    {
        if (kind == IsaacCompanionKind.Infestation2 && (context.Acquisition == null ||
            !context.Acquisition.CombatEffects.ContainsReference(onKillEffect)))
            throw new InvalidOperationException("Infestation2 item must include its matching kill relay in combatEffects.");
        var state = context.Owner.GetComponent<IsaacPassiveRuntime>().CreateCompanionState(context, kind, onKillEffect);
        receipt.OwnerState = state;
    }
    public override void OnOwnershipChanged(in ItemAcquisitionContext context, ItemGrantReceipt receipt, ItemOwnershipChange change)
    {
        if (receipt.OwnerState is IsaacCompanionState state) state.SetOwnership(change);
    }
}

public sealed class IsaacCompanionState
{
    public readonly ItemAcquisitionContext Context;
    public readonly IsaacCompanionKind Kind;
    internal readonly IsaacPassiveRuntime Runtime;
    internal readonly IsaacCompanionKillEffectDefinition KillEffect;
    internal readonly List<CompanionUnit> Units = new();
    internal readonly HashSet<AttackEmissionBundle> SeenBundles = new();
    internal bool CancelIssued;
    internal double Clock, NextContact;
    internal float PursuitRest;
    internal int PursuitBlocks;
    public bool Active { get; private set; }
    public bool Removed { get; private set; }
    public int Interceptions { get; internal set; }
    public float PursuitRestSeconds => PursuitRest;
    public int PursuitCycleBlocks => PursuitBlocks;
    public int SpawnedSpiders { get; internal set; }
    public int RejectedSpawns { get; internal set; }
    public string LastSuppression { get; internal set; }
    public string Error { get; internal set; }
    internal IsaacCompanionState(in ItemAcquisitionContext context, IsaacCompanionKind kind,
        IsaacPassiveRuntime runtime, IsaacCompanionKillEffectDefinition killEffect)
    { Context = context; Kind = kind; Runtime = runtime; KillEffect = killEffect; }
    public void SetOwnership(ItemOwnershipChange change)
    {
        if (change == ItemOwnershipChange.Activated)
        {
            if (Removed) return;
            Active = true; CancelIssued = false;
            if (Runtime != null && Runtime.isActiveAndEnabled) Runtime.BindCompanion(this);
        }
        else
        {
            Active = false;
            Runtime?.UnbindCompanion(this);
            if (change == ItemOwnershipChange.Removed)
            { Removed = true; SeenBundles.Clear(); Runtime?.ForgetCompanion(this); }
        }
    }
}

internal sealed class CompanionUnit
{
    internal IsaacCompanionState State;
    internal int Slot;
    internal long Id;
    internal uint Lease;
    internal GameObject View;
    internal Vector3 BaseScale;
    internal Vector2 Position, Direction;
    internal EnemyActor Target;
    internal uint TargetVersion;
    internal bool Alive, Retired;
    internal float Age, Lifetime, Damage;
    internal double NextDamage;
    internal AttackExecutionPermit Authority;
    internal AttackExecutionRuntime.ExternalAttack Attack;
}

public readonly struct CompanionUnitSnapshot
{
    public readonly string SourceId;
    public readonly IsaacCompanionKind Kind;
    public readonly int Slot, ViewInstanceId;
    public readonly long UnitId;
    public readonly uint LeaseGeneration;
    public readonly Vector2 Position;
    public readonly float RemainingLife, Damage, ContactRadius, VisualScale;
    internal CompanionUnitSnapshot(CompanionUnit unit, float damage, float radius, float visualScale)
    {
        SourceId = unit.State.Context.SourceId; Kind = unit.State.Kind; Slot = unit.Slot;
        ViewInstanceId = unit.View != null ? unit.View.GetInstanceID() : 0; UnitId = unit.Id; LeaseGeneration = unit.Lease;
        Position = unit.Position; RemainingLife = unit.Lifetime > 0 ? Mathf.Max(0, unit.Lifetime - unit.Age) : float.PositiveInfinity;
        Damage = damage; ContactRadius = radius; VisualScale = visualScale;
    }
}

public readonly struct CompanionEmissionObservation
{
    public readonly string SourceId;
    public readonly IsaacCompanionKind Kind;
    public readonly int Slot;
    public readonly long RootAttackId;
    public readonly AttackBundlePhase Phase;
    public readonly Vector2 Origin;
    public readonly float DamageScale;
    public readonly AttackEmissionResult Result;
    internal CompanionEmissionObservation(CompanionUnit unit, AttackEmissionBundle bundle, float scale, AttackEmissionResult result)
    { SourceId = unit.State.Context.SourceId; Kind = unit.State.Kind; Slot = unit.Slot; RootAttackId = bundle.RootAttackId;
        Phase = bundle.Phase; Origin = unit.Position; DamageScale = scale; Result = result; }
}


