using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VolcanoNestLayout
{
    private bool TryOrganicDetour(int a, int b, bool[] hull, List<Tunnel> placed, out Tunnel chosen)
    {
        chosen = null;
        organicDetourSearches++;
        const float radius = 3.15f;
        const float maximum = radius + .65f;
        Vector2 direction = (Rooms[b].Center - Rooms[a].Center).normalized;
        Vector2 side = Vector2.Perpendicular(direction);
        foreach (float turn in new[] { 0f, .47f, -.47f })
        {
            Vector2 portA = WallPort(Rooms[a], direction + side * turn);
            Vector2 portB = WallPort(Rooms[b], -direction + side * turn);
            var path = FindOrganicDetour(portA, portB, a, b, maximum, hull, placed);
            if (path == null) continue;
            if (!TunnelFits(a, b, path, maximum + .6f, hull, placed) ||
                !SeparateGraphMouths(path, maximum, placed, 1.1f)) continue;
            var widths = new float[path.Length];
            Array.Fill(widths, radius);
            widths[0] = widths[widths.Length - 1] = maximum;
            chosen = new Tunnel { A = a, B = b, Path = path, Radius = maximum, Widths = widths, Kind = VolcanoTunnelKind.Curved };
            return true;
        }
        return false;
    }

    private Vector2[] FindOrganicDetour(Vector2 from, Vector2 to, int roomA, int roomB, float radius, bool[] hull,
        List<Tunnel> placed)
    {
        const int spacing = 3;
        const int visitLimit = 2200;
        Vector2 low = Vector2.Min(from, to) - Vector2.one * 30;
        Vector2 high = Vector2.Max(from, to) + Vector2.one * 30;
        int minX = Mathf.FloorToInt(low.x / spacing) * spacing;
        int minY = Mathf.FloorToInt(low.y / spacing) * spacing;
        int columns = Mathf.CeilToInt((high.x - minX) / spacing) + 1;
        int rows = Mathf.CeilToInt((high.y - minY) / spacing) + 1;
        int count = columns * rows;
        if (count > 12000) return null;
        var cost = new float[count];
        Array.Fill(cost, float.PositiveInfinity);
        var parent = new int[count];
        Array.Fill(parent, -1);
        var state = new byte[count];
        var closed = new bool[count];
        var frontier = new SortedSet<(float Score, int Order, int Node)>();
        int order = 0;
        int start = Mathf.RoundToInt((from.y - minY) / spacing) * columns + Mathf.RoundToInt((from.x - minX) / spacing);
        int end = Mathf.RoundToInt((to.y - minY) / spacing) * columns + Mathf.RoundToInt((to.x - minX) / spacing);
        if (!Clear(start) || !Clear(end)) return null;
        cost[start] = 0;
        frontier.Add((0, order++, start));
        int visited = 0;
        while (frontier.Count > 0 && visited < visitLimit)
        {
            var first = frontier.Min;
            frontier.Remove(first);
            int at = first.Node;
            if (closed[at]) continue;
            closed[at] = true;
            visited++;
            if (at == end)
            {
                var points = new List<Vector2> { to };
                int point = end;
                while (point != start)
                {
                    points.Add(Position(point));
                    point = parent[point];
                }
                points.Add(Position(start));
                points.Add(from);
                points.Reverse();
                return RoundDetour(points);
            }

            int x = at % columns, y = at / columns;
            foreach (var step in GraphContactSteps)
            {
                int nextX = x + step.x, nextY = y + step.y;
                if (nextX < 0 || nextY < 0 || nextX >= columns || nextY >= rows) continue;
                int next = nextY * columns + nextX;
                if (closed[next] || !Clear(next)) continue;
                float distance = step.x != 0 && step.y != 0 ? 4.242641f : spacing;
                float candidate = cost[at] + distance;
                if (candidate >= cost[next]) continue;
                cost[next] = candidate;
                parent[next] = at;
                float heuristic = Mathf.Sqrt((Position(next) - to).sqrMagnitude);
                frontier.Add((candidate + heuristic, order++, next));
            }
        }
        return null;

        Vector2 Position(int i) => new(minX + i % columns * spacing, minY + i / columns * spacing);

        bool Clear(int i)
        {
            if (i < 0 || i >= count) return false;
            if (state[i] != 0) return state[i] == 1;
            Vector2 point = Position(i);
            bool allowed = IsOrganicRoutePointClear(point, roomA, roomB, radius, hull, placed);
            state[i] = allowed ? (byte)1 : (byte)2;
            return allowed;
        }
    }

    private bool IsOrganicRoutePointClear(Vector2 point, int roomA, int roomB, float radius, bool[] hull, List<Tunnel> placed)
    {
        float margin = radius + 4.6f;
        if (!InsideInset(point + Vector2.one * margin, hull) || !InsideInset(point - Vector2.one * margin, hull) ||
            !InsideInset(point + new Vector2(margin, -margin), hull) || !InsideInset(point + new Vector2(-margin, margin), hull))
            return false;
        for (int room = 0; room < Rooms.Length; room++)
        {
            var chamber = Rooms[room];
            if (chamber == null) continue;
            if (room == roomA || room == roomB)
            {
                if (chamber.OrganicShape.Contains(point - chamber.Center, -.5f)) return false;
            }
            else if (!OrganicTunnelClearsRoom(chamber, point, point, radius + 2.6f)) return false;
        }
        foreach (var tunnel in placed)
        {
            float clearance = radius + tunnel.Radius + 1.2f;
            for (int i = 1; i < tunnel.Path.Length; i++)
                if (SegmentDistance(point, tunnel.Path[i - 1], tunnel.Path[i]) < clearance * clearance) return false;
        }
        return true;
    }

    private static Vector2[] RoundDetour(List<Vector2> points)
    {
        var corners = new List<Vector2> { points[0] };
        for (int i = 1; i < points.Count - 1; i++)
        {
            Vector2 first = (points[i] - corners[corners.Count - 1]).normalized;
            Vector2 second = (points[i + 1] - points[i]).normalized;
            if (Vector2.Dot(first, second) < .999f) corners.Add(points[i]);
        }
        corners.Add(points[points.Count - 1]);
        var smooth = new List<Vector2> { corners[0] };
        for (int i = 1; i < corners.Count - 1; i++)
        {
            Vector2 a = Vector2.Lerp(corners[i - 1], corners[i], .78f);
            Vector2 b = Vector2.Lerp(corners[i], corners[i + 1], .22f);
            smooth.Add(a);
            for (int sample = 1; sample <= 4; sample++)
            {
                float t = sample / 4f;
                smooth.Add(Vector2.Lerp(Vector2.Lerp(a, corners[i], t), Vector2.Lerp(corners[i], b, t), t));
            }
        }
        smooth.Add(corners[corners.Count - 1]);
        return smooth.ToArray();
    }
}
