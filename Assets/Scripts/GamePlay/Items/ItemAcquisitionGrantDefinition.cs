using System;
using System.Collections.Generic;
using UnityEngine;

public enum ItemGrantStatus { MutationClaimed, Delivered, Uncertain }
public enum ItemOwnershipChange { Activated, Deactivated, Removed }
public readonly struct ItemAcquisitionContext
{
    public readonly string SourceId, RunId, DefinitionKey;
    public readonly Transform Owner;
    public readonly PlayerItemInventory Inventory;
    public readonly ItemAcquisition Acquisition;
    public readonly SurvivalRunController Run;
    public ItemAcquisitionContext(string sourceId, Transform owner, PlayerItemInventory inventory = null,
        ItemAcquisition acquisition = null, SurvivalRunController run = null)
    {
        SourceId = sourceId; Owner = owner; Inventory = inventory; Acquisition = acquisition; Run = run;
        RunId = inventory != null ? inventory.OwnershipRunId : "standalone";
        DefinitionKey = acquisition?.DefinitionKey;
    }
}
public sealed class ItemGrantReceipt
{
    public string SourceId { get; internal set; }
    public ItemAcquisitionGrantDefinition Definition { get; internal set; }
    public ItemGrantStatus Status { get; internal set; }
    public string Error { get; internal set; }
    public ItemAcquisitionContext Context { get; internal set; }
    public object OwnerState { get; set; }
    public bool OwnershipActive { get; internal set; }
    public bool OwnershipRemoved { get; internal set; }
    public bool RemovalRequested { get; internal set; }
    public ItemOwnershipChange? PendingOwnershipChange => Transitions.First?.Value;
    internal readonly LinkedList<ItemOwnershipChange> Transitions = new();
    internal bool ApplyingGrant, DispatchingOwnership, OwnershipBlocked, MayOwnActiveResources, DesiredActive;
    internal ItemOwnershipChange? InFlight;
}

// Grant ownership is acquisition-level. Never implement one-shot grants in OnActivated.
public abstract class ItemAcquisitionGrantDefinition : ScriptableObject
{
    public abstract string GrantKind { get; }
    public virtual string ValidateOwner(Transform owner) => null;
    public abstract void ApplyCommitted(in ItemAcquisitionContext context, ItemGrantReceipt receipt);
    // Per-acquisition state belongs to receipt.OwnerState, never mutable ScriptableObject fields.
    public virtual void OnOwnershipChanged(in ItemAcquisitionContext context, ItemGrantReceipt receipt, ItemOwnershipChange change) { }
}

public sealed class ItemGrantLedger
{
    private readonly Dictionary<(string, string), ItemGrantReceipt> receipts = new();
    public ItemGrantReceipt Deliver(string sourceId, ItemAcquisitionGrantDefinition definition, Transform owner) =>
        Deliver(new ItemAcquisitionContext(sourceId, owner), definition);
    public ItemGrantReceipt Deliver(in ItemAcquisitionContext context, ItemAcquisitionGrantDefinition definition,
        Action<ItemGrantReceipt> publishClaim = null)
    {
        if (string.IsNullOrWhiteSpace(context.SourceId) || definition == null || string.IsNullOrWhiteSpace(definition.GrantKind))
            throw new ArgumentException("Grant delivery needs source and stable kind IDs.");
        var key = (context.SourceId, definition.GrantKind);
        if (receipts.TryGetValue(key, out var old)) { publishClaim?.Invoke(old); return old; }
        // Claim before calling external code. Reentry/notification exceptions never cause blind repayment.
        var result = new ItemGrantReceipt { SourceId = context.SourceId, Context = context, Definition = definition, Status = ItemGrantStatus.MutationClaimed };
        receipts.Add(key, result);
        result.ApplyingGrant = true;
        publishClaim?.Invoke(result); // Public ownership registry precedes every external payout callback.
        try { definition.ApplyCommitted(context, result); result.Status = ItemGrantStatus.Delivered; }
        catch (Exception error) { result.Status = ItemGrantStatus.Uncertain; result.Error = error.ToString(); }
        finally { result.ApplyingGrant = false; DrainOwnership(result, false); }
        return result;
    }
    public void NotifyOwnership(ItemGrantReceipt receipt, ItemOwnershipChange change, bool retry = false)
    {
        if (retry) { DrainOwnership(receipt, true); return; }
        if (change == ItemOwnershipChange.Activated)
        {
            if (receipt.RemovalRequested || receipt.OwnershipRemoved) return;
            receipt.DesiredActive = true;
            if (!receipt.OwnershipActive || receipt.Transitions.Contains(ItemOwnershipChange.Deactivated))
                Enqueue(receipt, ItemOwnershipChange.Activated);
        }
        else
        {
            receipt.DesiredActive = false;
            DropActivations(receipt);
            if (change == ItemOwnershipChange.Removed) receipt.RemovalRequested = true;
            if (receipt.MayOwnActiveResources) Enqueue(receipt, ItemOwnershipChange.Deactivated);
            if (change == ItemOwnershipChange.Removed && !receipt.OwnershipRemoved)
                Enqueue(receipt, ItemOwnershipChange.Removed);
        }
        DrainOwnership(receipt, false);
    }
    private static void Enqueue(ItemGrantReceipt receipt, ItemOwnershipChange change)
    {
        if (receipt.InFlight != change && !receipt.Transitions.Contains(change)) receipt.Transitions.AddLast(change);
    }
    private static void DropActivations(ItemGrantReceipt receipt)
    {
        var node = receipt.Transitions.First;
        while (node != null)
        {
            var next = node.Next;
            if (node.Value == ItemOwnershipChange.Activated) receipt.Transitions.Remove(node);
            node = next;
        }
    }
    private static void DrainOwnership(ItemGrantReceipt receipt, bool retry)
    {
        if (receipt.ApplyingGrant || receipt.DispatchingOwnership || (receipt.OwnershipBlocked && !retry)) return;
        receipt.DispatchingOwnership = true;
        receipt.OwnershipBlocked = false;
        try
        {
            int remaining = 32; // Bound callbacks which repeatedly request opposing ownership states.
            while (receipt.Transitions.Count > 0 && remaining-- > 0)
            {
                var change = receipt.Transitions.First.Value;
                receipt.Transitions.RemoveFirst();
                if (change == ItemOwnershipChange.Activated && (receipt.RemovalRequested || !receipt.DesiredActive)) continue;
                if (change == ItemOwnershipChange.Removed && receipt.OwnershipRemoved) continue;
                receipt.InFlight = change;
                if (change == ItemOwnershipChange.Activated)
                { receipt.OwnershipActive = true; receipt.MayOwnActiveResources = true; }
                else receipt.OwnershipActive = false;
                bool staleActivationFailed = false;
                try
                {
                    receipt.Definition.OnOwnershipChanged(receipt.Context, receipt, change);
                    if (change == ItemOwnershipChange.Deactivated) receipt.MayOwnActiveResources = false;
                    if (change == ItemOwnershipChange.Removed)
                    { receipt.OwnershipRemoved = true; receipt.MayOwnActiveResources = false; }
                }
                catch (Exception error)
                {
                    receipt.Error = error.ToString();
                    staleActivationFailed = change == ItemOwnershipChange.Activated &&
                        (receipt.RemovalRequested || !receipt.DesiredActive);
                    if (!staleActivationFailed)
                    {
                        receipt.Transitions.AddFirst(change); // Never erase an unfinished cleanup with a later transition.
                        receipt.OwnershipBlocked = true;
                        return;
                    }
                }
                finally { receipt.InFlight = null; }
                if (staleActivationFailed)
                {
                    if (receipt.MayOwnActiveResources) Enqueue(receipt, ItemOwnershipChange.Deactivated);
                    if (receipt.RemovalRequested) Enqueue(receipt, ItemOwnershipChange.Removed);
                }
            }
            if (receipt.Transitions.Count > 0)
            { receipt.OwnershipBlocked = true; receipt.Error = "Ownership callback reentry limit reached."; }
        }
        finally { receipt.DispatchingOwnership = false; }
    }
}

