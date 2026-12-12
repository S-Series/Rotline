using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

// A run that starts rotten: all the land is corrupted except a purified region around the start.
// That region fades like any purified land; only the ground inside a PurifiedSanctuary stays purified.
public sealed partial class CorruptionField
{
    [Header("Corrupted start (expedition only)")]
    [Tooltip("Above 0, a run starts with all reachable land fully corrupted, except a purified region around the start covering " +
        "this share of it. The run seed shapes the region. 0 = start clean. The corrupted cell limit does not apply.")]
    [SerializeField, Range(0, 1)] private float startPurifiedShare;
    [Tooltip("How far the region's edge wanders in and out. 0 = a circle.")]
    [SerializeField, Range(0, .9f)] private float startRegionRoughness = .6f;
    [Tooltip("World size of one bulge or dent in the region's edge.")]
    [SerializeField, Min(1)] private float startRegionFeatureSize = 25;

    private readonly HashSet<Vector3Int> sanctuaryCells = new();
    private PurifiedSanctuary[] sanctuaries;
    public bool IsSanctuary(Vector2 position) => sanctuaryCells.Contains(Cell(position));

    private bool InSanctuary(Vector3Int cell)
    {
        Vector2 point = groundTilemap.GetCellCenterWorld(cell);
        foreach (var sanctuary in sanctuaries) if (sanctuary.Contains(point)) return true;
        return false;
    }

    // A sanctuary changes size. Ground it gives up becomes ordinary purified land and runs out;
    // ground it takes is cleansed for good.
    public void ResizeSanctuary(PurifiedSanctuary sanctuary, float radius)
    {
        if (sanctuaries == null) return;
        Vector2 center = sanctuary.transform.position;
        float reach = Mathf.Max(sanctuary.Radius, radius);
        sanctuary.Radius = radius;
        Vector3Int low = Cell(center - Vector2.one * reach), high = Cell(center + Vector2.one * reach);
        var land = expeditionMap.ReachableCells;
        for (int x = low.x; x <= high.x; x++)
            for (int y = low.y; y <= high.y; y++)
            {
                var cell = new Vector3Int(x, y, low.z);
                bool inside = InSanctuary(cell);
                if (!land.Contains(cell) || inside == sanctuaryCells.Contains(cell)) continue;
                if (inside)
                {
                    sanctuaryCells.Add(cell);
                    if (infectedSet.Contains(cell)) Remove(cell);
                    MarkPurified(cell, float.PositiveInfinity);
                }
                else
                {
                    sanctuaryCells.Remove(cell);
                    MarkPurified(cell, purifiedClock + purifiedSeconds);
                }
                VisualChanged?.Invoke(cell);
            }
    }

    private void CorruptAllButStart()
    {
        var land = expeditionMap.ReachableCells;
        if (land == null) { Debug.LogError($"{name}: a corrupted start needs a map that knows its reachable land.", this); return; }

        // The region grows from the start by always taking the lowest-scoring cell that touches it, so it stays in one piece
        // and flows around rocks. The score is the distance from the start, pushed in and out by seeded noise.
        var random = new ExpeditionRandom(ExpeditionSeed.Derive(expeditionMap.Seed, expeditionMap.LayoutVersion, "corruption", "start", "region"));
        Vector2 offset = new(random.NextIndex(100000) * .01f, random.NextIndex(100000) * .01f);
        Vector3Int start = Cell(expeditionMap.StartPosition);
        Vector2 center = groundTilemap.GetCellCenterWorld(start);
        float Score(Vector3Int cell)
        {
            Vector2 point = groundTilemap.GetCellCenterWorld(cell);
            float noise = Mathf.PerlinNoise(point.x / startRegionFeatureSize + offset.x, point.y / startRegionFeatureSize + offset.y);
            return (point - center).magnitude * (1 + startRegionRoughness * (noise * 2 - 1));
        }
        int target = Mathf.RoundToInt(land.Count * startPurifiedShare);
        var region = new HashSet<Vector3Int>();
        var seen = new HashSet<Vector3Int> { start };
        var edge = new SortedSet<(float score, int x, int y)> { (0, start.x, start.y) };
        while (region.Count < target && edge.Count > 0)
        {
            var next = edge.Min;
            edge.Remove(next);
            var cell = new Vector3Int(next.x, next.y, start.z);
            region.Add(cell);
            foreach (var step in Directions)
                if (land.Contains(cell + step) && seen.Add(cell + step)) edge.Add((Score(cell + step), cell.x + step.x, cell.y + step.y));
        }

        sanctuaries = FindObjectsByType<PurifiedSanctuary>(FindObjectsSortMode.None);
        float strength = Mathf.Max(.01f, resistancePerCell);
        var corrupted = new List<Vector3Int>(land.Count);
        infectedSet.EnsureCapacity(land.Count);
        remaining.EnsureCapacity(land.Count);
        foreach (var cell in land)
        {
            bool sanctuary = InSanctuary(cell);
            if (sanctuary) sanctuaryCells.Add(cell);
            if (sanctuary || region.Contains(cell))
            {
                if (infectedSet.Contains(cell)) Remove(cell); // corruption painted in the scene
                MarkPurified(cell, sanctuary ? float.PositiveInfinity : purifiedClock + purifiedSeconds);
            }
            else if (infectedSet.Add(cell))
            {
                spreadingCells.Add(cell);
                remaining[cell] = strength;
                corrupted.Add(cell);
            }
        }
        var tiles = new TileBase[corrupted.Count];
        Array.Fill(tiles, corruptionTile);
        corruptionTilemap.SetTiles(corrupted.ToArray(), tiles);
        // Only corruption next to purified land has a clean neighbour.
        foreach (var cell in purifiedUntil.Keys)
            foreach (var step in Directions) UpdateFrontier(cell + step);
    }
}
