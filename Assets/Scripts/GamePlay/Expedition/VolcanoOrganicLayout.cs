using System;
using System.Collections.Generic;
using UnityEngine;

public enum VolcanoRoomShapeKind { Ellipse, Organic, Elongated, Composite }
public enum VolcanoTunnelKind { Regular, Curved, Expanded }

public readonly struct VolcanoOrganicRoomInfo
{
    public int RoomId { get; }
    public int ClusterId { get; }
    public VolcanoRoomShapeKind Shape { get; }
    public float Rotation { get; }
    public float Aspect { get; }
    public int BlobCount { get; }
    public IReadOnlyList<Vector2> Outline { get; }

    internal VolcanoOrganicRoomInfo(int id, int cluster, VolcanoRoomShapeKind shape, float rotation, float aspect,
        int blobs, IReadOnlyList<Vector2> outline)
    {
        RoomId = id; ClusterId = cluster; Shape = shape;
        Rotation = rotation; Aspect = aspect; BlobCount = blobs; Outline = outline;
    }
}

public readonly struct VolcanoOrganicTunnelInfo
{
    public int RoomA { get; }
    public int RoomB { get; }
    public VolcanoTunnelKind Kind { get; }
    public IReadOnlyList<Vector2> Path { get; }
    public IReadOnlyList<float> HalfWidths { get; }
    public bool BetweenClusters { get; }

    internal VolcanoOrganicTunnelInfo(int a, int b, VolcanoTunnelKind kind, IReadOnlyList<Vector2> path,
        IReadOnlyList<float> widths, bool betweenClusters)
    {
        RoomA = a; RoomB = b; Kind = kind; Path = path; HalfWidths = widths; BetweenClusters = betweenClusters;
    }
}

internal sealed class OrganicRoomShape
{
    internal const int Samples = 64;
    internal readonly Vector2[] Outline;
    internal readonly float[] Radii;
    internal readonly VolcanoRoomShapeKind Kind;
    internal readonly float Rotation, Aspect;
    internal readonly int Blobs;
    internal readonly Vector2 Bounds;

    internal OrganicRoomShape(VolcanoRoomShapeKind kind, float rotation, float aspect, int blobs, float[] radii)
    {
        Kind = kind; Rotation = rotation; Aspect = aspect; Blobs = blobs; Radii = radii;
        Outline = new Vector2[Samples];
        Vector2 extent = Vector2.zero;
        for (int i = 0; i < Samples; i++)
        {
            float angle = i * (2 * Mathf.PI / Samples);
            var p = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radii[i];
            Outline[i] = p;
            extent = Vector2.Max(extent, new Vector2(Mathf.Abs(p.x), Mathf.Abs(p.y)));
        }
        Bounds = extent;
    }

    private float RadiusAt(Vector2 direction)
    {
        float angle = Mathf.Atan2(direction.y, direction.x);
        if (angle < 0) angle += 2 * Mathf.PI;
        float f = angle * (Samples / (2 * Mathf.PI));
        int first = (int)f % Samples, second = (first + 1) % Samples;
        return Radii[first] + (Radii[second] - Radii[first]) * (f - (int)f);
    }

    internal Vector2 Ray(Vector2 direction) => direction.normalized * RadiusAt(direction);

    internal bool Contains(Vector2 offset, float margin = 0)
    {
        if (offset.sqrMagnitude < .000001f) return true;
        float radius = RadiusAt(offset) + margin;
        return offset.sqrMagnitude <= radius * radius;
    }

}

internal sealed partial class VolcanoNestLayout
{
    private Vector2[] organicClusters;
    private int[] organicAssignments;
    private ExpeditionRandom organicShapeRandom;
    private int organicRoutingVariant;
    private int organicDetourSearches;
    internal VolcanoOrganicRoomInfo[] OrganicRooms { get; private set; }
    internal VolcanoOrganicTunnelInfo[] OrganicTunnels { get; private set; }
    internal int OrganicAttempts { get; private set; }
    internal int OrganicConnectionAttempts { get; private set; }

    internal static VolcanoNestLayout GenerateOrganicGraph(int width, int height, bool[] allowed, ulong seed,
        Vector2 hubDirection, int spawnCount, int detourCount)
    {
        if (spawnCount is < 2 or > 4 || detourCount is < 1 or > 4)
            throw new ArgumentException("The volcano graph needs two to four spawn anchors and one to four detour anchors.");
        var structure = new ExpeditionRandom(seed);
        var shape = new ExpeditionRandom(seed ^ 0x926ea84187145b6fUL);
        var surface = new ExpeditionRandom(seed ^ 0xa9a071a12c86f95dUL);
        bool[] hull = null;
        var storage = new VolcanoNestLayout[25];
        int networkAttempts = 0;
        for (int attempt = 0; attempt < 64; attempt++)
        {
            if (attempt % 8 == 0) hull = PlanGraphHull(width, height, allowed, ref surface);
            int approach = 5 + structure.NextIndex(2), ward = 2 + structure.NextIndex(2);
            int firstSmall = PortalCount + approach + 4 + ward;
            int count = firstSmall + 5 + structure.NextIndex(2);
            var geometry = new VolcanoNestLayout(width, height, allowed, count, false);
            var sizes = new VolcanoNestRoomSize[count];
            var tiers = new int[count];
            geometry.organicShapeRandom = new ExpeditionRandom(shape.NextUInt64());
            if (!geometry.PlaceOrganicRooms(hull, hubDirection, approach, firstSmall, sizes, tiers, ref structure)) continue;
            int optional = 2 + structure.NextIndex(2);
            var sideShape = geometry.organicShapeRandom;
            var centers = new Vector2[firstSmall];
            for (int id = 0; id < firstSmall; id++) centers[id] = geometry.Rooms[id].Center;
            // Repair corridor choices locally before replacing an otherwise valid chamber arrangement.
            for (int repair = 0; repair < 4; repair++)
            {
                networkAttempts++;
                for (int id = 0; id < firstSmall; id++) geometry.Rooms[id].Center = centers[id];
                for (int id = firstSmall; id < count - 1; id++)
                {
                    geometry.Rooms[id] = null;
                    geometry.organicAssignments[id] = -1;
                }
                geometry.organicShapeRandom = sideShape;
                geometry.organicRoutingVariant = repair;
                geometry.organicDetourSearches = 0;
                var connection = new ExpeditionRandom(structure.NextUInt64());
                if (repair >= 2) geometry.RepairOrganicBlockers(hull, firstSmall, tiers, sizes, ref connection);
                var links = geometry.ConnectComplexRooms(hull, firstSmall, optional, tiers, ref connection);
                if (links == null || !geometry.HasOrganicContrast(links)) continue;
                var layout = storage[count];
                if (layout == null) storage[count] = layout = new VolcanoNestLayout(width, height, allowed, count);
                else layout.ClearComplexMasks();
                Array.Copy(geometry.Rooms, layout.Rooms, count);
                layout.organicClusters = geometry.organicClusters;
                layout.organicAssignments = geometry.organicAssignments;
                if (!layout.CarveRoomGraph(links, true) || layout.Rooms[count - 1].Zone.Depth < 5 ||
                    !layout.BuildAntHull(hull, ref connection) || !layout.OpenComplexEntrances(ref connection)) continue;
                int guard = layout.ChooseCoreApproachGuard(links, sizes);
                if (guard < 0 || !layout.PlaceGraphAnchors(links, sizes, firstSmall, spawnCount, detourCount, ref connection, guard, allLargeRooms: true) ||
                    !layout.KeepsCombatSpace(sizes) || !layout.VerifyOrganicChambers(sizes)) continue;
                layout.PaintExteriorStain(ref surface, true);
                layout.PublishOrganic(links);
                layout.OrganicAttempts = attempt + 1;
                layout.OrganicConnectionAttempts = networkAttempts;
                return layout;
            }
        }
        throw new ArgumentException("No clustered volcano fit safe room outlines, independent corridors and five exterior gates.");
    }

    private bool GrowOrganicTree(int root, int firstSmall, List<(int A, int B, float Weight)> choices, bool[] hull,
        List<Tunnel> links, ref ExpeditionRandom random)
    {
        var joined = new bool[Rooms.Length];
        joined[root] = true;
        while (links.Count < firstSmall)
        {
            bool attached = false;
            foreach (var (a, b, _) in choices)
            {
                if (joined[a] == joined[b] || !TryOrganicTunnel(a, b, hull, links, ref random, out var tunnel)) continue;
                links.Add(tunnel);
                joined[a] = joined[b] = true;
                attached = true;
                break;
            }
            if (!attached) return false;
        }
        return true;
    }

    private void RepairOrganicBlockers(bool[] hull, int firstSmall, int[] tiers, VolcanoNestRoomSize[] sizes,
        ref ExpeditionRandom random)
    {
        int core = Rooms.Length - 1;
        var blocked = new int[firstSmall];
        for (int a = 0; a < firstSmall; a++)
        for (int b = a + 1; b <= core; b++)
        {
            if (b >= firstSmall && b != core || b < PortalCount || Math.Abs(tiers[a] - tiers[b]) > 1) continue;
            Vector2 from = WallPort(Rooms[a], Rooms[b].Center - Rooms[a].Center);
            Vector2 to = WallPort(Rooms[b], Rooms[a].Center - Rooms[b].Center);
            for (int room = PortalCount; room < firstSmall; room++)
            {
                if (room == a || room == b || sizes[room] != VolcanoNestRoomSize.Medium) continue;
                if (!OrganicTunnelClearsRoom(Rooms[room], from, to, 6)) blocked[room]++;
            }
        }
        // Move the strongest obstruction inside its existing cluster, preserving its shape and ownership.
        for (int change = 0; change < 2; change++)
        {
            int candidate = -1;
            for (int room = PortalCount; room < firstSmall; room++)
                if (blocked[room] > 0 && (candidate < 0 || blocked[room] > blocked[candidate])) candidate = room;
            if (candidate < 0) return;
            blocked[candidate] = 0;
            var chamber = Rooms[candidate];
            Vector2 original = chamber.Center;
            for (int trial = 0; trial < 24; trial++)
            {
                float angle = Range(ref random, 0, 2 * Mathf.PI);
                float distance = Range(ref random, 7, 18);
                Vector2 point = original + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * distance;
                int cluster = organicAssignments[candidate];
                if (cluster >= 0 && (point - organicClusters[cluster]).sqrMagnitude > 80 * 80) continue;
                chamber.Center = point;
                if (RoomFits(chamber, candidate, hull, 2.6f)) break;
                chamber.Center = original;
            }
        }
    }

    private bool HasOrganicContrast(List<Tunnel> links)
    {
        var groups = new int[organicClusters.Length];
        foreach (int cluster in organicAssignments)
            if (cluster >= 0) groups[cluster]++;
        int smallest = int.MaxValue, largest = 0;
        foreach (int size in groups)
        {
            if (size < 2) return false;
            smallest = Math.Min(smallest, size);
            largest = Math.Max(largest, size);
        }
        if (largest - smallest < 2) return false;
        float local = 0, remote = 0;
        int localCount = 0, remoteCount = 0;
        foreach (var link in links)
        {
            int a = organicAssignments[link.A], b = organicAssignments[link.B];
            if (a < 0 || b < 0) continue;
            float distance = 0;
            for (int i = 1; i < link.Path.Length; i++) distance += Mathf.Sqrt((link.Path[i] - link.Path[i - 1]).sqrMagnitude);
            if (a == b) { local += distance; localCount++; }
            else { remote += distance; remoteCount++; }
        }
        return localCount >= 2 && remoteCount >= 1 && remote / remoteCount >= local / localCount * 1.25f;
    }

    private bool PlaceOrganicRooms(bool[] hull, Vector2 towardHub, int approachCount, int firstSmall,
        VolcanoNestRoomSize[] sizes, int[] tiers, ref ExpeditionRandom random)
    {
        int core = Rooms.Length - 1;
        int clusterRoll = random.NextIndex(100);
        organicClusters = new Vector2[clusterRoll < 12 ? 2 : clusterRoll < 56 ? 3 : 4];
        organicAssignments = new int[Rooms.Length];
        Array.Fill(organicAssignments, -1);
        float phase = Range(ref random, 0, 2 * Mathf.PI);
        for (int c = 0; c < organicClusters.Length; c++)
        {
            bool placed = false;
            for (int trial = 0; trial < 40; trial++)
            {
                float angle = phase + c * (2 * Mathf.PI / organicClusters.Length) + Range(ref random, -.48f, .48f);
                float radius = Range(ref random, 62, 108);
                var center = new Vector2(Mathf.Cos(angle) * radius * 1.15f, Mathf.Sin(angle) * radius * .83f);
                if (!InsideInset(center, hull)) continue;
                bool separate = true;
                for (int other = 0; other < c; other++)
                    if ((organicClusters[other] - center).sqrMagnitude < 72 * 72) separate = false;
                if (!separate) continue;
                organicClusters[c] = center;
                placed = true; break;
            }
            if (!placed) return false;
        }

        sizes[core] = VolcanoNestRoomSize.Core;
        tiers[core] = 4;
        Rooms[core] = MakeOrganicRoom(Vector2.zero, sizes[core]);
        float rotate = Mathf.Atan2(towardHub.y, towardHub.x) * .24f;
        int firstLargeEntry = random.NextIndex(PortalCount);
        for (int i = 0; i < PortalCount; i++)
        {
            sizes[i] = (i + PortalCount - firstLargeEntry) % PortalCount < 3 ?
                VolcanoNestRoomSize.Large : VolcanoNestRoomSize.Medium;
            float angle = GraphAngles[i] * Mathf.PI / 180 + rotate;
            bool placed = false;
            var room = MakeOrganicRoom(Vector2.zero, sizes[i]);
            for (int trial = 0; trial < 90; trial++)
            {
                float a = angle + Range(ref random, -.30f, .30f);
                float r = Range(ref random, .65f, 1.03f);
                room.Center = new Vector2(Mathf.Cos(a) * Width * .375f * r, Mathf.Sin(a) * Height * .369f * r);
                if (!RoomFits(room, i, hull, 2.6f)) continue;
                Rooms[i] = room; placed = true; break;
            }
            if (!placed) return false;
        }

        int firstMiddle = PortalCount + approachCount, firstWard = firstMiddle + 4;
        var interiorLarge = new HashSet<int>();
        int largeCount = 1 + random.NextIndex(2);
        while (interiorLarge.Count < largeCount) interiorLarge.Add(PortalCount + random.NextIndex(firstWard - PortalCount));
        int cursor = random.NextIndex(organicClusters.Length);
        if (!PlaceSet(firstWard, firstSmall, 3, 26, 67, ref random) ||
            !PlaceSet(firstMiddle, firstWard, 2, 48, 115, ref random) ||
            !PlaceSet(PortalCount, firstMiddle, 1, 73, 165, ref random)) return false;
        for (int i = firstSmall; i < core; i++) sizes[i] = VolcanoNestRoomSize.Small;
        return true;

        bool PlaceSet(int first, int end, int tier, float low, float high, ref ExpeditionRandom rng)
        {
            for (int id = first; id < end; id++)
            {
                sizes[id] = interiorLarge.Contains(id) ? VolcanoNestRoomSize.Large : VolcanoNestRoomSize.Medium;
                tiers[id] = tier;
                // Unequal seed-derived quotas favor some clusters across every depth band.
                int preferred = rng.NextIndex(100) < 58 ? cursor : rng.NextIndex(organicClusters.Length);
                var room = MakeOrganicRoom(Vector2.zero, sizes[id]);
                bool placed = false;
                for (int trial = 0; trial < 160; trial++)
                {
                    int cluster = trial < 90 ? preferred : rng.NextIndex(organicClusters.Length);
                    Vector2 hub = organicClusters[cluster];
                    float angle = Range(ref rng, 0, 2 * Mathf.PI);
                    float radius = Range(ref rng, 13, trial < 90 ? 54 : 74);
                    Vector2 center = hub + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                    float radial = Mathf.Sqrt(center.sqrMagnitude);
                    if (radial < low || radial > high) continue;
                    room.Center = center;
                    if (!RoomFits(room, id, hull, 2.6f)) continue;
                    Rooms[id] = room;
                    organicAssignments[id] = cluster;
                    placed = true; break;
                }
                if (!placed) return false;
                if (rng.NextIndex(100) < 38) cursor = (cursor + 1) % organicClusters.Length;
            }
            return true;
        }
    }

    private Room MakeOrganicRoom(Vector2 center, VolcanoNestRoomSize size)
    {
        int roll = organicShapeRandom.NextIndex(100);
        var kind = roll < 25 ? VolcanoRoomShapeKind.Ellipse : roll < 60 ? VolcanoRoomShapeKind.Organic :
            roll < 80 ? VolcanoRoomShapeKind.Elongated : VolcanoRoomShapeKind.Composite;
        float aspect = kind == VolcanoRoomShapeKind.Elongated ? Range(ref organicShapeRandom, 1.65f, 2.25f) :
            Range(ref organicShapeRandom, 1.03f, 1.48f);
        float rotation = Range(ref organicShapeRandom, 0, 2 * Mathf.PI);
        float phase = Range(ref organicShapeRandom, 0, 2 * Mathf.PI);
        int blobs = kind == VolcanoRoomShapeKind.Composite ? 2 + organicShapeRandom.NextIndex(2) : 1;
        var radii = new float[OrganicRoomShape.Samples];
        var blobAngle = new float[blobs];
        var blobOffset = new float[blobs];
        for (int i = 0; i < blobs; i++)
        {
            blobAngle[i] = Range(ref organicShapeRandom, 0, 2 * Mathf.PI);
            blobOffset[i] = i == 0 ? 0 : Range(ref organicShapeRandom, .3f, .68f);
        }
        for (int i = 0; i < radii.Length; i++)
        {
            float angle = i * (2 * Mathf.PI / radii.Length) - rotation;
            float x = Mathf.Cos(angle), y = Mathf.Sin(angle);
            float reach = 1 / Mathf.Sqrt(x * x / aspect + y * y * aspect);
            if (kind == VolcanoRoomShapeKind.Organic)
                reach *= 1 + .17f * Mathf.Sin(angle + phase) + .105f * Mathf.Cos(2 * angle - phase);
            if (kind == VolcanoRoomShapeKind.Composite)
            {
                reach *= .84f;
                for (int b = 1; b < blobs; b++)
                {
                    float projection = Mathf.Cos(angle - blobAngle[b]) * blobOffset[b];
                    float perpendicular = blobOffset[b] * blobOffset[b] - projection * projection;
                    float radial = projection + Mathf.Sqrt(Mathf.Max(0, .78f * .78f - perpendicular));
                    reach = Mathf.Max(reach, radial);
                }
            }
            float rim = 1 + .035f * Mathf.Sin(3 * angle + phase);
            radii[i] = reach * rim;
        }
        float area = 0;
        for (int i = 0; i < radii.Length; i++) area += radii[i] * radii[(i + 1) % radii.Length];
        area *= Mathf.Sin(2 * Mathf.PI / radii.Length) * .5f;
        float target = size switch
        {
            VolcanoNestRoomSize.Core => Range(ref organicShapeRandom, 610, 660),
            VolcanoNestRoomSize.Large => Range(ref organicShapeRandom, 1010, 1180),
            VolcanoNestRoomSize.Medium => Range(ref organicShapeRandom, 595, 680),
            _ => Range(ref organicShapeRandom, 355, 405)
        };
        float scale = Mathf.Sqrt(target / area);
        for (int i = 0; i < radii.Length; i++) radii[i] *= scale;
        var shape = new OrganicRoomShape(kind, rotation, aspect, blobs, radii);
        return new Room { Center = center, Radius = shape.Bounds / 1.12f, OrganicShape = shape };
    }

    private bool OrganicRoomFits(Room room, int id, bool[] inset, float separation)
    {
        var shape = room.OrganicShape;
        foreach (var point in shape.Outline)
        {
            Vector2 p = room.Center + point;
            float margin = 5.7f;
            if (!InsideInset(p + Vector2.one * margin, inset) || !InsideInset(p - Vector2.one * margin, inset) ||
                !InsideInset(p + new Vector2(margin, -margin), inset) || !InsideInset(p + new Vector2(-margin, margin), inset)) return false;
        }
        foreach (var other in Rooms)
        {
            if (other == null || ReferenceEquals(other, room)) continue;
            Vector2 delta = room.Center - other.Center;
            Vector2 ext = shape.Bounds + other.OrganicShape.Bounds + Vector2.one * (separation + 2);
            if (Mathf.Abs(delta.x) > ext.x || Mathf.Abs(delta.y) > ext.y) continue;
            foreach (var p in shape.Outline)
                if (other.OrganicShape.Contains(delta + p, separation + 1.5f)) return false;
            foreach (var p in other.OrganicShape.Outline)
                if (shape.Contains(p - delta, separation + 1.5f)) return false;
        }
        return true;
    }

    private void CutOrganicRoom(Room room)
    {
        Vector2 extent = room.OrganicShape.Bounds + Vector2.one;
        var low = Vector2Int.FloorToInt(room.Center - extent);
        var high = Vector2Int.CeilToInt(room.Center + extent);
        for (int y = low.y; y <= high.y; y++)
        for (int x = low.x; x <= high.x; x++)
        {
            var cell = new Vector2Int(x, y);
            int i = Index(cell);
            if (i < 0 || !Allowed[i] || !room.OrganicShape.Contains(Center(cell) - room.Center)) continue;
            Open[i] = true;
            Zones[i] = room.Zone;
        }
    }

    private bool PlaceOrganicSideChamber(int id, int firstSmall, bool leaf, bool[] hull, List<Tunnel> links, int[] tiers,
        ref ExpeditionRandom random)
    {
        var choices = new List<(int Room, float Weight)>();
        var room = MakeOrganicRoom(Vector2.zero, VolcanoNestRoomSize.Small);
        for (int trial = 0; trial < 160; trial++)
        {
            int cluster = trial < 100 ? random.NextIndex(organicClusters.Length) : -1;
            float angle = Range(ref random, 0, 2 * Mathf.PI);
            float spread = Range(ref random, 30, 77);
            Vector2 center = cluster < 0 ?
                new Vector2(Mathf.Cos(angle) * Width * .39f, Mathf.Sin(angle) * Height * .35f) * Range(ref random, .45f, 1.08f) :
                organicClusters[cluster] + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * spread;
            room.Center = center;
            if (!RoomFits(room, id, hull, 2.6f) || !FitsAsideFromTunnels(room, links)) continue;
            choices.Clear();
            for (int other = 0; other < firstSmall; other++)
            {
                float length = Mathf.Sqrt((Rooms[other].Center - center).sqrMagnitude);
                if (length < Width * .32f) choices.Add((other, length * Range(ref random, .8f, 1.15f)));
            }
            choices.Sort((a, b) => a.Weight != b.Weight ? a.Weight.CompareTo(b.Weight) : a.Room.CompareTo(b.Room));
            Rooms[id] = room;
            organicAssignments[id] = cluster;
            foreach (var (a, _) in choices)
            {
                if (!TryOrganicTunnel(a, id, hull, links, ref random, out var first)) continue;
                links.Add(first);
                if (leaf) return true;
                foreach (var (b, _) in choices)
                {
                    if (a == b || Math.Abs(tiers[a] - tiers[b]) > 1 || !TryOrganicTunnel(b, id, hull, links, ref random, out var second))
                        continue;
                    links.Add(second); return true;
                }
                links.RemoveAt(links.Count - 1);
            }
            Rooms[id] = null;
        }
        return false;
    }

    private bool TryOrganicTunnel(int a, int b, bool[] hull, List<Tunnel> placed, ref ExpeditionRandom random, out Tunnel chosen)
    {
        Vector2 from = Rooms[a].Center, to = Rooms[b].Center;
        Vector2 direction = (to - from).normalized, tangent = Vector2.Perpendicular(direction);
        bool distant = (to - from).sqrMagnitude > 75 * 75;
        var kind = random.NextIndex(100) < (distant ? 70 : 25) ? VolcanoTunnelKind.Curved :
            random.NextIndex(100) < 35 ? VolcanoTunnelKind.Expanded : VolcanoTunnelKind.Regular;
        for (int trial = 0; trial < 10; trial++)
        {
            float bend = kind == VolcanoTunnelKind.Curved ? Range(ref random, -20, 20) : Range(ref random, -5, 5);
            Vector2 portA = WallPort(Rooms[a], to - from + tangent * bend);
            Vector2 portB = WallPort(Rooms[b], from - to + tangent * bend);
            if (Vector2.Dot(portB - portA, direction) < 5) continue;
            float baseWidth = Range(ref random, 2.95f, 4.05f);
            float widest = kind == VolcanoTunnelKind.Expanded ? baseWidth + Range(ref random, .8f, 1.65f) : baseWidth + .2f;
            const int pieces = 8;
            var path = new Vector2[pieces + 1];
            var widths = new float[pieces + 1];
            for (int i = 0; i <= pieces; i++)
            {
                float t = i / (float)pieces;
                path[i] = Vector2.Lerp(portA, portB, t) + tangent * (Mathf.Sin(Mathf.PI * t) * bend);
                float expansion = Mathf.Sin(Mathf.PI * t);
                widths[i] = baseWidth + (widest - baseWidth) * expansion;
                if (i == 0 || i == pieces) widths[i] = baseWidth + .65f;
            }
            float maximum = Mathf.Max(widest, baseWidth + .65f);
            if (!TunnelFits(a, b, path, maximum + .6f, hull, placed) || !SeparateGraphMouths(path, maximum, placed, 1.1f)) continue;
            chosen = new Tunnel { A = a, B = b, Path = path, Radius = maximum, Widths = widths, Kind = kind };
            return true;
        }
        chosen = null;
        return organicRoutingVariant == 3 && organicDetourSearches < 6 &&
            TryOrganicDetour(a, b, hull, placed, out chosen);
    }

    private void CutOrganicTunnel(Tunnel tunnel, int[] depths)
    {
        int last = tunnel.Path.Length - 1;
        for (int segment = 0; segment < last; segment++)
        {
            Vector2 a = tunnel.Path[segment], b = tunnel.Path[segment + 1];
            float length = Mathf.Sqrt((b - a).sqrMagnitude);
            int steps = Math.Max(1, Mathf.CeilToInt(length * 1.5f));
            var zone = new VolcanoNestZone(-1, VolcanoNestRoomKind.Passage, depths[segment < last / 2 ? tunnel.A : tunnel.B]);
            Vector2 from = a;
            for (int step = 1; step <= steps; step++)
            {
                float t = step / (float)steps;
                Vector2 to = Vector2.Lerp(a, b, t);
                float radius = tunnel.Widths[segment] + (tunnel.Widths[segment + 1] - tunnel.Widths[segment]) * t;
                CutSegment(from, to, radius, zone, false);
                from = to;
            }
        }
    }

    private static bool OrganicTunnelClearsRoom(Room room, Vector2 a, Vector2 b, float clearance)
    {
        Vector2 p = a - room.Center, q = b - room.Center;
        Vector2 low = Vector2.Min(p, q), high = Vector2.Max(p, q);
        Vector2 extent = room.OrganicShape.Bounds + Vector2.one * clearance;
        if (low.x > extent.x || low.y > extent.y || high.x < -extent.x || high.y < -extent.y) return true;
        if (room.OrganicShape.Contains(p) || room.OrganicShape.Contains(q)) return false;
        var outline = room.OrganicShape.Outline;
        float squared = clearance * clearance;
        for (int i = 0; i < outline.Length; i++)
        {
            Vector2 c = outline[i], d = outline[(i + 1) % outline.Length];
            if (Crosses(p, q, c, d) || SegmentDistance(p, c, d) < squared || SegmentDistance(q, c, d) < squared ||
                SegmentDistance(c, p, q) < squared || SegmentDistance(d, p, q) < squared) return false;
        }
        return true;
    }

    private bool VerifyOrganicChambers(VolcanoNestRoomSize[] sizes)
    {
        var floors = new int[Rooms.Length];
        var arenas = new int[Rooms.Length];
        var evades = new int[Rooms.Length];
        var safe = new bool[Open.Length];
        for (int i = 0; i < Open.Length; i++)
        {
            if (!Open[i]) continue;
            int room = Zones[i].RoomId;
            if (room < 0 || room >= Rooms.Length) continue;
            floors[room]++;
            bool fits = true;
            Vector2Int c = Cell(i);
            for (int y = -1; fits && y <= 1; y++)
            for (int x = -1; fits && x <= 1; x++)
            {
                int n = Index(c + new Vector2Int(x, y));
                fits = n >= 0 && Open[n] && Zones[n].RoomId == room;
            }
            if (!fits) continue;
            safe[i] = true;
            arenas[room]++;
            if ((Center(c) - Meteors[room].Position).sqrMagnitude > 1.85f * 1.85f) evades[room]++;
        }
        var pending = new List<int>();
        var seen = new bool[Open.Length];
        for (int r = 0; r < Rooms.Length; r++)
        {
            var min = sizes[r] switch
            {
                VolcanoNestRoomSize.Core => (Floor: 571, Arena: 464, Evade: 455),
                VolcanoNestRoomSize.Large => (Floor: 827, Arena: 697, Evade: 688),
                VolcanoNestRoomSize.Medium => (Floor: 454, Arena: 360, Evade: 351),
                _ => (Floor: 271, Arena: 199, Evade: 190)
            };
            if (floors[r] < min.Floor || arenas[r] < min.Arena || evades[r] < min.Evade) return false;
            int start = Index(Vector2Int.FloorToInt(Rooms[r].Center));
            if (!safe[start] || Zones[start].RoomId != r) return false;
            pending.Clear(); pending.Add(start); seen[start] = true;
            for (int i = 0; i < pending.Count; i++)
            foreach (var step in Steps)
            {
                int n = Index(Cell(pending[i]) + step);
                if (n < 0 || !safe[n] || seen[n] || Zones[n].RoomId != r) continue;
                seen[n] = true; pending.Add(n);
            }
            if (pending.Count != arenas[r]) return false;
        }
        return true;
    }

    private void PublishOrganic(List<Tunnel> links)
    {
        OrganicRooms = new VolcanoOrganicRoomInfo[Rooms.Length];
        for (int i = 0; i < Rooms.Length; i++)
        {
            var points = new Vector2[OrganicRoomShape.Samples];
            for (int n = 0; n < points.Length; n++) points[n] = Rooms[i].Center + Rooms[i].OrganicShape.Outline[n];
            var shape = Rooms[i].OrganicShape;
            OrganicRooms[i] = new VolcanoOrganicRoomInfo(i, organicAssignments[i], shape.Kind, shape.Rotation,
                shape.Aspect, shape.Blobs, Array.AsReadOnly(points));
        }
        OrganicTunnels = new VolcanoOrganicTunnelInfo[links.Count];
        for (int i = 0; i < links.Count; i++)
        {
            var t = links[i];
            bool separated = organicAssignments[t.A] != organicAssignments[t.B];
            OrganicTunnels[i] = new VolcanoOrganicTunnelInfo(t.A, t.B, t.Kind, Array.AsReadOnly(t.Path), Array.AsReadOnly(t.Widths), separated);
        }
    }
}
