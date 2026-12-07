using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

public enum ExpeditionFloodPhase { Dry, Warning, Flooded }

[DefaultExecutionOrder(200), DisallowMultipleComponent]
public sealed class ExpeditionFlood : ExpeditionNestMechanic
{
    [SerializeField] private ExpeditionFloodSettings settings;
    private readonly Dictionary<Vector3Int, ChannelTile> tiles = new();
    private readonly Dictionary<Vector3Int, float> protectedUntil = new();
    private readonly List<Vector3Int> expired = new();
    private Tilemap channel;
    private Color savedTint;
    private float remaining, pulse;

    private readonly struct ChannelTile
    {
        internal readonly Vector3Int LocalCell;
        internal readonly Color Color;
        internal readonly TileFlags Flags;
        internal ChannelTile(Vector3Int localCell, Color color, TileFlags flags) { LocalCell = localCell; Color = color; Flags = flags; }
    }

    protected override ExpeditionNestId NestId => ExpeditionNestId.Flood;
    public ExpeditionFloodPhase Phase { get; private set; }
    public int ChannelCellCount => tiles.Count;
    public float SecondsRemaining => remaining;
    public int PulseCount { get; private set; }

    public bool IsChannelCell(Vector2 position) => IsBound && tiles.ContainsKey(Corruption.ExpeditionCell(position));
    public bool IsFloodProtected(Vector2 position) => IsBound && Protects(Corruption.ExpeditionCell(position));
    public bool IsFlooded(Vector2 position) => Phase == ExpeditionFloodPhase.Flooded && IsChannelCell(position) && !IsFloodProtected(position);

    protected override bool TryBind(out string error)
    {
        error = "Assign the flood settings and a saved channel with a separate dry bypass.";
        if (settings == null || !settings.IsValid || Corruption == null || Sockets == null || Sockets.FloodChannel == null || Sockets.FloodBypass.Count < 2) return false;
        channel = Sockets.FloodChannel;
        savedTint = channel.color;
        foreach (var collider in channel.GetComponentsInChildren<Collider2D>(true))
            if (collider.enabled && !collider.isTrigger) { error = "Flood visuals cannot block movement."; return false; }
        foreach (var local in channel.cellBounds.allPositionsWithin)
        {
            if (!channel.HasTile(local)) continue;
            Vector2 center = channel.GetCellCenterWorld(local);
            Vector3Int worldCell = Corruption.ExpeditionCell(center);
            var aligned = Corruption.ExpeditionCellCenter(worldCell);
            if (!Inside(center) || (center - aligned).sqrMagnitude > .0001f || tiles.ContainsKey(worldCell))
            { error = $"Flood tile {local} at {center} does not align with a distinct nest cell at {aligned}."; return false; }
            // The saved channel art can extend over the banks. Existing solid cells never flood or receive protection.
            if (!Run.Map.IsTerrainWalkable(worldCell)) continue;
            tiles.Add(worldCell, new ChannelTile(local, channel.GetColor(local), channel.GetTileFlags(local)));
        }
        if (tiles.Count == 0) return false;
        foreach (var waypoint in Sockets.FloodBypass)
            if (waypoint == null || !Inside(waypoint.position) || !Run.Map.IsReachable(waypoint.position) || tiles.ContainsKey(Corruption.ExpeditionCell(waypoint.position)))
            { error = "Dry bypass waypoints must be reachable and outside the channel cells."; return false; }
        if (!Corruption.TryAttachFlood(this)) { error = "A flood mechanic is already attached to the active corruption field."; return false; }

        var random = RegionRandom("flood-cycle");
        remaining = settings.quietSeconds + settings.initialStaggerSeconds * random.NextIndex(1000) / 1000f;
        PulseCount = 0;
        SetPhase(ExpeditionFloodPhase.Dry);
        error = null;
        return true;
    }

    internal bool Protects(Vector3Int cell) => IsBound && protectedUntil.TryGetValue(cell, out float until) && until > Run.ActiveSeconds;

    internal void OnCellPurified(Vector3Int cell)
    {
        if (!ActivePlay || !Run.IsCoreAlive(NestId) || !tiles.TryGetValue(cell, out var tile)) return;
        protectedUntil[cell] = Run.ActiveSeconds + settings.purifiedProtectionSeconds;
        channel.SetTileFlags(tile.LocalCell, tile.Flags & ~TileFlags.LockColor);
        channel.SetColor(tile.LocalCell, settings.protectedTileColor);
    }

    protected override void Tick(float seconds)
    {
        ExpireProtection();
        if (!Run.IsCoreAlive(NestId)) return;
        remaining -= seconds;
        if (remaining <= 0)
        {
            switch (Phase)
            {
                case ExpeditionFloodPhase.Dry:
                    SetPhase(ExpeditionFloodPhase.Warning);
                    remaining = settings.warningSeconds;
                    break;
                case ExpeditionFloodPhase.Warning:
                    SetPhase(ExpeditionFloodPhase.Flooded);
                    remaining = settings.floodSeconds;
                    SeedPulse();
                    break;
                default:
                    SetPhase(ExpeditionFloodPhase.Dry);
                    remaining = settings.quietSeconds;
                    break;
            }
        }
        else if (Phase == ExpeditionFloodPhase.Flooded && (pulse -= seconds) <= 0) SeedPulse();
    }

    private void SeedPulse()
    {
        pulse = settings.pulseSeconds;
        PulseCount++;
        foreach (var cell in tiles.Keys) Corruption.TrySeedExpeditionCell(cell);
    }

    private void ExpireProtection()
    {
        expired.Clear();
        foreach (var entry in protectedUntil) if (entry.Value <= Run.ActiveSeconds) expired.Add(entry.Key);
        foreach (var cell in expired)
        {
            protectedUntil.Remove(cell);
            Restore(tiles[cell]);
        }
    }

    private void SetPhase(ExpeditionFloodPhase phase)
    {
        Phase = phase;
        if (channel == null) return;
        channel.color = phase switch
        {
            ExpeditionFloodPhase.Warning => settings.warningColor,
            ExpeditionFloodPhase.Flooded => settings.floodColor,
            _ => savedTint
        };
    }

    private void Restore(ChannelTile tile)
    {
        channel.SetTileFlags(tile.LocalCell, tile.Flags & ~TileFlags.LockColor);
        channel.SetColor(tile.LocalCell, tile.Color);
        channel.SetTileFlags(tile.LocalCell, tile.Flags);
    }

    protected override void CoreBroken() { SetPhase(ExpeditionFloodPhase.Dry); remaining = 0; }

    protected override void Release()
    {
        if (Corruption != null) Corruption.DetachFlood(this);
        CoreBroken();
        if (channel != null)
            foreach (var cell in protectedUntil.Keys) Restore(tiles[cell]);
        protectedUntil.Clear();
        tiles.Clear();
        expired.Clear();
        channel = null;
    }
}
