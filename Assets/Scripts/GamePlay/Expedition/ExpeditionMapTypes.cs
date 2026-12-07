using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

// Stable, serialized identities. Do not renumber or derive seed keys from display names.
public enum ExpeditionNestId { Volcano = 1, Maze = 2, Flood = 3, Colony = 4 }

public enum ExpeditionSlotId
{
    NorthwestA = 1, NorthwestB = 2, NortheastA = 3, NortheastB = 4,
    SouthwestA = 5, SouthwestB = 6, SoutheastA = 7, SoutheastB = 8,
    ChallengeNorth = 9, ChallengeEast = 10, ChallengeSouth = 11, ChallengeWest = 12,
    VolcanoDetour = 13, MazeDetour = 14, FloodDetour = 15, ColonyDetour = 16
}

public enum ExpeditionSlotKind { Field, Challenge, NestDetour }

public enum ExpeditionGroundMode { PaintedTiles = 0, Ellipse = 1 }

public readonly struct ExpeditionBoundary
{
    public Vector2 Center { get; }
    public Vector2 Radii { get; }
    public Rect Bounds => new(Center - Radii, Radii * 2);

    public ExpeditionBoundary(Vector2 center, float width)
    {
        if (!float.IsFinite(center.x) || !float.IsFinite(center.y) || !float.IsFinite(width) || width <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        Center = center;
        Radii = new Vector2(width * 0.5f, width * 0.3f);
    }

    public Vector2 Normalize(Vector2 point)
        => new((point.x - Center.x) / Radii.x, (point.y - Center.y) / Radii.y);

    public bool Contains(Vector2 point) => Radii.x > 0 && Normalize(point).sqrMagnitude <= 1;
}

[Serializable]
public sealed class ExpeditionNestAuthoring
{
    [SerializeField] internal ExpeditionNestId id;
    [SerializeField] internal Transform center;
    [SerializeField] internal Vector2 size = new(16, 12);
    [SerializeField] internal ExpeditionPatternAuthoring[] patterns = Array.Empty<ExpeditionPatternAuthoring>();
}

[Serializable]
public sealed class ExpeditionPatternAuthoring
{
    [SerializeField] internal string id;
    [SerializeField] internal bool fallback;
    [SerializeField] internal GameObject root;
    [SerializeField] internal Tilemap obstacles;
    [SerializeField] internal Transform entry;
    [SerializeField] internal Transform core;
    [SerializeField] internal Transform drop;
    [SerializeField] internal Transform[] reinforcementPoints = Array.Empty<Transform>();
}

[Serializable]
public sealed class ExpeditionSlotAuthoring
{
    [SerializeField] internal ExpeditionSlotId id;
    [SerializeField] internal ExpeditionCandidateAuthoring[] candidates = Array.Empty<ExpeditionCandidateAuthoring>();
}

[Serializable]
public sealed class ExpeditionCandidateAuthoring
{
    [SerializeField] internal string id;
    [SerializeField] internal Transform point;
}

public sealed class ExpeditionNestPlacement
{
    public ExpeditionNestId Id { get; }
    public Rect Bounds { get; }
    public string PatternId { get; }
    public GameObject PatternRoot { get; }
    public Transform EntryAnchor { get; }
    public Transform CoreAnchor { get; }
    public Transform DropAnchor { get; }
    public Vector2 Entry { get; }
    public Vector2 Core { get; }
    public Vector2 SafeDrop { get; }
    public IReadOnlyList<Vector2> ReinforcementPoints { get; }

    internal ExpeditionNestPlacement(ExpeditionNestId id, Rect bounds, ExpeditionPatternAuthoring pattern)
    {
        Id = id;
        Bounds = bounds;
        PatternId = pattern.id;
        PatternRoot = pattern.root;
        EntryAnchor = pattern.entry;
        CoreAnchor = pattern.core;
        DropAnchor = pattern.drop;
        Entry = EntryAnchor.position;
        Core = CoreAnchor.position;
        SafeDrop = DropAnchor.position;
        var points = new Vector2[pattern.reinforcementPoints.Length];
        for (int i = 0; i < points.Length; i++) points[i] = pattern.reinforcementPoints[i].position;
        ReinforcementPoints = Array.AsReadOnly(points);
    }
}

public sealed class ExpeditionSlotPlacement
{
    public ExpeditionSlotId Id { get; }
    public ExpeditionSlotKind Kind { get; }
    public string CandidateId { get; }
    public Transform Anchor { get; }
    public Vector2 Position { get; }

    internal ExpeditionSlotPlacement(ExpeditionSlotId id, ExpeditionCandidateAuthoring candidate)
    {
        Id = id;
        Kind = id <= ExpeditionSlotId.SoutheastB ? ExpeditionSlotKind.Field :
            id <= ExpeditionSlotId.ChallengeWest ? ExpeditionSlotKind.Challenge : ExpeditionSlotKind.NestDetour;
        CandidateId = candidate.id;
        Anchor = candidate.point;
        Position = candidate.point.position;
    }
}
