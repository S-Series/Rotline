using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

// Shrinks an open expedition field to one seeded, noise-shaped landmass around the start.
// Paints the rim and rocks into the fixed obstacle Tilemap before the map snapshots its walls.
[DisallowMultipleComponent]
public sealed class ExpeditionRandomTerrain : MonoBehaviour
{
    private static readonly Vector2Int[] Steps = { Vector2Int.left, Vector2Int.right, Vector2Int.down, Vector2Int.up };

    [Tooltip("Average land width in world units; height follows the field ellipse (0.6 × width). " +
        "On a 1000-wide field, 354 is 1/8 of the area; 425 is that with both axes × 1.2.")]
    [SerializeField, Min(20)] private float landWidth = 425;
    [Tooltip("How far the coast wanders in and out, as a fraction of the land radius.")]
    [SerializeField, Range(0, .6f)] private float coastRoughness = .3f;
    [Tooltip("World size of one bay or headland.")]
    [SerializeField, Min(4)] private float coastFeatureSize = 45;
    [Tooltip("Noise level above which land becomes rock. 1 = no rocks, lower = more.")]
    [SerializeField, Range(.5f, 1)] private float rockThreshold = .77f;
    [Tooltip("World size of one rock cluster.")]
    [SerializeField, Min(2)] private float rockFeatureSize = 14;
    [Header("Ridges and trails (borrowed from the volcano noise map)")]
    [Tooltip("Layered noise level above which land becomes a large rock mass. 1 = no ridges, lower = more maze-like.")]
    [SerializeField, Range(.4f, 1)] private float ridgeThreshold = .6f;
    [Tooltip("World size of one ridge.")]
    [SerializeField, Min(8)] private float ridgeFeatureSize = 45;
    [Tooltip("Extra ridge pressure toward the coast, so the middle stays more open.")]
    [SerializeField, Range(0, .5f)] private float ridgeTowardCoast = .12f;
    [Tooltip("Winding trails carved from the start out to the coast. They cut through ridges and rocks, so every side stays reachable.")]
    [SerializeField, Range(0, 12)] private int trailCount = 5;
    [Tooltip("World width of a trail.")]
    [SerializeField, Min(1)] private float trailWidth = 6;
    [Tooltip("How far a trail swings off its heading, in degrees.")]
    [SerializeField, Range(0, 75)] private float trailWander = 60;
    [Tooltip("Rocks never grow this close to the start, return and shop anchors.")]
    [SerializeField, Min(1)] private float anchorClearRadius = 8;
    [Tooltip("Gaps and necks narrower than this are filled in, so enemies do not snag in them.")]
    [SerializeField, Min(0)] private float minimumPassageWidth = 3f;
    [Tooltip("Rock patches smaller than this world area are dropped as noise.")]
    [SerializeField, Min(0)] private float rockSpeckArea = 20;
    [Tooltip("Smaller rock patches grow to this world area, so the land holds fewer, larger rocks instead of crumbs.")]
    [SerializeField, Min(0)] private float minimumRockArea = 60;
    [Header("Pockets (side rooms behind a narrow neck)")]
    [Tooltip("A passage narrower than this world width cuts a room off from the main land.")]
    [SerializeField, Min(1)] private float pocketNeckWidth = 5;
    [Tooltip("World area of the room's wide inner part. Smaller rooms are ignored, larger ones count as open land.")]
    [SerializeField, Min(1)] private float minimumPocketArea = 12;
    [SerializeField, Min(1)] private float maximumPocketArea = 700;
    [SerializeField, Range(0, 32)] private int maximumPockets = 6;
    [Tooltip("World units of wall painted outward from the coast. Keep it wider than half the camera view so the unused field stays hidden.")]
    [SerializeField, Range(1, 60)] private int rimThickness = 26;
    [Tooltip("World units of the rim nearest the land that get solid obstacle tiles when a wall visual draws the rest.")]
    [SerializeField, Min(1)] private float solidRimThickness = 3;
    [Tooltip("A solid tile (collider type other than None). The obstacle Tilemap is the collision and logic layer.")]
    [SerializeField] private TileBase wallTile;
    [Tooltip("Optional picture of the walls: a Tilemap without a collider, offset by half a cell so each of its cells sits on a corner " +
        "of four logic cells. Empty: the whole rim is solid obstacle tiles and those are what you see.")]
    [SerializeField, UnityEngine.Serialization.FormerlySerializedAs("rimTilemap")] private Tilemap wallVisual;
    [Tooltip("16 dual-grid tiles for the wall visual. Index = bottom-left 1 + bottom-right 2 + top-left 4 + top-right 8, " +
        "counting the logic cells that are wall. Index 0 is never painted.")]
    [SerializeField] private TileBase[] edgeTiles = Array.Empty<TileBase>();

    public float LandWidth => landWidth;
    public int LandCellCount { get; private set; }
    // World area of the walkable land.
    public float LandArea { get; private set; }
    // The ground cells this terrain generated: land, rocks and rim.
    public BoundsInt CellBounds { get; private set; }

    public readonly struct Pocket
    {
        public readonly Vector2 Center;
        // Free space around the center, in world units.
        public readonly float Radius;
        public Pocket(Vector2 center, float radius) { Center = center; Radius = radius; }
    }
    private readonly List<Pocket> pockets = new();
    // Side rooms of the generated land, widest first.
    public IReadOnlyList<Pocket> Pockets => pockets;

    // Returns the ground cells that are land and connected to the start.
    internal HashSet<Vector3Int> Paint(int seed, int layoutVersion, ExpeditionBoundary boundary, Tilemap ground, Tilemap obstacles,
        IReadOnlyList<Vector2> anchors)
    {
        if (!Application.isPlaying) throw new ArgumentException("Generate expedition terrain on a live scene instance.");
        if (wallTile == null || obstacles == null || !obstacles.TryGetComponent<TilemapCollider2D>(out var wallCollider))
            throw new ArgumentException("Random terrain needs a wall tile and a fixed obstacle Tilemap with a TilemapCollider2D.");
        if (landWidth > boundary.Radii.x * 2)
            throw new ArgumentException("Random terrain land width must fit inside the expedition field width.");

        Vector2 radii = boundary.Radii * (landWidth / (boundary.Radii.x * 2));
        Vector3Int origin = NavigationGrid.WorldToGroundCell(ground, boundary.Center);
        float cellSize = (ground.GetCellCenterWorld(origin + Vector3Int.right) - ground.GetCellCenterWorld(origin)).x;
        int rimCells = Mathf.CeilToInt(rimThickness / cellSize), solidCells = Mathf.CeilToInt(solidRimThickness / cellSize);
        int halfX = Mathf.CeilToInt(radii.x * (1 + coastRoughness) / cellSize) + rimCells + 1;
        int halfY = Mathf.CeilToInt(radii.y * (1 + coastRoughness) / cellSize) + rimCells + 1;
        int width = halfX * 2 + 1, height = halfY * 2 + 1;

        var random = new ExpeditionRandom(ExpeditionSeed.Derive(seed, layoutVersion, "terrain", "open-field", "land"));
        Vector2 coastOffset = new(random.NextIndex(100000) * .01f, random.NextIndex(100000) * .01f);
        Vector2 rockOffset = new(random.NextIndex(100000) * .01f, random.NextIndex(100000) * .01f);
        Vector2 ridgeOffset = new(random.NextIndex(100000) * .01f, random.NextIndex(100000) * .01f);

        var inside = new bool[width * height];
        var keep = new bool[width * height];
        var open = new bool[width * height];
        for (int i = 0; i < open.Length; i++)
        {
            Vector2 point = ground.GetCellCenterWorld(new Vector3Int(origin.x + i % width - halfX, origin.y + i / width - halfY, 0));
            // Stay a little inside the field ellipse: its edge collider and floor mesh end there.
            if (boundary.Normalize(point).sqrMagnitude > .94f) continue;
            Vector2 fromCenter = point - boundary.Center;
            float distance = new Vector2(fromCenter.x / radii.x, fromCenter.y / radii.y).magnitude;
            if (distance > 1 + coastRoughness * (Noise(point, coastFeatureSize, coastOffset) * 2 - 1)) continue;
            inside[i] = true;
            bool rock = Mathf.PerlinNoise(point.x / rockFeatureSize + rockOffset.x, point.y / rockFeatureSize + rockOffset.y) >= rockThreshold;
            bool ridge = ridgeThreshold < 1 &&
                Layered(point / ridgeFeatureSize + ridgeOffset) + ridgeTowardCoast * distance * distance * distance >= ridgeThreshold;
            keep[i] = NearAnchor(point, anchors);
            open[i] = (!rock && !ridge) || keep[i];
        }

        // Trails: steer from the start toward evenly spread points near the coast while noise swings the heading.
        // The swing stays under 90 degrees, so every step gets closer and the walk always arrives.
        float reach = Mathf.Max(0, 1 - coastRoughness) * .9f;
        int trailRadius = Mathf.Max(1, Mathf.RoundToInt(trailWidth * .5f / cellSize));
        for (int trail = 0; trail < trailCount; trail++)
        {
            float heading = (trail + random.NextIndex(1000) * .001f) * Mathf.PI * 2 / trailCount;
            Vector2 target = boundary.Center + new Vector2(Mathf.Cos(heading) * radii.x, Mathf.Sin(heading) * radii.y) * reach;
            Vector2 wanderOffset = new(random.NextIndex(100000) * .01f, trail * 7.3f);
            Vector2 position = boundary.Center;
            for (float travelled = 0; (target - position).sqrMagnitude > 9 && travelled < landWidth * 4; travelled += cellSize)
            {
                Vector2 toTarget = target - position;
                float angle = Mathf.Atan2(toTarget.y, toTarget.x) + trailWander * Mathf.Deg2Rad *
                    Mathf.Clamp(4 * Layered(new Vector2(travelled / 40, 0) + wanderOffset) - 2, -1, 1);
                position += new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * cellSize;
                Vector3Int at = ground.WorldToCell(position);
                int cx = at.x - origin.x + halfX, cy = at.y - origin.y + halfY;
                for (int y = Mathf.Max(0, cy - trailRadius); y <= Mathf.Min(height - 1, cy + trailRadius); y++)
                    for (int x = Mathf.Max(0, cx - trailRadius); x <= Mathf.Min(width - 1, cx + trailRadius); x++)
                        if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= trailRadius * trailRadius && inside[y * width + x])
                            open[y * width + x] = keep[y * width + x] = true;
            }
        }

        Widen(open, width, height, Mathf.CeilToInt(minimumPassageWidth / cellSize - .001f));
        // After widening, because filled-in gaps join small rocks into larger ones. Then widen again around the grown rocks.
        float cellArea = cellSize * cellSize;
        ShapeRocks(open, inside, keep, width, height, Mathf.CeilToInt(rockSpeckArea / cellArea), Mathf.CeilToInt(minimumRockArea / cellArea));
        Widen(open, width, height, Mathf.CeilToInt(minimumPassageWidth / cellSize - .001f));

        // Keep only the land the player can walk to; sealed pockets become wall.
        int start = halfY * width + halfX;
        if (!open[start]) throw new ArgumentException("Random terrain left no land under the expedition start.");
        var distanceToLand = new int[width * height];
        Array.Fill(distanceToLand, -1);
        var queue = new Queue<int>();
        var land = new HashSet<Vector3Int>();
        queue.Enqueue(start);
        distanceToLand[start] = 0;
        while (queue.Count > 0)
        {
            int cell = queue.Dequeue();
            land.Add(new Vector3Int(origin.x + cell % width - halfX, origin.y + cell / width - halfY, 0));
            foreach (var step in Steps)
                if (TryStep(cell, step, width, height, out int next) && open[next] && distanceToLand[next] < 0)
                {
                    distanceToLand[next] = 0;
                    queue.Enqueue(next);
                }
        }

        FindPockets(distanceToLand, width, height, start, cellSize,
            index => ground.GetCellCenterWorld(new Vector3Int(origin.x + index % width - halfX, origin.y + index / width - halfY, 0)));

        // Grow the rim outward from the land, one cell per step.
        bool dualGrid = wallVisual != null;
        if (dualGrid && (wallVisual == obstacles || wallVisual.TryGetComponent<Collider2D>(out _) || edgeTiles.Length != 16 ||
            Array.FindIndex(edgeTiles, 1, tile => tile == null) >= 0))
            throw new ArgumentException("The wall visual needs its own Tilemap without a collider and 16 edge tiles.");
        var positions = new List<Vector3Int>();
        Vector3Int toObstacleCell = obstacles.WorldToCell(ground.GetCellCenterWorld(origin)) - origin;
        for (int i = 0; i < distanceToLand.Length; i++) if (distanceToLand[i] == 0) queue.Enqueue(i);
        while (queue.Count > 0)
        {
            int cell = queue.Dequeue();
            if (distanceToLand[cell] == rimCells) continue;
            foreach (var step in Steps)
                if (TryStep(cell, step, width, height, out int next) && distanceToLand[next] < 0)
                {
                    distanceToLand[next] = distanceToLand[cell] + 1;
                    queue.Enqueue(next);
                    var groundCell = new Vector3Int(origin.x + next % width - halfX, origin.y + next / width - halfY, 0);
                    if (!dualGrid || distanceToLand[next] <= solidCells) positions.Add(groundCell + toObstacleCell);
                }
        }

        var tiles = new TileBase[positions.Count];
        Array.Fill(tiles, wallTile);
        obstacles.SetTiles(positions.ToArray(), tiles);
        obstacles.CompressBounds();
        if (dualGrid) PaintWallVisual(distanceToLand, width, height, ground, new Vector3Int(origin.x - halfX, origin.y - halfY, 0));
        CellBounds = new BoundsInt(origin.x - halfX, origin.y - halfY, 0, width, height, 1);
        wallCollider.ProcessTilemapChanges();
        Physics2D.SyncTransforms();
        LandCellCount = land.Count;
        LandArea = land.Count * cellSize * cellSize;
        return land;
    }

    // Dual grid: each visual cell is centered on the corner shared by four logic cells and picks its tile from which of them are wall.
    private void PaintWallVisual(int[] distanceToLand, int width, int height, Tilemap ground, Vector3Int minCell)
    {
        // The visual cell whose center is the bottom-left corner of the first logic cell.
        Vector3Int toVisualCell = wallVisual.WorldToCell(ground.CellToWorld(minCell)) - minCell;
        if (((Vector2)wallVisual.GetCellCenterWorld(minCell + toVisualCell) - (Vector2)ground.CellToWorld(minCell)).sqrMagnitude > .0001f)
            throw new ArgumentException("Offset the wall visual Tilemap by half a cell from the ground Tilemap.");

        // Cells outside the painted rim count as wall, so the rim has no outer edge.
        bool Wall(int x, int y) => x < 0 || y < 0 || x >= width || y >= height || distanceToLand[y * width + x] != 0;
        bool Painted(int x, int y) => x >= 0 && y >= 0 && x < width && y < height && distanceToLand[y * width + x] > 0;

        var positions = new List<Vector3Int>();
        var tiles = new List<TileBase>();
        for (int y = 0; y <= height; y++)
            for (int x = 0; x <= width; x++)
            {
                if (!Painted(x - 1, y - 1) && !Painted(x, y - 1) && !Painted(x - 1, y) && !Painted(x, y)) continue;
                int index = (Wall(x - 1, y - 1) ? 1 : 0) | (Wall(x, y - 1) ? 2 : 0) | (Wall(x - 1, y) ? 4 : 0) | (Wall(x, y) ? 8 : 0);
                positions.Add(minCell + new Vector3Int(x, y, 0) + toVisualCell);
                tiles.Add(edgeTiles[index]);
            }
        wallVisual.SetTiles(positions.ToArray(), tiles.ToArray());
        wallVisual.CompressBounds();
    }

    // Morphological opening: a cell stays open only if some fully open size × size block covers it.
    private static void Widen(bool[] open, int width, int height, int size)
    {
        if (size <= 1) return;
        var block = new bool[open.Length];
        for (int y = 0; y + size <= height; y++)
            for (int x = 0; x + size <= width; x++)
            {
                bool full = true;
                for (int dy = 0; dy < size && full; dy++)
                    for (int dx = 0; dx < size && full; dx++) full = open[(y + dy) * width + x + dx];
                block[y * width + x] = full;
            }
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                if (!open[y * width + x]) continue;
                bool covered = false;
                for (int dy = 0; dy < size && !covered; dy++)
                    for (int dx = 0; dx < size && !covered; dx++)
                        covered = y - dy >= 0 && x - dx >= 0 && block[(y - dy) * width + x - dx];
                open[y * width + x] = covered;
            }
    }

    // Pockets: shave the land back by half a neck width, so narrow passages vanish and the land falls apart into rooms.
    // The room holding the start is the main land; every other room of a fitting size is a pocket.
    private void FindPockets(int[] distanceToLand, int width, int height, int start, float cellSize, Func<int, Vector2> toWorld)
    {
        pockets.Clear();
        if (maximumPockets == 0) return;
        // Steps to the nearest wall for every land cell.
        var clearance = new int[distanceToLand.Length];
        var queue = new Queue<int>();
        for (int i = 0; i < clearance.Length; i++)
        {
            int x = i % width, y = i / width;
            bool land = distanceToLand[i] == 0;
            bool edge = x == 0 || y == 0 || x == width - 1 || y == height - 1;
            clearance[i] = land && !edge ? -1 : 0;
            if (!land || edge) queue.Enqueue(i);
        }
        while (queue.Count > 0)
        {
            int cell = queue.Dequeue();
            foreach (var step in Steps)
                if (TryStep(cell, step, width, height, out int next) && clearance[next] < 0)
                {
                    clearance[next] = clearance[cell] + 1;
                    queue.Enqueue(next);
                }
        }

        int shave = Mathf.Max(1, Mathf.CeilToInt(pocketNeckWidth * .5f / cellSize));
        float cellArea = cellSize * cellSize;
        var seen = new bool[clearance.Length];
        var room = new List<int>();
        var found = new List<(float area, Pocket pocket)>();
        for (int first = 0; first < clearance.Length; first++)
        {
            if (seen[first] || clearance[first] <= shave) continue;
            room.Clear();
            room.Add(first);
            seen[first] = true;
            int widest = first;
            bool main = false;
            for (int i = 0; i < room.Count; i++)
            {
                if (room[i] == start) main = true;
                if (clearance[room[i]] > clearance[widest]) widest = room[i];
                foreach (var step in Steps)
                    if (TryStep(room[i], step, width, height, out int next) && !seen[next] && clearance[next] > shave)
                    {
                        seen[next] = true;
                        room.Add(next);
                    }
            }
            float area = room.Count * cellArea;
            if (!main && area >= minimumPocketArea && area <= maximumPocketArea)
                found.Add((area, new Pocket(toWorld(widest), clearance[widest] * cellSize)));
        }
        found.Sort((a, b) => b.area.CompareTo(a.area));
        for (int i = 0; i < found.Count && i < maximumPockets; i++) pockets.Add(found[i].pocket);
    }

    // Corrects the rocks while generating: specks vanish, and a small patch grows ring by ring into a rock worth walking around.
    // Growth never enters kept cells (trails and anchor clearings).
    private static void ShapeRocks(bool[] open, bool[] inside, bool[] keep, int width, int height, int speckCells, int minimumCells)
    {
        if (minimumCells <= 1 && speckCells <= 1) return;
        var seen = new bool[open.Length];
        var patch = new List<int>();
        var ring = new List<int>();
        for (int first = 0; first < open.Length; first++)
        {
            if (seen[first] || open[first] || !inside[first]) continue;
            patch.Clear();
            patch.Add(first);
            seen[first] = true;
            for (int i = 0; i < patch.Count; i++)
                foreach (var step in Steps)
                    if (TryStep(patch[i], step, width, height, out int next) && !seen[next] && !open[next] && inside[next])
                    {
                        seen[next] = true;
                        patch.Add(next);
                    }
            if (patch.Count < speckCells)
            {
                foreach (int cell in patch) open[cell] = true;
                continue;
            }
            for (int grown = 0; patch.Count < minimumCells; grown = patch.Count)
            {
                ring.Clear();
                for (int i = grown; i < patch.Count; i++)
                    foreach (var step in Steps)
                        if (TryStep(patch[i], step, width, height, out int next) && !seen[next] && open[next] && inside[next] && !keep[next])
                        {
                            seen[next] = true;
                            ring.Add(next);
                        }
                if (ring.Count == 0) break;
                foreach (int cell in ring) open[cell] = false;
                patch.AddRange(ring);
            }
        }
    }

    // Two octaves: broad bays with smaller notches along them.
    private static float Noise(Vector2 point, float size, Vector2 offset)
        => Mathf.PerlinNoise(point.x / size + offset.x, point.y / size + offset.y) * .7f +
            Mathf.PerlinNoise(point.x * 2.7f / size + offset.y, point.y * 2.7f / size + offset.x) * .3f;

    // Three octaves in 0..1, mostly between .25 and .75.
    private static float Layered(Vector2 point)
        => (Mathf.PerlinNoise(point.x, point.y) + Mathf.PerlinNoise(point.x * 2 + 31.7f, point.y * 2 + 11.3f) * .5f +
            Mathf.PerlinNoise(point.x * 4 + 73.1f, point.y * 4 + 47.9f) * .25f) / 1.75f;

    private bool NearAnchor(Vector2 point, IReadOnlyList<Vector2> anchors)
    {
        foreach (var anchor in anchors)
            if ((point - anchor).sqrMagnitude < anchorClearRadius * anchorClearRadius) return true;
        return false;
    }

    private static bool TryStep(int cell, Vector2Int step, int width, int height, out int next)
    {
        int x = cell % width + step.x, y = cell / width + step.y;
        next = y * width + x;
        return x >= 0 && y >= 0 && x < width && y < height;
    }
}
