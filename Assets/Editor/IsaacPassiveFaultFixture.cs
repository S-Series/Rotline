using System;
using System.Collections.Generic;
using UnityEngine;

// Expected faults confined to in-memory tests. Product assets never use this type.
public sealed class IsaacPassiveFaultFixture : ItemAcquisitionGrantDefinition
{
    public IsaacPassiveGrantDefinition Inner;
    public bool FailAfterGrant;
    public bool FailCleanupOnce;
    public bool RemoveDuringGrant;
    public bool RemoveDuringActivation;
    private static readonly HashSet<string> failedCleanup = new();
    public override string GrantKind => Inner.GrantKind;
    public override string ValidateOwner(Transform owner) => Inner.ValidateOwner(owner);
    public override void ApplyCommitted(in ItemAcquisitionContext context, ItemGrantReceipt receipt)
    {
        Inner.ApplyCommitted(context, receipt);
        if (RemoveDuringGrant) context.Inventory.RemoveSource(context.SourceId);
        if (FailAfterGrant) throw new InvalidOperationException("Expected fault after passive grant mutation.");
    }
    public override void OnOwnershipChanged(in ItemAcquisitionContext context, ItemGrantReceipt receipt, ItemOwnershipChange change)
    {
        Inner.OnOwnershipChanged(context, receipt, change);
        if (RemoveDuringActivation && change == ItemOwnershipChange.Activated)
        {
            context.Inventory.RemoveSource(context.SourceId);
            throw new InvalidOperationException("Expected stale activation fault after exact-source removal.");
        }
        if (FailCleanupOnce && change == ItemOwnershipChange.Deactivated && failedCleanup.Add(context.SourceId))
            throw new InvalidOperationException("Expected fault after passive token cleanup.");
    }
}
