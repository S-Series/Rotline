using UnityEngine;

[CreateAssetMenu(menuName = "Game/Items/Grants/Full Heal")]
public sealed class FullHealAcquisitionGrant : ItemAcquisitionGrantDefinition
{
    public override string GrantKind => "full-heal";
    public override string ValidateOwner(Transform owner) =>
        owner != null && owner.GetComponent<PlayerHealth>() != null ? null : "Full heal needs PlayerHealth.";
    public override void ApplyCommitted(in ItemAcquisitionContext context, ItemGrantReceipt receipt)
    {
        var health = context.Owner.GetComponent<PlayerHealth>();
        health.Heal(health.Maximum);
    }
}

