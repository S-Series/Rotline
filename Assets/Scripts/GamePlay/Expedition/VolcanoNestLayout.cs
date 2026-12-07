using System;
using System.Collections.Generic;
using UnityEngine;

public enum VolcanoNestRoomKind { Entry, Intermediate, Core, Passage }

public readonly struct VolcanoNestZone
{
    public int RoomId { get; }
    public VolcanoNestRoomKind Kind { get; }
    public int Depth { get; }

    internal VolcanoNestZone(int roomId, VolcanoNestRoomKind kind, int depth)
    {
        RoomId = roomId;
        Kind = kind;
        Depth = depth;
    }
}

public readonly struct VolcanoNestSocket
{
    public Vector2 Position { get; }
    public VolcanoNestZone Zone { get; }
    public int RoomId => Zone.RoomId;
    public int Depth => Zone.Depth;

    internal VolcanoNestSocket(Vector2 position, VolcanoNestZone zone)
    {
        Position = position;
        Zone = zone;
    }
}

// The graph is embedded first. Rock is the difference between the sealed hull and the carved space.
internal sealed partial class VolcanoNestLayout
{
    private const int HullThickness = 5;
    private const int MaximumAttempts = 12;
    private const int EntryRoom = 0, NorthOuter = 1, SouthOuter = 2, NorthRoom = 3, SouthRoom = 4,
        JoinRoom = 5, InnerRoom = 6, CoreRoom = 7;
    private static readonly Vector2Int[] Steps = { Vector2Int.right, Vector2Int.left, Vector2Int.up, Vector2Int.down };

    internal sealed class Room
    {
        internal VolcanoNestZone Zone;
        internal Vector2 Center;
        internal Vector2 Radius;
        internal float RimPhase;
        internal OrganicRoomShape OrganicShape;
    }

    internal readonly int Width, Height;
    internal readonly bool[] Floor, Pits, Open, Entrance, Allowed;
    internal readonly VolcanoNestZone[] Zones;
    internal readonly Room[] Rooms;
    internal Vector2 Entry, Drop;
    internal Vector2[] Detours;
    internal VolcanoNestSocket[] Spawn, Meteors;
    internal int GateColumn;
    internal float WalkFraction;

    private VolcanoNestLayout(int width, int height, bool[] allowed, int roomCount = 8, bool allocateMasks = true)
    {
        Width = width;
        Height = height;
        Allowed = allowed;
        Rooms = new Room[roomCount];
        int cells = allocateMasks ? width * height : 0;
        Floor = new bool[cells];
        Pits = new bool[cells];
        Open = new bool[cells];
        Entrance = new bool[cells];
        Zones = new VolcanoNestZone[cells];
    }

    internal static VolcanoNestLayout Generate(int width, int height, bool[] allowed, ulong seed, Vector2 hubDirection, int spawnCount, int detourCount)
    {
        if (spawnCount is < 2 or > 4 || detourCount is < 1 or > 4)
            throw new ArgumentException("The volcano nest needs two to four spawn anchors and one to four detour anchors.");
        var random = new ExpeditionRandom(seed);
        for (int attempt = 0; attempt < MaximumAttempts; attempt++)
        {
            var layout = new VolcanoNestLayout(width, height, allowed);
            layout.CarveGraph(hubDirection, ref random);
            if (layout.WalkFraction < .35f || layout.WalkFraction > .55f || !layout.VerifyPassages()) continue;
            if (layout.TryPlaceAnchors(spawnCount, detourCount, ref random)) return layout;
        }
        throw new ArgumentException("No generated volcano nest could preserve its entrance, two routes, and clear room anchors.");
    }

    internal bool TryGetZone(Vector2 point, out VolcanoNestZone zone)
    {
        int i = Index(Vector2Int.FloorToInt(point));
        if (i >= 0 && Open[i]) { zone = Zones[i]; return true; }
        zone = default;
        return false;
    }

    internal bool ContainsFootprint(Vector2 point)
    {
        int i = Index(Vector2Int.FloorToInt(point));
        return i >= 0 && (Open[i] || Pits[i]);
    }

    private void CarveGraph(Vector2 hubDirection, ref ExpeditionRandom random)
    {
        float sign = hubDirection.x >= 0 ? 1 : -1;
        bool hasInnerRoom = random.NextIndex(3) != 0;
        var links = new List<(int From, int To)> { (EntryRoom, NorthOuter), (EntryRoom, SouthOuter),
            (NorthOuter, NorthRoom), (SouthOuter, SouthRoom), (NorthRoom, JoinRoom), (SouthRoom, JoinRoom) };
        if (hasInnerRoom) { links.Add((JoinRoom, InnerRoom)); links.Add((InnerRoom, CoreRoom)); }
        else links.Add((JoinRoom, CoreRoom));
        int[] depths = DepthsFromEntry(links);
        Rooms[EntryRoom] = MakeRoom(new(sign * Width * .368f, -Height * .05f + Range(ref random, -5, 5)),
            new(15.5f, 13f), VolcanoNestRoomKind.Entry, EntryRoom, depths, ref random);
        Rooms[NorthOuter] = MakeRoom(new(sign * Width * .245f + Range(ref random, -6, 6), Height * .175f + Range(ref random, -4, 4)),
            new(18f, 14.5f), VolcanoNestRoomKind.Intermediate, NorthOuter, depths, ref random);
        Rooms[SouthOuter] = MakeRoom(new(sign * Width * .247f + Range(ref random, -6, 6), -Height * .19f + Range(ref random, -4, 4)),
            new(18.5f, 14.5f), VolcanoNestRoomKind.Intermediate, SouthOuter, depths, ref random);
        Rooms[NorthRoom] = MakeRoom(new(sign * Width * .002f + Range(ref random, -10, 10), Height * .284f + Range(ref random, -6, 6)),
            new(19.5f, 15f), VolcanoNestRoomKind.Intermediate, NorthRoom, depths, ref random);
        Rooms[SouthRoom] = MakeRoom(new(sign * Width * .012f + Range(ref random, -10, 10), -Height * .286f + Range(ref random, -6, 6)),
            new(19f, 16f), VolcanoNestRoomKind.Intermediate, SouthRoom, depths, ref random);
        Rooms[JoinRoom] = MakeRoom(new(-sign * Width * .334f + Range(ref random, -5, 5), Range(ref random, -9, 9)),
            new(18.5f, 17f), VolcanoNestRoomKind.Intermediate, JoinRoom, depths, ref random);
        if (hasInnerRoom)
            Rooms[InnerRoom] = MakeRoom(new(-sign * Width * .169f + Range(ref random, -6, 6), Range(ref random, -6, 6)),
                new(16f, 14f), VolcanoNestRoomKind.Intermediate, InnerRoom, depths, ref random);
        Rooms[CoreRoom] = MakeRoom(Vector2.zero, new(17.5f, 16f), VolcanoNestRoomKind.Core, CoreRoom, depths, ref random);

        foreach (var link in links)
        {
            Room start = Rooms[link.From], finish = Rooms[link.To];
            Vector2 cross = Vector2.Perpendicular((finish.Center - start.Center).normalized);
            Vector2 bendA = Vector2.Lerp(start.Center, finish.Center, .34f) + cross * Range(ref random, -9, 9);
            Vector2 bendB = Vector2.Lerp(start.Center, finish.Center, .67f) + cross * Range(ref random, -10, 10);
            float width = Range(ref random, 3.3f, 5.1f);
            var passage = new VolcanoNestZone(-1, VolcanoNestRoomKind.Passage, depths[link.From]);
            CutSegment(start.Center, bendA, width, passage, false);
            CutSegment(bendA, (bendA + bendB) * .5f, width + .7f, passage, false);
            passage = new VolcanoNestZone(-1, VolcanoNestRoomKind.Passage, depths[link.To]);
            CutSegment((bendA + bendB) * .5f, bendB, width + .7f, passage, false);
            CutSegment(bendB, finish.Center, width, passage, false);
        }
        foreach (var room in Rooms)
            if (room != null) CutRoom(room);

        int facingEdge = int.MinValue;
        for (int i = 0; i < Open.Length; i++)
            if (Open[i]) facingEdge = Mathf.Max(facingEdge, (int)sign * Cell(i).x);
        GateColumn = (int)sign * (facingEdge + 1);
        float entryY = Mathf.Clamp(hubDirection.y * Height * .20f + Range(ref random, -6, 6), -Height * .145f, Height * .145f);
        Entry = Center(Vector2Int.FloorToInt(new Vector2(sign * (Width * .5f - 4f), entryY)));
        Vector2 throat = new(GateColumn + .5f, Mathf.Lerp(Rooms[EntryRoom].Center.y, Entry.y, .62f));
        Vector2 outer = new(sign * (Width * .5f + 5), Entry.y + hubDirection.y * 4);
        foreach (var segment in new[] { (Rooms[EntryRoom].Center, throat), (throat, Entry), (Entry, outer) })
            CutSegment(segment.Item1, segment.Item2, 3f, Rooms[EntryRoom].Zone, true);

        BuildHull(sign, ref random);
    }

    private void BuildHull(float sign, ref ExpeditionRandom random)
    {
        int walk = 0;
        for (int i = 0; i < Floor.Length; i++)
        {
            if (!Open[i]) continue;
            walk++;
            Floor[i] = true;
            Vector2Int cell = Cell(i);
            // The entry collar reaches beyond the choke. Everywhere else the exterior meets unbroken rock.
            if (Entrance[i] && sign * (cell.x - GateColumn) > 2) continue;
            for (int y = -HullThickness; y <= HullThickness; y++)
            for (int x = -HullThickness; x <= HullThickness; x++)
            {
                int index = Index(cell + new Vector2Int(x, y));
                if (index >= 0 && Allowed[index]) Floor[index] = true;
            }
        }
        int footprint = 0;
        foreach (bool floor in Floor) if (floor) footprint++;
        int request = Mathf.RoundToInt(walk / Range(ref random, .385f, .45f));
        if (footprint < request)
        {
            // Prefer contiguous central masses, with uneven lobes that follow the carved branches.
            float phase = Range(ref random, 0, 2 * Mathf.PI);
            var candidates = new List<(int Cell, float Score)>();
            for (int i = 0; i < Floor.Length; i++)
            {
                if (!Allowed[i] || Floor[i]) continue;
                Vector2 point = Center(Cell(i));
                var normalized = new Vector2(point.x / (Width * .47f), point.y / (Height * .435f));
                float angle = Mathf.Atan2(normalized.y, normalized.x);
                float rim = 1f + .09f * Mathf.Sin(angle * 3 + phase) + .047f * Mathf.Cos(angle * 5 - phase);
                float score = (Mathf.Pow(Mathf.Abs(normalized.x), 2.45f) + Mathf.Pow(Mathf.Abs(normalized.y), 2.45f)) / (rim * rim);
                candidates.Add((i, score));
            }
            candidates.Sort((a, b) => a.Score != b.Score ? a.Score.CompareTo(b.Score) : a.Cell.CompareTo(b.Cell));
            for (int i = 0; i < candidates.Count && footprint < request; i++, footprint++) Floor[candidates[i].Cell] = true;
        }
        footprint += SealIsolatedGround();
        for (int i = 0; i < Floor.Length; i++)
            Pits[i] = Floor[i] && !Open[i];
        WalkFraction = footprint > 0 ? (float)walk / footprint : 0;
    }

    private int SealIsolatedGround()
    {
        // Unpainted cells still have a walkable field underneath. Only ground connected to the outer field may stay open.
        var exterior = new bool[Floor.Length];
        var queue = new List<int>();
        for (int x = 0; x < Width; x++)
        {
            Add(x);
            Add((Height - 1) * Width + x);
        }
        for (int y = 1; y < Height - 1; y++)
        {
            Add(y * Width);
            Add(y * Width + Width - 1);
        }
        for (int i = 0; i < queue.Count; i++)
        {
            int cell = queue[i], x = cell % Width, y = cell / Width;
            if (x > 0) Add(cell - 1);
            if (x + 1 < Width) Add(cell + 1);
            if (y > 0) Add(cell - Width);
            if (y + 1 < Height) Add(cell + Width);
        }

        int sealedCount = 0;
        for (int i = 0; i < Floor.Length; i++)
        {
            if (Floor[i] || exterior[i] || !Allowed[i]) continue;
            Floor[i] = true;
            sealedCount++;
        }
        return sealedCount;

        void Add(int i)
        {
            if (exterior[i] || Floor[i] || !Allowed[i]) return;
            exterior[i] = true;
            queue.Add(i);
        }
    }

    private static int[] DepthsFromEntry(List<(int From, int To)> links)
    {
        var depths = new[] { 0, -1, -1, -1, -1, -1, -1, -1 };
        var open = new List<int> { EntryRoom };
        for (int i = 0; i < open.Count; i++)
        {
            int room = open[i];
            foreach (var link in links)
            {
                int next = link.From == room ? link.To : link.To == room ? link.From : -1;
                if (next < 0 || depths[next] >= 0) continue;
                depths[next] = depths[room] + 1;
                open.Add(next);
            }
        }
        return depths;
    }

    private static Room MakeRoom(Vector2 center, Vector2 radius, VolcanoNestRoomKind kind, int id, int[] depths, ref ExpeditionRandom random)
    {
        float scale = Range(ref random, .94f, 1.065f);
        return new Room { Center = center, Radius = radius * scale, RimPhase = Range(ref random, 0, 2 * Mathf.PI),
            Zone = new VolcanoNestZone(kind == VolcanoNestRoomKind.Passage ? -1 : id, kind, depths[id]) };
    }

    private void CutRoom(Room room)
    {
        if (room.OrganicShape != null)
        {
            CutOrganicRoom(room);
            return;
        }
        Vector2 extent = room.Radius * 1.16f;
        Vector2Int lo = Vector2Int.FloorToInt(room.Center - extent), hi = Vector2Int.CeilToInt(room.Center + extent);
        for (int y = lo.y; y <= hi.y; y++)
        for (int x = lo.x; x <= hi.x; x++)
        {
            var cell = new Vector2Int(x, y);
            int index = Index(cell);
            if (index < 0 || !Allowed[index]) continue;
            Vector2 sample = Center(cell) - room.Center;
            var point = new Vector2(sample.x / room.Radius.x, sample.y / room.Radius.y);
            float angle = Mathf.Atan2(point.y, point.x);
            float rim = 1f + .09f * Mathf.Sin(3 * angle + room.RimPhase) + .042f * Mathf.Cos(5 * angle - room.RimPhase);
            if (point.sqrMagnitude >= rim * rim) continue;
            Open[index] = true;
            Zones[index] = room.Zone;
        }
    }

    private void CutSegment(Vector2 from, Vector2 to, float radius, VolcanoNestZone zone, bool entrance)
    {
        Vector2 min = Vector2.Min(from, to) - Vector2.one * radius, max = Vector2.Max(from, to) + Vector2.one * radius;
        Vector2Int low = Vector2Int.FloorToInt(min), high = Vector2Int.CeilToInt(max);
        Vector2 segment = to - from;
        float lengthSquared = segment.sqrMagnitude;
        for (int y = low.y; y <= high.y; y++)
        for (int x = low.x; x <= high.x; x++)
        {
            var cell = new Vector2Int(x, y);
            int index = Index(cell);
            if (index < 0 || !Allowed[index]) continue;
            Vector2 point = Center(cell) - from;
            float along = lengthSquared > .0001f ? Mathf.Clamp01(Vector2.Dot(point, segment) / lengthSquared) : 0f;
            if ((point - segment * along).sqrMagnitude > radius * radius) continue;
            Open[index] = true;
            Zones[index] = zone;
            if (entrance) Entrance[index] = true;
        }
    }

    internal bool VerifyPassages()
    {
        var exterior = Flood(null, false, false, false);
        var sealedExterior = Flood(null, true, false, false);
        int core = Index(Vector2Int.zero);
        if (sealedExterior[core] || !exterior[core]) return false;
        foreach (var room in Rooms)
        {
            if (room == null) continue;
            int index = Index(Vector2Int.FloorToInt(room.Center));
            if (!exterior[index] || sealedExterior[index]) return false;
        }
        if (!exterior[Index(Vector2Int.FloorToInt(Entry))]) return false;
        Vector2 start = Rooms[EntryRoom].Center;
        return Flood(start, true, true, false)[core] && Flood(start, true, false, true)[core] && !Flood(start, true, true, true)[core];
    }

    private bool[] Flood(Vector2? start, bool shutGate, bool closeNorth, bool closeSouth)
    {
        int cut = Mathf.RoundToInt(Height * .124f);
        bool Occupied(Vector2Int cell)
        {
            int i = Index(cell);
            if (i < 0) return false;
            return !Allowed[i] || Pits[i] || (shutGate && cell.x == GateColumn && Entrance[i]) ||
                ((closeNorth && cell.y == cut) || (closeSouth && cell.y == -cut)) && Open[i] && !Entrance[i];
        }
        var seen = new bool[Open.Length];
        var pending = new List<Vector2Int>();
        void Add(Vector2Int cell)
        {
            int index = Index(cell);
            if (index < 0 || seen[index]) return;
            // At the center of a 1-unit cell a 1.02-unit swept box touches the neighboring row and column.
            for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
                if (Occupied(cell + new Vector2Int(x, y))) return;
            seen[index] = true;
            pending.Add(cell);
        }
        if (start.HasValue) Add(Vector2Int.FloorToInt(start.Value));
        else
            for (int i = 0; i < Open.Length; i++)
            {
                Vector2Int cell = Cell(i);
                if (!Floor[i] || cell.x == -Width / 2 || cell.x == Width / 2 - 1 || cell.y == -Height / 2 || cell.y == Height / 2 - 1) Add(cell);
            }
        for (int i = 0; i < pending.Count; i++)
            foreach (var step in Steps) Add(pending[i] + step);
        return seen;
    }

    private bool TryPlaceAnchors(int spawnCount, int detourCount, ref ExpeditionRandom random)
    {
        var taken = new List<Vector2> { Vector2.zero };
        Vector2 preferredDrop = new(4.5f, random.NextIndex(2) == 0 ? -1.5f : 1.5f);
        if (!Pick(Rooms[CoreRoom], preferredDrop, 2.5f, 3.8f, taken, out Drop)) return false;
        var meteor = new List<VolcanoNestSocket>();
        foreach (int id in new[] { NorthOuter, SouthOuter, NorthRoom, SouthRoom, JoinRoom, InnerRoom, CoreRoom })
        {
            Room room = Rooms[id];
            if (room == null) continue;
            Vector2 preferred = room.Center + Offset(3.4f, ref random);
            if (!Pick(room, preferred, 3.4f, 3.8f, taken, out var point)) return false;
            meteor.Add(new VolcanoNestSocket(point, room.Zone));
        }
        Meteors = meteor.ToArray();

        Spawn = new VolcanoNestSocket[spawnCount];
        bool upper = random.NextIndex(2) == 0;
        var spawnRooms = new[] { upper ? NorthOuter : SouthOuter, CoreRoom, upper ? SouthRoom : NorthRoom,
            Rooms[InnerRoom] == null ? JoinRoom : InnerRoom };
        for (int i = 0; i < Spawn.Length; i++)
        {
            Room room = Rooms[spawnRooms[i]];
            if (!Pick(room, room.Center + Offset(4.3f, ref random), 1.65f, 3.15f, taken, out var point)) return false;
            Spawn[i] = new VolcanoNestSocket(point, room.Zone);
        }

        Detours = new Vector2[detourCount];
        for (int i = 0; i < Detours.Length; i++)
        {
            Room room = Rooms[i % 2 == 0 ? NorthRoom : SouthRoom];
            if (!Pick(room, room.Center + Offset(5, ref random), 1.65f, 3.1f, taken, out Detours[i])) return false;
        }
        return true;
    }

    private bool Pick(Room room, Vector2 preferred, float clearance, float spacing, List<Vector2> taken, out Vector2 point)
    {
        point = default;
        float best = float.PositiveInfinity;
        for (int i = 0; i < Zones.Length; i++)
        {
            if (!Open[i] || Zones[i].RoomId != room.Zone.RoomId) continue;
            Vector2 candidate = Center(Cell(i));
            float distance = (candidate - preferred).sqrMagnitude;
            if (distance >= best) continue;
            bool separated = true;
            foreach (var other in taken)
                if ((candidate - other).sqrMagnitude < spacing * spacing) { separated = false; break; }
            if (!separated || !HasRoomClearance(candidate, room.Zone.RoomId, clearance)) continue;
            point = candidate;
            best = distance;
        }
        if (float.IsPositiveInfinity(best)) return false;
        taken.Add(point);
        return true;
    }

    private bool HasRoomClearance(Vector2 point, int roomId, float clearance)
    {
        Vector2Int min = Vector2Int.FloorToInt(point - Vector2.one * clearance), max = Vector2Int.FloorToInt(point + Vector2.one * clearance);
        for (int y = min.y; y <= max.y; y++)
        for (int x = min.x; x <= max.x; x++)
        {
            int i = Index(new Vector2Int(x, y));
            if (i < 0 || !Open[i] || Zones[i].RoomId != roomId) return false;
        }
        return true;
    }

    private int Index(Vector2Int cell)
    {
        int x = cell.x + Width / 2, y = cell.y + Height / 2;
        return x >= 0 && x < Width && y >= 0 && y < Height ? y * Width + x : -1;
    }

    private Vector2Int Cell(int index) => new(index % Width - Width / 2, index / Width - Height / 2);
    private static Vector2 Center(Vector2Int cell) => (Vector2)cell + Vector2.one * .5f;
    private static float Range(ref ExpeditionRandom random, float min, float max) =>
        Mathf.Lerp(min, max, (float)(random.NextUInt64() >> 40) / 16777216);
    private static Vector2 Offset(float radius, ref ExpeditionRandom random)
    {
        float angle = Range(ref random, 0, 2 * Mathf.PI);
        return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
    }
}
