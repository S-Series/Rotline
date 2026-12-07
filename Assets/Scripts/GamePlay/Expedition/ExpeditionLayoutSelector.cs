using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.Tilemaps;

internal sealed class ExpeditionLayout
{
    internal readonly Dictionary<ExpeditionNestId, ExpeditionNestPlacement> Nests = new();
    internal readonly Dictionary<ExpeditionSlotId, ExpeditionSlotPlacement> Slots = new();
    internal readonly Dictionary<ExpeditionNestId, HashSet<Vector3Int>> NestReachable = new();
    internal HashSet<Vector3Int> Walls;
    internal HashSet<Vector3Int> Reachable;
    internal bool UsesFallback;
}

internal sealed class ExpeditionLayoutSelector
{
    private const int LayoutLimit = 128;
    private const int PlacementLimit = 4096;
    private const int MaxOptions = 32;
    private readonly Transform owner;
    private readonly ExpeditionTerrain terrain;
    private readonly ExpeditionBoundary boundary;
    private readonly int seed;
    private readonly int version;
    private readonly Transform start;
    private readonly Transform returnPoint;
    private readonly Transform shop;
    private readonly float combatClearance;
    private readonly float slotSpacing;
    private readonly float challengeMinRadius;
    private readonly Region[] regions = new Region[4];
    private readonly Slot[] slots = new Slot[16];
    private readonly List<Pattern> allPatterns = new();
    private readonly Pattern[] selected = new Pattern[4];
    private int layoutsExamined;
    private string lastFailure;

    private sealed class Region
    {
        internal ExpeditionNestId Id;
        internal Rect Bounds;
        internal Pattern[] Patterns;
        internal Pattern Fallback;
    }

    private sealed class Pattern
    {
        internal ExpeditionPatternAuthoring Authored;
        internal HashSet<Vector3Int> Walls;
    }

    private sealed class Slot
    {
        internal ExpeditionSlotId Id;
        internal Candidate[] Options;
    }

    private sealed class Candidate
    {
        internal ExpeditionCandidateAuthoring Authored;
        internal Pattern Pattern;
    }

    internal ExpeditionLayoutSelector(Transform owner, ExpeditionTerrain terrain, ExpeditionBoundary boundary, int seed, int version,
        Transform start, Transform returnPoint, Transform shop, Tilemap ground, Tilemap fixedObstacles, ExpeditionNestAuthoring[] nests,
        ExpeditionSlotAuthoring[] authoredSlots, float hubRadius, float combatClearance, float slotSpacing, float challengeMinRadius,
        bool generatedVolcano, bool clippedVolcano)
    {
        this.owner = owner;
        this.terrain = terrain;
        this.boundary = boundary;
        this.seed = seed;
        this.version = version;
        this.start = start;
        this.returnPoint = returnPoint;
        this.shop = shop;
        this.combatClearance = combatClearance;
        this.slotSpacing = slotSpacing;
        this.challengeMinRadius = challengeMinRadius;
        RequireOwned(start, "start");
        RequireOwned(returnPoint, "return");
        RequireOwned(shop, "shop");
        if (Vector2.Distance(start.position, returnPoint.position) > hubRadius || Vector2.Distance(start.position, shop.position) > hubRadius)
            throw new ArgumentException("Return and shop anchors must be inside the central hub radius.");
        ReadRegions(nests, fixedObstacles, generatedVolcano, clippedVolcano);
        if (UnderPattern(ground.transform) != null || (fixedObstacles != null && UnderPattern(fixedObstacles.transform) != null))
            throw new ArgumentException("The shared ground and fixed obstacles must be outside the selectable variants.");
        ReadSlots(authoredSlots, fixedObstacles);
        foreach (Transform point in new[] { start, returnPoint, shop })
            if (UnderPattern(point) != null || !HasActiveParents(point, null))
                throw new ArgumentException("The central anchors must be outside all variants with active parents.");
    }

    private void ReadRegions(ExpeditionNestAuthoring[] authored, Tilemap fixedObstacles, bool generatedVolcano, bool clippedVolcano)
    {
        if (authored == null || authored.Length != regions.Length)
            throw new ArgumentException("Author each of the four nest IDs exactly once.");
        foreach (var nest in authored)
        {
            if (nest == null || (int)nest.id < 1 || (int)nest.id > regions.Length || regions[(int)nest.id - 1] != null)
                throw new ArgumentException("Nest IDs must be the four distinct, defined IDs.");
            RequireOwned(nest.center, $"{nest.id} center");
            if (!float.IsFinite(nest.size.x) || !float.IsFinite(nest.size.y) || nest.size.x <= 0 || nest.size.y <= 0)
                throw new ArgumentException($"{nest.id} has invalid bounds.");
            var bounds = new Rect((Vector2)nest.center.position - nest.size * .5f, nest.size);
            bool clipped = clippedVolcano && nest.id == ExpeditionNestId.Volcano;
            if (clipped)
            {
                Vector2 center = nest.center.position;
                if (!boundary.Contains(center) || Quadrant(center - boundary.Center) != (int)nest.id)
                    throw new ArgumentException("The clipped Volcano template center must stay in its original field quadrant.");
            }
            else
                foreach (var corner in Corners(bounds))
                    if (!boundary.Contains(corner) || Quadrant(corner - boundary.Center) != (int)nest.id)
                        throw new ArgumentException($"{nest.id} bounds must stay in its fixed quadrant and inside the ellipse.");

            if (nest.patterns == null || nest.patterns.Length == 0 || nest.patterns.Length > MaxOptions)
                throw new ArgumentException($"{nest.id} needs 1–{MaxOptions} authored patterns.");
            var region = new Region { Id = nest.id, Bounds = bounds };
            regions[(int)nest.id - 1] = region;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var patterns = new List<Pattern>();
            foreach (var authoredPattern in nest.patterns)
            {
                if (authoredPattern == null || !ExpeditionSeed.IsStableId(authoredPattern.id) || !ids.Add(authoredPattern.id))
                    throw new ArgumentException($"{nest.id} has an invalid or duplicate stable pattern ID.");
                if (authoredPattern.root == null || !StrictChild(authoredPattern.root.transform, nest.center))
                    throw new ArgumentException($"{nest.id}/{authoredPattern.id} root must be a child of its nest center.");
                Transform root = authoredPattern.root.transform;
                foreach (var other in allPatterns)
                    if (Related(root, other.Authored.root.transform))
                        throw new ArgumentException("Expedition pattern roots must be distinct and cannot be nested.");
                if (!HasActiveParents(root, null))
                    throw new ArgumentException($"{nest.id}/{authoredPattern.id} has an inactive parent outside its variant.");
                foreach (Transform anchor in new[] { authoredPattern.entry, authoredPattern.core, authoredPattern.drop })
                    if (!StrictChild(anchor, root))
                        throw new ArgumentException($"{nest.id}/{authoredPattern.id} needs entry, core and drop anchors under its root.");
                var reinforcementPoints = authoredPattern.reinforcementPoints;
                if (reinforcementPoints == null || reinforcementPoints.Length == 0 || reinforcementPoints.Length > MaxOptions ||
                    reinforcementPoints.Any(point => !StrictChild(point, root)) || reinforcementPoints.Distinct().Count() != reinforcementPoints.Length)
                    throw new ArgumentException($"{nest.id}/{authoredPattern.id} needs 1–{MaxOptions} distinct reinforcement anchors under its root.");
                if (authoredPattern.obstacles != null && (authoredPattern.obstacles == fixedObstacles ||
                    !StrictChild(authoredPattern.obstacles.transform, root) || !HasActiveParents(authoredPattern.obstacles.transform, root) ||
                    !authoredPattern.obstacles.gameObject.activeSelf))
                    throw new ArgumentException($"{nest.id}/{authoredPattern.id} needs its own obstacle layer inside the variant.");
                var walls = terrain.ReadWalls(authoredPattern.obstacles);
                foreach (var cell in walls)
                {
                    Vector2 point = terrain.Center(cell);
                    if (!bounds.Contains(point))
                        throw new ArgumentException($"{nest.id}/{authoredPattern.id} has a wall tile outside its nest bounds.");
                    if (clipped && (!boundary.Contains(point) || Quadrant(point - boundary.Center) != (int)nest.id))
                        throw new ArgumentException("The clipped Volcano produced a wall outside its field quadrant.");
                }
                var pattern = new Pattern { Authored = authoredPattern, Walls = walls };
                if (authoredPattern.fallback)
                {
                    if (region.Fallback != null) throw new ArgumentException($"{nest.id} has multiple fallback patterns.");
                    region.Fallback = pattern;
                }
                patterns.Add(pattern);
                allPatterns.Add(pattern);
            }
            if (generatedVolcano && nest.id == ExpeditionNestId.Volcano) region.Fallback = patterns[0];
            if (region.Fallback == null) throw new ArgumentException($"{nest.id} needs one authored fallback pattern.");
            region.Patterns = patterns.OrderBy(p => p.Authored.fallback).ThenBy(p => Rank("pattern", (int)nest.id, p.Authored.id))
                .ThenBy(p => p.Authored.id, StringComparer.Ordinal).ToArray();
        }
        if (clippedVolcano)
        {
            var volcano = regions[(int)ExpeditionNestId.Volcano - 1];
            foreach (var region in regions)
                if (region != volcano && region.Bounds.Overlaps(volcano.Bounds))
                    throw new ArgumentException("The clipped Volcano bounds cannot overlap another nest.");
        }
    }

    private void ReadSlots(ExpeditionSlotAuthoring[] authored, Tilemap fixedObstacles)
    {
        if (authored == null || authored.Length != slots.Length)
            throw new ArgumentException("Author all 16 reward slots exactly once.");
        var allPoints = new List<Transform>();
        foreach (var slot in authored)
        {
            if (slot == null || (int)slot.id < 1 || (int)slot.id > slots.Length || slots[(int)slot.id - 1] != null)
                throw new ArgumentException("Reward slots must have distinct, defined IDs.");
            if (slot.candidates == null || slot.candidates.Length == 0 || slot.candidates.Length > MaxOptions)
                throw new ArgumentException($"{slot.id} needs 1–{MaxOptions} authored candidates.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var options = new List<Candidate>();
            foreach (var candidate in slot.candidates)
            {
                if (candidate == null || !ExpeditionSeed.IsStableId(candidate.id) || !ids.Add(candidate.id))
                    throw new ArgumentException($"{slot.id} has an invalid or duplicate stable candidate ID.");
                RequireOwned(candidate.point, $"{slot.id}/{candidate.id}");
                var pattern = UnderPattern(candidate.point);
                if (!HasActiveParents(candidate.point, pattern?.Authored.root.transform) ||
                    allPoints.Exists(other => Related(candidate.point, other)) ||
                    allPatterns.Exists(p => ConflictsWithPattern(candidate.point, p.Authored)) ||
                    Related(candidate.point, start) || Related(candidate.point, returnPoint) || Related(candidate.point, shop) ||
                    (fixedObstacles != null && Related(candidate.point, fixedObstacles.transform)) ||
                    candidate.point.GetComponentInChildren<Tilemap>(true) != null)
                    throw new ArgumentException($"{slot.id}/{candidate.id} must be an independent reward anchor with active parents and no terrain.");
                allPoints.Add(candidate.point);
                options.Add(new Candidate { Authored = candidate, Pattern = pattern });
            }
            slots[(int)slot.id - 1] = new Slot { Id = slot.id, Options = options.OrderBy(c => Rank("slot", (int)slot.id, c.Authored.id))
                .ThenBy(c => c.Authored.id, StringComparer.Ordinal).ToArray() };
        }
    }

    private static bool ConflictsWithPattern(Transform point, ExpeditionPatternAuthoring pattern)
        => pattern.root.transform.IsChildOf(point) || Related(point, pattern.entry) || Related(point, pattern.core) || Related(point, pattern.drop) ||
            pattern.reinforcementPoints.Any(reinforcement => Related(point, reinforcement)) ||
            (pattern.obstacles != null && Related(point, pattern.obstacles.transform));

    private Pattern UnderPattern(Transform point) => allPatterns.Find(p => point.IsChildOf(p.Authored.root.transform));

    private void RequireOwned(Transform point, string label)
    {
        if (!StrictChild(point, owner)) throw new ArgumentException($"The {label} anchor must be under the ExpeditionMap root.");
    }

    private bool HasActiveParents(Transform item, Transform variantRoot)
    {
        for (Transform parent = item.parent; parent != null && parent != owner; parent = parent.parent)
            if (parent != variantRoot && !parent.gameObject.activeSelf) return false;
        return true;
    }

    private static bool StrictChild(Transform child, Transform parent) => child != null && child != parent && child.IsChildOf(parent);
    private static bool Related(Transform first, Transform second) => first.IsChildOf(second) || second.IsChildOf(first);
    private static bool IsDetour(ExpeditionSlotId id) => id >= ExpeditionSlotId.VolcanoDetour;
    private static int Quadrant(Vector2 relative)
    {
        if (relative.x == 0 || relative.y == 0) return 0;
        return relative.y > 0 ? (relative.x < 0 ? 1 : 2) : (relative.x < 0 ? 3 : 4);
    }

    private static IEnumerable<Vector2> Corners(Rect bounds)
    {
        yield return bounds.min;
        yield return bounds.max;
        yield return new Vector2(bounds.xMin, bounds.yMax);
        yield return new Vector2(bounds.xMax, bounds.yMin);
    }

    private ulong Rank(string domain, int scope, string id) => ExpeditionSeed.Derive(seed, version, domain, scope.ToString(CultureInfo.InvariantCulture), id);

    internal bool TrySelect(out ExpeditionLayout layout, out string error)
    {
        if (TryPatterns(0, out layout)) { error = null; return true; }
        for (int i = 0; i < regions.Length; i++) selected[i] = regions[i].Fallback;
        if (TryLayout(out layout)) { error = null; return true; }
        error = $"No valid authored expedition layout (searched {layoutsExamined} combinations and checked the designated fallback). {lastFailure}";
        return false;
    }

    internal bool TryValidateAll(out int combinationsChecked, out string error)
    {
        long total = 1;
        foreach (var region in regions) total *= region.Patterns.Length;
        combinationsChecked = 0;
        if (total > LayoutLimit)
        {
            error = $"The authored matrix has {total} combinations. The exhaustive validation limit is {LayoutLimit}.";
            return false;
        }
        if (ValidatePatterns(0, ref combinationsChecked)) { error = null; return true; }
        string combination = string.Join(", ", selected.Select((pattern, i) => $"{regions[i].Id}/{pattern.Authored.id}"));
        error = $"Invalid pattern combination {combination}. {lastFailure}";
        return false;
    }

    private bool ValidatePatterns(int index, ref int checkedCount)
    {
        if (index == regions.Length)
        {
            checkedCount++;
            return TryLayout(out _);
        }
        foreach (var pattern in regions[index].Patterns)
        {
            selected[index] = pattern;
            if (!ValidatePatterns(index + 1, ref checkedCount)) return false;
        }
        return true;
    }

    private bool TryPatterns(int index, out ExpeditionLayout layout)
    {
        layout = null;
        if (layoutsExamined >= LayoutLimit) return false;
        if (index == regions.Length)
        {
            layoutsExamined++;
            return TryLayout(out layout);
        }
        foreach (var pattern in regions[index].Patterns)
        {
            selected[index] = pattern;
            if (TryPatterns(index + 1, out layout)) return true;
            if (layoutsExamined >= LayoutLimit) break;
        }
        return false;
    }

    private bool TryLayout(out ExpeditionLayout layout)
    {
        layout = null;
        var result = new ExpeditionLayout { Walls = terrain.CombineWalls(selected.Select(p => p.Walls)) };
        for (int i = 0; i < regions.Length; i++)
        {
            Region region = regions[i];
            var pattern = selected[i].Authored;
            var nest = new ExpeditionNestPlacement(region.Id, region.Bounds, pattern);
            var reachable = terrain.Flood(nest.Entry, result.Walls, nest.Bounds);
            if (!terrain.CanReach(nest.Core, reachable, result.Walls, nest.Bounds) ||
                !terrain.HasClearance(nest.Core, combatClearance, result.Walls, nest.Bounds) ||
                !terrain.CanReach(nest.SafeDrop, reachable, result.Walls, nest.Bounds))
                return Reject($"{region.Id}/{pattern.id} needs an internal path, clear core combat space and a reachable drop anchor.");
            if (nest.ReinforcementPoints.Any(point => !terrain.CanReach(point, reachable, result.Walls, nest.Bounds)))
                return Reject($"{region.Id}/{pattern.id} has an unreachable reinforcement anchor.");
            result.Nests.Add(region.Id, nest);
            result.NestReachable.Add(region.Id, reachable);
            result.UsesFallback |= pattern.fallback;
        }

        if (!terrain.UsesEllipseFloor) result.Reachable = terrain.Flood(start.position, result.Walls);
        if (!CanReachFromStart(returnPoint.position, result) || !CanReachFromStart(shop.position, result))
            return Reject("Start, return and shop must share reachable ground.");
        foreach (var nest in result.Nests.Values)
            if (!CanReachFromStart(nest.Entry, result))
                return Reject($"{nest.Id}/{nest.PatternId} has an unreachable entrance.");

        var options = new List<(Slot Slot, List<Candidate> Candidates)>();
        foreach (var slot in slots)
        {
            var eligible = slot.Options.Where(candidate => Eligible(slot, candidate, result)).ToList();
            if (eligible.Count == 0) return Reject($"{slot.Id} has no reachable eligible candidate for this layout.");
            options.Add((slot, eligible));
        }
        options.Sort((a, b) => a.Candidates.Count != b.Candidates.Count ? a.Candidates.Count.CompareTo(b.Candidates.Count) : a.Slot.Id.CompareTo(b.Slot.Id));
        int attempts = 0;
        if (!PlaceSlots(options, 0, result, ref attempts))
            return Reject($"Reward candidates cannot satisfy the minimum spacing ({attempts} placement attempts).");
        layout = result;
        return true;
    }

    private bool Reject(string reason) { lastFailure = reason; return false; }

    private bool Eligible(Slot slot, Candidate candidate, ExpeditionLayout result)
    {
        Vector2 point = candidate.Authored.point.position;
        int id = (int)slot.Id;
        if (IsDetour(slot.Id))
        {
            int regionIndex = id - (int)ExpeditionSlotId.VolcanoDetour;
            var nest = result.Nests[regions[regionIndex].Id];
            if (candidate.Pattern != null && candidate.Pattern != selected[regionIndex]) return false;
            return Spaced(point, nest.Core) && Spaced(point, nest.SafeDrop) &&
                terrain.CanReach(point, result.NestReachable[nest.Id], result.Walls, nest.Bounds);
        }
        if (candidate.Pattern != null || regions.Any(region => region.Bounds.Contains(point)) ||
            !Spaced(point, start.position) || !Spaced(point, returnPoint.position) || !Spaced(point, shop.position) ||
            !CanReachFromStart(point, result)) return false;
        if (id <= (int)ExpeditionSlotId.SoutheastB) return Quadrant(point - boundary.Center) == (id + 1) / 2;

        Vector2 normalized = boundary.Normalize(point);
        if (normalized.sqrMagnitude < challengeMinRadius * challengeMinRadius) return false;
        int sector = Mathf.Abs(normalized.y) >= Mathf.Abs(normalized.x)
            ? (normalized.y > 0 ? 9 : 11)
            : (normalized.x > 0 ? 10 : 12);
        return id == sector;
    }

    private bool PlaceSlots(List<(Slot Slot, List<Candidate> Candidates)> options, int index, ExpeditionLayout result, ref int attempts)
    {
        if (index == options.Count) return true;
        var option = options[index];
        foreach (var candidate in option.Candidates)
        {
            if (attempts >= PlacementLimit) return false;
            attempts++;
            Vector2 point = candidate.Authored.point.position;
            if (result.Slots.Values.Any(other => !Spaced(point, other.Position))) continue;
            result.Slots.Add(option.Slot.Id, new ExpeditionSlotPlacement(option.Slot.Id, candidate.Authored));
            if (PlaceSlots(options, index + 1, result, ref attempts)) return true;
            result.Slots.Remove(option.Slot.Id);
        }
        return false;
    }

    private bool Spaced(Vector2 first, Vector2 second) => (first - second).sqrMagnitude >= slotSpacing * slotSpacing;

    private bool CanReachFromStart(Vector2 point, ExpeditionLayout layout)
        => terrain.CanReachFromHub(start.position, point, layout.Reachable, layout.Walls);

    internal void Activate(ExpeditionLayout layout)
    {
        // Disable unselected anchors and variants before enabling any selected content.
        foreach (var slot in slots)
            foreach (var candidate in slot.Options)
                if (candidate.Authored.point != layout.Slots[slot.Id].Anchor) candidate.Authored.point.gameObject.SetActive(false);
        foreach (var pattern in allPatterns)
            if (Array.IndexOf(selected, pattern) < 0) pattern.Authored.root.SetActive(false);
        foreach (var pattern in selected) pattern.Authored.root.SetActive(true);
        foreach (var slot in slots) layout.Slots[slot.Id].Anchor.gameObject.SetActive(true);
    }
}
