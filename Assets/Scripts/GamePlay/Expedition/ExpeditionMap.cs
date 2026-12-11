using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

[DisallowMultipleComponent]
public sealed class ExpeditionMap : MonoBehaviour
{
    [SerializeField, Min(1)] private int layoutVersion = ExpeditionSeed.CurrentLayoutVersion;
    [SerializeField, Min(20)] private float fieldWidth = 100;
    [SerializeField] private ExpeditionGroundMode groundMode;
    [SerializeField, Min(1)] private float hubRadius = 5;
    [SerializeField, Min(.1f)] private float pathClearance = .35f;
    [SerializeField, Min(.5f)] private float coreCombatClearance = 2;
    [SerializeField, Min(.5f)] private float slotSpacing = 3;
    [SerializeField, Range(.1f, .95f)] private float challengeMinRadius = .55f;
    [SerializeField] private Tilemap ground;
    [SerializeField] private Tilemap fixedObstacles;
    [SerializeField] private Transform start;
    [SerializeField] private Transform returnPoint;
    [SerializeField] private Transform shop;
    [SerializeField] private ExpeditionNestAuthoring[] nests = Array.Empty<ExpeditionNestAuthoring>();
    [SerializeField] private ExpeditionSlotAuthoring[] slots = Array.Empty<ExpeditionSlotAuthoring>();

    private ExpeditionTerrain terrain;
    private ExpeditionLayout layout;
    private VolcanoRuntimeTerrain runtimeVolcano;
    private bool initializing;

    public int LayoutVersion => layoutVersion;
    public bool IsReady => layout != null;
    public int Seed { get; private set; }
    public bool UsedFallback { get; private set; }
    public Tilemap Ground => ground;
    public ExpeditionGroundMode GroundMode => groundMode;
    public ExpeditionBoundary Boundary { get; private set; }
    public Vector2 StartPosition { get; private set; }
    public Vector2 ReturnPosition { get; private set; }
    public Vector2 ShopPosition { get; private set; }
    public Transform StartAnchor => start;
    public Transform ReturnAnchor => returnPoint;
    public Transform ShopAnchor => shop;

    // The run owner calls this once, before navigation and corruption consume the tilemaps.
    public bool TryInitialize(int seed, out string error)
    {
        error = null;
        // The early scene bootstrap can bind this before Unity invokes this component's OnEnable.
        if (!Application.isPlaying || !enabled || !gameObject.activeInHierarchy)
        {
            error = "Activate the authored expedition map in Play Mode before initializing it.";
            return false;
        }
        if (IsReady)
        {
            if (seed == Seed) return true;
            error = "Load a fresh scene to select a different expedition seed.";
            return false;
        }
        if (initializing)
        {
            error = "Expedition map initialization is already in progress.";
            return false;
        }

        initializing = true;
        try
        {
            ValidateSettings();
            if (nests.Length == 0 && slots.Length == 0) return InitializeOpenField(seed, out error);
            var volcano = FindRuntimeVolcano(out var volcanicNest, out var volcanoPattern);
            if (volcano != null)
                volcano.Paint(seed, layoutVersion, volcanicNest, volcanoPattern, ReadVolcanoDetours(volcano.transform),
                    new ExpeditionBoundary(start.position, fieldWidth));
            var selector = CreateSelector(seed, volcano, out var sourceTerrain, out var boundary);
            if (!selector.TrySelect(out var accepted, out error)) return false;

            selector.Activate(accepted);
            if (volcano != null) volcano.RefreshCollision();
            terrain = sourceTerrain;
            Boundary = boundary;
            Seed = seed;
            StartPosition = start.position;
            ReturnPosition = returnPoint.position;
            ShopPosition = shop.position;
            UsedFallback = accepted.UsesFallback;
            runtimeVolcano = volcano;
            layout = accepted;
            return true;
        }
        catch (ArgumentException exception)
        {
            error = exception.Message;
            return false;
        }
        finally { initializing = false; }
    }

    // A map authored without nests or reward slots is one open field: only the fixed obstacles block it.
    private bool InitializeOpenField(int seed, out string error)
    {
        var boundary = new ExpeditionBoundary(start.position, fieldWidth);
        HashSet<Vector3Int> land = null;
        if (TryGetComponent<ExpeditionRandomTerrain>(out var generated) && generated.enabled)
        {
            if (groundMode != ExpeditionGroundMode.Ellipse) throw new ArgumentException("Random terrain needs the ellipse ground mode.");
            land = generated.Paint(seed, layoutVersion, boundary, ground, fixedObstacles,
                new Vector2[] { start.position, returnPoint.position, shop.position });
        }
        var source = new ExpeditionTerrain(ground, fixedObstacles, boundary, pathClearance, groundMode);
        source.RestrictTo(land);
        var open = new ExpeditionLayout { Walls = source.CombineWalls(Array.Empty<HashSet<Vector3Int>>()) };
        if (land != null) open.Reachable = land;
        else if (!source.UsesEllipseFloor) open.Reachable = source.Flood(start.position, open.Walls);
        if (!source.CanReachFromHub(start.position, returnPoint.position, open.Reachable, open.Walls) ||
            !source.CanReachFromHub(start.position, shop.position, open.Reachable, open.Walls))
        {
            error = "Start, return and shop must share reachable ground.";
            return false;
        }
        terrain = source;
        Boundary = boundary;
        Seed = seed;
        StartPosition = start.position;
        ReturnPosition = returnPoint.position;
        ShopPosition = shop.position;
        layout = open;
        error = null;
        return true;
    }

    // Authoring checks can inspect a saved scene without entering Play Mode or toggling variants.
    public bool TryValidateAllPatterns(int seed, out int combinationsChecked, out string error)
    {
        combinationsChecked = 0;
        error = null;
        try
        {
            ValidateSettings();
            var volcano = FindRuntimeVolcano(out _, out _);
            return CreateSelector(seed, volcano, out _, out _).TryValidateAll(out combinationsChecked, out error);
        }
        catch (ArgumentException exception)
        {
            error = exception.Message;
            return false;
        }
    }

    private VolcanoRuntimeTerrain FindRuntimeVolcano(out ExpeditionNestAuthoring nest, out ExpeditionPatternAuthoring template)
    {
        nest = null;
        template = null;
        foreach (var candidateNest in nests)
        {
            if (candidateNest?.id != ExpeditionNestId.Volcano || candidateNest.patterns == null) continue;
            foreach (var pattern in candidateNest.patterns)
            {
                if (pattern?.root == null || !pattern.root.TryGetComponent<VolcanoRuntimeTerrain>(out var terrainSource)) continue;
                if (candidateNest.patterns.Length != 1 || pattern.fallback || candidateNest.center == null || pattern.core == null ||
                    pattern.reinforcementPoints == null || !pattern.root.transform.IsChildOf(candidateNest.center))
                    throw new ArgumentException("Author exactly one non-fallback runtime volcano template under its nest center.");
                nest = candidateNest;
                template = pattern;
                return terrainSource;
            }
        }
        return null;
    }

    private List<Transform> ReadVolcanoDetours(Transform template)
    {
        var detours = new List<Transform>();
        foreach (var slot in slots)
        {
            if (slot?.id != ExpeditionSlotId.VolcanoDetour || slot.candidates == null) continue;
            foreach (var candidate in slot.candidates)
            {
                if (candidate?.point == null || !candidate.point.IsChildOf(template))
                    throw new ArgumentException("Keep the active volcano detour candidates below its runtime template.");
                detours.Add(candidate.point);
            }
        }
        return detours;
    }

    private ExpeditionLayoutSelector CreateSelector(int seed, VolcanoRuntimeTerrain volcano, out ExpeditionTerrain sourceTerrain, out ExpeditionBoundary boundary)
    {
        boundary = new ExpeditionBoundary(start.position, fieldWidth);
        sourceTerrain = new ExpeditionTerrain(ground, fixedObstacles, boundary, pathClearance, groundMode);
        return new ExpeditionLayoutSelector(transform, sourceTerrain, boundary, seed, layoutVersion,
            start, returnPoint, shop, ground, fixedObstacles, nests, slots, hubRadius, coreCombatClearance, slotSpacing, challengeMinRadius,
            volcano != null);
    }

    private void ValidateSettings()
    {
        if (ground == null || start == null || returnPoint == null || shop == null || nests == null || slots == null)
            throw new ArgumentException("Assign the expedition ground, start, return and shop anchors.");
        if (!ground.gameObject.activeInHierarchy || (fixedObstacles != null && !fixedObstacles.gameObject.activeInHierarchy))
            throw new ArgumentException("Ground and the fixed obstacle layer must be active before expedition selection.");
        if (layoutVersion < 1 || !float.IsFinite(fieldWidth) || fieldWidth < 20 ||
            (groundMode != ExpeditionGroundMode.PaintedTiles && groundMode != ExpeditionGroundMode.Ellipse) ||
            !float.IsFinite(pathClearance) || pathClearance < .1f || pathClearance > 2 ||
            !float.IsFinite(coreCombatClearance) || coreCombatClearance < pathClearance ||
            !float.IsFinite(slotSpacing) || slotSpacing < .5f || !float.IsFinite(hubRadius) || hubRadius < 1 ||
            !float.IsFinite(challengeMinRadius) || challengeMinRadius < .1f || challengeMinRadius > .95f)
            throw new ArgumentException("The expedition layout version, dimensions or clearances are invalid.");
    }

    public bool TryGetNest(ExpeditionNestId id, out ExpeditionNestPlacement placement)
    {
        placement = null;
        return layout != null && layout.Nests.TryGetValue(id, out placement);
    }

    public bool TryGetSlot(ExpeditionSlotId id, out ExpeditionSlotPlacement placement)
    {
        placement = null;
        return layout != null && layout.Slots.TryGetValue(id, out placement);
    }

    public bool TryLocateNest(Vector2 worldPosition, out ExpeditionNestId id)
    {
        if (layout != null)
            foreach (var nest in layout.Nests.Values)
                if (nest.Bounds.Contains(worldPosition) && (nest.Id != ExpeditionNestId.Volcano || runtimeVolcano == null ||
                    !runtimeVolcano.HasNestLayout || runtimeVolcano.ContainsFootprint(worldPosition)))
                {
                    id = nest.Id;
                    return true;
                }
        id = default;
        return false;
    }

    // Uses the same authored fixed and selected obstacle layers for navigation and corruption.
    public bool IsTerrainWalkable(Vector3Int groundCell) => layout != null && terrain.IsWalkable(groundCell, layout.Walls);

    // Every ground cell that can be walked to from the start. Null on an ellipse floor without generated terrain.
    internal HashSet<Vector3Int> ReachableCells => layout?.Reachable;

    // A validation/progression query. Use IsTerrainWalkable for high-frequency occupancy checks.
    public bool IsReachable(Vector2 position)
    {
        if (layout == null) return false;
        if (runtimeVolcano != null && runtimeVolcano.HasNestLayout && runtimeVolcano.ContainsFootprint(position))
        {
            var volcano = layout.Nests[ExpeditionNestId.Volcano];
            // The selector proved hub-to-entrance and cached the whole clearance-aware component beyond it.
            return terrain.CanReach(position, layout.NestReachable[volcano.Id], layout.Walls, volcano.Bounds);
        }
        return terrain.CanReachFromHub(StartPosition, position, layout.Reachable, layout.Walls);
    }

    internal bool CanNavigateEdge(Vector3Int from, Vector3Int to)
        => layout != null && terrain.CanNavigateEdge(from, to, layout.Walls);

    // Use the validated anchor when the actual death point is off ground or is blocked.
    public bool TryGetSafeDrop(ExpeditionNestId nestId, Vector2 preferred, out Vector2 position)
    {
        position = default;
        if (!TryGetNest(nestId, out var nest)) return false;
        position = terrain.CanReach(preferred, layout.NestReachable[nestId], layout.Walls, nest.Bounds)
            ? preferred
            : nest.SafeDrop;
        return true;
    }

    private void OnDrawGizmosSelected()
    {
        if (start == null || !float.IsFinite(fieldWidth) || fieldWidth <= 0) return;
        var boundary = new ExpeditionBoundary(start.position, fieldWidth);
        Gizmos.color = new Color(.25f, .85f, .95f);
        Vector3 previous = boundary.Center + Vector2.right * boundary.Radii.x;
        for (int i = 1; i <= 64; i++)
        {
            float angle = i * (2 * Mathf.PI / 64);
            Vector3 next = boundary.Center + new Vector2(Mathf.Cos(angle) * boundary.Radii.x, Mathf.Sin(angle) * boundary.Radii.y);
            Gizmos.DrawLine(previous, next);
            previous = next;
        }
    }
}
