using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

[InitializeOnLoad]
public static class ExpeditionMapChecks
{
    private const string Key = "Rotline.ExpeditionMapChecks";
    private static int assertions;
    private static bool runtimeError;
    private static double startAfter;

    static ExpeditionMapChecks()
    {
        if (!SessionState.GetBool(Key, false)) return;
        BatchCheckGuard.RestoreProfile();
        startAfter = EditorApplication.timeSinceStartup + 1;
        Application.logMessageReceived += OnLog;
        EditorApplication.update += Check;
    }

    public static void RunBatch() => BatchCheckGuard.Run(Key, 120, () =>
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        EditorApplication.isPlaying = true;
    });

    private static void OnLog(string message, string stack, LogType type)
    {
        if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) runtimeError = true;
    }

    private static void Check()
    {
        if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup < startAfter) return;
        EditorApplication.update -= Check;
        try
        {
            ZOffsetNavigation();
            SeedContract();
            SelectionAndNavigation();
            IndependentFallback();
            CandidateConflicts();
            InvalidAuthors();
            MovingTargetDoesNotCycle();
            EllipseScale(1);
            EllipseScale(10);
            Need(!runtimeError, "Runtime must be free of errors.");
            Debug.Log($"[ExpeditionMapChecks] PASS {assertions} assertions.");
            BatchCheckGuard.Finish(Key, 0);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            BatchCheckGuard.Finish(Key, 1);
        }
        finally { Application.logMessageReceived -= OnLog; }
    }

    private static void MovingTargetDoesNotCycle()
    {
        using var fixture = new Fixture(ellipseScale: 10);
        Need(fixture.Map.TryInitialize(42, out var error), error);
        var navigation = fixture.CreateNavigation(bindBeforeAwake: true);
        var update = typeof(NavigationService).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic);
        var frame = (Action)Delegate.CreateDelegate(typeof(Action), navigation, update);
        var target = (Transform)typeof(NavigationService).GetField("target", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(navigation);
        Vector2 a = fixture.Point(2, 0), b = fixture.Point(3, 0), c = fixture.Point(4, 0);
        target.position = a;
        navigation.GetDirection(b);
        frame();
        target.position = b;
        navigation.GetDirection(a);
        frame();
        target.position = c;
        Vector2 aStep = navigation.GetDirection(a), bStep = navigation.GetDirection(b);
        Debug.Log($"[ScaleCacheCycle] moving target A -> B -> C, A step {aStep}, B step {bStep}.");
        Need(!(aStep.x > .9f && bStep.x < -.9f), "A and B must not form a cycle from two cached goal snapshots.");
        for (int i = 0; i < 4; i++)
        {
            frame();
            navigation.GetDirection(a);
            navigation.GetDirection(b);
        }
        Need(navigation.GetDirection(a).x > .9f && navigation.GetDirection(b).x > .9f,
            "Both routes advance to the latest target after its two single-cell moves.");

        // Repeated reversals across several neighboring goal cells must never publish a loop.
        for (int step = 0; step < 20; step++)
        {
            target.position = fixture.Point(2 + step % 5, 0);
            for (int x = 1; x <= 7; x++) navigation.GetDirection(fixture.Point(x, 0));
            frame();
            for (int x = 1; x < 7; x++)
            {
                Vector2 left = navigation.GetDirection(fixture.Point(x, 0));
                Vector2 right = navigation.GetDirection(fixture.Point(x + 1, 0));
                Need(!(left.x > .9f && right.x < -.9f), "Incremental retargeting must not leave opposite cached edges.");
            }
        }
    }

    private static void EllipseScale(int scale)
    {
        using var fixture = new Fixture(ellipseScale: scale, terrainWorldZ: 1);
        int width = 100 * scale;
        Need(fixture.Ground.GetUsedTilesCount() == 0, "Ellipse navigation starts with an empty ground tilemap.");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        long beforeInitialize = GC.GetTotalMemory(false);
        Need(fixture.Map.TryInitialize(42, out var error), error);
        var navigation = fixture.CreateNavigation(bindBeforeAwake: true);
        double initializeMs = watch.Elapsed.TotalMilliseconds;
        long initializeHeapDelta = GC.GetTotalMemory(false) - beforeInitialize;
        Need(fixture.Map.Boundary.Bounds.size == new Vector2(width, 60 * scale), "Requested ellipse dimensions are preserved.");
        Need(navigation.IsWalkable(fixture.Point(0, 0)) && !navigation.IsWalkable(fixture.Point(49 * scale, 29 * scale)),
            "Empty analytic ground is walkable inside and clipped outside.");
        var wallCell = fixture.Cell(fixture.Point(13, 0));
        Need(!navigation.IsWalkable(fixture.Point(13, 0)) && !fixture.Map.IsTerrainWalkable(wallCell), "Sparse fixed wall is shared by occupancy queries.");
        fixture.FixedWalls.GetComponent<TilemapCollider2D>().ProcessTilemapChanges();
        Physics2D.SyncTransforms();
        Need(Physics2D.OverlapPoint(fixture.Point(13, 0), 1 << 8) != null, "Sparse World wall has a physical collider.");
        Need(fixture.Map.TryGetNest(ExpeditionNestId.Volcano, out var nest) && nest.Bounds.size == new Vector2(20, 14) &&
            nest.Bounds.center == fixture.Point(-25 * scale, 12 * scale), "Scale moves the nest and preserves its 1-unit detail.");
        Need(fixture.Map.TryGetSafeDrop(nest.Id, fixture.Point(49 * scale, 29 * scale), out var drop) && drop == nest.SafeDrop,
            "Safe drop still resolves locally on the large map.");
        Need(fixture.Map.IsReachable(nest.Entry), "The hub and distant nest share a proved path.");
        var activeWall = fixture.Nests[0].patterns.Single(pattern => pattern.root.activeSelf).obstacles;
        var inactiveWall = fixture.Nests[0].patterns.Single(pattern => !pattern.fallback && !pattern.root.activeSelf).obstacles;
        Vector2 selectedWallPoint = activeWall.GetCellCenterWorld(FirstTile(activeWall));
        Vector2 inactiveWallPoint = inactiveWall.GetCellCenterWorld(FirstTile(inactiveWall));
        Need(!navigation.IsWalkable(selectedWallPoint) && navigation.IsWalkable(inactiveWallPoint), "Ellipse reads the selected local wall Tilemap even if the variant was inactive at validation.");

        var update = typeof(NavigationService).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic);
        var frame = (Action)Delegate.CreateDelegate(typeof(Action), navigation, update);
        var planner = typeof(NavigationService).GetField("expeditionNavigation", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(navigation);
        var target = (Transform)typeof(NavigationService).GetField("target", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(navigation);
        Func<int> work = Counter(planner, "LastWork"), pops = Counter(planner, "LastPops");
        Func<int> cache = Counter(planner, "CachedCells"), discovered = Counter(planner, "DiscoveredCells");
        var moves = new double[5];
        frame();
        long beforeMoves = GC.GetTotalMemory(false);
        int originalGc = GC.CollectionCount(0);
        for (int i = 0; i < moves.Length; i++)
        {
            target.position = fixture.Point(i + 1, 0);
            watch.Restart(); frame(); moves[i] = watch.Elapsed.TotalMilliseconds;
            Need(work() == 0, "Walking across a new cell without an obstacle request does no search work.");
        }
        long moveHeapDelta = GC.GetTotalMemory(false) - beforeMoves;
        int moveCollections = GC.CollectionCount(0) - originalGc;
        Array.Sort(moves);

        target.position = fixture.Point(15, 2);
        Vector2 corridor = fixture.Point(11, 2);
        navigation.GetDirection(corridor);
        frame();
        FollowRoute(navigation, corridor, target.position, 8);

        // Demand a route from one far side, then move the target before admitting a second request.
        Vector2 origin = fixture.Point(-26 * scale, 12 * scale);
        Vector2 otherOrigin = fixture.Point(26 * scale, -12 * scale);
        navigation.GetDirection(origin);
        navigation.GetDirection(otherOrigin);
        var demandTimes = new List<double>();
        int totalPops = 0, maxWork = 0, frames = 0, idleFrames = 0;
        long beforeDemand = GC.GetTotalMemory(false);
        for (; frames < 30; frames++)
        {
            if (frames == 1) target.position = fixture.Point(22, 2);
            watch.Restart(); frame(); demandTimes.Add(watch.Elapsed.TotalMilliseconds);
            int used = work(); totalPops += pops(); maxWork = Math.Max(maxWork, used);
            bool bothRouted = (navigation.GetDirection(origin) != Vector2.zero) & (navigation.GetDirection(otherOrigin) != Vector2.zero);
            idleFrames = used == 0 && bothRouted ? idleFrames + 1 : 0;
            if (idleFrames == 2) break;
        }
        long demandHeapDelta = GC.GetTotalMemory(false) - beforeDemand;
        Need(frames < 30 && maxWork <= 512, "Far requests progress under the per-update work budget even when the player moves.");
        FollowRoute(navigation, origin, target.position, width);
        FollowRoute(navigation, otherOrigin, target.position, width);
        demandTimes.Sort();
        Debug.Log($"[ScaleFoundation] width={width} floorTiles=0 init_ms={initializeMs:F3} init_heap_delta_B={initializeHeapDelta} " +
            $"idle_median_ms={moves[2]:F4} idle_heap_delta_B={moveHeapDelta} idle_gc0={moveCollections} " +
            $"demand_updates={frames + 1} demand_median_ms={demandTimes[demandTimes.Count / 2]:F3} demand_max_ms={demandTimes[demandTimes.Count - 1]:F3} " +
            $"demand_heap_delta_B={demandHeapDelta} max_work={maxWork} pops={totalPops} cached={cache()} last_discovered={discovered()}.");

        if (scale > 1)
        {
            watch.Restart();
            Need(fixture.Map.TryValidateAllPatterns(42, out int combinations, out error) && combinations == 81, error);
            Debug.Log($"[ScaleFoundation] width={width} matrix=81 validation_ms={watch.Elapsed.TotalMilliseconds:F3}.");
        }
    }

    private static Func<int> Counter(object planner, string name)
    {
        var getter = planner.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic).GetMethod;
        return (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), planner, getter);
    }

    private static void FollowRoute(NavigationService navigation, Vector2 from, Vector2 target, int limit)
    {
        for (int i = 0; i < limit && Vector2.Distance(from, target) > .1f; i++)
        {
            Vector2 direction = navigation.GetDirection(from);
            Need(direction.sqrMagnitude > .9f, $"Path continues from {from} to {target} at route step {i}.");
            var collision = Physics2D.BoxCast(from, Vector2.one * .7f, 0, direction, 1, 1 << 8);
            Need(collision.collider == null && navigation.IsWalkable(from + direction), "Fine-grid route clears actual authored World wall with its agent footprint.");
            from += direction;
        }
        Need(Vector2.Distance(from, target) < .1f, "Path reaches the latest target.");
    }

    private static void ZOffsetNavigation()
    {
        foreach (float worldZ in new[] { 1f, -2f })
        {
            using var fixture = new Fixture(terrainWorldZ: worldZ);
            Need(fixture.Map.TryInitialize(42, out var error), error);
            var navigation = fixture.CreateNavigation();
            Need(navigation.TryBindExpeditionMap(fixture.Map), "Bind the map with an offset ground plane.");

            Vector2 start = fixture.Map.StartPosition;
            Vector3Int mapCell = fixture.Cell(start);
            var grid = (NavigationGrid)typeof(NavigationService).GetField("navigationGrid", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(navigation);
            Vector3Int navigationCell = grid.WorldToCell(start);
            bool reachable = fixture.Map.IsReachable(start);
            bool walkable = navigation.IsWalkable(start);
            Debug.Log($"[ExpeditionMapChecks] Ground Z={worldZ}, mapCell={mapCell}, navigationCell={navigationCell}, reachable={reachable}, navWalkable={walkable}.");
            Need(mapCell == Vector3Int.zero && navigationCell == mapCell && reachable && walkable,
                "Navigation and the validated map must use the same painted cell on an offset ground plane.");
            Need(!navigation.IsWalkable(fixture.Point(13, 0)), "The fixed wall still blocks on an offset ground plane.");
            Need(Vector2.Dot(navigation.GetDirection(fixture.Point(0, -1)), Vector2.up) > .99f,
                "Flow field targets the same offset plane as walkability.");
        }
    }

    private static void SeedContract()
    {
        var random = new ExpeditionRandom(0);
        Need(random.NextUInt64() == 0xe220a8397b1dcdafUL && random.NextUInt64() == 0x6e789e6aa1b965f4UL, "Freeze SplitMix64 vectors.");
        ulong reference = ExpeditionSeed.Derive(42, 1, "pattern", "1", "alt-a");
        Need(reference == 0x762571caa22adb68UL, "Freeze layout seed derivation little-endian hash vector.");
        Need(reference != ExpeditionSeed.Derive(42, 1, "slot", "1", "alt-a") &&
            reference != ExpeditionSeed.Derive(42, 1, "pattern", "2", "alt-a") &&
            reference != ExpeditionSeed.Derive(42, 2, "pattern", "1", "alt-a"), "Domain, region and version are independent seed inputs.");
        var sampler = new ExpeditionRandom(reference);
        var indexes = new HashSet<int>();
        for (int i = 0; i < 30; i++) indexes.Add(sampler.NextIndex(3));
        Need(indexes.SetEquals(new[] { 0, 1, 2 }), "Seeded sampling stays in range and reaches all options.");
        Debug.Log($"[ExpeditionMapChecks] Seed derivation example 42/1/pattern/1/alt-a = {reference:X16}.");
    }

    private static void SelectionAndNavigation()
    {
        using var fixture = new Fixture();
        int transformCount = fixture.Root.GetComponentsInChildren<Transform>(true).Length;
        var authorData = new SerializedObject(fixture.Map);
        Need(authorData.FindProperty("nests").arraySize == 4 && authorData.FindProperty("slots").arraySize == 16,
            "Nested authoring data is available as saved Inspector fields.");
        bool[] beforeValidation = fixture.Activation();
        Need(fixture.Map.TryValidateAllPatterns(42, out int combinations, out var error) && combinations == 81, error);
        Need(!fixture.Map.IsReady && fixture.Activation().SequenceEqual(beforeValidation), "Validation reads all 81 patterns without enabling anything.");
        Debug.Log($"[ExpeditionMapChecks] Validated {combinations} saved pattern combinations.");
        Random.InitState(987);
        var state = Random.state;
        float expectedRandom = Random.value;
        Random.state = state;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        Need(fixture.Map.TryInitialize(42, out error), error);
        timer.Stop();
        Need(Random.value == expectedRandom, "Map selection does not advance Unity Random.");
        Need(!fixture.Map.UsedFallback && fixture.Map.IsReady, "Ordinary patterns selected for every nest.");
        Need(fixture.Map.Boundary.Bounds.size == new Vector2(100, 60), "Width setting gives fixed 2:1.2 proportions.");
        Need(!fixture.Map.Boundary.Contains(fixture.Point(49, 29)), "Ellipse excludes rectangle corners.");
        Need(fixture.Root.GetComponentsInChildren<Transform>(true).Length == transformCount, "Selection activates authored transforms without creating any.");
        Need(fixture.Map.IsReachable(fixture.Map.StartPosition) && fixture.Map.IsReachable(fixture.Map.ReturnPosition) && fixture.Map.IsReachable(fixture.Map.ShopPosition), "Hub anchors are reachable.");

        foreach (ExpeditionNestId id in Enum.GetValues(typeof(ExpeditionNestId)))
        {
            Need(fixture.Map.TryGetNest(id, out var nest), "Resolve each fixed nest.");
            Need(fixture.Map.TryLocateNest(nest.Core, out var found) && found == id, "Position resolves to the stable nest ID.");
            Need(fixture.Map.IsReachable(nest.Entry) && fixture.Map.IsReachable(nest.Core) && fixture.Map.IsReachable(nest.SafeDrop), "Entrance, core and drop share reachable ground.");
            Need(nest.EntryAnchor.IsChildOf(nest.PatternRoot.transform) && nest.CoreAnchor.IsChildOf(nest.PatternRoot.transform) &&
                nest.DropAnchor.IsChildOf(nest.PatternRoot.transform), "Runtime receives the original saved anchors for the selected pattern.");
            Need(nest.ReinforcementPoints.Count == 2 && nest.ReinforcementPoints.All(fixture.Map.IsReachable), "Every reinforcement anchor has a path.");
            Need(fixture.Map.TryGetSafeDrop(id, nest.SafeDrop, out var located) && located == nest.SafeDrop &&
                fixture.Map.TryGetSafeDrop(id, fixture.Point(90, 90), out located) && located == nest.SafeDrop, "Safe drops preserve valid positions and fall back from blocked positions.");
            var authored = fixture.Nests.Single(r => r.id == id);
            Need(authored.patterns.Count(p => p.root.activeInHierarchy) == 1 && nest.PatternRoot.activeInHierarchy, "Exactly one saved pattern active.");
        }

        var placements = Enum.GetValues(typeof(ExpeditionSlotId)).Cast<ExpeditionSlotId>().Select(id =>
        {
            Need(fixture.Map.TryGetSlot(id, out var placement) && placement.Anchor.gameObject.activeInHierarchy && fixture.Map.IsReachable(placement.Position), "Each active reward is reachable.");
            Need(fixture.Slots.Single(s => s.id == id).candidates.Count(c => c.point.gameObject.activeInHierarchy) == 1, "Exactly one anchor per reward is active.");
            return placement;
        }).ToArray();
        Need(placements.Select(x => x.Anchor).Distinct().Count() == 16, "No reward point is reused.");
        for (int i = 0; i < placements.Length; i++)
            for (int j = i + 1; j < placements.Length; j++)
                Need(Vector2.Distance(placements[i].Position, placements[j].Position) >= 3, "All reward slots respect spacing.");

        var volcano = fixture.Nests.Single(n => n.id == ExpeditionNestId.Volcano);
        var active = volcano.patterns.Single(p => p.root.activeSelf);
        var inactive = volcano.patterns.Single(p => !p.fallback && !p.root.activeSelf);
        Vector3Int blocked = FirstTile(active.obstacles);
        Vector3Int available = FirstTile(inactive.obstacles);
        Vector2 blockedPoint = fixture.Ground.GetCellCenterWorld(blocked);
        Vector2 availablePoint = fixture.Ground.GetCellCenterWorld(available);
        Need(!fixture.Map.IsTerrainWalkable(blocked) && fixture.Map.IsTerrainWalkable(available), "Only the selected variant contributes obstacle cells.");
        var fixedCell = fixture.Cell(fixture.Point(13, 0));
        Need(!fixture.Map.IsTerrainWalkable(fixedCell), "Fixed obstacle layer is respected.");
        Need(active.obstacles.GetComponent<TilemapCollider2D>().isActiveAndEnabled && !inactive.obstacles.GetComponent<TilemapCollider2D>().isActiveAndEnabled,
            "Selected wall collider is enabled through its saved hierarchy.");
        active.obstacles.GetComponent<TilemapCollider2D>().ProcessTilemapChanges();
        Physics2D.SyncTransforms();
        Need(Physics2D.OverlapPoint(blockedPoint, 1 << 8) != null && Physics2D.OverlapPoint(availablePoint, 1 << 8) == null,
            "Physics sees the selected wall and leaves the inactive variant passable.");
        var navigation = fixture.CreateNavigation();
        Need(navigation.IsWalkable(blockedPoint) && !navigation.IsWalkable(fixture.Ground.GetCellCenterWorld(fixedCell)), "Legacy navigation sees only its original fixed wall layer.");
        Need(navigation.TryBindExpeditionMap(fixture.Map), "Navigation binds the proven map using the same ground.");
        Need(!navigation.IsWalkable(blockedPoint) && navigation.IsWalkable(availablePoint) && !navigation.IsWalkable(fixture.Point(49, 29)), "Bound navigation uses variant and ellipse walkability.");
        navigation.RefreshGrid();
        Need(!navigation.IsWalkable(blockedPoint), "Grid refresh retains map binding.");
        Need(fixture.Map.TryInitialize(42, out _) && !fixture.Map.TryInitialize(43, out _), "Same-seed call is idempotent; replacement needs a fresh scene.");

        string signature = fixture.Signature();
        using var reordered = new Fixture(reverse: true, offset: 130);
        Random.InitState(-2222);
        Need(reordered.Map.TryInitialize(42, out error) && reordered.Signature() == signature, "Same seed and version reproduce IDs after hierarchy, array and Random changes.");
        using var anotherSeed = new Fixture(offset: 260);
        Need(anotherSeed.Map.TryInitialize(43, out error) && anotherSeed.Signature() != signature, "Another seed can vary authored choices.");
        Debug.Log($"[ExpeditionMapChecks] Full valid layout selected in {timer.Elapsed.TotalMilliseconds:F1} ms. Seed 42 signature {signature}.");
    }

    private static void IndependentFallback()
    {
        using var ordinary = new Fixture();
        using var fallback = new Fixture(offset: 130);
        foreach (var pattern in fallback.Nests[0].patterns.Where(p => !p.fallback))
            pattern.obstacles.SetTile(fallback.Cell(pattern.core.position), fallback.Wall);
        Need(!fallback.Map.TryValidateAllPatterns(-7, out int invalidCombination, out var validationError) && invalidCombination == 1 &&
            validationError.Contains("Volcano") && validationError.Contains("core combat"), "Authoring validation names the blocked combination even though runtime can use a fallback.");
        Need(ordinary.Map.TryInitialize(-7, out var error) && fallback.Map.TryInitialize(-7, out error), error);
        Need(fallback.Map.UsedFallback && fallback.Map.TryGetNest(ExpeditionNestId.Volcano, out var volcano) && volcano.PatternId == "safe", "Invalid core arena falls back to a saved variant.");
        foreach (var id in new[] { ExpeditionNestId.Maze, ExpeditionNestId.Flood, ExpeditionNestId.Colony })
        {
            ordinary.Map.TryGetNest(id, out var expected);
            fallback.Map.TryGetNest(id, out var actual);
            Need(expected.PatternId == actual.PatternId, "An invalid variant in a different nest does not perturb the preferred pattern.");
        }
        fallback.Map.TryGetSlot(ExpeditionSlotId.VolcanoDetour, out var slot);
        Need(slot.Anchor.IsChildOf(fallback.Nests[0].patterns.Single(p => p.fallback).root.transform), "Fallback uses its own viable authored detour.");
    }

    private static void CandidateConflicts()
    {
        using var fixture = new Fixture();
        var near = fixture.Slots[0].candidates[0];
        var alternate = fixture.Slots[0].candidates[1];
        alternate.point.position = fixture.Point(-12, 11);
        fixture.Slots[1].candidates[0].point.position = near.point.position;
        fixture.Slots[1].candidates = new[] { fixture.Slots[1].candidates[0] };
        Need(fixture.Map.TryInitialize(16, out var error), error);
        Need(fixture.Map.TryGetSlot(ExpeditionSlotId.NorthwestA, out var first) && first.CandidateId == alternate.id,
            "Candidate selector avoids a position reserved by a constrained slot.");

        using var disconnected = new Fixture(offset: 130);
        var chosen = disconnected.Slots[0].candidates[0].point.position;
        var center = disconnected.Cell(chosen);
        foreach (var step in new[] {Vector3Int.left, Vector3Int.right, Vector3Int.up, Vector3Int.down})
            disconnected.FixedWalls.SetTile(center + step, disconnected.Wall);
        Need(disconnected.Map.TryInitialize(16, out error), error);
        Need(disconnected.Map.TryGetSlot(ExpeditionSlotId.NorthwestA, out var slot) && slot.CandidateId != disconnected.Slots[0].candidates[0].id,
            "Reachability rejects a walkable tile isolated by a wall ring.");
        Need(!disconnected.Map.IsReachable(chosen) && disconnected.Map.IsTerrainWalkable(center), "Disconnected ground and blocked terrain are distinct queries.");
    }

    private static void InvalidAuthors()
    {
        using var duplicate = new Fixture();
        duplicate.Slots[0].candidates[1].id = duplicate.Slots[0].candidates[0].id;
        Need(!duplicate.Map.TryInitialize(0, out var error) && error.Contains("duplicate") && !duplicate.Map.IsReady, "Duplicate candidate IDs fail validation.");
        duplicate.Slots[0].candidates[1].id = "fixed";
        Set(duplicate.Nests[1].data, "id", duplicate.Nests[0].id);
        Need(!duplicate.Map.TryInitialize(0, out error) && error.Contains("distinct"), "Duplicate nest IDs fail validation.");

        using var shortage = new Fixture(offset: 130, initiallyActive: true);
        foreach (var candidate in shortage.Slots[0].candidates) candidate.point.position = shortage.Point(49, 29);
        bool[] authoredActivation = shortage.Activation();
        Need(!shortage.Map.TryInitialize(0, out error) && error.Contains("NorthwestA") && !shortage.Map.IsReady, "A required unreachable slot rejects even the fallback.");
        Need(shortage.Activation().SequenceEqual(authoredActivation), "A rejected layout never changes authored activation.");
        Need(!shortage.Map.TryGetSafeDrop(ExpeditionNestId.Volcano, Vector2.zero, out _), "Invalid run exposes no invented reward destination.");

        using var trapped = new Fixture(offset: 260);
        foreach (var pattern in trapped.Nests[0].patterns)
            pattern.obstacles.SetTile(trapped.Cell(pattern.drop.position), trapped.Wall);
        Need(!trapped.Map.TryInitialize(0, out error) && error.Contains("drop anchor"), "An invalid safe-drop anchor invalidates every pattern, including fallback.");

        using var missingCollision = new Fixture(offset: 390);
        missingCollision.FixedWalls.GetComponent<TilemapCollider2D>().enabled = false;
        Need(!missingCollision.Map.TryInitialize(0, out error) && error.Contains("TilemapCollider2D"), "A collisionless authored wall cannot disagree with navigation.");
    }

    private static void Need(bool condition, string message)
    {
        assertions++;
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Set(object value, string field, object data)
        => value.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(value, data);

    private static Vector3Int FirstTile(Tilemap map)
    {
        foreach (var cell in map.cellBounds.allPositionsWithin)
            if (map.HasTile(cell)) return cell;
        throw new InvalidOperationException("The fixture obstacle layer is empty.");
    }

    private static T Record<T>(params (string Field, object Value)[] fields) where T : new()
    {
        var value = new T();
        foreach (var field in fields) Set(value, field.Field, field.Value);
        return value;
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly GameObject Root;
        internal readonly ExpeditionMap Map;
        internal readonly Tilemap Ground, FixedWalls;
        internal readonly Tile Wall;
        internal readonly NestFixture[] Nests;
        internal readonly SlotFixture[] Slots;
        private readonly Tile floor;
        private readonly Vector2 offset;
        private readonly float terrainWorldZ;
        private readonly float tilemapOrigin;

        internal Fixture(bool reverse = false, int offset = 0, bool initiallyActive = false, float terrainWorldZ = 0, int ellipseScale = 0)
        {
            float anchorOffset = ellipseScale == 0 ? .5f : 0;
            this.offset = new Vector2(offset + anchorOffset, anchorOffset);
            this.terrainWorldZ = terrainWorldZ;
            tilemapOrigin = anchorOffset - .5f;
            Root = new GameObject("Expedition test layout", typeof(Grid), typeof(ExpeditionMap));
            if (terrainWorldZ != 0) Root.GetComponent<Grid>().cellSize = Vector3.one;
            Map = Root.GetComponent<ExpeditionMap>();
            floor = ScriptableObject.CreateInstance<Tile>();
            Wall = ScriptableObject.CreateInstance<Tile>(); Wall.colliderType = Tile.ColliderType.Grid;
            Ground = MapLayer("Ground", Root.transform, false);
            FixedWalls = MapLayer("Fixed walls", Root.transform, true);
            int scale = Math.Max(ellipseScale, 1);
            if (ellipseScale == 0)
            {
                var ellipse = new ExpeditionBoundary(Point(0, 0), 100);
                var cells = new List<Vector3Int>();
                for (int x = -50; x <= 50; x++)
                    for (int y = -30; y <= 30; y++)
                        if (ellipse.Contains(Point(x, y))) cells.Add(Cell(Point(x, y)));
                cells.Add(Cell(Point(49, 29))); // Prove that navigation clips painted ground to the ellipse.
                Ground.SetTiles(cells.ToArray(), Enumerable.Repeat<TileBase>(floor, cells.Count).ToArray());
                Ground.CompressBounds();
                FixedWalls.SetTile(Cell(Point(13, 0)), Wall);
            }
            else
            {
                Set(Map, "groundMode", ExpeditionGroundMode.Ellipse);
                Set(Map, "fieldWidth", (float)(100 * scale));
                Set(Map, "pathClearance", .51f);
                for (int y = -5; y <= 5; y++)
                    if (y != 2) FixedWalls.SetTile(Cell(Point(13, y)), Wall);
                int distantWallX = scale == 1 ? -10 : -23 * scale;
                for (int y = -5; y <= 5; y++) FixedWalls.SetTile(Cell(Point(distantWallX, 12 * scale + y)), Wall);
                // The fixed layer spans more than the old 150k-cell rectangular scan limit.
                FixedWalls.SetTile(Cell(Point(43 * scale, -14 * scale)), Wall);
                FixedWalls.CompressBounds();
            }

            var start = Node("Start", Root.transform, Point(0, 0));
            var back = Node("Return", Root.transform, Point(0, 2));
            var shop = Node("Shop", Root.transform, Point(2, 0));
            Set(Map, "ground", Ground); Set(Map, "fixedObstacles", FixedWalls); Set(Map, "start", start);
            Set(Map, "returnPoint", back); Set(Map, "shop", shop);

            var centers = new[] { (-25, 12), (25, 12), (-25, -12), (25, -12) }.Select(p => (p.Item1 * scale, p.Item2 * scale)).ToArray();
            Nests = new NestFixture[4];
            for (int n = 0; n < Nests.Length; n++)
            {
                var center = Point(centers[n].Item1, centers[n].Item2);
                var id = (ExpeditionNestId)(n + 1);
                var pivot = Node(id.ToString(), Root.transform, center);
                var variants = new PatternFixture[3];
                for (int j = 0; j < variants.Length; j++)
                {
                    string name = j == 2 ? "safe" : j == 0 ? "alt-a" : "alt-b";
                    var body = Node(name, pivot, center);
                    var walls = MapLayer("Variant walls", body, true);
                    if (j != 2) walls.SetTile(Cell(center + new Vector2(j == 0 ? -5 : 5, 2)), Wall);
                    walls.CompressBounds();
                    var entry = Node("Entry", body, center + new Vector2(centers[n].Item1 < 0 ? 7 : -7, 0));
                    var core = Node("Core", body, center);
                    var drop = Node("Drop", body, center + new Vector2(0, -3));
                    var reinforcements = new[] { Node("Spawn A", body, center + new Vector2(-4, -3)), Node("Spawn B", body, center + new Vector2(4, -3)) };
                    body.gameObject.SetActive(initiallyActive);
                    variants[j] = new PatternFixture { root = body.gameObject, core = core, drop = drop, obstacles = walls, fallback = j == 2,
                        data = Record<ExpeditionPatternAuthoring>(("id", name), ("fallback", j == 2), ("root", body.gameObject), ("entry", entry), ("core", core),
                            ("drop", drop), ("obstacles", walls), ("reinforcementPoints", reinforcements)) };
                }
                var ordered = reverse ? variants.Reverse().ToArray() : variants;
                Nests[n] = new NestFixture { id = id, patterns = variants, data = Record<ExpeditionNestAuthoring>(("id", id), ("center", pivot),
                    ("size", new Vector2(20, 14)), ("patterns", ordered.Select(p => p.data).ToArray())) };
                if (reverse) pivot.SetAsFirstSibling();
            }
            Set(Map, "nests", (reverse ? Nests.Reverse() : Nests).Select(n => n.data).ToArray());

            var outdoor = new[] { (-12, 7), (-8, 4), (12, 7), (8, 4), (-12, -7), (-8, -4), (12, -7), (8, -4), (0, 23), (39, 0), (0, -23), (-39, 0) };
            Slots = new SlotFixture[16];
            for (int i = 0; i < Slots.Length; i++)
            {
                var id = (ExpeditionSlotId)(i + 1);
                var options = new List<PointFixture>();
                if (i < outdoor.Length)
                {
                    var (x, y) = outdoor[i];
                    options.Add(Candidate("a", Root.transform, Point(x * scale, y * scale), initiallyActive));
                    options.Add(Candidate("b", Root.transform, Point(x * scale, y * scale + (y < 0 ? -2 : 2)), initiallyActive));
                }
                else
                {
                    int nest = i - outdoor.Length;
                    foreach (var pattern in Nests[nest].patterns)
                        options.Add(Candidate(pattern.root.name, pattern.root.transform, Point(centers[nest].Item1, centers[nest].Item2 + 5), initiallyActive));
                }
                Slots[i] = new SlotFixture(id, options.ToArray(), reverse);
            }
            Set(Map, "slots", (reverse ? Slots.Reverse() : Slots).Select(s => s.Data).ToArray());
        }

        internal NavigationService CreateNavigation(bool bindBeforeAwake = false)
        {
            var point = Node("Navigation", Root.transform, Point(0, 0));
            point.gameObject.SetActive(false);
            var navigation = point.gameObject.AddComponent<NavigationService>();
            Set(navigation, "groundTilemap", Ground); Set(navigation, "obstacleTilemap", FixedWalls); Set(navigation, "target", point);
            if (bindBeforeAwake) Need(navigation.TryBindExpeditionMap(Map), "Bind ellipse navigation before consumer Awake.");
            point.gameObject.SetActive(true);
            return navigation;
        }

        internal bool[] Activation() => Nests.SelectMany(n => n.patterns.Select(p => p.root.activeSelf))
            .Concat(Slots.SelectMany(s => s.candidates.Select(p => p.point.gameObject.activeSelf))).ToArray();

        internal string Signature() => string.Join("/", Nests.Select(n => { Map.TryGetNest(n.id, out var actual); return actual.PatternId; })
            .Concat(Slots.Select(s => { Map.TryGetSlot(s.id, out var actual); return actual.CandidateId; })));

        internal Vector2 Point(int x, int y) => offset + new Vector2(x, y);
        internal Vector3Int Cell(Vector2 point) => Ground.WorldToCell(new Vector3(point.x, point.y, terrainWorldZ));

        private static PointFixture Candidate(string id, Transform parent, Vector2 point, bool active)
        {
            var anchor = Node(id, parent, point);
            anchor.gameObject.SetActive(active);
            return new PointFixture(id, anchor);
        }

        private static Transform Node(string name, Transform parent, Vector2 point)
        {
            var node = new GameObject(name).transform;
            node.SetParent(parent, false);
            node.position = point;
            return node;
        }

        private Tilemap MapLayer(string name, Transform parent, bool collider)
        {
            var obj = new GameObject(name, typeof(Tilemap));
            obj.transform.SetParent(parent, false);
            obj.transform.position = new Vector3(tilemapOrigin, tilemapOrigin, terrainWorldZ);
            if (collider)
            {
                obj.layer = 8;
                obj.AddComponent<TilemapCollider2D>();
            }
            return obj.GetComponent<Tilemap>();
        }

        public void Dispose() { Object.DestroyImmediate(Root); Object.DestroyImmediate(Wall); Object.DestroyImmediate(floor); }
    }

    private sealed class NestFixture { internal ExpeditionNestId id; internal PatternFixture[] patterns; internal ExpeditionNestAuthoring data; }
    private sealed class PatternFixture { internal GameObject root; internal Transform core, drop; internal Tilemap obstacles; internal bool fallback; internal ExpeditionPatternAuthoring data; }

    private sealed class SlotFixture
    {
        internal readonly ExpeditionSlotId id;
        internal readonly ExpeditionSlotAuthoring Data;
        private PointFixture[] points;
        private readonly bool reverse;
        internal PointFixture[] candidates
        {
            get => points;
            set
            {
                points = value;
                Set(Data, "candidates", (reverse ? points.Reverse() : points).Select(p => p.Data).ToArray());
            }
        }
        internal SlotFixture(ExpeditionSlotId id, PointFixture[] values, bool reverse)
        {
            this.id = id;
            this.reverse = reverse;
            Data = Record<ExpeditionSlotAuthoring>(("id", id));
            candidates = values;
        }
    }

    private sealed class PointFixture
    {
        internal readonly Transform point;
        internal readonly ExpeditionCandidateAuthoring Data;
        private string stableId;
        internal string id { get => stableId; set { stableId = value; Set(Data, "id", value); } }
        internal PointFixture(string id, Transform point)
        {
            this.point = point;
            Data = Record<ExpeditionCandidateAuthoring>(("point", point));
            this.id = id;
        }
    }
}
