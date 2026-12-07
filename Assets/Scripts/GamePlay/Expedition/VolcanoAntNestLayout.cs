using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VolcanoNestLayout
{
    private const int OuterRoomCount = 6;
    private const int PortalCount = 5;
    private const int OpenApron = 8;
    private static readonly int[][] HullSpans = BuildHullSpans();
    private static readonly float[] OuterAngles = { 0, 51, 110, 187, 237, 289 };
    private static readonly int[] PortalRooms = { 0, 1, 2, 3, 5 };

    internal VolcanoNestSocket[] AntEntrances { get; private set; }
    // Visual-only tones. Zero means no exterior stain. The remaining values are palette indices plus one.
    internal byte[] ExteriorStain { get; private set; }
    internal byte[] PortalOwner { get; private set; }
    internal (int A, int B)[] AntLinks { get; private set; }

    private sealed class Tunnel
    {
        internal int A, B;
        internal Vector2[] Path;
        internal float Radius;
        internal float[] Widths;
        internal VolcanoTunnelKind Kind;
    }

    internal static VolcanoNestLayout GenerateAntNest(int width, int height, bool[] allowed, ulong seed, Vector2 hubDirection,
        int spawnCount, int detourCount)
    {
        if (spawnCount is < 2 or > 4 || detourCount is < 1 or > 4)
            throw new ArgumentException("The ant nest needs two to four spawn anchors and one to four detour anchors.");
        var random = new ExpeditionRandom(seed);
        var inset = MakeInset(width, height, allowed);
        for (int attempt = 0; attempt < MaximumAttempts; attempt++)
        {
            int innerCount = 3 + random.NextIndex(3);
            var layout = new VolcanoNestLayout(width, height, allowed, OuterRoomCount + innerCount + 1);
            if (!layout.TryCarveAntGraph(inset, hubDirection, ref random) || !layout.BuildAntHull(inset, ref random) ||
                !layout.TryCutPortals(ref random) || !layout.VerifyAntEntrances() ||
                !layout.TryPlaceAntAnchors(spawnCount, detourCount, ref random)) continue;
            layout.PaintExteriorStain(ref random);
            return layout;
        }
        throw new ArgumentException("No ant nest could fit five distinct entrances and a connected, clear chamber network.");
    }

    internal byte ExteriorTone(int index) => ExteriorStain != null ? ExteriorStain[index] : (byte)0;

    private static bool[] MakeInset(int width, int height, bool[] allowed)
    {
        var inset = new bool[allowed.Length];
        int diagonal = OpenApron * width;
        for (int y = OpenApron; y < height - OpenApron; y++)
        for (int x = OpenApron; x < width - OpenApron; x++)
        {
            int i = y * width + x;
            inset[i] = allowed[i] && allowed[i - diagonal - OpenApron] && allowed[i + diagonal + OpenApron] &&
                allowed[i + diagonal - OpenApron] && allowed[i - diagonal + OpenApron];
        }
        return inset;
    }

    private bool TryCarveAntGraph(bool[] inset, Vector2 hubDirection, ref ExpeditionRandom random)
    {
        int core = Rooms.Length - 1;
        float eastBias = Mathf.Atan2(hubDirection.y, hubDirection.x) * .22f;
        for (int i = 0; i < OuterRoomCount; i++)
        {
            float angle = OuterAngles[i] * Mathf.PI / 180f + eastBias + Range(ref random, -.13f, .13f);
            float radial = Range(ref random, .79f, .99f);
            Vector2 center = new(Mathf.Cos(angle) * Width * .334f * radial, Mathf.Sin(angle) * Height * .37f * radial);
            Rooms[i] = AntRoom(center, new Vector2(Range(ref random, 12.5f, 20), Range(ref random, 11.5f, 16.5f)), ref random);
        }

        int numberOfInnerRooms = core - OuterRoomCount;
        Rooms[core] = AntRoom(Vector2.zero, new Vector2(13.5f, 12.5f), ref random);
        float firstAngle = Range(ref random, 0, 2 * Mathf.PI);
        for (int n = 0; n < numberOfInnerRooms; n++)
        {
            int index = OuterRoomCount + n;
            for (int sample = 0; sample < 24; sample++)
            {
                float angle = firstAngle + n * (2 * Mathf.PI / numberOfInnerRooms) + Range(ref random, -.5f, .5f);
                float radial = Range(ref random, 32, 48);
                Vector2 center = new(Mathf.Cos(angle) * radial, Mathf.Sin(angle) * radial);
                var room = AntRoom(center, new Vector2(Range(ref random, 10.5f, 13.5f), Range(ref random, 10.5f, 13)), ref random);
                if (!RoomFits(room, index, inset)) continue;
                Rooms[index] = room;
                break;
            }
            if (Rooms[index] == null) return false;
        }
        for (int i = 0; i < OuterRoomCount; i++)
            if (!RoomFits(Rooms[i], i, inset)) return false;

        var links = BuildAntTunnels(inset, ref random);
        if (links == null) return false;
        AntLinks = new (int A, int B)[links.Count];
        for (int i = 0; i < links.Count; i++) AntLinks[i] = (links[i].A, links[i].B);
        int[] depths = AntDepths(links);
        for (int i = 0; i < Rooms.Length; i++)
            Rooms[i].Zone = new VolcanoNestZone(i, i == core ? VolcanoNestRoomKind.Core : VolcanoNestRoomKind.Intermediate, depths[i]);

        foreach (var tunnel in links)
        {
            for (int i = 0; i < tunnel.Path.Length - 1; i++)
            {
                var from = new VolcanoNestZone(-1, VolcanoNestRoomKind.Passage, depths[tunnel.A]);
                var to = new VolcanoNestZone(-1, VolcanoNestRoomKind.Passage, depths[tunnel.B]);
                // Leave a short neck at each small chamber so branch joins do not flatten its rim.
                bool meetsSmallRoom = i == 0 ? IsSmallRoom(tunnel.A) : i == 2 && IsSmallRoom(tunnel.B);
                float radius = meetsSmallRoom ? Mathf.Min(tunnel.Radius, 3.05f) : tunnel.Radius + (i == 1 ? .35f : 0);
                if (i != 1) CutSegment(tunnel.Path[i], tunnel.Path[i + 1], radius, i == 0 ? from : to, false);
                else
                {
                    Vector2 middle = (tunnel.Path[i] + tunnel.Path[i + 1]) * .5f;
                    CutSegment(tunnel.Path[i], middle, radius, from, false);
                    CutSegment(middle, tunnel.Path[i + 1], radius, to, false);
                }
            }
        }
        foreach (var room in Rooms) CutRoom(room);
        return true;

        bool IsSmallRoom(int id) => id >= OuterRoomCount && id < core;
    }

    private static Room AntRoom(Vector2 center, Vector2 radius, ref ExpeditionRandom random) =>
        new() { Center = center, Radius = radius, RimPhase = Range(ref random, 0, 2 * Mathf.PI) };

    private bool RoomFits(Room room, int slot, bool[] inset, float separation = 4)
    {
        if (room.OrganicShape != null) return OrganicRoomFits(room, slot, inset, separation);
        Vector2 size = room.Radius * 1.18f + Vector2.one * 5;
        foreach (var corner in new[] { size, -size, new Vector2(size.x, -size.y), new Vector2(-size.x, size.y) })
            if (!InsideInset(room.Center + corner, inset)) return false;
        for (int i = 0; i < Rooms.Length; i++)
        {
            var other = Rooms[i];
            if (i == slot || other == null) continue;
            Vector2 extent = (room.Radius + other.Radius) * 1.15f + Vector2.one * separation;
            Vector2 offset = room.Center - other.Center;
            if (new Vector2(offset.x / extent.x, offset.y / extent.y).sqrMagnitude < 1) return false;
        }
        return true;
    }

    private bool InsideInset(Vector2 point, bool[] inset)
    {
        int i = Index(Vector2Int.FloorToInt(point));
        return i >= 0 && inset[i];
    }

    private List<Tunnel> BuildAntTunnels(bool[] inset, ref ExpeditionRandom random)
    {
        int count = Rooms.Length;
        int core = count - 1;
        var options = new List<(int A, int B, float Weight)>();
        for (int i = 0; i < count; i++)
        for (int j = i + 1; j < count; j++)
        {
            if (j == core && i < OuterRoomCount) continue;
            if (j < OuterRoomCount && j - i != 1 && j - i != OuterRoomCount - 1) continue;
            float length = Mathf.Sqrt((Rooms[i].Center - Rooms[j].Center).sqrMagnitude);
            if (length > Width * .42f) continue;
            options.Add((i, j, length * Range(ref random, .69f, 1.33f)));
        }
        options.Sort((a, b) => a.Weight != b.Weight ? a.Weight.CompareTo(b.Weight) : a.A != b.A ? a.A.CompareTo(b.A) : a.B.CompareTo(b.B));
        var groups = new int[count];
        for (int i = 0; i < groups.Length; i++) groups[i] = i;
        var links = new List<Tunnel>();
        foreach (var option in options)
        {
            if (groups[option.A] == groups[option.B] || !TryTunnel(option.A, option.B, inset, links, ref random, out var tunnel)) continue;
            links.Add(tunnel);
            int source = groups[option.A], dest = groups[option.B];
            for (int i = 0; i < groups.Length; i++) if (groups[i] == source) groups[i] = dest;
            if (links.Count == count - 1) break;
        }
        if (links.Count != count - 1) return null;

        int requestedCycles = 2 + random.NextIndex(3);
        foreach (var option in options)
        {
            if (RouteDistance(option.A, option.B, links) < 3 || !TryTunnel(option.A, option.B, inset, links, ref random, out var tunnel)) continue;
            links.Add(tunnel);
            if (links.Count == count - 1 + requestedCycles) break;
        }
        return links.Count >= count + 1 ? links : null;
    }

    private int RouteDistance(int a, int b, List<Tunnel> links)
    {
        var distances = new int[Rooms.Length];
        Array.Fill(distances, -1);
        distances[a] = 0;
        VisitRooms(links, distances, new List<int> { a });
        return distances[b];
    }

    private int[] AntDepths(List<Tunnel> links, int[] entrances = null)
    {
        entrances ??= PortalRooms;
        var depths = new int[Rooms.Length];
        Array.Fill(depths, -1);
        var pending = new List<int>(entrances);
        foreach (int room in entrances) depths[room] = 1;
        VisitRooms(links, depths, pending);
        return depths;
    }

    private static void VisitRooms(List<Tunnel> links, int[] depths, List<int> pending)
    {
        for (int i = 0; i < pending.Count; i++)
            foreach (var link in links)
            {
                int room = pending[i], next = link.A == room ? link.B : link.B == room ? link.A : -1;
                if (next < 0 || depths[next] >= 0) continue;
                depths[next] = depths[room] + 1;
                pending.Add(next);
            }
    }

    private bool TryTunnel(int a, int b, bool[] inset, List<Tunnel> placed, ref ExpeditionRandom random, out Tunnel chosen)
    {
        Vector2 from = Rooms[a].Center, to = Rooms[b].Center;
        Vector2 direction = to - from, side = Vector2.Perpendicular(direction.normalized);
        float maxBend = Mathf.Clamp(Mathf.Sqrt(direction.sqrMagnitude) * .22f, 4, 17);
        for (int attempt = 0; attempt < 4; attempt++)
        {
            float offsets = attempt == 3 ? .3f : 1f;
            float radius = Range(ref random, 2.65f, 4.45f);
            var path = new[] { from, Vector2.Lerp(from, to, .33f) + side * Range(ref random, -maxBend, maxBend) * offsets,
                Vector2.Lerp(from, to, .68f) + side * Range(ref random, -maxBend, maxBend) * offsets, to };
            if (!TunnelFits(a, b, path, radius + 1, inset, placed)) continue;
            chosen = new Tunnel { A = a, B = b, Path = path, Radius = radius };
            return true;
        }
        chosen = null;
        return false;
    }

    private bool TunnelFits(int a, int b, Vector2[] path, float radius, bool[] inset, List<Tunnel> placed)
    {
        for (int i = 0; i < path.Length - 1; i++)
        {
            Vector2 first = path[i], last = path[i + 1];
            Vector2 min = Vector2.Min(first, last) - Vector2.one * (radius + 4);
            Vector2 max = Vector2.Max(first, last) + Vector2.one * (radius + 4);
            if (!InsideInset(min, inset) || !InsideInset(max, inset) || !InsideInset(new Vector2(min.x, max.y), inset) ||
                !InsideInset(new Vector2(max.x, min.y), inset)) return false;
            for (int id = 0; id < Rooms.Length; id++)
            {
                var room = Rooms[id];
                if (room == null || id == a || id == b) continue;
                if (room.OrganicShape != null)
                {
                    if (!OrganicTunnelClearsRoom(room, first, last, radius + 2)) return false;
                    continue;
                }
                Vector2 extent = room.Radius * 1.14f + Vector2.one * (radius + 2);
                Vector2 Normal(Vector2 p) => new((p.x - room.Center.x) / extent.x, (p.y - room.Center.y) / extent.y);
                if (SegmentDistance(Vector2.zero, Normal(first), Normal(last)) < 1) return false;
            }
            foreach (var other in placed)
            {
                if (other.A == a || other.A == b || other.B == a || other.B == b) continue;
                float clearance = radius + other.Radius + 3;
                for (int j = 1; j < other.Path.Length; j++)
                {
                    Vector2 p = other.Path[j - 1], q = other.Path[j];
                    if (Crosses(first, last, p, q) || SegmentDistance(first, p, q) < clearance * clearance ||
                        SegmentDistance(last, p, q) < clearance * clearance || SegmentDistance(p, first, last) < clearance * clearance ||
                        SegmentDistance(q, first, last) < clearance * clearance) return false;
                }
            }
        }
        return true;
    }

    private static float SegmentDistance(Vector2 point, Vector2 a, Vector2 b)
    {
        Vector2 delta = b - a;
        float along = delta.sqrMagnitude > .0001f ? Mathf.Clamp01(Vector2.Dot(point - a, delta) / delta.sqrMagnitude) : 0;
        return (point - (a + delta * along)).sqrMagnitude;
    }

    private static bool Crosses(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        float Side(Vector2 p, Vector2 q, Vector2 r) => Vector2.Dot(Vector2.Perpendicular(q - p), r - p);
        return Side(a, b, c) * Side(a, b, d) < 0 && Side(c, d, a) * Side(c, d, b) < 0;
    }

    private static int[][] BuildHullSpans()
    {
        var radii = new int[9][];
        for (int radius = 5; radius <= 8; radius++)
        {
            var spans = new int[radius * 2 + 1];
            for (int y = -radius; y <= radius; y++)
                spans[y + radius] = (int)Mathf.Sqrt(radius * radius - y * y);
            radii[radius] = spans;
        }
        return radii;
    }

    private bool BuildAntHull(bool[] inset, ref ExpeditionRandom random)
    {
        float phase = Range(ref random, 0, 2 * Mathf.PI);
        int carved = 0;
        for (int i = 0; i < Open.Length; i++)
        {
            if (!Open[i]) continue;
            if (!inset[i]) return false;
            carved++;
            Vector2Int cell = Cell(i);
            int thickness = 5 + Mathf.RoundToInt(1.7f + 1.4f * Mathf.Sin(cell.x * .06f - cell.y * .045f + phase));
            int[] spans = HullSpans[thickness];
            for (int dy = -thickness; dy <= thickness; dy++)
            {
                int span = spans[dy + thickness];
                // The inset starts eight cells from the array sides, at least as far as the hull radius.
                int row = i + dy * Width;
                for (int index = row - span; index <= row + span; index++)
                {
                    if (!inset[index]) return false;
                    Floor[index] = true;
                }
            }
        }
        SealIsolatedGround();
        int footprint = 0;
        for (int i = 0; i < Floor.Length; i++)
        {
            if (Floor[i] && !inset[i]) return false;
            Pits[i] = Floor[i] && !Open[i];
            if (Floor[i]) footprint++;
        }
        if (footprint == 0) return false;
        // Compute from masks, including sealed masses, independent of route length or wall count.
        WalkFraction = (float)carved / footprint;
        return true;
    }

    private bool TryCutPortals(ref ExpeditionRandom random, int[] entrances = null, float approachLength = .32f)
    {
        entrances ??= PortalRooms;
        var owner = new byte[Floor.Length];
        PortalOwner = owner;
        var points = new VolcanoNestSocket[PortalCount];
        for (int portal = 0; portal < PortalCount; portal++)
        {
            Vector2 room = Rooms[entrances[portal]].Center;
            Vector2 outward = room.normalized, tangent = Vector2.Perpendicular(outward);
            Vector2 elbow = room + outward * 16 + tangent * Range(ref random, -5, 5);
            Vector2 tip = elbow + outward * (Width * approachLength) + tangent * Range(ref random, -8, 8);
            float radius = Range(ref random, 3.05f, 4.25f);
            byte bit = (byte)(1 << portal);
            var zone = new VolcanoNestZone(100 + portal, VolcanoNestRoomKind.Entry, 0);
            var lower = Vector2Int.FloorToInt(Vector2.Min(room, Vector2.Min(elbow, tip)) - Vector2.one * radius);
            var upper = Vector2Int.CeilToInt(Vector2.Max(room, Vector2.Max(elbow, tip)) + Vector2.one * radius);
            int firstX = Math.Max(lower.x, -Width / 2), lastX = Math.Min(upper.x, Width / 2 - 1);
            int firstY = Math.Max(lower.y, -Height / 2), lastY = Math.Min(upper.y, Height / 2 - 1);
            for (int y = firstY; y <= lastY; y++)
            for (int x = firstX; x <= lastX; x++)
            {
                var cell = new Vector2Int(x, y);
                int i = Index(cell);
                if (!Pits[i]) continue;
                Vector2 p = Center(cell);
                if (SegmentDistance(p, room, elbow) > radius * radius && SegmentDistance(p, elbow, tip) > radius * radius) continue;
                Pits[i] = false;
                Open[i] = true;
                Entrance[i] = true;
                Zones[i] = zone;
                owner[i] = bit;
            }
            Vector2 best = default;
            float score = float.NegativeInfinity;
            for (int y = firstY; y <= lastY; y++)
            for (int x = firstX; x <= lastX; x++)
            {
                var cell = new Vector2Int(x, y);
                int i = Index(cell);
                if (owner[i] != bit || !ClearPortalIndex(i)) continue;
                Vector2 p = Center(cell);
                float advance = Vector2.Dot(p, outward);
                if (advance <= score) continue;
                best = p;
                score = advance;
            }
            if (float.IsNegativeInfinity(score)) return false;
            points[portal] = new VolcanoNestSocket(best, zone);
        }
        AntEntrances = points;
        Entry = points[0].Position;
        return true;
    }

    private bool ClearPortalIndex(int index)
    {
        int column = index % Width;
        if (index < Width || index >= Allowed.Length - Width || column == 0 || column == Width - 1) return false;
        for (int row = index - Width; row <= index + Width; row += Width)
        for (int i = row - 1; i <= row + 1; i++)
            if (!Allowed[i] || Pits[i]) return false;
        return true;
    }

    internal bool VerifyAntEntrances()
    {
        if (PortalOwner == null || AntEntrances == null || !FiveFronts()) return false;
        var safe = new bool[Floor.Length];
        var influences = new byte[Floor.Length];
        for (int i = 0; i < safe.Length; i++)
        {
            if (!Allowed[i] || Pits[i]) continue;
            Vector2Int cell = Cell(i);
            bool fits = true;
            for (int y = -1; fits && y <= 1; y++)
            for (int x = -1; fits && x <= 1; x++)
            {
                int n = Index(cell + new Vector2Int(x, y));
                if (n < 0) continue;
                if (!Allowed[n] || Pits[n]) { fits = false; continue; }
                influences[i] |= PortalOwner[n];
            }
            safe[i] = fits;
        }

        int core = Index(Vector2Int.zero);
        var sealedOutside = FromOutside(0);
        if (sealedOutside[core]) return false;
        // Every standable, unstained exterior center shares the field even if every interior entrance is shuttered in the check.
        for (int i = 0; i < safe.Length; i++)
            if (safe[i] && influences[i] == 0 && !Open[i] && !Pits[i] && !sealedOutside[i]) return false;
        for (int gate = 0; gate < PortalCount; gate++)
        {
            var reached = FromOutside(1 << gate);
            if (!reached[core] || !reached[Index(Vector2Int.FloorToInt(AntEntrances[gate].Position))]) return false;
        }
        var all = FromOutside((1 << PortalCount) - 1);
        foreach (var room in Rooms)
            if (!all[Index(Vector2Int.FloorToInt(room.Center))]) return false;
        return true;

        bool[] FromOutside(int opened)
        {
            var seen = new bool[Floor.Length];
            var pending = new List<int>();
            for (int x = 0; x < Width; x++) { Add(x); Add((Height - 1) * Width + x); }
            for (int y = 1; y < Height - 1; y++) { Add(y * Width); Add(y * Width + Width - 1); }
            for (int j = 0; j < pending.Count; j++)
            {
                int i = pending[j], x = i % Width, y = i / Width;
                if (x > 0) Add(i - 1);
                if (x + 1 < Width) Add(i + 1);
                if (y > 0) Add(i - Width);
                if (y + 1 < Height) Add(i + Width);
            }
            return seen;

            void Add(int i)
            {
                if (seen[i] || !safe[i] || (influences[i] & ~opened) != 0) return;
                seen[i] = true;
                pending.Add(i);
            }
        }
    }

    private bool FiveFronts()
    {
        var front = new byte[Floor.Length];
        for (int i = 0; i < Open.Length; i++)
        {
            if (!Open[i]) continue;
            Vector2Int cell = Cell(i);
            foreach (var step in Steps)
            {
                int n = Index(cell + step);
                if (n < 0 || !Allowed[n] || Open[n] || Pits[n]) continue;
                if (PortalOwner[i] == 0) return false;
                front[i] = PortalOwner[i];
            }
        }
        int counted = 0;
        for (int i = 0; i < front.Length; i++)
        {
            byte gate = front[i];
            if (gate == 0) continue;
            if ((counted & gate) != 0) return false;
            counted |= gate;
            var pending = new List<int> { i };
            front[i] = 0;
            for (int j = 0; j < pending.Count; j++)
            {
                Vector2Int cell = Cell(pending[j]);
                for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                {
                    int n = Index(cell + new Vector2Int(x, y));
                    if (n < 0 || front[n] == 0) continue;
                    if (front[n] != gate) return false;
                    front[n] = 0;
                    pending.Add(n);
                }
            }
        }
        return counted == (1 << PortalCount) - 1;
    }

    private bool TryPlaceAntAnchors(int spawnCount, int detourCount, ref ExpeditionRandom random)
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
        var spawnRooms = new[] { PortalRooms[random.NextIndex(PortalCount)], core,
            OuterRoomCount + random.NextIndex(core - OuterRoomCount), 4 };
        Spawn = new VolcanoNestSocket[spawnCount];
        for (int i = 0; i < spawnCount; i++)
        {
            var room = Rooms[spawnRooms[i]];
            if (!Pick(room, room.Center + Offset(4.6f, ref random), 1.65f, 3.1f, taken, out var point)) return false;
            Spawn[i] = new VolcanoNestSocket(point, room.Zone);
        }
        Detours = new Vector2[detourCount];
        for (int i = 0; i < detourCount; i++)
        {
            var room = Rooms[i < 2 ? (i == 0 ? 4 : OuterRoomCount) : i];
            if (!Pick(room, room.Center + Offset(4.5f, ref random), 1.65f, 3.1f, taken, out Detours[i])) return false;
        }
        return true;
    }

    private void PaintExteriorStain(ref ExpeditionRandom random, bool fadeBeforeBoundary = false)
    {
        ExteriorStain = new byte[Floor.Length];
        byte[] rockDistance = MeasureExteriorRockDistance();
        float phase = Range(ref random, 0, 2 * Mathf.PI);
        Vector2 offset = new(Range(ref random, -7, 7), Range(ref random, -6, 6));
        // Give the visual apron an independent outline that fills the bays between cave lobes.
        Vector2 reach = new(Width * .431f, Height * .424f);
        for (int i = 0; i < Floor.Length; i++)
        {
            if (!Allowed[i] || Floor[i]) continue;
            Vector2Int cell = Cell(i);
            Vector2 p = Center(cell) - offset;
            Vector2 scaled = new(p.x / reach.x, p.y / reach.y);
            float angle = Mathf.Atan2(scaled.y, scaled.x);
            float rim = 1 + .11f * Mathf.Sin(3 * angle + phase) + .064f * Mathf.Cos(5 * angle - phase) +
                .04f * Mathf.Sin(2 * angle - phase);
            float insideRim = (rim - Mathf.Sqrt(scaled.sqrMagnitude)) * reach.y;
            float rockShoulder = 6.5f - rockDistance[i] * .7f;
            float depth = Mathf.Max(insideRim, rockShoulder);
            if (depth <= -6) continue;

            float fieldMargin = fadeBeforeBoundary ? FeatheredFieldMargin(cell, phase) : LegacyFieldMargin(cell);
            if (fieldMargin <= 0) continue;
            float coverage = Mathf.Clamp01((depth + 6) / 22) * fieldMargin;
            if (random.NextIndex(100) >= coverage * 100) continue;
            float tone = Mathf.Clamp01(depth / 23f);
            int grain = random.NextIndex(100);
            ExteriorStain[i] = rockDistance[i] <= 2 || grain < tone * 62 ? (byte)2 : grain < 82 ? (byte)3 : (byte)4;
            Floor[i] = true;
        }
    }

    private float LegacyFieldMargin(Vector2Int cell)
    {
        int margin = 6;
        while (margin > 0 && !HasFieldMargin(cell, margin)) margin--;
        return (margin + 1) / 7f;
    }

    private float FeatheredFieldMargin(Vector2Int cell, float phase)
    {
        // Leave a wandering, unpainted margin before the field and quadrant boundaries.
        int low = Math.Max(4, Mathf.RoundToInt(10 + 4.2f * Mathf.Sin(cell.x * .045f - cell.y * .028f + phase) +
            2.8f * Mathf.Cos(cell.x * .082f + cell.y * .037f - phase)));
        if (!HasFieldMargin(cell, low + 1)) return 0;
        const int fadeWidth = 16;
        int high = low + fadeWidth;
        if (HasFieldMargin(cell, high)) return 1;
        int nearest = low, farthest = high;
        while (farthest - nearest > 1)
        {
            int middle = (nearest + farthest) / 2;
            if (HasFieldMargin(cell, middle)) nearest = middle;
            else farthest = middle;
        }
        float t = (nearest - low) / (float)fadeWidth;
        return t * t * (3 - 2 * t);
    }

    private byte[] MeasureExteriorRockDistance()
    {
        var distance = new byte[Floor.Length];
        Array.Fill(distance, byte.MaxValue);
        var pending = new List<int>();
        for (int i = 0; i < Pits.Length; i++)
        {
            if (!Pits[i]) continue;
            foreach (var step in Steps) Add(Cell(i) + step, 1);
        }
        for (int j = 0; j < pending.Count; j++)
        {
            int i = pending[j];
            if (distance[i] == 20) continue;
            foreach (var step in Steps) Add(Cell(i) + step, (byte)(distance[i] + 1));
        }
        return distance;

        void Add(Vector2Int cell, byte steps)
        {
            int n = Index(cell);
            if (n < 0 || !Allowed[n] || Floor[n] || distance[n] != byte.MaxValue) return;
            distance[n] = steps;
            pending.Add(n);
        }
    }

    private bool HasFieldMargin(Vector2Int cell, int radius)
    {
        int low = Index(cell + new Vector2Int(-radius, -radius));
        int high = Index(cell + new Vector2Int(radius, radius));
        if (low < 0 || high < 0) return false;
        int diagonal = radius * Width;
        return Allowed[low] && Allowed[high] && Allowed[low + 2 * radius] && Allowed[low + 2 * diagonal];
    }
}
