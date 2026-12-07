using System;
using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(PlayerCharacter))]
public sealed class PlayerItemInventory : MonoBehaviour
{
    [SerializeField] private List<ItemDefinition> startingItems = new();
    [SerializeField] private ItemDefinition debugItem;
    private readonly List<ItemAcquisition> items = new();
    private PlayerStats stats;
    private PlayerCombatController combat;
    private bool started;
    private bool changing;
    private bool destroying;
    public int ItemCount => items.Count;
    public IReadOnlyList<ItemAcquisition> Items => items.AsReadOnly();
    public string Error { get; private set; }
    public bool CleanupPending => (!isActiveAndEnabled && items.Exists(item => item.IsActive)) || GrantCleanupPending;
    public event Action Changed;
    private readonly ItemGrantLedger grantLedger = new();
    public string OwnershipRunId { get; } = Guid.NewGuid().ToString("N");
    private readonly List<ItemGrantReceipt> grantReceipts = new();
    public IReadOnlyList<ItemGrantReceipt> GrantReceipts => grantReceipts.AsReadOnly();
    public bool GrantCleanupPending => grantReceipts.Exists(receipt => receipt.PendingOwnershipChange.HasValue);
    public void RetryGrantCleanup()
    {
        foreach (var receipt in grantReceipts.ToArray())
            if (receipt.PendingOwnershipChange.HasValue)
                grantLedger.NotifyOwnership(receipt, receipt.PendingOwnershipChange.Value, true);
    }
    public int Count(ItemDefinition item) => item == null ? 0 : items.FindAll(entry => entry.Definition == item).Count;
    public int CountDefinition(string definitionKey) => items.FindAll(entry => entry.DefinitionKey == definitionKey).Count;

    private void Awake() { stats = GetComponent<PlayerStats>(); combat = GetComponent<PlayerCombatController>(); }
    private void Start()
    {
        started = true;
        foreach (var item in startingItems) AddItem(item);
        // Keep the saved legacy fields; their acquisitions now share inventory ownership.
        if (combat != null)
        {
            foreach (var item in combat.StartingAttackItems) AddAttackItem(item);
            foreach (var effect in combat.StartingEffects) AddEffect(effect);
        }
    }
    private void OnEnable() { if (started) ApplyChange(new List<ItemAcquisition>(items), true); }
    private void OnDisable() { if (started) RetryPendingCleanup(); }
    private void OnDestroy()
    {
        destroying = true;
        bool cleaned = !started || RetryPendingCleanup();
        foreach (var receipt in grantReceipts.ToArray())
        {
            grantLedger.NotifyOwnership(receipt, ItemOwnershipChange.Deactivated);
            grantLedger.NotifyOwnership(receipt, ItemOwnershipChange.Removed);
        }
        // Removed itself can fail: decide retained ownership only after every final notification.
        if (started && (!cleaned || GrantCleanupPending) && stats != null) stats.RetainCleanup(RetryPendingCleanup);
    }

    public bool AddItem(ItemDefinition item) => TryAcquire(item, null, out _);
    public bool AddAttackItem(AttackRecipeModifier attack) => TryAcquire(null, attack, out _);
    public bool CanAcquire(ItemDefinition item, AttackRecipeModifier additionalAttack = null) => CanChange && AcquisitionError(item, additionalAttack) == null;
    private string AcquisitionError(ItemDefinition item, AttackRecipeModifier additionalAttack)
    {
        if (item == null && additionalAttack == null) return "No item definition was supplied.";
        if (item != null && string.IsNullOrWhiteSpace(item.Id)) return "Items need a non-empty definition ID.";
        foreach (var owned in items)
            if (item != null && owned.Definition != null && owned.Definition != item && owned.Definition.Id == item.Id)
                return "Item IDs must identify one definition.";
        if (item != null && item.MaximumStacks > 0 && Count(item) >= item.MaximumStacks) return "Item stack limit reached: " + item.Id;
        var grantKinds = new HashSet<string>(StringComparer.Ordinal);
        if (item != null) foreach (var grant in item.CopyAcquisitionGrants())
        {
            if (grant == null) return "Missing acquisition grant.";
            if (string.IsNullOrWhiteSpace(grant.GrantKind) || !grantKinds.Add(grant.GrantKind)) return "Grant kinds must be non-empty and unique per acquisition.";
            string grantError = grant.ValidateOwner(transform);
            if (grantError != null) return grantError;
        }
        var counts = new Dictionary<AttackRecipeModifier, int>();
        var ids = new Dictionary<string, AttackRecipeModifier>(StringComparer.Ordinal);
        string Add(AttackRecipeModifier attack)
        {
            if (attack == null || string.IsNullOrWhiteSpace(attack.Id)) return "Attack items need non-empty IDs.";
            if (ids.TryGetValue(attack.Id, out var other) && other != attack) return "Attack IDs must identify one definition.";
            ids[attack.Id] = attack;
            counts.TryGetValue(attack, out int count); counts[attack] = ++count;
            return count > attack.MaximumStacks ? "Attack stack limit reached: " + attack.Id : null;
        }
        foreach (var owned in items) foreach (var attack in owned.AttackModifiers) { string error = Add(attack); if (error != null) return error; }
        if (item != null) foreach (var attack in item.CopyAttackModifiers()) { string error = Add(attack); if (error != null) return error; }
        if (additionalAttack != null) { string error = Add(additionalAttack); if (error != null) return error; }
        if (combat == null)
        {
            if (counts.Count > 0 || (item != null && (item.CopyCombatEffects().Length > 0 || item.CopyAttackEffects().Length > 0)))
                return "Attack items need an authored PlayerCombatController.";
        }
        else if (!combat.SupportsAttackRecipe(counts)) return "The resulting attack recipe is not supported by the equipped weapon.";
        return null;
    }
    public bool TryAcquire(ItemDefinition item, AttackRecipeModifier additionalAttack, out ItemAcquisition acquisition)
    {
        acquisition = null;
        if (!CanChange) return false;
        Error = AcquisitionError(item, additionalAttack);
        if (Error != null) return false;
        var entry = new ItemAcquisition(item, additionalAttack);
        var next = new List<ItemAcquisition>(items) { entry };
        if (!ApplyChange(next, true, entry)) return false;
        acquisition = entry;
        return true;
    }
    public bool AddEffect(AttackEffectDefinition effect)
    {
        if (!CanChange || effect == null) return false;
        foreach (var entry in items) if (entry.AttackEffects.ContainsReference(effect)) return false;
        return ApplyChange(new List<ItemAcquisition>(items) { new ItemAcquisition(null, null, effect) }, true);
    }
    public bool RemoveItem(ItemDefinition item) => RemoveLast(entry => item != null && entry.Definition == item);
    public bool RemoveAttackItem(AttackRecipeModifier attack) => RemoveLast(entry => attack != null && entry.AttackModifiers.ContainsReference(attack));
    public bool RemoveEffect(AttackEffectDefinition effect) => RemoveLast(entry => effect != null && entry.AttackEffects.ContainsReference(effect));
    public bool RemoveSource(string sourceId) => RemoveLast(entry => entry.SourceId == sourceId);
    private bool RemoveLast(Predicate<ItemAcquisition> match)
    {
        if (!CanChange) return false;
        int index = items.FindLastIndex(match);
        if (index < 0) return false;
        var next = new List<ItemAcquisition>(items);
        next.RemoveAt(index);
        return ApplyChange(next, true);
    }
    private bool CanChange => started && isActiveAndEnabled && !changing;
    public bool RetryPendingCleanup()
    {
        if (!destroying && isActiveAndEnabled) return false;
        if (changing) return false;
        bool removed = ApplyChange(new List<ItemAcquisition>(items), false);
        RetryGrantCleanup();
        return removed && !GrantCleanupPending;
    }

    private bool ApplyChange(List<ItemAcquisition> next, bool active, ItemAcquisition newlyAcquired = null)
    {
        if (changing) return false;
        changing = true;
        bool succeeded = false;
        var removed = new List<ItemAcquisition>();
        var added = new Dictionary<ItemAcquisition, ModifierScope>();
        try
        {
            using var change = stats.BeginChange();
            foreach (var entry in items)
                if (entry.IsActive && (!active || !next.Contains(entry)))
                {
                    entry.Scope.StageRemoval();
                    removed.Add(entry);
                }
            if (active) foreach (var entry in next)
                if (!entry.IsActive)
                {
                    var scope = new ModifierScope(stats);
                    foreach (var modifier in entry.Modifiers) scope.AddModifier(modifier.stat, modifier.type, modifier.amount);
                    added.Add(entry, scope);
                }
            bool hasAttackSources = next.Exists(entry => entry.AttackModifiers.Count + entry.CombatEffects.Count + entry.AttackEffects.Count > 0);
            if (active && hasAttackSources && combat == null) throw new InvalidOperationException("Attack items need an authored PlayerCombatController.");
            IReadOnlyList<ItemAcquisition> activeSources = active ? next : Array.Empty<ItemAcquisition>();
            using var prepared = combat != null ? combat.PrepareItemLoadout(activeSources) : null;
            prepared?.Commit();
            foreach (var entry in removed) { entry.Scope.CompleteRemoval(); entry.Scope = null; entry.IsActive = false; }
            foreach (var entry in added) { entry.Key.Scope = entry.Value; entry.Key.IsActive = true; }
            items.Clear(); items.AddRange(next);
            Error = null;
            change.Commit();
            succeeded = true;
        }
        catch (Exception exception) { Error = exception.Message; }
        finally { changing = false; }
        // A stat observer may disable this component during committed notifications.
        if (!destroying && succeeded && !isActiveAndEnabled && items.Exists(item => item.IsActive)) RetryPendingCleanup();
        if (succeeded) foreach (var entry in removed)
            foreach (var receipt in grantReceipts.ToArray()) if (receipt.SourceId == entry.SourceId)
            {
                grantLedger.NotifyOwnership(receipt, ItemOwnershipChange.Deactivated);
                if (!items.Contains(entry)) grantLedger.NotifyOwnership(receipt, ItemOwnershipChange.Removed);
            }
        if (succeeded && newlyAcquired != null && items.Contains(newlyAcquired))
            foreach (var grant in newlyAcquired.AcquisitionGrants)
            {
                if (!items.Contains(newlyAcquired)) break;
                var context = new ItemAcquisitionContext(newlyAcquired.SourceId, transform, this, newlyAcquired,
                    FindFirstObjectByType<SurvivalRunController>());
                var receipt = grantLedger.Deliver(context, grant, claimed =>
                { if (!grantReceipts.Contains(claimed)) grantReceipts.Add(claimed); });
                // Payout/health observers may remove or disable this exact acquisition.
                if (destroying || !items.Contains(newlyAcquired)) grantLedger.NotifyOwnership(receipt, ItemOwnershipChange.Removed);
                else if (!newlyAcquired.IsActive) grantLedger.NotifyOwnership(receipt, ItemOwnershipChange.Deactivated);
            }
        if (succeeded) foreach (var entry in added.Keys)
            if (entry.IsActive && items.Contains(entry)) foreach (var receipt in grantReceipts.ToArray())
                if (receipt.SourceId == entry.SourceId && receipt.Status == ItemGrantStatus.Delivered)
                    grantLedger.NotifyOwnership(receipt, ItemOwnershipChange.Activated);
        if (!destroying && succeeded) NotifyChanged();
        return succeeded;
    }
    private void NotifyChanged()
    {
        if (Changed == null) return;
        foreach (Action observer in Changed.GetInvocationList())
            try { observer(); } catch (Exception exception) { Debug.LogException(exception, this); }
    }
    [ContextMenu("Debug/Add Selected Item (Play Mode)")]
    private void DebugAdd() { if (Application.isPlaying) Debug.Log($"[Item] Added={AddItem(debugItem)}, Item={debugItem?.DisplayName}", this); }
    [ContextMenu("Debug/Remove Selected Item (Play Mode)")]
    private void DebugRemove() { if (Application.isPlaying) Debug.Log($"[Item] Removed={RemoveItem(debugItem)}, Item={debugItem?.DisplayName}", this); }
}

internal static class ItemContributionList
{
    internal static bool ContainsReference<T>(this IReadOnlyList<T> values, T value) where T : UnityEngine.Object
    { foreach (var entry in values) if (entry == value) return true; return false; }
}
