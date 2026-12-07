using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Tilemaps;

// Paints the saved Volcano tilemaps once, before the expedition snapshots its walls.
[DisallowMultipleComponent]
public sealed class VolcanoRuntimeTerrain : MonoBehaviour
{
    private const int PitSeparation = 3;
    private const int OuterClearance = 4;
    private const int SmallestPit = 80;
    private const int LargestPit = 145;
    private const int PackingAttempts = 2200;
    private static readonly Vector2Int[] Steps = { Vector2Int.left, Vector2Int.right, Vector2Int.down, Vector2Int.up };

    [SerializeField, Min(1)] private int generationVersion = 1;
    [Header("Version 2 pit density")]
    [SerializeField, Range(12, 28), Tooltip("Target ordinary pit count, excluding the landmark. Clearance can limit available sites.")]
    private int ordinaryPitTarget = 23;
    [SerializeField, Tooltip("Inclusive area range in 1 by 1 tiles for roughly one third of ordinary pits.")]
    private Vector2Int smallPitArea = new(60, 88);
    [SerializeField] private Vector2Int regularPitArea = new(94, 124);
    [SerializeField] private Vector2Int mediumPitArea = new(128, 162);
    [SerializeField, Tooltip("Inclusive area range in tiles for the single landmark pit.")]
    private Vector2Int landmarkPitArea = new(480, 620);
    [SerializeField] private Tilemap floor;
    [SerializeField] private Tilemap pits;
    [SerializeField] private TileBase[] floorPalette = Array.Empty<TileBase>();
    [SerializeField] private TileBase[] pitPalette = Array.Empty<TileBase>();
    private readonly Dictionary<int, IReadOnlyList<VolcanoNestSocket>> meteorsByRoom = new();
    private VolcanoNestLayout nestLayout;
    private VolcanoNestRoomInfo[] graphRooms;
    private Grid nestGrid;
    private Vector3 nestOrigin;

    internal bool UsesClippedFootprint => generationVersion is 3 or 4 or 5 or 6 or 7;
    public bool HasNestLayout => nestLayout != null;
    public IReadOnlyList<VolcanoNestSocket> SpawnSockets { get; private set; } = Array.Empty<VolcanoNestSocket>();
    public IReadOnlyList<VolcanoNestSocket> MeteorSockets { get; private set; } = Array.Empty<VolcanoNestSocket>();
    public IReadOnlyList<VolcanoNestSocket> EntranceSockets { get; private set; } = Array.Empty<VolcanoNestSocket>();

    public bool TryGetZone(Vector2 worldPosition, out VolcanoNestZone zone)
    {
        if (nestLayout != null && nestGrid != null && float.IsFinite(worldPosition.x) && float.IsFinite(worldPosition.y))
            return nestLayout.TryGetZone(nestGrid.transform.InverseTransformPoint(worldPosition) - nestOrigin, out zone);
        zone = default;
        return false;
    }

    public IReadOnlyList<VolcanoOrganicRoomInfo> OrganicRooms { get; private set; } = Array.Empty<VolcanoOrganicRoomInfo>();
    public IReadOnlyList<VolcanoOrganicTunnelInfo> OrganicTunnels { get; private set; } = Array.Empty<VolcanoOrganicTunnelInfo>();

    public bool TryGetRoom(int roomId, out VolcanoNestRoomInfo room)
    {
        if (graphRooms != null && roomId >= 0 && roomId < graphRooms.Length)
        {
            room = graphRooms[roomId];
            return true;
        }
        room = default;
        return false;
    }

    public IReadOnlyList<VolcanoNestSocket> GetMeteorSockets(int roomId) =>
        meteorsByRoom.TryGetValue(roomId, out var sockets) ? sockets : Array.Empty<VolcanoNestSocket>();

    internal bool ContainsFootprint(Vector2 worldPosition) => nestLayout != null && nestGrid != null &&
        nestLayout.ContainsFootprint(nestGrid.transform.InverseTransformPoint(worldPosition) - nestOrigin);

    internal void Paint(int seed, int layoutVersion, ExpeditionNestAuthoring nest, ExpeditionPatternAuthoring pattern,
        IReadOnlyList<Transform> detours, ExpeditionBoundary boundary)
    {
        if (!Application.isPlaying) throw new ArgumentException("Generate volcano terrain on a live scene instance.");
        Grid grid = pits != null ? pits.GetComponentInParent<Grid>(true) : null;
        if (generationVersion < 1 || grid == null || floor == null || floor == pits || pits != pattern.obstacles ||
            floor.transform.parent != grid.transform || pits.transform.parent != grid.transform ||
            !grid.transform.IsChildOf(transform) || floor.TryGetComponent<Collider2D>(out _) ||
            !pits.TryGetComponent<TilemapCollider2D>(out var collider) || !collider.enabled || collider.isTrigger ||
            !pits.TryGetComponent<CompositeCollider2D>(out var composite) || !composite.enabled || composite.isTrigger ||
            pits.gameObject.layer != LayerMask.NameToLayer("World") || floorPalette == null || pitPalette == null ||
            floorPalette.Length != 4 || pitPalette.Length != 8 || Array.Exists(floorPalette, tile => tile == null) ||
            Array.Exists(pitPalette, tile => !(tile is Tile solid) || solid.colliderType != Tile.ColliderType.Grid))
            throw new ArgumentException("The volcano template needs aligned saved floor and solid pit Tilemaps and their palettes.");

        int width = Mathf.RoundToInt(nest.size.x);
        int height = Mathf.RoundToInt(nest.size.y);
        Vector3Int origin = grid.WorldToCell(nest.center.position);
        Vector3 originLocal = grid.CellToLocal(origin);
        Vector3 coreLocal = grid.transform.InverseTransformPoint(pattern.core.position) - originLocal;
        bool validSize = generationVersion switch
        {
            6 or 7 => width >= 220 && height >= 165 && (long)width * height <= 180000,
            3 or 4 or 5 => width >= 220 && height >= 165 && (long)width * height <= 100000,
            _ => width >= 60 && width <= 100 && height >= 48 && height <= 80
        };
        if (width != nest.size.x || height != nest.size.y || !validSize ||
            width % 2 != 0 || height % 2 != 0 || origin.z != 0 || coreLocal.sqrMagnitude > .000001f ||
            ((Vector2)nest.center.position - (Vector2)pattern.core.position).sqrMagnitude > .000001f)
            throw new ArgumentException("Keep the volcano core centered on an even-sized, cell-aligned template with room for its selected generation version.");

        var sockets = GetComponent<ExpeditionPatternSockets>();
        if (sockets == null || sockets.MeteorPoints.Count == 0 || detours.Count == 0)
            throw new ArgumentException("The volcano template needs its saved meteor sockets and detour points.");
        ulong terrainSeed = ExpeditionSeed.Derive(seed, layoutVersion, "volcano-terrain", "volcano", generationVersion.ToString(CultureInfo.InvariantCulture));
        if (UsesClippedFootprint)
        {
            PaintNest(width, height, terrainSeed, grid, origin, originLocal, boundary, pattern, sockets, detours);
            return;
        }

        Vector2 Local(Transform point)
        {
            if (point == null || !point.IsChildOf(transform)) throw new ArgumentException("Keep volcano anchors below the template root.");
            Vector2 local = grid.transform.InverseTransformPoint(point.position) - originLocal;
            if (Mathf.Abs(local.x) > width / 2f - 3 || Mathf.Abs(local.y) > height / 2f - 3)
                throw new ArgumentException($"Volcano anchor {point.name} needs three units of clearance inside the region bounds.");
            return local;
        }

        Vector2 entry = Local(pattern.entry);
        var anchors = new List<Vector2> { Local(pattern.drop) };
        foreach (var point in pattern.reinforcementPoints) anchors.Add(Local(point));
        foreach (var point in sockets.MeteorPoints) anchors.Add(Local(point));
        foreach (var point in detours) anchors.Add(Local(point));
        Vector2 outsideDirection = (Vector2)grid.transform.InverseTransformPoint(boundary.Center) - (entry + (Vector2)originLocal);
        var generated = GenerateConfigured(width, height, terrainSeed, entry, outsideDirection.normalized, anchors);
        Apply(generated, origin);
    }

    private void PaintNest(int width, int height, ulong seed, Grid grid, Vector3Int origin, Vector3 originLocal,
        ExpeditionBoundary boundary, ExpeditionPatternAuthoring pattern, ExpeditionPatternSockets sockets, IReadOnlyList<Transform> detours)
    {
        ValidateAnchor(pattern.entry);
        ValidateAnchor(pattern.drop);
        foreach (var point in pattern.reinforcementPoints) ValidateAnchor(point);
        foreach (var point in sockets.MeteorPoints) ValidateAnchor(point);
        foreach (var point in detours) ValidateAnchor(point);

        Vector2 localHub = grid.transform.InverseTransformPoint(boundary.Center) - originLocal;
        var allowed = new bool[width * height];
        // The cell's full square must fit inside the field and Volcano's quadrant, including the collider margin.
        for (int i = 0; i < allowed.Length; i++)
        {
            Vector2 center = WorldPoint(new Vector2(i % width - width / 2 + .5f, i / width - height / 2 + .5f));
            Vector2 min = center - Vector2.one * .505f, max = center + Vector2.one * .505f;
            allowed[i] = max.x < boundary.Center.x && center.y > boundary.Center.y &&
                boundary.Contains(min) && boundary.Contains(max) &&
                boundary.Contains(new Vector2(min.x, max.y)) && boundary.Contains(new Vector2(max.x, min.y));
        }
        Vector2 towardHub = localHub.normalized;
        int spawnCount = pattern.reinforcementPoints.Length;
        var layout = generationVersion switch
        {
            7 => VolcanoNestLayout.GenerateOrganicGraph(width, height, allowed, seed, towardHub, spawnCount, detours.Count),
            6 => VolcanoNestLayout.GenerateComplexGraph(width, height, allowed, seed, towardHub, spawnCount, detours.Count),
            5 => VolcanoNestLayout.GenerateRoomGraph(width, height, allowed, seed, towardHub, spawnCount, detours.Count),
            4 => VolcanoNestLayout.GenerateAntNest(width, height, allowed, seed, towardHub, spawnCount, detours.Count),
            _ => VolcanoNestLayout.Generate(width, height, allowed, seed, towardHub, spawnCount, detours.Count)
        };
        var paint = new Terrain(width, height, seed) { Pits = layout.Pits };
        Array.Copy(layout.Floor, paint.Floor, layout.Floor.Length);
        Array.Copy(layout.Open, paint.Reserved, layout.Open.Length);
        Apply(paint, origin, layout);

        Move(pattern.entry, layout.Entry);
        Move(pattern.drop, layout.Drop);
        for (int i = 0; i < detours.Count; i++) Move(detours[i], layout.Detours[i]);
        var spawnPoints = new VolcanoNestSocket[layout.Spawn.Length];
        for (int i = 0; i < spawnPoints.Length; i++)
        {
            var local = layout.Spawn[i];
            Move(pattern.reinforcementPoints[i], local.Position);
            spawnPoints[i] = new VolcanoNestSocket(WorldPoint(local.Position), local.Zone);
        }
        var meteorPoints = new VolcanoNestSocket[layout.Meteors.Length];
        for (int i = 0; i < meteorPoints.Length; i++)
        {
            var local = layout.Meteors[i];
            meteorPoints[i] = new VolcanoNestSocket(WorldPoint(local.Position), local.Zone);
            meteorsByRoom.Add(local.RoomId, Array.AsReadOnly(new[] { meteorPoints[i] }));
        }
        for (int i = 0; i < sockets.MeteorPoints.Count; i++)
        {
            int socket = i == sockets.MeteorPoints.Count - 1 ? layout.Meteors.Length - 1 : i % layout.Meteors.Length;
            Move(sockets.MeteorPoints[i], layout.Meteors[socket].Position);
        }
        nestGrid = grid;
        nestOrigin = originLocal;
        SpawnSockets = Array.AsReadOnly(spawnPoints);
        MeteorSockets = Array.AsReadOnly(meteorPoints);
        if (layout.AntEntrances != null)
        {
            var entries = new VolcanoNestSocket[layout.AntEntrances.Length];
            for (int i = 0; i < entries.Length; i++)
            {
                var portal = layout.AntEntrances[i];
                entries[i] = new VolcanoNestSocket(WorldPoint(portal.Position), portal.Zone);
            }
            EntranceSockets = Array.AsReadOnly(entries);
        }
        else if (layout.TryGetZone(layout.Entry, out var entrance))
            EntranceSockets = Array.AsReadOnly(new[] { new VolcanoNestSocket(WorldPoint(layout.Entry), entrance) });
        if (layout.GraphRooms != null)
        {
            graphRooms = new VolcanoNestRoomInfo[layout.GraphRooms.Length];
            for (int i = 0; i < graphRooms.Length; i++)
            {
                var room = layout.GraphRooms[i];
                graphRooms[i] = new VolcanoNestRoomInfo(room.Zone, room.SizeClass, room.Role, WorldPoint(room.Center),
                    room.Neighbors, room.IsOptionalBranch);
            }
        }
        if (layout.OrganicRooms != null)
        {
            var rooms = new VolcanoOrganicRoomInfo[layout.OrganicRooms.Length];
            for (int i = 0; i < rooms.Length; i++)
            {
                var room = layout.OrganicRooms[i];
                var outline = new Vector2[room.Outline.Count];
                for (int n = 0; n < outline.Length; n++) outline[n] = WorldPoint(room.Outline[n]);
                rooms[i] = new VolcanoOrganicRoomInfo(room.RoomId, room.ClusterId, room.Shape, room.Rotation,
                    room.Aspect, room.BlobCount, Array.AsReadOnly(outline));
            }
            OrganicRooms = Array.AsReadOnly(rooms);
            var tunnels = new VolcanoOrganicTunnelInfo[layout.OrganicTunnels.Length];
            for (int i = 0; i < tunnels.Length; i++)
            {
                var tunnel = layout.OrganicTunnels[i];
                var points = new Vector2[tunnel.Path.Count];
                for (int n = 0; n < points.Length; n++) points[n] = WorldPoint(tunnel.Path[n]);
                tunnels[i] = new VolcanoOrganicTunnelInfo(tunnel.RoomA, tunnel.RoomB, tunnel.Kind, Array.AsReadOnly(points),
                    tunnel.HalfWidths, tunnel.BetweenClusters);
            }
            OrganicTunnels = Array.AsReadOnly(tunnels);
        }
        nestLayout = layout;

        Vector2 WorldPoint(Vector2 local) => grid.transform.TransformPoint(originLocal + (Vector3)local);
        void Move(Transform anchor, Vector2 local)
        {
            Vector2 world = WorldPoint(local);
            anchor.position = new Vector3(world.x, world.y, anchor.position.z);
        }
        void ValidateAnchor(Transform anchor)
        {
            if (anchor == null || !anchor.IsChildOf(transform)) throw new ArgumentException("Keep volcano anchors below the generated template root.");
        }
    }

    internal void RefreshCollision()
    {
        pits.GetComponent<TilemapCollider2D>().ProcessTilemapChanges();
        var composite = pits.GetComponent<CompositeCollider2D>();
        if (composite.generationType == CompositeCollider2D.GenerationType.Manual) composite.GenerateGeometry();
        Physics2D.SyncTransforms();
    }

    private sealed class Terrain
    {
        internal readonly int Width, Height;
        internal readonly bool[] Floor, Reserved;
        internal bool[] Pits;
        internal readonly ulong Seed;

        internal Terrain(int width, int height, ulong seed)
        {
            Width = width;
            Height = height;
            Seed = seed;
            Floor = new bool[width * height];
            Reserved = new bool[Floor.Length];
        }

        internal Vector2Int Cell(int index) => new(index % Width - Width / 2, index / Width - Height / 2);

        internal int Index(Vector2Int cell)
        {
            int x = cell.x + Width / 2;
            int y = cell.y + Height / 2;
            return x >= 0 && x < Width && y >= 0 && y < Height ? y * Width + x : -1;
        }
    }

    private static Terrain Generate(int width, int height, ulong seed, Vector2 entry, Vector2 outsideDirection,
        IReadOnlyList<Vector2> anchors)
    {
        var terrain = PrepareTerrain(width, height, seed, entry, outsideDirection, anchors, out var random);
        var shapes = new List<Vector2Int[]>();
        for (int i = 0; i < 24; i++)
        {
            var shape = CreatePit(ref random);
            if (shape.Length >= SmallestPit && shape.Length <= LargestPit) shapes.Add(shape);
        }
        int best = 0;
        int preferredArea = width * height * 22 / 100;
        for (int pass = 0; pass < 3; pass++)
        {
            var packed = Pack(terrain, shapes, ref random, preferredArea, out int area);
            if (area <= best) continue;
            terrain.Pits = packed;
            best = area;
            if (area >= preferredArea) break;
        }
        if (terrain.Pits == null || best < width * height / 8)
            throw new ArgumentException("Volcano terrain could not pack enough separated pits around its reserved paths.");
        return terrain;
    }

    private Terrain GenerateConfigured(int width, int height, ulong seed, Vector2 entry, Vector2 outsideDirection,
        IReadOnlyList<Vector2> anchors)
    {
        if (generationVersion == 1) return Generate(width, height, seed, entry, outsideDirection, anchors);
        if (generationVersion != 2 || ordinaryPitTarget < 12 || ordinaryPitTarget > 28 ||
            !ValidArea(smallPitArea, 36, 130) || !ValidArea(regularPitArea, smallPitArea.y + 1, 175) ||
            !ValidArea(mediumPitArea, regularPitArea.y + 1, 230) || !ValidArea(landmarkPitArea, 340, 720))
            throw new ArgumentException("Set an available volcano generation version and ordered, non-overlapping pit area ranges.");

        var terrain = PrepareTerrain(width, height, seed, entry, outsideDirection, anchors, out var random, denseOutline: true);
        var bands = new[] { regularPitArea, mediumPitArea, smallPitArea };
        bool[] best = null;
        int bestScore = 0;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            bool keepCorners = attempt == 3;
            terrain.Pits = new bool[terrain.Floor.Length];
            var moat = CreateMoat(terrain);
            if (!PlaceDensePit(terrain, moat, landmarkPitArea, true, keepCorners, ref random)) continue;
            int firstBand = random.NextIndex(bands.Length);
            var placed = new int[bands.Length];
            int total = 0;
            for (int i = 0; i < ordinaryPitTarget; i++)
            {
                int band = (i + firstBand) % bands.Length;
                if (!PlaceDensePit(terrain, moat, bands[band], false, keepCorners, ref random)) continue;
                placed[band]++;
                total++;
            }
            int score = total * 4 + Math.Min(placed[0], Math.Min(placed[1], placed[2]));
            if ((best == null || score > bestScore) && HasConnectedPaths(terrain, entry, anchors))
            {
                best = terrain.Pits;
                bestScore = score;
                if (total == ordinaryPitTarget) break;
            }
        }
        terrain.Pits = best ?? throw new ArgumentException("The volcano landmark does not fit around the saved paths and anchors.");
        return terrain;
    }

    private static bool ValidArea(Vector2Int range, int min, int max) => range.x >= min && range.x <= range.y && range.y <= max;

    private static Terrain PrepareTerrain(int width, int height, ulong seed, Vector2 entry, Vector2 outsideDirection,
        IReadOnlyList<Vector2> anchors, out ExpeditionRandom random, bool denseOutline = false)
    {
        var terrain = new Terrain(width, height, seed);
        random = new ExpeditionRandom(seed);
        float phase = Range(ref random, 0, 2 * Mathf.PI);
        for (int i = 0; i < terrain.Floor.Length; i++)
        {
            Vector2 center = (Vector2)terrain.Cell(i) + Vector2.one * .5f;
            var normalized = new Vector2(center.x / (width * .5f), center.y / (height * .5f));
            float angle = Mathf.Atan2(normalized.y, normalized.x);
            float outline = .985f + .066f * Mathf.Sin(angle * 3 + phase) + .035f * Mathf.Cos(angle * 5 - phase);
            terrain.Floor[i] = denseOutline
                ? Mathf.Pow(Mathf.Abs(normalized.x), 3.25f) + Mathf.Pow(Mathf.Abs(normalized.y), 3.25f) < Mathf.Pow(outline, 3.25f)
                : normalized.sqrMagnitude < outline * outline;
        }

        Protect(terrain, Vector2.zero, 8.5f);
        Protect(terrain, entry, 2.75f);
        foreach (var anchor in anchors) Protect(terrain, anchor, 2.6f);

        // Keep a bent approach from the hub side. The gaps around each separate island form the other routes.
        Vector2 tangent = Vector2.Perpendicular(entry.normalized);
        Vector2 corner = entry * .55f + tangent * Range(ref random, -9, 9);
        ProtectSegment(terrain, Vector2.zero, corner);
        ProtectSegment(terrain, corner, entry);
        ProtectSegment(terrain, entry, entry + outsideDirection * 45);

        return terrain;
    }

    private static bool PlaceDensePit(Terrain terrain, bool[] moat, Vector2Int area, bool landmark, bool keepCorners, ref ExpeditionRandom random)
    {
        int size = area.x + random.NextIndex(area.y - area.x + 1);
        for (int attempt = 0; attempt < 4; attempt++)
        {
            var shape = CreateDenseOutline(size, ref random);
            if (!FindSite(terrain, moat, shape, landmark, ref random, out var site)) continue;
            Place(terrain, terrain.Pits, moat, site, shape, keepCorners);
            return true;
        }
        return false;
    }

    private static Vector2Int[] CreateDenseOutline(int area, ref ExpeditionRandom random)
    {
        float stretch = Range(ref random, 1.02f, 1.49f);
        float phase = Range(ref random, 0, 2 * Mathf.PI);
        float angle = random.NextIndex(2) * Mathf.PI * .5f + Range(ref random, -.38f, .38f);
        float exponent = Range(ref random, 2.75f, 4.2f);
        var axis = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        Vector2 cross = Vector2.Perpendicular(axis);
        int extent = Mathf.CeilToInt(Mathf.Sqrt(area));
        var ranked = new List<(Vector2Int Cell, float Distance)>();
        for (int y = -extent; y <= extent; y++)
        for (int x = -extent; x <= extent; x++)
        {
            var cell = new Vector2Int(x, y);
            float along = Vector2.Dot(cell, axis) / stretch;
            float across = Vector2.Dot(cell, cross);
            float theta = Mathf.Atan2(across, along);
            float lobes = 1 + .13f * Mathf.Sin(3 * theta + phase) + .08f * Mathf.Cos(5 * theta - phase);
            float distance = Mathf.Pow(Mathf.Abs(along) / lobes, exponent) + Mathf.Pow(Mathf.Abs(across) / lobes, exponent);
            ranked.Add((cell, distance));
        }
        ranked.Sort((a, b) =>
        {
            int order = a.Distance.CompareTo(b.Distance);
            if (order == 0) order = a.Cell.y.CompareTo(b.Cell.y);
            return order == 0 ? a.Cell.x.CompareTo(b.Cell.x) : order;
        });
        var connected = new List<Vector2Int>(area) { Vector2Int.zero };
        var used = new HashSet<Vector2Int> { Vector2Int.zero };
        while (connected.Count < area)
        {
            int before = connected.Count;
            foreach (var item in ranked)
            {
                if (used.Contains(item.Cell)) continue;
                foreach (var step in Steps)
                {
                    if (!used.Contains(item.Cell + step)) continue;
                    connected.Add(item.Cell);
                    used.Add(item.Cell);
                    break;
                }
                if (connected.Count == area) break;
            }
            if (before == connected.Count) throw new ArgumentException("Could not grow a connected volcano pit.");
        }
        return connected.ToArray();
    }

    private static bool FindSite(Terrain terrain, bool[] moat, Vector2Int[] shape, bool landmark, ref ExpeditionRandom random, out Vector2Int site)
    {
        site = default;
        var tips = new Vector2Int[Steps.Length];
        foreach (var cell in shape)
        for (int i = 0; i < Steps.Length; i++)
            if (Vector2.Dot(cell, Steps[i]) > Vector2.Dot(tips[i], Steps[i])) tips[i] = cell;

        int position = random.NextIndex(moat.Length);
        int best = -1;
        // A prime stride visits every cell in any supported map size without repeating the first valid corner.
        for (int i = 0; i < moat.Length; i++, position = (position + 137) % moat.Length)
        {
            if (moat[position] || !terrain.Floor[position]) continue;
            Vector2Int candidate = terrain.Cell(position);
            int contacts = 0;
            bool fits = true;
            for (int k = 0; k < tips.Length; k++)
            {
                if (!Available(candidate + tips[k])) { fits = false; break; }
                for (int distance = 1; distance <= PitSeparation + 1; distance++)
                {
                    if (Available(candidate + tips[k] + Steps[k] * distance)) continue;
                    contacts += PitSeparation + 2 - distance;
                    break;
                }
            }
            if (!fits || contacts <= best || !Fits(terrain, moat, candidate, shape)) continue;
            site = candidate;
            best = contacts;
            if (contacts == Steps.Length * (PitSeparation + 1) || (landmark && contacts >= 8)) break;
        }
        return best >= 0;

        bool Available(Vector2Int cell)
        {
            int index = terrain.Index(cell);
            return index >= 0 && !moat[index] && terrain.Floor[index];
        }
    }

    private static bool HasConnectedPaths(Terrain terrain, Vector2 entry, IReadOnlyList<Vector2> anchors)
    {
        var open = new bool[terrain.Pits.Length];
        int openCount = 0;
        for (int i = 0; i < open.Length; i++)
        {
            Vector2Int cell = terrain.Cell(i);
            bool fits = true;
            for (int y = -1; fits && y <= 1; y++)
            for (int x = -1; fits && x <= 1; x++)
            {
                int index = terrain.Index(cell + new Vector2Int(x, y));
                fits = index >= 0 && !terrain.Pits[index];
            }
            if (fits) { open[i] = true; openCount++; }
        }
        int origin = terrain.Index(Vector2Int.zero);
        if (!open[origin]) return false;
        var seen = new bool[open.Length];
        var route = new List<int> { origin };
        seen[origin] = true;
        for (int i = 0; i < route.Count; i++)
        {
            Vector2Int cell = terrain.Cell(route[i]);
            foreach (var step in Steps)
            {
                int next = terrain.Index(cell + step);
                if (next < 0 || !open[next] || seen[next]) continue;
                seen[next] = true;
                route.Add(next);
            }
        }
        if (route.Count < openCount * 98 / 100 || !Reachable(entry)) return false;
        foreach (var point in anchors)
            if (!Reachable(point)) return false;
        return true;

        bool Reachable(Vector2 point)
        {
            int index = terrain.Index(Vector2Int.FloorToInt(point));
            return index >= 0 && seen[index];
        }
    }

    private static void ProtectSegment(Terrain terrain, Vector2 from, Vector2 to)
    {
        int count = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(from, to)));
        for (int i = 0; i <= count; i++) Protect(terrain, Vector2.Lerp(from, to, i / (float)count), 1.9f);
    }

    private static void Protect(Terrain terrain, Vector2 center, float radius)
    {
        for (int y = Mathf.FloorToInt(center.y - radius); y <= Mathf.CeilToInt(center.y + radius); y++)
        for (int x = Mathf.FloorToInt(center.x - radius); x <= Mathf.CeilToInt(center.x + radius); x++)
        {
            var cell = new Vector2Int(x, y);
            int index = terrain.Index(cell);
            if (index < 0 || ((Vector2)cell + Vector2.one * .5f - center).sqrMagnitude > radius * radius) continue;
            terrain.Floor[index] = true;
            terrain.Reserved[index] = true;
        }
    }

    private static Vector2Int[] CreatePit(ref ExpeditionRandom random)
    {
        float a = Range(ref random, 5.9f, 7.75f);
        float b = Range(ref random, 4.6f, 6.05f);
        float phase = Range(ref random, 0, 2 * Mathf.PI);
        float rotation = Range(ref random, 0, Mathf.PI);
        var axis = new Vector2(Mathf.Cos(rotation), Mathf.Sin(rotation));
        Vector2 cross = Vector2.Perpendicular(axis);
        var mask = new HashSet<Vector2Int>();
        for (int y = -9; y <= 9; y++)
        for (int x = -9; x <= 9; x++)
        {
            var cell = new Vector2Int(x, y);
            var local = new Vector2(Vector2.Dot(cell, axis) / a, Vector2.Dot(cell, cross) / b);
            float angle = Mathf.Atan2(local.y, local.x);
            float outline = 1f + .13f * Mathf.Sin(angle * 3 + phase) + .065f * Mathf.Sin(angle * 5 - phase);
            if (local.sqrMagnitude <= outline * outline) mask.Add(cell);
        }

        // Keep the edge-connected center island even if a rounded outline left a diagonal fleck.
        var connected = new List<Vector2Int> { Vector2Int.zero };
        mask.Remove(Vector2Int.zero);
        for (int i = 0; i < connected.Count; i++)
            foreach (var step in Steps)
                if (mask.Remove(connected[i] + step)) connected.Add(connected[i] + step);
        return connected.ToArray();
    }

    private static bool[] Pack(Terrain terrain, List<Vector2Int[]> shapes, ref ExpeditionRandom random,
        int preferredArea, out int area)
    {
        var packed = new bool[terrain.Floor.Length];
        var moat = CreateMoat(terrain);
        area = 0;
        if (shapes.Count == 0) return packed;
        for (int attempt = 0; attempt < PackingAttempts && area < preferredArea; attempt++)
        {
            int position = random.NextIndex(terrain.Floor.Length);
            if (moat[position] || !terrain.Floor[position]) continue;
            Vector2Int center = terrain.Cell(position);
            Vector2Int[] shape = null;
            int firstShape = random.NextIndex(shapes.Count);
            for (int variation = 0; variation < Mathf.Min(4, shapes.Count); variation++)
            {
                var candidate = shapes[(firstShape + variation) % shapes.Count];
                if (!Fits(terrain, moat, center, candidate)) continue;
                shape = candidate;
                break;
            }
            if (shape == null) continue;
            Place(terrain, packed, moat, center, shape);
            area += shape.Length;
        }
        return packed;
    }

    private static bool[] CreateMoat(Terrain terrain)
    {
        var moat = (bool[])terrain.Reserved.Clone();
        for (int i = 0; i < moat.Length; i++)
        {
            int x = i % terrain.Width;
            int y = i / terrain.Width;
            if (x < OuterClearance || x >= terrain.Width - OuterClearance ||
                y < OuterClearance || y >= terrain.Height - OuterClearance) moat[i] = true;
        }
        return moat;
    }

    private static void Place(Terrain terrain, bool[] packed, bool[] moat, Vector2Int center, Vector2Int[] shape,
        bool keepCornerClearance = false)
    {
        foreach (var offset in shape)
        {
            Vector2Int cell = center + offset;
            packed[terrain.Index(cell)] = true;
            for (int dy = -PitSeparation; dy <= PitSeparation; dy++)
            for (int dx = -PitSeparation; dx <= PitSeparation; dx++)
            {
                // Version 2 keeps the full corner gap so two swept collider margins cannot close a route.
                if (!keepCornerClearance && Math.Abs(dx) + Math.Abs(dy) > PitSeparation + 1) continue;
                int i = terrain.Index(cell + new Vector2Int(dx, dy));
                if (i >= 0) moat[i] = true;
            }
        }
    }

    private static bool Fits(Terrain terrain, bool[] moat, Vector2Int center, Vector2Int[] shape)
    {
        foreach (var offset in shape)
        {
            int index = terrain.Index(center + offset);
            if (index < 0 || moat[index] || !terrain.Floor[index]) return false;
        }
        return true;
    }

    private void Apply(Terrain terrain, Vector3Int origin, VolcanoNestLayout layout = null)
    {
        int size = terrain.Floor.Length;
        var floorTiles = new TileBase[size];
        var pitTiles = new TileBase[size];
        var depth = new byte[size];
        var edges = new List<int>();
        var grain = new ExpeditionRandom(terrain.Seed);
        for (int i = 0; i < size; i++)
        {
            Vector2Int cell = terrain.Cell(i);
            if (terrain.Floor[i])
            {
                int stain = layout?.ExteriorTone(i) ?? 0;
                if (stain != 0) floorTiles[i] = floorPalette[stain - 1];
                else if (layout != null && layout.Open[i])
                    floorTiles[i] = floorPalette[NestFloorIndex(layout.Zones[i], grain.NextIndex(100))];
                else
                {
                    int noise = grain.NextIndex(9);
                    floorTiles[i] = floorPalette[IsEdge(terrain, cell, terrain.Floor) ? 0 : noise < 2 ? 1 : terrain.Reserved[i] && noise > 5 ? 3 : 2];
                }
            }
            if (!terrain.Pits[i]) continue;
            if (IsEdge(terrain, cell, terrain.Pits)) edges.Add(i);
            else depth[i] = byte.MaxValue;
        }
        for (int i = 0; i < edges.Count; i++)
        {
            int index = edges[i];
            Vector2Int cell = terrain.Cell(index);
            byte distance = depth[index];
            pitTiles[index] = pitPalette[distance == 0 ? (HasTile(terrain, cell + Vector2Int.up, terrain.Pits) ? 1 : 0) : Mathf.Min(distance + 1, 7)];
            foreach (var step in Steps)
            {
                int next = terrain.Index(cell + step);
                if (next < 0 || depth[next] != byte.MaxValue) continue;
                depth[next] = (byte)(distance + 1);
                edges.Add(next);
            }
        }
        var bounds = new BoundsInt(origin.x - terrain.Width / 2, origin.y - terrain.Height / 2, origin.z,
            terrain.Width, terrain.Height, 1);
        floor.ClearAllTiles();
        floor.SetTilesBlock(bounds, floorTiles);
        floor.CompressBounds();
        pits.ClearAllTiles();
        pits.SetTilesBlock(bounds, pitTiles);
        pits.CompressBounds();
    }

    private static int NestFloorIndex(VolcanoNestZone zone, int roll)
    {
        const int dark = 1, basalt = 2, ash = 3;
        if (zone.Kind == VolcanoNestRoomKind.Entry) return roll < 70 ? ash : basalt;
        if (zone.Kind == VolcanoNestRoomKind.Core) return roll < 80 ? dark : basalt;
        if (zone.Kind != VolcanoNestRoomKind.Intermediate || roll >= 20) return basalt;
        // Replace the light flecks with darker basalt as the entry-to-room graph depth increases.
        int ashShare = Mathf.Clamp(30 - 10 * zone.Depth, 0, 20);
        return roll < ashShare ? ash : dark;
    }

    private static bool IsEdge(Terrain terrain, Vector2Int cell, bool[] mask)
    {
        foreach (var step in Steps)
            if (!HasTile(terrain, cell + step, mask)) return true;
        return false;
    }

    private static bool HasTile(Terrain terrain, Vector2Int cell, bool[] mask)
    {
        int index = terrain.Index(cell);
        return index >= 0 && mask[index];
    }

    private static float Range(ref ExpeditionRandom random, float min, float max) =>
        Mathf.Lerp(min, max, (float)(random.NextUInt64() >> 40) / 16777216);
}
