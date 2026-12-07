using System;
using System.Collections.Generic;
using UnityEngine;

// Dispatch one shared search workspace only when steering asks for an obstacle route.
internal sealed class ExpeditionNavigation
{
    internal const int WorkBudget = 512;
    private const int MaxPending = 512;
    private const int MaxCachedCells = 32768;
    private const int GoalUpdateDistance = 6;

    private readonly ExpeditionMap map;
    private readonly ExpeditionCellSearch search;
    private readonly Queue<Vector3Int> pending = new();
    private readonly HashSet<Vector3Int> requested = new();
    private readonly Dictionary<Vector3Int, RouteStep> routes = new();
    private readonly Queue<Vector3Int> cacheOrder = new();
    private Vector3Int origin, goal, requestedTarget, cursor;
    private long routeVersion;
    private bool active, publishing, publishEndpoint;

    private readonly struct RouteStep
    {
        internal readonly Vector3Int Next;
        internal readonly Vector3Int Target;
        internal readonly long Version;
        internal RouteStep(Vector3Int next, Vector3Int target, long version) { Next = next; Target = target; Version = version; }
    }

    internal int LastWork { get; private set; }
    internal int LastPops { get; private set; }
    internal int LastPublished { get; private set; }
    internal int CachedCells => routes.Count;
    internal int DiscoveredCells => search.Discovered;

    internal ExpeditionNavigation(ExpeditionMap map)
    {
        this.map = map;
        search = new ExpeditionCellSearch(map.CanNavigateEdge);
    }

    private Vector3Int Cell(Vector2 world) => NavigationGrid.WorldToGroundCell(map.Ground, world);

    internal bool IsWalkable(Vector2 world) => map.Boundary.Contains(world) && map.IsTerrainWalkable(Cell(world));

    internal Vector2 GetDirection(Vector2 world, Vector2 target)
    {
        if (!IsWalkable(world) || !map.Boundary.Contains(target)) return Vector2.zero;
        Vector3Int cell = Cell(world);
        Vector3Int targetCell = Cell(target);
        if (cell == targetCell) return (target - world).normalized;

        bool cached = routes.TryGetValue(cell, out var route);
        if (!cached || NeedsRoute(cell, targetCell, route))
            if (requested.Count < MaxPending && requested.Add(cell)) pending.Enqueue(cell);
        if (!cached || !CanFollow(cell, route)) return Vector2.zero;
        return ((Vector2)map.Ground.GetCellCenterWorld(route.Next) - world).normalized;
    }

    private bool NeedsRoute(Vector3Int cell, Vector3Int target, RouteStep route)
    {
        // An endpoint or failed request must retry even on a one-cell target move.
        if (route.Next == cell) return route.Target != target;
        return Distance(route.Target, target) >= GoalUpdateDistance || !CanFollow(cell, route);
    }

    private bool CanFollow(Vector3Int cell, RouteStep route)
    {
        if (route.Next == cell) return false;
        // A job publishes its destination first, then one acyclic chain. Across chains only
        // follow links toward the same or a newer job, so an older link cannot create a loop.
        return !routes.TryGetValue(route.Next, out var next) || next.Version >= route.Version;
    }

    internal void Update(Vector2 target)
    {
        LastWork = LastPops = LastPublished = 0;
        if (!map.Boundary.Contains(target) || (!active && pending.Count == 0)) return;
        Vector3Int targetCell = Cell(target);
        Vector3Int projected = default;
        bool projectedTarget = false, hasProjection = false;
        // Finish an admitted request even if the target moves to another cell. New jobs use its latest position.
        while (LastWork < WorkBudget)
        {
            if (!active)
            {
                if (pending.Count == 0) return;
                origin = pending.Dequeue();
                LastWork++;
                if (!map.IsTerrainWalkable(origin) || (routes.TryGetValue(origin, out var cached) && !NeedsRoute(origin, targetCell, cached)))
                {
                    requested.Remove(origin);
                    continue;
                }
                if (!projectedTarget)
                {
                    projectedTarget = true;
                    hasProjection = TryFindTarget(targetCell, out projected);
                }
                goal = projected;
                requestedTarget = targetCell;
                routeVersion++;
                if (!hasProjection || goal == origin)
                {
                    Record(origin, new RouteStep(origin, targetCell, routeVersion));
                    requested.Remove(origin);
                    continue;
                }
                search.Begin(origin, goal);
                active = true;
            }

            if (!publishing)
            {
                int used = search.Advance(WorkBudget - LastWork);
                LastWork += used;
                LastPops += used;
                if (!search.Complete) return;
                if (!search.Found)
                {
                    Record(origin, new RouteStep(origin, requestedTarget, routeVersion));
                    FinishRequest();
                    continue;
                }
                cursor = goal;
                publishing = true;
                publishEndpoint = true;
            }

            if (publishEndpoint)
            {
                if (LastWork == WorkBudget) return;
                Record(goal, new RouteStep(goal, requestedTarget, routeVersion));
                LastPublished++;
                LastWork++;
                publishEndpoint = false;
            }
            while (cursor != origin && LastWork < WorkBudget)
            {
                Vector3Int previous = search.Previous(cursor);
                Record(previous, new RouteStep(cursor, requestedTarget, routeVersion));
                cursor = previous;
                LastPublished++;
                LastWork++;
            }
            if (cursor == origin) FinishRequest();
        }
    }

    private bool TryFindTarget(Vector3Int cell, out Vector3Int target)
    {
        target = cell;
        if (map.IsTerrainWalkable(cell)) return true;
        for (int radius = 1; radius <= 3; radius++)
            for (int x = -radius; x <= radius; x++)
                for (int y = -radius; y <= radius; y++)
                {
                    if (Math.Max(Math.Abs(x), Math.Abs(y)) != radius) continue;
                    var candidate = cell + new Vector3Int(x, y, 0);
                    if (!map.IsTerrainWalkable(candidate)) continue;
                    target = candidate;
                    return true;
                }
        return false;
    }

    private void Record(Vector3Int cell, RouteStep step)
    {
        if (!routes.ContainsKey(cell))
        {
            if (routes.Count == MaxCachedCells) routes.Remove(cacheOrder.Dequeue());
            cacheOrder.Enqueue(cell);
        }
        routes[cell] = step;
    }

    private void FinishRequest()
    {
        requested.Remove(origin);
        active = false;
        publishing = false;
    }

    private static int Distance(Vector3Int a, Vector3Int b) => Math.Abs(a.x - b.x) + Math.Abs(a.y - b.y);
}
