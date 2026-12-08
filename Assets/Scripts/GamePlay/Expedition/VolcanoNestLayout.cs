using System;
using System.Collections.Generic;
using UnityEngine;

public enum VolcanoNestRoomKind { Entry, Intermediate, Core, Passage }
public enum VolcanoNestRoomRole { None, Spawn, Reward }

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

public readonly struct VolcanoNestRoomInfo
{
    public VolcanoNestZone Zone { get; }
    public VolcanoNestRoomRole Role { get; }
    public Vector2 Center { get; }

    internal VolcanoNestRoomInfo(VolcanoNestZone zone, VolcanoNestRoomRole role, Vector2 center)
    {
        Zone = zone;
        Role = role;
        Center = center;
    }
}

[Serializable]
public sealed class VolcanoLayoutSettings
{
    [Tooltip("Distance between neighbouring chambers. Smaller means more, tighter chambers.")]
    [Range(24, 44)] public float roomSpacing = 30;
    [Tooltip("Must leave a 3-cell-wide walkable core for the expedition path checks.")]
    [Range(5, 10)] public float tunnelWidth = 6;
    [Tooltip("Share of chambers widened into large halls.")]
    [Range(0, 1)] public float hallShare = .2f;
    [Tooltip("Shortest entrance-to-core walk in units. 900 is about two minutes at move speed 7.5.")]
    [Min(0)] public float targetRouteLength = 900;
    [Range(1, 4)] public int gateCount = 3;
    [Tooltip("Extra corridors that close maze loops. They never shorten the route below the target.")]
    [Range(0, 10)] public int loopCount = 4;
    [Tooltip("Rock kept between the cave and the edge of its region.")]
    [Range(2, 20)] public float wallMargin = 6;
    [Tooltip("Share of the volcano's quadrant region the cave covers. The rest stays open field.")]
    [Range(.3f, 1)] public float regionFill = .6f;
}

// An ant-nest maze: chambers on a jittered grid locked to the core, joined by a random
// spanning tree so the route winds, plus a few loops and dead-end reward chambers.
// Cells are row-major, and local position (0, 0) is the core at the grid's center.
internal sealed class VolcanoNestLayout
{
    private const float CoreRadius = 13;
    // Narrower tunnels fail the expedition's path check, which needs a 3x3 clear area around each step.
    private const float MinTunnelWidth = 5;
    private static readonly Vector2Int[] GridSteps = { Vector2Int.right, Vector2Int.left, Vector2Int.up, Vector2Int.down };

    internal sealed class Room
    {
        internal Vector2Int Grid;
        internal Vector2 Center;
        internal float Radius;
        internal bool IsHall;
        internal VolcanoNestRoomKind Kind = VolcanoNestRoomKind.Intermediate;
        internal VolcanoNestRoomRole Role;
        internal int Depth;
        internal Vector2 GateExit;   // Entrance chambers only: a point just outside the hull.
        internal readonly List<int> Links = new();
    }

    internal readonly int Width, Height;
    internal readonly bool[] Hull, Open;
    internal readonly int[] RoomOf;   // Chamber index of an open cell, -1 for tunnels and rock.
    internal readonly List<Room> Rooms = new();
    internal Vector2 Entry, Drop;
    internal Vector2[] Spawns, Detours;
    internal float RouteLength;

    private readonly VolcanoLayoutSettings settings;
    private ExpeditionRandom random;
    private int core;

    private VolcanoNestLayout(int width, int height, VolcanoLayoutSettings settings, ulong seed)
    {
        Width = width;
        Height = height;
        this.settings = settings;
        random = new ExpeditionRandom(seed);
        Hull = new bool[width * height];
        Open = new bool[width * height];
        RoomOf = new int[width * height];
        Array.Fill(RoomOf, -1);
    }

    internal static VolcanoNestLayout Generate(int width, int height, bool[] allowed, ulong seed, Vector2 towardHub,
        int spawnCount, int detourCount, VolcanoLayoutSettings settings)
    {
        var layout = new VolcanoNestLayout(width, height, settings, seed);
        layout.BuildHull(allowed);
        layout.PlaceRooms();
        layout.GrowMaze();
        var gates = layout.ChooseGates(towardHub);
        layout.AddLoops(gates);
        layout.AssignRoles(gates, spawnCount, detourCount);
        layout.Carve();
        layout.Verify();
        return layout;
    }

    internal bool TryGetZone(Vector2 point, out VolcanoNestZone zone)
    {
        int i = IndexOf(Vector2Int.FloorToInt(point));
        zone = default;
        if (i < 0 || !Open[i]) return false;
        zone = RoomOf[i] >= 0 ? ZoneOf(RoomOf[i]) : new VolcanoNestZone(-1, VolcanoNestRoomKind.Passage, 0);
        return true;
    }

    internal VolcanoNestZone ZoneOf(int room) => new(room, Rooms[room].Kind, Rooms[room].Depth);

    internal bool ContainsFootprint(Vector2 point)
    {
        int i = IndexOf(Vector2Int.FloorToInt(point));
        return i >= 0 && Hull[i];
    }

    internal Vector2Int CellOf(int index) => new(index % Width - Width / 2, index / Width - Height / 2);

    internal int IndexOf(Vector2Int cell)
    {
        int x = cell.x + Width / 2, y = cell.y + Height / 2;
        return x >= 0 && x < Width && y >= 0 && y < Height ? y * Width + x : -1;
    }

    // The hull is a lumpy blob around the core, grown until it covers `regionFill` of the
    // allowed region, so the cave sits inside its quadrant instead of filling it.
    private void BuildHull(bool[] allowed)
    {
        var toEdge = DistanceToOutside(allowed);
        ulong edgeSeed = random.NextUInt64(), blobSeed = random.NextUInt64();
        var usable = new bool[Hull.Length];
        var reach = new float[Hull.Length];   // Blob size needed to cover each cell.
        int usableCount = 0;
        for (int i = 0; i < Hull.Length; i++)
        {
            Vector2 p = CellOf(i);
            usable[i] = toEdge[i] >= settings.wallMargin + 6 * ValueNoise(p / (settings.roomSpacing * 1.5f), edgeSeed);
            if (usable[i]) usableCount++;
            Vector2 unit = new Vector2(p.x / Width, p.y / Height) * 2;   // The region's box maps to the unit square.
            float lump = .75f + .5f * ValueNoise(unit.normalized * 2.5f + Vector2.one * 10, blobSeed);
            reach[i] = unit.magnitude / lump;
        }

        // Binary search the blob size whose usable cells match the requested share.
        float low = 0, high = 4;
        for (int step = 0; step < 16; step++)
        {
            float size = (low + high) * .5f;
            int covered = 0;
            for (int i = 0; i < Hull.Length; i++)
                if (usable[i] && reach[i] <= size) covered++;
            if (covered < usableCount * settings.regionFill) low = size;
            else high = size;
        }
        for (int i = 0; i < Hull.Length; i++) Hull[i] = usable[i] && reach[i] <= high;
    }

    // A chamber is kept only where it fits inside the hull with a little rock around it.
    private void PlaceRooms()
    {
        var toEdge = DistanceToOutside(Hull);
        float spacing = settings.roomSpacing, jitter = spacing * .3f;
        int reachX = Mathf.CeilToInt(Width / 2f / spacing), reachY = Mathf.CeilToInt(Height / 2f / spacing);
        for (int gy = -reachY; gy <= reachY; gy++)
        for (int gx = -reachX; gx <= reachX; gx++)
        {
            bool isCore = gx == 0 && gy == 0;
            bool hall = !isCore && Range(0, 1) < settings.hallShare;
            Vector2 center = isCore ? Vector2.zero
                : new Vector2(gx, gy) * spacing + new Vector2(Range(-jitter, jitter), Range(-jitter, jitter));
            float radius = isCore ? CoreRadius : hall ? Range(.36f, .46f) * spacing : Range(.15f, .22f) * spacing;
            int i = IndexOf(Vector2Int.FloorToInt(center));
            if (i < 0 || toEdge[i] < radius + 2)
            {
                if (isCore) throw new ArgumentException("The volcano core chamber does not fit inside its region.");
                continue;
            }
            if (isCore) core = Rooms.Count;
            Rooms.Add(new Room { Grid = new Vector2Int(gx, gy), Center = center, Radius = radius, IsHall = hall });
        }
    }

    // A depth-first random walk from the core gives the long, winding corridors of a maze.
    private void GrowMaze()
    {
        var byGrid = new Dictionary<Vector2Int, int>();
        for (int i = 0; i < Rooms.Count; i++) byGrid.Add(Rooms[i].Grid, i);
        var visited = new bool[Rooms.Count];
        var stack = new Stack<int>();
        var options = new List<int>(4);
        stack.Push(core);
        visited[core] = true;
        while (stack.Count > 0)
        {
            int room = stack.Peek();
            options.Clear();
            foreach (var step in GridSteps)
                if (byGrid.TryGetValue(Rooms[room].Grid + step, out int next) && !visited[next]) options.Add(next);
            if (options.Count == 0) { stack.Pop(); continue; }
            int pick = options[random.NextIndex(options.Count)];
            Link(room, pick);
            visited[pick] = true;
            stack.Push(pick);
        }
        // Chambers the hull outline cut off from the core are dropped.
        for (int i = Rooms.Count - 1; i >= 0; i--)
            if (!visited[i]) RemoveRoom(i);
    }

    // Entrances are edge chambers that can tunnel straight out toward the hub. The first one is the
    // chamber whose route is nearest the target without being shorter; the others must also reach it.
    private List<int> ChooseGates(Vector2 towardHub)
    {
        var distance = DistancesFrom(core);
        float target = settings.targetRouteLength;
        var candidates = new List<int>();
        for (int i = 0; i < Rooms.Count; i++)
            if (i != core && TryFindExit(Rooms[i], towardHub, out Rooms[i].GateExit)) candidates.Add(i);
        if (candidates.Count == 0) throw new ArgumentException("No volcano chamber can open an entrance toward the hub.");
        candidates.Sort((a, b) => Score(a).CompareTo(Score(b)));

        var gates = new List<int>();
        foreach (int room in candidates)
        {
            if (gates.Count == settings.gateCount || (gates.Count > 0 && distance[room] < target)) break;
            if (gates.TrueForAll(g => (Rooms[g].Center - Rooms[room].Center).magnitude >= settings.roomSpacing * 3)) gates.Add(room);
        }
        foreach (int gate in gates) Rooms[gate].Kind = VolcanoNestRoomKind.Entry;
        return gates;

        // Routes at or above the target come first, nearest to it. Shorter ones follow, longest first.
        float Score(int room) => distance[room] >= target ? distance[room] - target : 1e6f - distance[room];
    }

    private bool TryFindExit(Room room, Vector2 towardHub, out Vector2 exit)
    {
        foreach (var direction in new[] { new Vector2(Mathf.Sign(towardHub.x), 0), new Vector2(0, Mathf.Sign(towardHub.y)) })
            for (float d = room.Radius; d <= room.Radius + settings.roomSpacing * 1.5f; d++)
            {
                int i = IndexOf(Vector2Int.FloorToInt(room.Center + direction * d));
                if (i < 0) break;
                if (Hull[i]) continue;
                exit = room.Center + direction * (d + 3);
                return true;
            }
        exit = default;
        return false;
    }

    // Extra links between grid neighbours break up the tree, but only where every entrance stays at
    // least as far from the core as the target (or as before, if the maze was already short).
    private void AddLoops(List<int> gates)
    {
        var candidates = new List<(int A, int B)>();
        for (int a = 0; a < Rooms.Count; a++)
        for (int b = a + 1; b < Rooms.Count; b++)
            if ((Rooms[a].Grid - Rooms[b].Grid).sqrMagnitude == 1 && !Rooms[a].Links.Contains(b)) candidates.Add((a, b));
        float floor = Mathf.Min(ShortestGateRoute(gates), settings.targetRouteLength);
        for (int added = 0; added < settings.loopCount && candidates.Count > 0;)
        {
            int pick = random.NextIndex(candidates.Count);
            var (a, b) = candidates[pick];
            candidates.RemoveAt(pick);
            Link(a, b);
            if (ShortestGateRoute(gates) >= floor) added++;
            else Unlink(a, b);
        }
        RouteLength = ShortestGateRoute(gates);
    }

    private void AssignRoles(List<int> gates, int spawnCount, int detourCount)
    {
        Rooms[core].Kind = VolcanoNestRoomKind.Core;
        var steps = StepsFrom(gates);
        for (int i = 0; i < Rooms.Count; i++) Rooms[i].Depth = steps[i];

        var route = ShortestPath(gates[0], core);
        Entry = Rooms[gates[0]].GateExit;
        Drop = Vector2.MoveTowards(Vector2.zero, Rooms[route[route.Count - 2]].Center, CoreRadius * .5f);

        // Reinforcements wait in chambers spread evenly between the entrance and the core.
        // A very short route can put two of them in one chamber.
        var between = route.Count > 2 ? route.GetRange(1, route.Count - 2) : route.GetRange(0, 1);
        Spawns = new Vector2[spawnCount];
        for (int i = 0; i < spawnCount; i++)
        {
            var room = Rooms[between[between.Count * (2 * i + 1) / (2 * spawnCount)]];
            room.Role = VolcanoNestRoomRole.Spawn;
            Spawns[i] = room.Center;
        }

        // Chambers far off the main route become rewards, dead ends first.
        var offRoute = DistancesFrom(route.ToArray());
        var candidates = new List<int>();
        for (int i = 0; i < Rooms.Count; i++)
            if (Rooms[i].Kind == VolcanoNestRoomKind.Intermediate && Rooms[i].Role == VolcanoNestRoomRole.None && offRoute[i] > 0)
                candidates.Add(i);
        if (candidates.Count < detourCount) throw new ArgumentException("The volcano maze has too few side chambers for its rewards.");
        candidates.Sort((a, b) => Rooms[a].Links.Count != Rooms[b].Links.Count
            ? Rooms[a].Links.Count.CompareTo(Rooms[b].Links.Count)
            : offRoute[b].CompareTo(offRoute[a]));
        Detours = new Vector2[detourCount];
        for (int i = 0; i < detourCount; i++)
        {
            var reward = Rooms[candidates[i]];
            reward.Role = VolcanoNestRoomRole.Reward;
            reward.Radius = Mathf.Max(reward.Radius, settings.roomSpacing * .25f);
            Detours[i] = reward.Center;
        }
    }

    // Chambers first, so tunnels run center to center through any pillar and always connect.
    private void Carve()
    {
        for (int i = 0; i < Rooms.Count; i++) CarveRoom(i);
        for (int a = 0; a < Rooms.Count; a++)
        {
            foreach (int b in Rooms[a].Links)
                if (a < b) CarveTunnel(Rooms[a].Center, Rooms[b].Center, Range(-.45f, .45f));
            if (Rooms[a].Kind == VolcanoNestRoomKind.Entry) CarveTunnel(Rooms[a].Center, Rooms[a].GateExit, 0);
        }
    }

    // A quadratic curve bent sideways by `bend` (a fraction of its length) with a wavering width.
    private void CarveTunnel(Vector2 from, Vector2 to, float bend)
    {
        Vector2 control = (from + to) * .5f + Vector2.Perpendicular(to - from) * bend;
        float phase = Range(0, 2 * Mathf.PI);
        int samples = Mathf.CeilToInt((to - from).magnitude * 2);
        for (int s = 0; s <= samples; s++)
        {
            float t = s / (float)samples;
            Vector2 point = Vector2.Lerp(Vector2.Lerp(from, control, t), Vector2.Lerp(control, to, t), t);
            float radius = Mathf.Max(settings.tunnelWidth, MinTunnelWidth) * .5f * (1 + .15f * Mathf.Sin(t * 9 + phase));
            ForDisk(point, radius, i => Open[i] = true);
        }
    }

    // A noisy ellipse. Plain halls get a few rock pillars so they read as caverns, not arenas.
    private void CarveRoom(int id)
    {
        var room = Rooms[id];
        float aspect = room.Kind == VolcanoNestRoomKind.Core ? 1 : Range(.7f, 1.3f);
        float angle = Range(0, Mathf.PI), wobble1 = Range(0, 2 * Mathf.PI), wobble2 = Range(0, 2 * Mathf.PI);
        ForDisk(room.Center, room.Radius * 1.6f, i =>
        {
            Vector2 offset = (Vector2)CellOf(i) + Vector2.one * .5f - room.Center;
            Vector2 local = Rotate(offset, -angle);
            local.x /= aspect;
            float theta = Mathf.Atan2(local.y, local.x);
            float edge = room.Radius * (1 + .12f * Mathf.Sin(2 * theta + wobble1) + .08f * Mathf.Sin(5 * theta + wobble2));
            if (!Hull[i] || local.sqrMagnitude > edge * edge) return;
            Open[i] = true;
            // Where chambers overlap, a cell belongs to the nearer center.
            int owner = RoomOf[i];
            if (owner < 0 || ((Vector2)CellOf(i) + Vector2.one * .5f - Rooms[owner].Center).sqrMagnitude > offset.sqrMagnitude) RoomOf[i] = id;
        });

        if (!room.IsHall || room.Role != VolcanoNestRoomRole.None) return;
        for (int pillars = random.NextIndex(3); pillars > 0; pillars--)
        {
            Vector2 point = room.Center + Rotate(Vector2.right, Range(0, 2 * Mathf.PI)) * Range(.25f, .5f) * room.Radius;
            ForDisk(point, Range(1.5f, 2.5f), i =>
            {
                if (RoomOf[i] != id) return;
                Open[i] = false;
                RoomOf[i] = -1;
            });
        }
    }

    private void ForDisk(Vector2 center, float radius, Action<int> visit)
    {
        int r = Mathf.CeilToInt(radius);
        var origin = Vector2Int.FloorToInt(center);
        for (int y = -r; y <= r; y++)
        for (int x = -r; x <= r; x++)
        {
            var cell = origin + new Vector2Int(x, y);
            int i = IndexOf(cell);
            if (i >= 0 && ((Vector2)cell + Vector2.one * .5f - center).sqrMagnitude <= radius * radius) visit(i);
        }
    }

    // Every chamber and anchor must be reachable from the main entrance by a body that needs
    // its whole 3x3 neighbourhood free of rock, matching the expedition's path clearance.
    private void Verify()
    {
        var reached = new bool[Open.Length];
        var queue = new Queue<int>();
        int start = IndexOf(Vector2Int.FloorToInt(Entry));
        if (!IsClear(start)) throw new ArgumentException("The volcano entrance is blocked.");
        reached[start] = true;
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            var cell = CellOf(queue.Dequeue());
            foreach (var step in GridSteps)
            {
                int next = IndexOf(cell + step);
                if (next < 0 || reached[next] || !IsClear(next)) continue;
                reached[next] = true;
                queue.Enqueue(next);
            }
        }
        var anchors = new List<Vector2> { Drop };
        anchors.AddRange(Spawns);
        anchors.AddRange(Detours);
        foreach (var room in Rooms) anchors.Add(room.Center);
        foreach (var point in anchors)
            if (!reached[IndexOf(Vector2Int.FloorToInt(point))])
                throw new ArgumentException("A volcano chamber is too narrow to reach from the entrance.");
    }

    private bool IsClear(int index)
    {
        if (index < 0) return false;
        var cell = CellOf(index);
        for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
        {
            int i = IndexOf(cell + new Vector2Int(x, y));
            if (i < 0 || (Hull[i] && !Open[i])) return false;
        }
        return true;
    }

    // --- Chamber graph. An edge's length is the straight distance between chamber centers. ---

    private void Link(int a, int b) { Rooms[a].Links.Add(b); Rooms[b].Links.Add(a); }
    private void Unlink(int a, int b) { Rooms[a].Links.Remove(b); Rooms[b].Links.Remove(a); }

    private void RemoveRoom(int index)
    {
        Rooms.RemoveAt(index);
        if (core > index) core--;
        foreach (var room in Rooms)
            for (int i = 0; i < room.Links.Count; i++)
                if (room.Links[i] > index) room.Links[i]--;
    }

    private float ShortestGateRoute(List<int> gates)
    {
        var distance = DistancesFrom(core);
        float shortest = float.MaxValue;
        foreach (int gate in gates)
            shortest = Mathf.Min(shortest, distance[gate] + (Rooms[gate].GateExit - Rooms[gate].Center).magnitude);
        return shortest;
    }

    // Dijkstra with a linear scan. Fine for the hundred or so chambers a region holds.
    private float[] DistancesFrom(params int[] sources)
    {
        var distance = new float[Rooms.Count];
        var done = new bool[Rooms.Count];
        Array.Fill(distance, float.MaxValue);
        foreach (int source in sources) distance[source] = 0;
        while (true)
        {
            int best = -1;
            for (int i = 0; i < Rooms.Count; i++)
                if (!done[i] && distance[i] < float.MaxValue && (best < 0 || distance[i] < distance[best])) best = i;
            if (best < 0) return distance;
            done[best] = true;
            foreach (int next in Rooms[best].Links)
                distance[next] = Mathf.Min(distance[next], distance[best] + (Rooms[next].Center - Rooms[best].Center).magnitude);
        }
    }

    private List<int> ShortestPath(int from, int to)
    {
        var distance = DistancesFrom(to);
        var path = new List<int> { from };
        while (path[path.Count - 1] != to)
        {
            int best = -1;
            foreach (int next in Rooms[path[path.Count - 1]].Links)
                if (best < 0 || distance[next] < distance[best]) best = next;
            path.Add(best);
        }
        return path;
    }

    private int[] StepsFrom(List<int> sources)
    {
        var steps = new int[Rooms.Count];
        Array.Fill(steps, -1);
        var queue = new Queue<int>(sources);
        foreach (int source in sources) steps[source] = 0;
        while (queue.Count > 0)
        {
            int room = queue.Dequeue();
            foreach (int next in Rooms[room].Links)
                if (steps[next] < 0) { steps[next] = steps[room] + 1; queue.Enqueue(next); }
        }
        return steps;
    }

    // Chebyshev distance in cells to the nearest cell outside the mask. The array border counts as outside.
    private int[] DistanceToOutside(bool[] inside)
    {
        var distance = new int[inside.Length];
        var queue = new Queue<int>();
        for (int i = 0; i < inside.Length; i++)
        {
            var c = CellOf(i);
            int border = 1 + Mathf.Min(Mathf.Min(c.x + Width / 2, Width / 2 - 1 - c.x), Mathf.Min(c.y + Height / 2, Height / 2 - 1 - c.y));
            distance[i] = inside[i] ? border : 0;
            if (!inside[i]) queue.Enqueue(i);
        }
        while (queue.Count > 0)
        {
            int i = queue.Dequeue();
            var cell = CellOf(i);
            for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                int next = IndexOf(cell + new Vector2Int(x, y));
                if (next < 0 || distance[next] <= distance[i] + 1) continue;
                distance[next] = distance[i] + 1;
                queue.Enqueue(next);
            }
        }
        return distance;
    }

    private float Range(float min, float max) => Mathf.Lerp(min, max, (random.NextUInt64() >> 40) / 16777216f);

    private static Vector2 Rotate(Vector2 v, float angle)
    {
        float c = Mathf.Cos(angle), s = Mathf.Sin(angle);
        return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
    }

    // Smooth value noise in [0, 1], seeded and identical on every platform.
    private static float ValueNoise(Vector2 p, ulong seed)
    {
        int x = Mathf.FloorToInt(p.x), y = Mathf.FloorToInt(p.y);
        float fx = p.x - x, fy = p.y - y;
        fx = fx * fx * (3 - 2 * fx);
        fy = fy * fy * (3 - 2 * fy);
        float bottom = Mathf.Lerp(Hash(x, y, seed), Hash(x + 1, y, seed), fx);
        float top = Mathf.Lerp(Hash(x, y + 1, seed), Hash(x + 1, y + 1, seed), fx);
        return Mathf.Lerp(bottom, top, fy);
    }

    private static float Hash(int x, int y, ulong seed) =>
        (new ExpeditionRandom(seed ^ ((ulong)(uint)x << 32 | (uint)y)).NextUInt64() >> 40) / 16777216f;
}
