using System;
using System.Collections.Generic;
using UnityEngine;

public enum VolcanoNestRoomSize { Core, Large, Medium, Small }
public enum VolcanoNestRoomRole { None, Spawn, Guard, Reward }

public readonly struct VolcanoNestRoomInfo
{
    public VolcanoNestZone Zone { get; }
    public int RoomId => Zone.RoomId;
    public VolcanoNestRoomSize SizeClass { get; }
    public VolcanoNestRoomRole Role { get; }
    public Vector2 Center { get; }
    public IReadOnlyList<int> Neighbors { get; }
    public bool IsOptionalBranch { get; }

    internal VolcanoNestRoomInfo(VolcanoNestZone zone, VolcanoNestRoomSize sizeClass, VolcanoNestRoomRole role, Vector2 center,
        IReadOnlyList<int> neighbors, bool isOptionalBranch)
    {
        Zone = zone;
        SizeClass = sizeClass;
        Role = role;
        Center = center;
        Neighbors = neighbors;
        IsOptionalBranch = isOptionalBranch;
    }
}

internal sealed partial class VolcanoNestLayout
{
    private static readonly int[] GraphEntrances = { 0, 1, 2, 3, 4 };
    private static readonly float[] GraphAngles = { 0, 51, 110, 187, 289 };
    internal VolcanoNestRoomInfo[] GraphRooms { get; private set; }

    internal static VolcanoNestLayout GenerateRoomGraph(int width, int height, bool[] allowed, ulong seed,
        Vector2 hubDirection, int spawnCount, int detourCount)
    {
        if (spawnCount is < 2 or > 4 || detourCount is < 1 or > 4)
            throw new ArgumentException("The volcano graph needs two to four spawn anchors and one to four detour anchors.");

        var structure = new ExpeditionRandom(seed);
        // Fix the envelope before any chamber or tunnel is proposed.
        bool[] hull = PlanGraphHull(width, height, allowed, ref structure);
        for (int attempt = 0; attempt < 32; attempt++)
        {
            int large = 3 + structure.NextIndex(2);
            int interiorMedium = 2 + structure.NextIndex(2);
            int small = 2 + structure.NextIndex(3);
            int firstSmall = PortalCount + interiorMedium;
            var layout = new VolcanoNestLayout(width, height, allowed, firstSmall + small + 1);
            var sizes = new VolcanoNestRoomSize[layout.Rooms.Length];
            if (!layout.PlaceGraphRooms(hull, hubDirection, large, firstSmall, sizes, ref structure)) continue;
            var links = layout.ConnectGraph(hull, firstSmall, ref structure);
            if (links == null || !layout.CarveRoomGraph(links) ||
                !layout.BuildAntHull(hull, ref structure) || !layout.TryCutPortals(ref structure, GraphEntrances) ||
                !layout.VerifyAntEntrances() || !layout.PlaceGraphAnchors(links, sizes, firstSmall, spawnCount, detourCount, ref structure))
                continue;

            // The visual apron uses the existing ash treatment and does not participate in collision or zones.
            var surface = new ExpeditionRandom(seed ^ 0xa9a071a12c86f95dUL);
            layout.PaintExteriorStain(ref surface);
            return layout;
        }
        throw new ArgumentException("No volcano graph fit its envelope with five gates and distinct room connections.");
    }

    private static bool[] PlanGraphHull(int width, int height, bool[] allowed, ref ExpeditionRandom random)
    {
        var hull = MakeInset(width, height, allowed);
        float phase = Range(ref random, 0, 2 * Mathf.PI);
        Vector2 offset = new(Range(ref random, -5, 5), Range(ref random, -4, 4));
        for (int i = 0; i < hull.Length; i++)
        {
            if (!hull[i]) continue;
            float x = (i % width - width / 2 + .5f - offset.x) / (width * .515f);
            float y = (i / width - height / 2 + .5f - offset.y) / (height * .545f);
            float angle = Mathf.Atan2(y, x);
            float rim = 1 + .075f * Mathf.Sin(3 * angle + phase) + .044f * Mathf.Cos(5 * angle - phase);
            hull[i] = x * x + y * y <= rim * rim;
        }
        return hull;
    }

    private bool PlaceGraphRooms(bool[] hull, Vector2 hubDirection, int large, int firstSmall, VolcanoNestRoomSize[] sizes,
        ref ExpeditionRandom random)
    {
        int core = Rooms.Length - 1;
        Rooms[core] = AntRoom(Vector2.zero, new Vector2(13.5f, 12.5f), ref random);
        sizes[core] = VolcanoNestRoomSize.Core;
        int firstLarge = random.NextIndex(PortalCount);
        float towardHub = Mathf.Atan2(hubDirection.y, hubDirection.x) * .2f;
        for (int i = 0; i < PortalCount; i++)
        {
            bool isLarge = (i + PortalCount - firstLarge) % PortalCount < large;
            float angle = GraphAngles[i] * Mathf.PI / 180 + towardHub + Range(ref random, -.115f, .115f);
            float radius = Range(ref random, .84f, .98f);
            Vector2 location = new(Mathf.Cos(angle) * Width * .337f * radius, Mathf.Sin(angle) * Height * .371f * radius);
            Vector2 size = isLarge ? new Vector2(Range(ref random, 16.5f, 19.5f), Range(ref random, 14.8f, 17.5f)) :
                new Vector2(Range(ref random, 12, 14.5f), Range(ref random, 11.5f, 13));
            var room = AntRoom(location, size, ref random);
            if (!RoomFits(room, i, hull)) return false;
            Rooms[i] = room;
            sizes[i] = isLarge ? VolcanoNestRoomSize.Large : VolcanoNestRoomSize.Medium;
        }

        int inner = firstSmall - PortalCount;
        float turn = Range(ref random, 0, 2 * Mathf.PI);
        for (int i = PortalCount; i < core; i++)
        {
            bool small = i >= firstSmall;
            sizes[i] = small ? VolcanoNestRoomSize.Small : VolcanoNestRoomSize.Medium;
            for (int trial = 0; trial < 48; trial++)
            {
                float angle = small ? Range(ref random, 0, 2 * Mathf.PI) :
                    turn + (i - PortalCount) * (2 * Mathf.PI / inner) + Range(ref random, -.5f, .5f);
                float radius = small ? Range(ref random, 35, 70) : Range(ref random, 33, 47);
                Vector2 location = new(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius);
                Vector2 size = small ? new Vector2(Range(ref random, 9.3f, 11), Range(ref random, 8.8f, 10.5f)) :
                    new Vector2(Range(ref random, 12, 14.5f), Range(ref random, 11.5f, 13));
                var room = AntRoom(location, size, ref random);
                if (!RoomFits(room, i, hull)) continue;
                Rooms[i] = room;
                break;
            }
            if (Rooms[i] == null) return false;
        }
        return true;
    }

    private List<Tunnel> ConnectGraph(bool[] hull, int firstSmall, ref ExpeditionRandom random)
    {
        int core = Rooms.Length - 1;
        var options = new List<(int A, int B, float Weight)>();
        for (int a = 0; a < firstSmall; a++)
        for (int b = a + 1; b <= core; b++)
        {
            if (b == core && a < PortalCount) continue;
            if (b < PortalCount && b - a != 1 && b - a != PortalCount - 1) continue;
            float length = Mathf.Sqrt((Rooms[a].Center - Rooms[b].Center).sqrMagnitude);
            if (length > (a < PortalCount && b < PortalCount ? 135 : 118)) continue;
            float coreWeight = b == core ? .59f : a < PortalCount && b >= PortalCount && b < firstSmall ? .86f : 1;
            options.Add((a, b, length * coreWeight * Range(ref random, .8f, 1.22f)));
        }
        options.Sort((a, b) =>
        {
            int result = a.Weight.CompareTo(b.Weight);
            if (result == 0) result = a.A.CompareTo(b.A);
            return result == 0 ? a.B.CompareTo(b.B) : result;
        });

        var links = new List<Tunnel>();
        var groups = new int[Rooms.Length];
        for (int i = 0; i < groups.Length; i++) groups[i] = i;
        foreach (var (a, b, _) in options)
        {
            if (b >= firstSmall && b != core || groups[a] == groups[b] ||
                !TryGraphTunnel(a, b, hull, links, ref random, out var tunnel)) continue;
            links.Add(tunnel);
            int source = groups[b], dest = groups[a];
            for (int i = 0; i < groups.Length; i++)
                if (groups[i] == source) groups[i] = dest;
            if (links.Count == firstSmall) break;
        }
        if (links.Count != firstSmall) return null;

        for (int room = firstSmall; room < core; room++)
        {
            bool found = false;
            foreach (var (a, b, _) in options)
            {
                if (b != room || !TryGraphTunnel(a, b, hull, links, ref random, out var tunnel)) continue;
                links.Add(tunnel);
                found = true;
                break;
            }
            if (!found) return null;
        }

        int optional = (core - firstSmall == 3 ? 2 : 1);
        int minExtra = core - firstSmall - optional;
        int extra = Math.Max(minExtra, 1 + random.NextIndex(3));
        for (int room = firstSmall + optional; room < core; room++)
        {
            bool found = false;
            foreach (var (a, b, _) in options)
            {
                if (b != room || RouteDistance(a, b, links) < 2 || !TryGraphTunnel(a, b, hull, links, ref random, out var tunnel))
                    continue;
                links.Add(tunnel);
                found = true;
                break;
            }
            if (!found) return null;
        }

        foreach (var (a, b, _) in options)
        {
            if (links.Count >= core + extra) break;
            if (b >= firstSmall && b != core || RouteDistance(a, b, links) < 3 ||
                !TryGraphTunnel(a, b, hull, links, ref random, out var tunnel)) continue;
            links.Add(tunnel);
        }
        return links.Count > core ? links : null;
    }

    private bool TryGraphTunnel(int a, int b, bool[] hull, List<Tunnel> placed, ref ExpeditionRandom random, out Tunnel chosen, bool expanded = false)
    {
        if (organicClusters != null) return TryOrganicTunnel(a, b, hull, placed, ref random, out chosen);
        Vector2 from = Rooms[a].Center, to = Rooms[b].Center;
        Vector2 along = (to - from).normalized, across = Vector2.Perpendicular(along);
        float maxBend = Mathf.Clamp(Mathf.Sqrt((to - from).sqrMagnitude) * .24f, 5, 18);
        for (int attempt = 0; attempt < 8; attempt++)
        {
            float bend1 = Range(ref random, -maxBend, maxBend);
            float bend2 = Range(ref random, -maxBend, maxBend);
            Vector2 bendA = Vector2.Lerp(from, to, .34f) + across * bend1;
            Vector2 bendB = Vector2.Lerp(from, to, .66f) + across * bend2;
            float radius = Range(ref random, 2.8f, expanded ? 3.9f : 3.8f);
            Vector2 portA = WallPort(Rooms[a], bendA - from);
            Vector2 portB = WallPort(Rooms[b], bendB - to);
            float gap = Vector2.Dot(portB - portA, along);
            if (gap < 5) continue;
            if (Vector2.Dot(bendA - portA, along) < 2 || Vector2.Dot(portB - bendB, along) < 2)
            {
                bendA = Vector2.Lerp(portA, portB, .3f) + across * (bend1 * .25f);
                bendB = Vector2.Lerp(portA, portB, .7f) + across * (bend2 * .25f);
            }
            var path = new[] { portA, bendA, bendB, portB };
            if (!TunnelFits(a, b, path, radius + .8f, hull, placed) || !SeparateGraphMouths(path, radius, placed, expanded ? 1.1f : .8f)) continue;
            chosen = new Tunnel { A = a, B = b, Path = path, Radius = radius };
            return true;
        }
        chosen = null;
        return false;
    }

    private static Vector2 WallPort(Room room, Vector2 direction)
    {
        if (room.OrganicShape != null) return room.Center + room.OrganicShape.Ray(direction);
        var scaled = new Vector2(direction.x / room.Radius.x, direction.y / room.Radius.y);
        float angle = Mathf.Atan2(scaled.y, scaled.x);
        float rim = 1 + .09f * Mathf.Sin(3 * angle + room.RimPhase) + .042f * Mathf.Cos(5 * angle - room.RimPhase);
        return room.Center + direction * (rim / Mathf.Sqrt(scaled.sqrMagnitude));
    }

    private static bool SeparateGraphMouths(Vector2[] path, float radius, List<Tunnel> placed, float margin)
    {
        foreach (var other in placed)
        {
            float clearance = radius + other.Radius + margin;
            float squared = clearance * clearance;
            for (int i = 1; i < path.Length; i++)
            for (int j = 1; j < other.Path.Length; j++)
            {
                Vector2 a = path[i - 1], b = path[i], p = other.Path[j - 1], q = other.Path[j];
                if (Crosses(a, b, p, q) || SegmentDistance(a, p, q) < squared || SegmentDistance(b, p, q) < squared ||
                    SegmentDistance(p, a, b) < squared || SegmentDistance(q, a, b) < squared) return false;
            }
        }
        return true;
    }

    private bool CarveRoomGraph(List<Tunnel> links, bool includeDiagonalContact = false)
    {
        int[] depths = AntDepths(links, GraphEntrances);
        int core = Rooms.Length - 1;
        if (depths[core] < 3) return false;
        for (int i = 0; i < Rooms.Length; i++)
            Rooms[i].Zone = new VolcanoNestZone(i, i == core ? VolcanoNestRoomKind.Core : VolcanoNestRoomKind.Intermediate, depths[i]);

        AntLinks = new (int A, int B)[links.Count];
        for (int i = 0; i < links.Count; i++)
        {
            var t = links[i];
            AntLinks[i] = (t.A, t.B);
            if (t.Widths != null)
            {
                CutOrganicTunnel(t, depths);
                continue;
            }
            Vector2 center = (t.Path[1] + t.Path[2]) * .5f;
            var first = new VolcanoNestZone(-1, VolcanoNestRoomKind.Passage, depths[t.A]);
            var second = new VolcanoNestZone(-1, VolcanoNestRoomKind.Passage, depths[t.B]);
            CutSegment(t.Path[0], t.Path[1], t.Radius, first, false);
            CutSegment(t.Path[1], center, t.Radius + .35f, first, false);
            CutSegment(center, t.Path[2], t.Radius + .35f, second, false);
            CutSegment(t.Path[2], t.Path[3], t.Radius, second, false);
        }
        foreach (var room in Rooms) CutRoom(room);
        // Check both the visible openings and a route with a one-cell margin on every side.
        if (!VerifyCarvedLinks(links, Open, false)) return false;
        var clearance = new bool[Open.Length];
        for (int i = 0; i < clearance.Length; i++)
        {
            if (!Open[i]) continue;
            Vector2Int cell = Cell(i);
            bool fits = true;
            for (int y = -1; fits && y <= 1; y++)
            for (int x = -1; fits && x <= 1; x++)
            {
                int n = Index(cell + new Vector2Int(x, y));
                fits = n >= 0 && Open[n];
            }
            clearance[i] = fits;
        }
        return VerifyCarvedLinks(links, clearance, false) &&
            (!includeDiagonalContact || VerifyCarvedLinks(links, clearance, true));
    }

    private bool VerifyCarvedLinks(List<Tunnel> links, bool[] walkable, bool includeDiagonalContact)
    {
        var neighbors = includeDiagonalContact ? GraphContactSteps : Steps;
        var remaining = new HashSet<(int, int)>();
        foreach (var link in links) remaining.Add((link.A, link.B));
        var seen = new bool[Open.Length];
        var component = new List<int>();
        for (int i = 0; i < Open.Length; i++)
        {
            if (!walkable[i] || seen[i]) continue;
            int room = Zones[i].RoomId;
            if (room >= 0)
            {
                foreach (var step in neighbors)
                {
                    int n = Index(Cell(i) + step);
                    if (n >= 0 && walkable[n] && Zones[n].RoomId >= 0 && Zones[n].RoomId != room) return false;
                }
                continue;
            }

            component.Clear();
            component.Add(i);
            seen[i] = true;
            int a = -1, b = -1;
            for (int j = 0; j < component.Count; j++)
            foreach (var step in neighbors)
            {
                int n = Index(Cell(component[j]) + step);
                if (n < 0 || !walkable[n] || seen[n]) continue;
                int neighbor = Zones[n].RoomId;
                if (neighbor < 0) { seen[n] = true; component.Add(n); }
                else if (a < 0) a = neighbor;
                else if (neighbor != a && b < 0) b = neighbor;
                else if (neighbor != a && neighbor != b) return false;
            }
            if (a < 0 || b < 0 || !remaining.Remove((Math.Min(a, b), Math.Max(a, b)))) return false;
        }
        return remaining.Count == 0;
    }

    private bool PlaceGraphAnchors(List<Tunnel> links, VolcanoNestRoomSize[] sizes, int firstSmall,
        int spawnCount, int detourCount, ref ExpeditionRandom random, int guardRoom = -1, bool allLargeRooms = false)
    {
        int core = Rooms.Length - 1;
        var taken = new List<Vector2> { Vector2.zero };
        if (!Pick(Rooms[core], new Vector2(4.5f, 1.5f), 2.5f, 3.8f, taken, out Drop)) return false;
        Meteors = new VolcanoNestSocket[Rooms.Length];
        for (int i = 0; i < Rooms.Length; i++)
        {
            var room = Rooms[i];
            if (!Pick(room, room.Center + Offset(3.6f, ref random), 3.35f, 3.8f, taken, out var point)) return false;
            Meteors[i] = new VolcanoNestSocket(point, room.Zone);
        }

        var large = new List<int>();
        int largeCandidates = allLargeRooms ? Rooms.Length : PortalCount;
        for (int i = 0; i < largeCandidates; i++)
            if (sizes[i] == VolcanoNestRoomSize.Large) large.Add(i);
        int firstLarge = random.NextIndex(large.Count);
        if (guardRoom < 0)
        {
            guardRoom = PortalCount;
            for (int i = PortalCount + 1; i < firstSmall; i++)
                if (Rooms[i].Zone.Depth > Rooms[guardRoom].Zone.Depth) guardRoom = i;
        }
        int[] spawnRooms = { large[firstLarge], core, guardRoom, large[(firstLarge + 1) % large.Count] };
        var roles = new VolcanoNestRoomRole[Rooms.Length];
        Spawn = new VolcanoNestSocket[spawnCount];
        for (int i = 0; i < Spawn.Length; i++)
        {
            var room = Rooms[spawnRooms[i]];
            if (!Pick(room, room.Center + Offset(4.6f, ref random), 1.65f, 3.1f, taken, out var point)) return false;
            Spawn[i] = new VolcanoNestSocket(point, room.Zone);
            roles[spawnRooms[i]] = i == 2 ? VolcanoNestRoomRole.Guard : VolcanoNestRoomRole.Spawn;
        }

        Detours = new Vector2[detourCount];
        var branch = Rooms[firstSmall];
        for (int i = 0; i < Detours.Length; i++)
            if (!Pick(branch, branch.Center + Offset(3.5f, ref random), 1.8f, 3.4f, taken, out Detours[i])) return false;
        roles[firstSmall] = VolcanoNestRoomRole.Reward;
        PublishGraphRooms(links, sizes, roles);
        return true;
    }

    private void PublishGraphRooms(List<Tunnel> links, VolcanoNestRoomSize[] sizes, VolcanoNestRoomRole[] roles)
    {
        var neighbors = new List<int>[Rooms.Length];
        for (int room = 0; room < Rooms.Length; room++) neighbors[room] = new List<int>();
        foreach (var link in links)
        {
            neighbors[link.A].Add(link.B);
            neighbors[link.B].Add(link.A);
        }

        GraphRooms = new VolcanoNestRoomInfo[Rooms.Length];
        for (int room = 0; room < Rooms.Length; room++)
        {
            neighbors[room].Sort();
            var chamber = Rooms[room];
            GraphRooms[room] = new VolcanoNestRoomInfo(chamber.Zone, sizes[room], roles[room], chamber.Center,
                neighbors[room].AsReadOnly(), sizes[room] == VolcanoNestRoomSize.Small && neighbors[room].Count == 1);
        }
    }
}
