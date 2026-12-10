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
        "On a 1000-wide field, 354 is 1/8 of the area and 125 is 1/8 of each axis.")]
    [SerializeField, Min(20)] private float landWidth = 354;
    [Tooltip("How far the coast wanders in and out, as a fraction of the land radius.")]
    [SerializeField, Range(0, .6f)] private float coastRoughness = .3f;
    [Tooltip("World size of one bay or headland.")]
    [SerializeField, Min(4)] private float coastFeatureSize = 45;
    [Tooltip("Noise level above which land becomes rock. 1 = no rocks, lower = more.")]
    [SerializeField, Range(.5f, 1)] private float rockThreshold = .74f;
    [Tooltip("World size of one rock cluster.")]
    [SerializeField, Min(2)] private float rockFeatureSize = 9;
    [Tooltip("Rocks never grow this close to the start, return and shop anchors.")]
    [SerializeField, Min(1)] private float anchorClearRadius = 8;
    [Tooltip("Gaps and necks narrower than this are filled in, so enemies do not snag in them.")]
    [SerializeField, Min(0)] private float minimumPassageWidth = 1.5f;
    [Tooltip("World units of wall painted outward from the coast. Keep it wider than half the camera view so the unused field stays hidden.")]
    [SerializeField, Range(1, 60)] private int rimThickness = 26;
    [Tooltip("World units of the rim nearest the land that go to the solid obstacle Tilemap. The rest goes to the rim Tilemap.")]
    [SerializeField, Min(1)] private float solidRimThickness = 3;
    [Tooltip("A solid tile (collider type other than None).")]
    [SerializeField] private TileBase wallTile;
    [Tooltip("Optional Tilemap without a collider for the deep rim. Empty: the whole rim is solid obstacle tiles.")]
    [SerializeField] private Tilemap rimTilemap;

    public float LandWidth => landWidth;
    public int LandCellCount { get; private set; }
    // World area of the walkable land.
    public float LandArea { get; private set; }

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

        var open = new bool[width * height];
        for (int i = 0; i < open.Length; i++)
        {
            Vector2 point = ground.GetCellCenterWorld(new Vector3Int(origin.x + i % width - halfX, origin.y + i / width - halfY, 0));
            // Stay a little inside the field ellipse: its edge collider and floor mesh end there.
            if (boundary.Normalize(point).sqrMagnitude > .94f) continue;
            Vector2 fromCenter = point - boundary.Center;
            float distance = new Vector2(fromCenter.x / radii.x, fromCenter.y / radii.y).magnitude;
            if (distance > 1 + coastRoughness * (Noise(point, coastFeatureSize, coastOffset) * 2 - 1)) continue;
            open[i] = Mathf.PerlinNoise(point.x / rockFeatureSize + rockOffset.x, point.y / rockFeatureSize + rockOffset.y) < rockThreshold ||
                NearAnchor(point, anchors);
        }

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

        // Grow the rim outward from the land, one cell per step.
        var positions = new List<Vector3Int>();
        var deepPositions = new List<Vector3Int>();
        Vector3Int toRimCell = rimTilemap != null ? rimTilemap.WorldToCell(ground.GetCellCenterWorld(origin)) - origin : default;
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
                    if (rimTilemap == null || distanceToLand[next] <= solidCells) positions.Add(groundCell + toObstacleCell);
                    else deepPositions.Add(groundCell + toRimCell);
                }
        }

        var tiles = new TileBase[positions.Count];
        Array.Fill(tiles, wallTile);
        obstacles.SetTiles(positions.ToArray(), tiles);
        obstacles.CompressBounds();
        if (deepPositions.Count > 0)
        {
            var deepTiles = new TileBase[deepPositions.Count];
            Array.Fill(deepTiles, wallTile);
            rimTilemap.SetTiles(deepPositions.ToArray(), deepTiles);
            rimTilemap.CompressBounds();
        }
        wallCollider.ProcessTilemapChanges();
        Physics2D.SyncTransforms();
        LandCellCount = land.Count;
        LandArea = land.Count * cellSize * cellSize;
        return land;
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

    // Two octaves: broad bays with smaller notches along them.
    private static float Noise(Vector2 point, float size, Vector2 offset)
        => Mathf.PerlinNoise(point.x / size + offset.x, point.y / size + offset.y) * .7f +
            Mathf.PerlinNoise(point.x * 2.7f / size + offset.y, point.y * 2.7f / size + offset.x) * .3f;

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
