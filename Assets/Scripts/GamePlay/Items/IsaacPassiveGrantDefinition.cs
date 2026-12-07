using System;
using UnityEngine;

public enum IsaacPassiveKind
{
    HolyMantle, Wafer, Pyromaniac, HostHat, Infamy, StopWatch, GnawedLeaf,
    DeadCat, BloodyLust, CrownOfLight, SteamSale, ContractFromBelow
}

[CreateAssetMenu(menuName = "Game/Items/Isaac/Passive Grant")]
public sealed class IsaacPassiveGrantDefinition : ItemAcquisitionGrantDefinition
{
    [SerializeField] private IsaacPassiveKind kind;
    public IsaacPassiveKind Kind => kind;
    public override string GrantKind => "isaac-passive:" + kind;
    public override string ValidateOwner(Transform owner)
    {
        if (!Enum.IsDefined(typeof(IsaacPassiveKind), kind)) return "Unknown passive kind.";
        if (owner == null || !owner.TryGetComponent<IsaacPassiveRuntime>(out var runtime)) return "Needs authored IsaacPassiveRuntime.";
        if (!owner.TryGetComponent<PlayerHealth>(out _) || !owner.TryGetComponent<PlayerStats>(out _)) return "Needs health and stats.";
        return kind == IsaacPassiveKind.HostHat ? runtime.CounterValidationError : null;
    }
    public override void ApplyCommitted(in ItemAcquisitionContext context, ItemGrantReceipt receipt)
    {
        var runtime = context.Owner.GetComponent<IsaacPassiveRuntime>();
        var state = runtime.CreateState(context, kind);
        receipt.OwnerState = state; // Claim acquired state before one-shot external mutations.
        runtime.InitializeGrant(state);
    }
    public override void OnOwnershipChanged(in ItemAcquisitionContext context, ItemGrantReceipt receipt, ItemOwnershipChange change)
    {
        if (receipt.OwnerState is not IsaacPassiveState state) return;
        state.SetOwnership(change);
    }
}
