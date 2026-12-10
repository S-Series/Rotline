using UnityEngine;

public sealed partial class CorruptionField
{
    private ExpeditionFlood expeditionFlood;

    internal Vector3Int ExpeditionCell(Vector2 position) => Cell(position);
    internal Vector2 ExpeditionCellCenter(Vector3Int cell) => groundTilemap.GetCellCenterWorld(cell);

    // A separate view may draw the field instead of the Tilemaps, which then only hold the data.
    internal event System.Action<Vector3Int> VisualChanged;

    internal System.Collections.Generic.IEnumerable<Vector3Int> VisualCells
    {
        get
        {
            foreach (var cell in infectedSet) yield return cell;
            foreach (var cell in purifiedUntil.Keys) yield return cell;
        }
    }

    // corruption: 0 = clean, otherwise the remaining strength in (0, 1]. purified: 0 = none, 1 = fresh, fading toward 0.
    internal void ReadVisual(Vector3Int cell, out float corruption, out float purified)
    {
        corruption = remaining.TryGetValue(cell, out float strength) ? Mathf.Clamp(strength / Mathf.Max(.01f, resistancePerCell), .01f, 1) : 0;
        purified = purifiedUntil.TryGetValue(cell, out float until)
            ? Mathf.Clamp01(purifiedFadeSeconds > 0 ? (until - purifiedClock) / purifiedFadeSeconds : 1) : 0;
    }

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
