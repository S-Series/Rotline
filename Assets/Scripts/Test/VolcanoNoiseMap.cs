using System;
using System.Collections.Generic;
using UnityEngine;

// Test of Minecraft-style generation for the volcano area: noise "climate" picks the nearest biome per cell,
// then one structure per coarse region. A winding main path from entry to core is carved last, so the core is always reachable.
public enum VolcanoBiome { Floor, Ash, Rock, Lava }
public enum VolcanoStructureKind { Chamber, Vent }

[Serializable]
public class VolcanoNoiseSettings
{
    public int width = 440;
    public int height = 340;
    public int octaves = 3;
    public float heatScale = 110f;
    public float roughScale = 45f;
    [Tooltip("Rock pressure toward the map border, like continentalness.")]
    public float edgeRock = .5f;
    public int regionSize = 70;
    public int regionSeparation = 24;
    [Tooltip("Main path width; 5+ keeps the expedition's 3x3 path check happy.")]
    public int pathWidth = 6;
    public int pathWaypoints = 2;
    [Tooltip("Max heading swing in degrees off the target direction.")]
    [Range(0f, 75f)] public float pathWander = 60f;
}

public readonly struct VolcanoStructure
{
    public readonly VolcanoStructureKind Kind;
    public readonly Vector2Int Center;
    public readonly int Radius;

    public VolcanoStructure(VolcanoStructureKind kind, Vector2Int center, int radius)
    {
        Kind = kind;
        Center = center;
        Radius = radius;
    }
}

public sealed class VolcanoNoiseMap
{
    public const int Version = 1;
    private const string Domain = "volcano-noise-test";
    private const int CoreRadius = 13;

    // Target climate (heat, roughness) per biome; each cell takes the nearest one.
    private static readonly (VolcanoBiome biome, float heat, float rough)[] Targets =
    {
        (VolcanoBiome.Floor, 0f, -.3f),
        (VolcanoBiome.Ash, -.45f, 0f),
        (VolcanoBiome.Rock, 0f, .45f),
        (VolcanoBiome.Lava, .45f, -.15f),
    };

    public readonly int Width, Height;
    public readonly VolcanoBiome[] Cells;
    public readonly List<VolcanoStructure> Structures = new();
    public readonly Vector2Int Core, Entry;

    private VolcanoNoiseMap(int width, int height)
    {
        Width = width;
        Height = height;
        Cells = new VolcanoBiome[width * height];
        Core = new Vector2Int(width / 2, height / 2);
        Entry = new Vector2Int(width - 8, height / 4); // toward the hub (south-east of the nest)
    }

    public VolcanoBiome this[int x, int y] => Cells[x + y * Width];

    public static VolcanoNoiseMap Generate(int seed, VolcanoNoiseSettings settings)
    {
        var map = new VolcanoNoiseMap(settings.width, settings.height);
        map.PaintBiomes(seed, settings);
        map.PlaceStructures(seed, settings);
        map.CarveMainPath(seed, settings);
        map.Stamp(map.Core, CoreRadius, VolcanoBiome.Floor);
        map.Stamp(map.Entry, 6, VolcanoBiome.Floor);
        return map;
    }

    private void PaintBiomes(int seed, VolcanoNoiseSettings settings)
    {
        var heat = new GradientNoise(ExpeditionSeed.Derive(seed, Version, Domain, "noise", "heat"));
        var rough = new GradientNoise(ExpeditionSeed.Derive(seed, Version, Domain, "noise", "rough"));
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            float edge = Mathf.Max(Mathf.Abs(2f * x / Width - 1f), Mathf.Abs(2f * y / Height - 1f));
            float h = heat.Fbm(x / settings.heatScale, y / settings.heatScale, settings.octaves);
            float r = rough.Fbm(x / settings.roughScale, y / settings.roughScale, settings.octaves)
                    + settings.edgeRock * edge * edge * edge;
            Cells[x + y * Width] = NearestBiome(h, r);
        }
    }

    private static VolcanoBiome NearestBiome(float heat, float rough)
    {
        var best = VolcanoBiome.Rock;
        float bestDistance = float.MaxValue;
        foreach (var target in Targets)
        {
            float dh = heat - target.heat, dr = rough - target.rough;
            float distance = dh * dh + dr * dr;
            if (distance < bestDistance) (best, bestDistance) = (target.biome, distance);
        }
        return best;
    }

    // One attempt per region at a seeded spot; the biome there decides what (if anything) spawns.
    private void PlaceStructures(int seed, VolcanoNoiseSettings settings)
    {
        int size = settings.regionSize, spread = Mathf.Max(1, size - settings.regionSeparation);
        for (int ry = 0; ry * size < Height; ry++)
        for (int rx = 0; rx * size < Width; rx++)
        {
            var random = new ExpeditionRandom(ExpeditionSeed.Derive(seed, Version, Domain, "structure", $"r{rx}_{ry}"));
            var center = new Vector2Int(rx * size + random.NextIndex(spread), ry * size + random.NextIndex(spread));
            if (center.x >= Width || center.y >= Height) continue;

            VolcanoStructure structure;
            switch (this[center.x, center.y])
            {
                case VolcanoBiome.Lava: structure = new(VolcanoStructureKind.Vent, center, 4 + random.NextIndex(4)); break;
                case VolcanoBiome.Rock: continue;
                default: structure = new(VolcanoStructureKind.Chamber, center, 9 + random.NextIndex(7)); break;
            }
            Structures.Add(structure);
            Stamp(center, structure.Radius, structure.Kind == VolcanoStructureKind.Vent ? VolcanoBiome.Lava : VolcanoBiome.Floor);
        }
    }

    // Steers from entry through offset waypoints to the core. Noise swings the heading at most 75 degrees off target,
    // so each unit step outside the 3-unit arrival radius gets closer and the walk always arrives. Lava on the way becomes a floor bridge.
    private void CarveMainPath(int seed, VolcanoNoiseSettings settings)
    {
        var random = new ExpeditionRandom(ExpeditionSeed.Derive(seed, Version, Domain, "path", "waypoints"));
        var wander = new GradientNoise(ExpeditionSeed.Derive(seed, Version, Domain, "path", "wander"));
        Vector2 from = Entry, to = Core, side = Vector2.Perpendicular((to - from).normalized);
        float length = Vector2.Distance(from, to), maxAngle = Mathf.Clamp(settings.pathWander, 0f, 75f) * Mathf.Deg2Rad;
        int radius = Mathf.Max(settings.pathWidth, 5) / 2;

        var position = from;
        float travelled = 0f;
        for (int i = 1; i <= settings.pathWaypoints + 1; i++)
        {
            var target = Vector2.Lerp(from, to, i / (settings.pathWaypoints + 1f));
            if (i <= settings.pathWaypoints) target += side * (length * (random.NextIndex(51) - 25) / 100f);
            while (Vector2.Distance(position, target) > 3f)
            {
                var toTarget = target - position;
                float angle = Mathf.Atan2(toTarget.y, toTarget.x) + maxAngle * Mathf.Clamp(2f * wander.Fbm(travelled / 40f, .5f, 2), -1f, 1f);
                position += new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                travelled += 1f;
                Stamp(Vector2Int.FloorToInt(position), radius, VolcanoBiome.Floor, keepAsh: true);
            }
        }
    }

    private void Stamp(Vector2Int center, int radius, VolcanoBiome biome, bool keepAsh = false)
    {
        for (int y = Mathf.Max(0, center.y - radius); y <= Mathf.Min(Height - 1, center.y + radius); y++)
        for (int x = Mathf.Max(0, center.x - radius); x <= Mathf.Min(Width - 1, center.x + radius); x++)
            if ((x - center.x) * (x - center.x) + (y - center.y) * (y - center.y) <= radius * radius
                && !(keepAsh && Cells[x + y * Width] == VolcanoBiome.Ash))
                Cells[x + y * Width] = biome;
    }

    // Diagnostic only: 4-way flood over Floor/Ash from the entry.
    public bool CoreReachable()
    {
        var seen = new bool[Cells.Length];
        var open = new Stack<int>();
        open.Push(Entry.x + Entry.y * Width);
        seen[open.Peek()] = true;
        int core = Core.x + Core.y * Width;
        while (open.Count > 0)
        {
            int i = open.Pop();
            if (i == core) return true;
            int x = i % Width, y = i / Width;
            TryVisit(x + 1, y); TryVisit(x - 1, y); TryVisit(x, y + 1); TryVisit(x, y - 1);
        }
        return false;

        void TryVisit(int x, int y)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height) return;
            int i = x + y * Width;
            if (seen[i] || Cells[i] == VolcanoBiome.Rock || Cells[i] == VolcanoBiome.Lava) return;
            seen[i] = true;
            open.Push(i);
        }
    }

    // Seeded 2D Perlin noise with a shuffled permutation table.
    private sealed class GradientNoise
    {
        private readonly int[] permutation = new int[512];

        public GradientNoise(ulong seed)
        {
            var random = new ExpeditionRandom(seed);
            for (int i = 0; i < 256; i++) permutation[i] = i;
            for (int i = 255; i > 0; i--)
            {
                int j = random.NextIndex(i + 1);
                (permutation[i], permutation[j]) = (permutation[j], permutation[i]);
            }
            Array.Copy(permutation, 0, permutation, 256, 256);
        }

        public float Fbm(float x, float y, int octaves)
        {
            float sum = 0f, amplitude = 1f, total = 0f;
            for (int i = 0; i < octaves; i++, x *= 2f, y *= 2f, amplitude *= .5f)
            {
                sum += amplitude * Sample(x, y);
                total += amplitude;
            }
            return sum / total;
        }

        private float Sample(float x, float y)
        {
            int xi = Mathf.FloorToInt(x), yi = Mathf.FloorToInt(y);
            float xf = x - xi, yf = y - yi;
            xi &= 255;
            yi &= 255;
            float u = Fade(xf), v = Fade(yf);
            int a = permutation[xi] + yi, b = permutation[xi + 1] + yi;
            return Mathf.Lerp(
                Mathf.Lerp(Grad(permutation[a], xf, yf), Grad(permutation[b], xf - 1, yf), u),
                Mathf.Lerp(Grad(permutation[a + 1], xf, yf - 1), Grad(permutation[b + 1], xf - 1, yf - 1), u),
                v);
        }

        private static float Fade(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);

        private static float Grad(int hash, float x, float y) => (hash & 3) switch
        {
            0 => x + y,
            1 => -x + y,
            2 => x - y,
            _ => -x - y,
        };
    }
}
