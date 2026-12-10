using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

// Reads saved tilemaps, including inactive variants, without enabling components or writing tiles.
internal sealed class ExpeditionTerrain
{
    private const int MaxScannedCells = 150000;
    private const int MaxSparseWalls = 150000;
    private const int AnchorSearchBudget = 8192;
    private static readonly Vector3Int[] Steps = { Vector3Int.left, Vector3Int.right, Vector3Int.down, Vector3Int.up };
    private readonly Tilemap ground;
    private readonly ExpeditionBoundary boundary;
    private readonly HashSet<Vector3Int> floor = new();
    private readonly HashSet<Vector3Int> fixedWalls;
    private readonly float pathClearance;
    private readonly Vector2 zeroCenter;
    private readonly Vector2 cellSize;
    private readonly bool ellipseFloor;
    private HashSet<Vector3Int> land;

    internal ExpeditionTerrain(Tilemap ground, Tilemap obstacles, ExpeditionBoundary boundary, float pathClearance, ExpeditionGroundMode mode)
    {
        this.ground = ground;
        this.boundary = boundary;
        this.pathClearance = pathClearance;
        ellipseFloor = mode == ExpeditionGroundMode.Ellipse;
        var grid = ground.layoutGrid;
        if (grid == null || grid.cellLayout != GridLayout.CellLayout.Rectangle || grid.cellSwizzle != GridLayout.CellSwizzle.XYZ ||
            grid.cellGap.sqrMagnitude > 0.000001f)
            throw new ArgumentException("The expedition needs a rectangular XY Grid without cell gaps.");

        Vector3 origin = ground.GetCellCenterWorld(Vector3Int.zero);
        Vector3 x = ground.GetCellCenterWorld(Vector3Int.right) - origin;
        Vector3 y = ground.GetCellCenterWorld(Vector3Int.up) - origin;
        if (x.x < .25f || y.y < .25f || Mathf.Abs(x.y) + Mathf.Abs(y.x) + Mathf.Abs(x.z) + Mathf.Abs(y.z) > .001f)
            throw new ArgumentException("The expedition Grid must be axis-aligned, with cells at least 0.25 world units wide and high.");
        zeroCenter = origin;
        cellSize = new Vector2(x.x, y.y);
        if (ellipseFloor && (Mathf.Abs(cellSize.x - 1) > .001f || Mathf.Abs(cellSize.y - 1) > .001f))
            throw new ArgumentException("Ellipse terrain needs a 1×1 world-unit Grid to match its authored wall tiles.");

        if (!ellipseFloor)
        {
            foreach (var cell in ReadOccupied(ground))
                if (boundary.Contains(Center(cell))) floor.Add(cell);
            if (floor.Count == 0) throw new ArgumentException("No authored ground cells lie inside the ellipse.");
        }
        fixedWalls = ReadWalls(obstacles);
    }

    internal bool UsesEllipseFloor => ellipseFloor;

    // Generated terrain narrows the ellipse floor to these cells.
    internal void RestrictTo(HashSet<Vector3Int> cells) => land = cells;
    internal Vector3Int Cell(Vector2 position) => NavigationGrid.WorldToGroundCell(ground, position);
    internal Vector2 Center(Vector3Int cell) => ellipseFloor
        ? zeroCenter + new Vector2(cell.x * cellSize.x, cell.y * cellSize.y)
        : (Vector2)ground.GetCellCenterWorld(cell);

    internal HashSet<Vector3Int> ReadWalls(Tilemap tilemap)
    {
        var cells = new HashSet<Vector3Int>();
        if (tilemap == null) return cells;
        var grid = tilemap.GetComponentInParent<Grid>(true);
        if (tilemap == ground || grid == null || grid.cellLayout != GridLayout.CellLayout.Rectangle ||
            grid.cellSwizzle != GridLayout.CellSwizzle.XYZ || grid.cellGap.sqrMagnitude > .000001f)
            throw new ArgumentException($"Obstacle Tilemap {tilemap.name} must be on an aligned rectangular XY Grid.");
        if (grid != ground.layoutGrid && tilemap.transform.parent != grid.transform)
            throw new ArgumentException($"Obstacle Tilemap {tilemap.name} must be directly below its local Grid.");

        // Inactive prefab Tilemaps do not reliably expose a native layoutGrid in Edit Mode.
        // Resolve cell centers using the saved Grid and tile anchor without activating the variant.
        Vector3 WallCenter(Vector3Int cell) => tilemap.transform.TransformPoint(
            grid.CellToLocalInterpolated((Vector3)cell + tilemap.tileAnchor));
        Vector3 origin = WallCenter(Vector3Int.zero);
        Vector3 groundOrigin = ground.GetCellCenterWorld(Vector3Int.zero);
        foreach (var axis in new[] { Vector3Int.right, Vector3Int.up })
            if (((WallCenter(axis) - origin) - (ground.GetCellCenterWorld(axis) - groundOrigin)).sqrMagnitude > .000001f)
                throw new ArgumentException($"Obstacle Tilemap {tilemap.name} must use the ground cell axes and size.");
        foreach (var cell in ellipseFloor ? ReadSparseWalls(tilemap) : ReadOccupied(tilemap))
        {
            Vector3 world = WallCenter(cell);
            // Prefab pattern layers can move by whole cells with the nest center.
            var groundCell = Cell(world);
            if ((world - ground.GetCellCenterWorld(groundCell)).sqrMagnitude > .000001f)
                throw new ArgumentException($"Obstacle Tilemap {tilemap.name} must align with the ground cell centers.");
            if (tilemap.GetColliderType(cell) == Tile.ColliderType.None)
                throw new ArgumentException($"Obstacle Tilemap {tilemap.name} has a wall tile without a collider type.");
            cells.Add(groundCell);
        }
        if (cells.Count > 0 && (!tilemap.TryGetComponent<TilemapCollider2D>(out var collider) || !collider.enabled || collider.isTrigger))
            throw new ArgumentException($"Obstacle Tilemap {tilemap.name} needs an enabled, solid TilemapCollider2D.");
        return cells;
    }

    private static IEnumerable<Vector3Int> ReadSparseWalls(Tilemap tilemap)
    {
        BoundsInt bounds = tilemap.cellBounds;
        if (bounds.size.x <= 0 || bounds.size.y <= 0 || bounds.size.z <= 0) yield break;
        Vector3Int last = bounds.max - Vector3Int.one;
        int count = tilemap.GetTilesRangeCount(bounds.min, last);
        if (count > MaxSparseWalls) throw new ArgumentException($"Obstacle Tilemap {tilemap.name} exceeds the authored wall cell limit.");
        if (count == 0) yield break;
        var positions = new Vector3Int[count];
        var tiles = new TileBase[count];
        int read = tilemap.GetTilesRangeNonAlloc(bounds.min, last, positions, tiles);
        for (int i = 0; i < read; i++)
        {
            if (tiles[i] == null) continue;
            if (positions[i].z != 0) throw new ArgumentException($"Tilemap {tilemap.name} must use cell Z = 0.");
            yield return positions[i];
        }
    }

    private static IEnumerable<Vector3Int> ReadOccupied(Tilemap tilemap)
    {
        BoundsInt bounds = tilemap.cellBounds;
        if ((long)bounds.size.x * bounds.size.y * bounds.size.z > MaxScannedCells)
            throw new ArgumentException($"Tilemap {tilemap.name} exceeds the expedition validation cell limit. Compress its authored bounds.");
        foreach (var cell in bounds.allPositionsWithin)
        {
            if (!tilemap.HasTile(cell)) continue;
            if (cell.z != 0) throw new ArgumentException($"Tilemap {tilemap.name} must use cell Z = 0.");
            yield return cell;
        }
    }

    internal HashSet<Vector3Int> CombineWalls(IEnumerable<HashSet<Vector3Int>> selected)
    {
        var combined = new HashSet<Vector3Int>(fixedWalls);
        foreach (var walls in selected) combined.UnionWith(walls);
        return combined;
    }

    internal bool IsWalkable(Vector3Int cell, HashSet<Vector3Int> walls)
        => (ellipseFloor ? cell.z == 0 && boundary.Contains(Center(cell)) && (land == null || land.Contains(cell)) : floor.Contains(cell)) &&
            !walls.Contains(cell);

    // A cardinal edge between adjacent open 1-unit cells keeps the center of an enemy inside open space.
    internal bool CanNavigateEdge(Vector3Int from, Vector3Int to, HashSet<Vector3Int> walls) => IsWalkable(to, walls);

    internal bool HasClearance(Vector2 position, float radius, HashSet<Vector3Int> walls, Rect? limit = null)
        => IsClearArea(position, position, radius, walls, limit);

    private bool IsClearArea(Vector2 from, Vector2 to, float radius, HashSet<Vector3Int> walls, Rect? limit)
    {
        Vector2 extent = Vector2.one * radius;
        Vector2 min = Vector2.Min(from, to) - extent;
        Vector2 max = Vector2.Max(from, to) + extent;
        // Use a conservative swept box, including the ellipse and region boundaries.
        if (!boundary.Contains(min) || !boundary.Contains(max) ||
            !boundary.Contains(new Vector2(min.x, max.y)) || !boundary.Contains(new Vector2(max.x, min.y))) return false;
        if (limit.HasValue && (!limit.Value.Contains(min) || !limit.Value.Contains(max))) return false;

        Vector3Int first = Cell(min);
        Vector3Int last = Cell(max);
        for (int x = first.x; x <= last.x; x++)
            for (int y = first.y; y <= last.y; y++)
                if (!IsWalkable(new Vector3Int(x, y, 0), walls)) return false;
        return true;
    }

    internal HashSet<Vector3Int> Flood(Vector2 start, HashSet<Vector3Int> walls, Rect? limit = null)
    {
        var reachable = new HashSet<Vector3Int>();
        if (!boundary.Contains(start)) return reachable;
        var visited = new HashSet<Vector3Int>();
        var queue = new Queue<Vector3Int>();
        Vector3Int origin = Cell(start);
        if (!IsClearArea(start, Center(origin), pathClearance, walls, limit)) return reachable;
        queue.Enqueue(origin);
        visited.Add(origin);
        reachable.Add(origin);
        while (queue.Count > 0)
        {
            Vector3Int cell = queue.Dequeue();
            foreach (var step in Steps)
            {
                Vector3Int next = cell + step;
                if (!visited.Add(next) || !HasClearance(Center(next), pathClearance, walls, limit)) continue;
                if (!IsClearArea(Center(cell), Center(next), pathClearance, walls, limit))
                {
                    visited.Remove(next);
                    continue;
                }
                reachable.Add(next);
                queue.Enqueue(next);
            }
        }
        return reachable;
    }

    internal bool CanReach(Vector2 point, HashSet<Vector3Int> reachable, HashSet<Vector3Int> walls, Rect? limit = null)
    {
        if (!boundary.Contains(point)) return false;
        Vector3Int cell = Cell(point);
        return reachable.Contains(cell) && IsClearArea(point, Center(cell), pathClearance, walls, limit);
    }

    internal bool CanReachFromHub(Vector2 hub, Vector2 point, HashSet<Vector3Int> reachable, HashSet<Vector3Int> walls)
    {
        if (!ellipseFloor || land != null) return CanReach(point, reachable, walls);
        if (!boundary.Contains(point)) return false;
        Vector3Int from = Cell(hub);
        Vector3Int to = Cell(point);
        if (!IsClearArea(hub, Center(from), pathClearance, walls, null) ||
            !IsClearArea(point, Center(to), pathClearance, walls, null)) return false;
        if (HasDirectRoute(from, to, walls)) return true;

        var search = new ExpeditionCellSearch((a, b) => IsClearArea(Center(a), Center(b), pathClearance, walls, null));
        // Start beside the authored destination obstacles, so a local detour is found before exploring the open field.
        search.Begin(to, from);
        search.Advance(AnchorSearchBudget);
        return search.Found;
    }

    private bool HasDirectRoute(Vector3Int from, Vector3Int to, HashSet<Vector3Int> walls)
    {
        int dx = Math.Abs(to.x - from.x);
        int dy = Math.Abs(to.y - from.y);
        int sx = Math.Sign(to.x - from.x);
        int sy = Math.Sign(to.y - from.y);
        int x = 0, y = 0;
        while (from != to)
        {
            Vector3Int next = from;
            if (y == dy || (x < dx && (2L * x + 1) * dy <= (2L * y + 1) * dx)) { next.x += sx; x++; }
            else { next.y += sy; y++; }
            if (!IsClearArea(Center(from), Center(next), pathClearance, walls, null)) return false;
            from = next;
        }
        return true;
    }
}
