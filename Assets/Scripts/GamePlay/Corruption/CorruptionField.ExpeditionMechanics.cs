using UnityEngine;

public sealed partial class CorruptionField
{
    private ExpeditionFlood expeditionFlood;

    internal Vector3Int ExpeditionCell(Vector2 position) => Cell(position);
    internal Vector2 ExpeditionCellCenter(Vector3Int cell) => groundTilemap.GetCellCenterWorld(cell);

    internal bool TrySeedExpeditionCell(Vector3Int cell)
        => isActiveAndEnabled && pressure != null && pressure.IsActivePlay && TryInfect(cell);

    internal bool TryAttachFlood(ExpeditionFlood owner)
    {
        if (expeditionFlood != null && expeditionFlood != owner) return false;
        expeditionFlood = owner;
        return true;
    }

    internal void DetachFlood(ExpeditionFlood owner)
    {
        if (expeditionFlood == owner) expeditionFlood = null;
    }
}
