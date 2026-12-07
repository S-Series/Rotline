using System;
using System.Collections.Generic;
using UnityEngine;

public enum ExpeditionMeteorPhase { Idle, Warning, Falling, Impact }

[DefaultExecutionOrder(200), DisallowMultipleComponent]
public sealed class ExpeditionVolcano : ExpeditionNestMechanic
{
    [SerializeField] private ExpeditionVolcanoSettings settings;
    [SerializeField] private Transform warning;
    [SerializeField] private Transform meteor;
    [SerializeField] private Transform impact;
    private readonly List<Vector2> points = new();
    private readonly Dictionary<int, List<Vector2>> roomPoints = new();
    private VolcanoRuntimeTerrain nestTerrain;
    private ExpeditionRandom random;
    private Vector2? previousStrike;
    private int idleRoomId = -1;
    private float remaining;
    private long sequence;
    protected override ExpeditionNestId NestId => ExpeditionNestId.Volcano;
    public ExpeditionMeteorPhase Phase { get; private set; }
    public Vector2 StrikePosition { get; private set; }
    public int StrikeRoomId { get; private set; } = -1;
    public float SecondsRemaining => remaining;
    public int ResolvedStrikes { get; private set; }

    protected override bool TryBind(out string error)
    {
        error = "Assign volcano settings, saved warning/falling/impact visuals and pattern sockets.";
        if (settings == null || !settings.IsValid || warning == null || meteor == null || impact == null ||
            Corruption == null || Sockets == null) return false;
        if (Nest.PatternRoot.TryGetComponent<VolcanoRuntimeTerrain>(out var terrain) && terrain.HasNestLayout)
        {
            error = "Assign valid intermediate/core meteor intervals and reachable generated meteor sockets for both room kinds.";
            if (!settings.HasValidRoomIntervals || !TryBindRooms(terrain)) return false;
            nestTerrain = terrain;
        }
        else
        {
            error = "Selected volcano pattern has no safe saved meteor point.";
            BindSavedPoints();
            if (points.Count == 0) return false;
        }

        random = RegionRandom("meteor");
        previousStrike = null;
        ResolvedStrikes = 0;
        ResetIdle(settings.quietSeconds);
        error = null;
        return true;
    }

    private void BindSavedPoints()
    {
        var available = new List<(string Name, Vector2 Position)>();
        foreach (var point in Sockets.MeteorPoints)
        {
            if (point == null) continue;
            Vector2 position = point.position;
            if (IsSafeMeteorPosition(position)) available.Add((point.name, position));
        }
        available.Sort((a, b) =>
        {
            int byName = StringComparer.Ordinal.Compare(a.Name, b.Name);
            return byName != 0 ? byName : ComparePositions(a.Position, b.Position);
        });
        points.Clear();
        foreach (var candidate in available) if (!points.Contains(candidate.Position)) points.Add(candidate.Position);
    }

    private bool TryBindRooms(VolcanoRuntimeTerrain terrain)
    {
        roomPoints.Clear();
        bool hasIntermediate = false;
        bool hasCore = false;
        foreach (var socket in terrain.MeteorSockets)
        {
            Vector2 position = socket.Position;
            if (!terrain.TryGetZone(position, out var zone) || zone.RoomId != socket.RoomId ||
                zone.Kind != socket.Zone.Kind || zone.Depth != socket.Depth || zone.Depth <= 0 ||
                zone.Kind is not (VolcanoNestRoomKind.Intermediate or VolcanoNestRoomKind.Core) ||
                !IsSafeMeteorPosition(position)) continue;

            if (!roomPoints.TryGetValue(zone.RoomId, out var candidates))
            {
                candidates = new List<Vector2>();
                roomPoints.Add(zone.RoomId, candidates);
            }
            if (!candidates.Contains(position)) candidates.Add(position);
            hasIntermediate |= zone.Kind == VolcanoNestRoomKind.Intermediate;
            hasCore |= zone.Kind == VolcanoNestRoomKind.Core;
        }

        foreach (var candidates in roomPoints.Values) candidates.Sort(ComparePositions);
        return hasIntermediate && hasCore;
    }

    private bool IsSafeMeteorPosition(Vector2 position)
    {
        float clearance = settings.radius + settings.entranceClearance;
        Vector2 margin = Vector2.one * settings.radius;
        return Nest.Bounds.Contains(position - margin) && Nest.Bounds.Contains(position + margin) &&
            (position - Nest.Entry).sqrMagnitude >= clearance * clearance && Run.Map.IsReachable(position);
    }

    private static int ComparePositions(Vector2 a, Vector2 b)
    {
        int byX = a.x.CompareTo(b.x);
        return byX != 0 ? byX : a.y.CompareTo(b.y);
    }

    protected override void Tick(float seconds)
    {
        if (!Run.IsCoreAlive(NestId)) return;
        var candidates = points;
        if (Phase == ExpeditionMeteorPhase.Idle && nestTerrain != null && !TryGetCurrentRoomPoints(out candidates)) return;
        remaining -= seconds;
        if (remaining > 0)
        {
            if (Phase == ExpeditionMeteorPhase.Falling) Position(meteor, StrikePosition + Vector2.up * (settings.fallingHeight * remaining / settings.fallingSeconds));
            return;
        }
        // At most one transition per active tick preserves a visible warning even after a hitch.
        switch (Phase)
        {
            case ExpeditionMeteorPhase.Idle:
                int previous = candidates.Count > 1 && previousStrike.HasValue ? candidates.IndexOf(previousStrike.Value) : -1;
                int index = random.NextIndex(candidates.Count - (previous >= 0 ? 1 : 0));
                if (previous >= 0 && index >= previous) index++;
                StrikePosition = candidates[index];
                previousStrike = StrikePosition;
                StrikeRoomId = idleRoomId;
                SetPhase(ExpeditionMeteorPhase.Warning);
                remaining = settings.warningSeconds;
                break;
            case ExpeditionMeteorPhase.Warning:
                SetPhase(ExpeditionMeteorPhase.Falling);
                remaining = settings.fallingSeconds;
                break;
            case ExpeditionMeteorPhase.Falling:
                // Advance before damage dispatch. A lethal hit can synchronously end the run and release this mechanic.
                SetPhase(ExpeditionMeteorPhase.Impact);
                remaining = settings.impactSeconds;
                ResolveStrike();
                break;
            default:
                ResetIdle(settings.quietSeconds);
                break;
        }
    }

    private bool TryGetCurrentRoomPoints(out List<Vector2> candidates)
    {
        candidates = null;
        if (!nestTerrain.TryGetZone(Survival.Player.transform.position, out var zone) ||
            !roomPoints.TryGetValue(zone.RoomId, out candidates))
        {
            idleRoomId = -1;
            remaining = settings.quietSeconds;
            return false;
        }

        if (idleRoomId != zone.RoomId)
        {
            idleRoomId = zone.RoomId;
            remaining = settings.quietSeconds * QuietMultiplier(zone);
        }
        return true;
    }

    private float QuietMultiplier(VolcanoNestZone zone)
    {
        if (zone.Kind == VolcanoNestRoomKind.Core) return settings.coreQuietMultiplier;
        if (!nestTerrain.TryGetRoom(zone.RoomId, out _)) return settings.intermediateQuietMultiplier;
        // Ease toward the core pace over depths 1 through 4, with the core remaining the fastest room.
        float approach = .6f * Mathf.InverseLerp(1, 4, zone.Depth);
        return Mathf.Lerp(settings.intermediateQuietMultiplier, settings.coreQuietMultiplier, approach);
    }

    private void ResolveStrike()
    {
        ResolvedStrikes++;
        long strike = ++sequence;
        Vector3Int center = Corruption.ExpeditionCell(StrikePosition);
        int extent = Mathf.CeilToInt(settings.radius) + 1;
        float radiusSquared = settings.radius * settings.radius;
        for (int x = -extent; x <= extent; x++)
            for (int y = -extent; y <= extent; y++)
            {
                var cell = center + new Vector3Int(x, y, 0);
                Vector2 point = Corruption.ExpeditionCellCenter(cell);
                if ((point - StrikePosition).sqrMagnitude <= radiusSquared && IsInStrikeRoom(point) && !BlockedByWall(point))
                    Corruption.TrySeedExpeditionCell(cell);
            }
        Vector2 player = Survival.Player.transform.position;
        if ((player - StrikePosition).sqrMagnitude > radiusSquared || !IsInStrikeRoom(player) || BlockedByWall(player)) return;
        Survival.Health.TakeDamage(new PlayerDamageContext(settings.damage, PlayerDamageKind.Environment, this,
            "expedition:volcano", PlayerDamageTags.Explosion | PlayerDamageTags.FallingProjectile,
            $"{AlphaSession.RunId}:volcano:{GetInstanceID()}:{strike}"));
    }

    private bool IsInStrikeRoom(Vector2 point) => Inside(point) &&
        (nestTerrain == null || (nestTerrain.TryGetZone(point, out var zone) && zone.RoomId == StrikeRoomId));

    private bool BlockedByWall(Vector2 point) => Physics2D.Linecast(StrikePosition, point, 1 << 8).collider != null;

    private void SetPhase(ExpeditionMeteorPhase phase)
    {
        Phase = phase;
        Show(warning, phase is ExpeditionMeteorPhase.Warning or ExpeditionMeteorPhase.Falling, StrikePosition, settings != null ? settings.radius : 1);
        Show(meteor, phase == ExpeditionMeteorPhase.Falling, StrikePosition + Vector2.up * (settings != null ? settings.fallingHeight : 0), 1);
        Show(impact, phase == ExpeditionMeteorPhase.Impact, StrikePosition, settings != null ? settings.radius : 1);
    }

    private static void Show(Transform view, bool visible, Vector2 position, float size)
    {
        if (view == null) return;
        if (visible)
        {
            Position(view, position);
            view.localScale = Vector3.one * size;
        }
        view.gameObject.SetActive(visible);
    }

    private static void Position(Transform view, Vector2 position)
        => view.position = new Vector3(position.x, position.y, view.position.z);

    private void ResetIdle(float seconds)
    {
        idleRoomId = -1;
        StrikeRoomId = -1;
        remaining = seconds;
        SetPhase(ExpeditionMeteorPhase.Idle);
    }

    protected override void CoreBroken() => ResetIdle(0);

    protected override void Release()
    {
        CoreBroken();
        points.Clear();
        roomPoints.Clear();
        nestTerrain = null;
    }
}
