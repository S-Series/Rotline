using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Tilemaps;

internal static class VolcanoTerrainBaker
{
    internal const string PrefabPath = "Assets/Expedition/Nests/Volcano.prefab";
    internal const string PalettePath = "Assets/Expedition/Tiles/VolcanoWall.asset";
    private const float Tau = 2 * Mathf.PI;
    private static readonly Vector2Int[] Steps = { Vector2Int.left, Vector2Int.right, Vector2Int.up, Vector2Int.down };
    private static readonly string[] Shades =
    {
        "Pit Lit Rim", "Pit Shadow Rim", "Pit Depth 1", "Pit Depth 2", "Pit Depth 3",
        "Pit Depth 4", "Pit Depth 5", "Pit Depth 6", "Basalt Edge", "Basalt Dark", "Basalt", "Basalt Ash",
    };

    internal sealed class Terrain
    {
        internal readonly HashSet<Vector2Int> Floor = new();
        internal readonly HashSet<Vector2Int> Pits = new();
        internal readonly HashSet<Vector2Int> Corridors = new();
        internal readonly List<Vector2[]> Gates = new();
        internal Vector2 Entry;
        internal Vector2 Drop;
        internal Vector2[] Reinforcements;
        internal Vector2[] Detours;
        internal Vector2[] Meteors;
    }

    internal static Terrain Generate(int seed)
    {
        var random = new ExpeditionRandom(ExpeditionSeed.Derive(seed, 1, "terrain", "volcano", "bake"));
        var terrain = new Terrain();
        var offset = new Vector2(Range(ref random,-140,140), Range(ref random,-140,140));
        float phase = Range(ref random,0,Tau);
        foreach (var cell in Cells())
        {
            Vector2 p = Center(cell);
            var norm = new Vector2(p.x / 49, p.y / 39);
            float angle = Mathf.Atan2(norm.y, norm.x);
            float radius = .87f + .085f*Mathf.Sin(3*angle+phase) + .052f*Mathf.Sin(5*angle-2*phase)
                + .17f*(Noise(p,offset)-.5f);
            if (norm.magnitude < Mathf.Min(.995f, radius)) terrain.Floor.Add(cell);
        }

        float east = Range(ref random,-.70f,.14f);
        var primary = DigRoute(terrain, Vector2.zero, Outside(east), ref random);
        int branchCount = 1 + random.NextIndex(3);
        float branchAngle = east + Range(ref random,.95f,2.7f);
        for (int i = 0; i < branchCount; i++)
        {
            float angle = branchAngle + i*(Tau/(branchCount+1)) + Range(ref random,-.32f,.32f);
            bool reachesOutside = i == 0 || Range(ref random,0,1) > .37f;
            Vector2 end = reachesOutside ? Outside(angle) : Direction(angle) * Range(ref random,24,31);
            Vector2 start = i == 0 ? Vector2.zero : primary[12 + random.NextIndex(8)];
            DigRoute(terrain,start,end,ref random);
            if (!reachesOutside) Stamp(terrain.Corridors,end,Range(ref random,5,8));
        }

        foreach (var cell in Cells())
        {
            Vector2 p = Center(cell);
            float angle = Mathf.Atan2(p.y,p.x);
            float arena = 9.6f + 1.7f*Mathf.Sin(3*angle+phase) + 1.05f*Mathf.Sin(5*angle-phase);
            if (p.magnitude < arena) terrain.Corridors.Add(cell);
        }

        var hollows = new HashSet<Vector2Int>();
        DigHollows(hollows,ref random,offset);
        foreach (var cell in hollows)
        {
            if (!terrain.Floor.Contains(cell) || terrain.Corridors.Contains(cell)) continue;
            if (Steps.All(step => terrain.Floor.Contains(cell + step*2)))
                terrain.Pits.Add(cell);
        }
        CullSmallPits(terrain.Pits);
        var reachable = Connected(Vector2Int.zero, cell => Within(cell) && !terrain.Pits.Contains(cell));
        foreach (var cell in terrain.Floor)
            if (!reachable.Contains(cell)) terrain.Pits.Add(cell);

        terrain.Entry = primary.Reverse().Select(Cell).Distinct()
            .Where(cell => terrain.Floor.Contains(cell) && Steps.All(step => terrain.Floor.Contains(cell+step*3)))
            .Select(Center).First(point => Clear(terrain.Pits,point,2.1f));
        var taken = new List<Vector2> { Vector2.zero, terrain.Entry };
        terrain.Drop = Anchor(terrain, reachable, Direction(east+Range(ref random,-.6f,.6f))*5.5f,
            2.4f, 4, 7.5f, taken, 3.5f);
        taken.Add(terrain.Drop);

        float rotation = Range(ref random,0,Tau);
        terrain.Reinforcements = new Vector2[4];
        for (int i = 0; i < terrain.Reinforcements.Length; i++)
            terrain.Reinforcements[i] = AddAnchor(terrain,reachable,
                Direction(rotation+i*Tau/4)*Range(ref random,15,23),2.25f,11,39,taken,5);

        terrain.Detours = new Vector2[2];
        for (int i = 0; i < 2; i++)
            terrain.Detours[i] = AddAnchor(terrain,reachable,
                Direction(rotation+.75f+i*Mathf.PI)*Range(ref random,29,38),1.6f,16,44,taken,6);

        terrain.Meteors = new Vector2[3];
        for (int i = 0; i < 3; i++)
            terrain.Meteors[i] = AddAnchor(terrain,reachable,
                Direction(east+1.8f+i*1.5f)*Range(ref random,15,26),2.2f,8,40,taken,4.5f);
        return terrain;
    }

    internal const string RuntimeTemplateMessage =
        "This pattern generates terrain from the run seed. Edit its saved anchors and settings directly in the Inspector.";

    internal static bool IsRuntimeTemplate(ExpeditionPatternSockets pattern) =>
        pattern != null && pattern.TryGetComponent<VolcanoRuntimeTerrain>(out _);

    internal static void Apply(ExpeditionPatternSockets sockets, Terrain terrain)
    {
        if (IsRuntimeTemplate(sockets))
            throw new InvalidOperationException(RuntimeTemplateMessage);
        var root = sockets.transform;
        var floor = root.Find("Terrain Floor")?.GetComponent<Tilemap>();
        var obstacles = root.Find("Obstacle Tiles")?.GetComponent<Tilemap>();
        if (floor == null || obstacles == null || floor.GetComponent<Collider2D>() != null
            || obstacles.GetComponent<CompositeCollider2D>() == null)
            throw new InvalidOperationException("Volcano needs a visual floor and the existing solid pit Tilemap.");
        var entry = root.Find("Entry");
        var core = root.Find("Core");
        var drop = root.Find("Drop");
        var spawns = Enumerable.Range(1,4).Select(i=>root.Find("Reinforcements/Spawn " + i)).ToArray();
        var detours = new[] { root.Find("Detour Candidates/inner"), root.Find("Detour Candidates/outer") };
        if (entry == null || core == null || drop == null || spawns.Any(point=>point == null) ||
            detours.Any(point=>point == null) || sockets.MeteorPoints.Count != 3 || sockets.MeteorPoints.Any(point=>point == null))
            throw new InvalidOperationException("Restore the selected pattern's saved entry, core, drop and socket references before rebaking.");
        var palette = AssetDatabase.LoadAllAssetsAtPath(PalettePath).OfType<Tile>().ToDictionary(tile=>tile.name);
        var depth = Depths(terrain.Pits);
        Paint(obstacles,terrain.Pits,cell =>
        {
            int value = depth[cell];
            int shade = value == 0 ? (!terrain.Pits.Contains(cell+Vector2Int.up) ? 0 : 1) : Mathf.Min(value+1,7);
            return palette[Shades[shade]];
        });
        Paint(floor,terrain.Floor,cell =>
        {
            if (Steps.Any(step => !terrain.Floor.Contains(cell+step))) return palette[Shades[8]];
            float grain = Noise(Center(cell),new Vector2(35f,9f));
            int shade = terrain.Corridors.Contains(cell) && grain > .43f ? 11 : grain < .37f ? 9 : 10;
            return palette[Shades[shade]];
        });

        Move(entry,terrain.Entry);
        Move(core,Vector2.zero);
        Move(drop,terrain.Drop);
        for (int i = 0; i < terrain.Reinforcements.Length; i++) Move(spawns[i],terrain.Reinforcements[i]);
        for (int i = 0; i < detours.Length; i++) Move(detours[i],terrain.Detours[i]);
        for (int i = 0; i < terrain.Meteors.Length; i++) Move(sockets.MeteorPoints[i],terrain.Meteors[i]);
    }

    private static Vector2[] DigRoute(Terrain terrain,Vector2 start,Vector2 end,ref ExpeditionRandom random)
    {
        var side = Vector2.Perpendicular((end-start).normalized);
        var first = Vector2.Lerp(start,end,.32f) + side*Range(ref random,-18,18);
        var second = Vector2.Lerp(start,end,.74f) + side*Range(ref random,-13,13);
        float wide = Range(ref random,4.4f,6.6f);
        float phase = Range(ref random,0,Tau);
        var points = new Vector2[65];
        for (int i = 0; i < points.Length; i++)
        {
            float t = (float)i/(points.Length-1);
            points[i] = Curve(start,first,second,end,t);
            float radius = Mathf.Max(3.15f, wide + 1.5f*Mathf.Sin(3*Mathf.PI*t+phase)
                + .75f*Mathf.Sin(7*Mathf.PI*t+phase));
            Stamp(terrain.Corridors,points[i],radius);
        }
        terrain.Gates.Add(points);
        return points;
    }

    private static void DigHollows(HashSet<Vector2Int> hollows,ref ExpeditionRandom random,Vector2 offset)
    {
        int count = 6 + random.NextIndex(3);
        float start = Range(ref random,0,Tau);
        var centers = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            float angle = start + i*Tau/count + Range(ref random,-.22f,.22f);
            centers[i] = Vector2.Scale(Direction(angle),new Vector2(28,21))*Range(ref random,.83f,1.15f);
            Vector2 axis = Direction(angle+Range(ref random,1.02f,2.12f));
            float major = Range(ref random,12,19);
            float minor = Range(ref random,7,13);
            foreach (var cell in Cells())
            {
                Vector2 p = Center(cell)-centers[i];
                var delta = new Vector2(Vector2.Dot(p,axis)/major,Vector2.Dot(p,Vector2.Perpendicular(axis))/minor);
                if (delta.sqrMagnitude < .67f + .72f*Noise(Center(cell),offset)) hollows.Add(cell);
            }
        }
        for (int i = 0; i < count; i++)
        {
            if (random.NextIndex(5) == 0) continue;
            Vector2 from = centers[i], to = centers[(i+1)%count];
            var arc = (from+to)*.5f + Vector2.Perpendicular((to-from).normalized)*Range(ref random,-9,9);
            float width = Range(ref random,3.2f,6.4f);
            for (int sample = 0; sample <= 24; sample++)
            {
                float t = sample/24f;
                Vector2 point = Vector2.Lerp(Vector2.Lerp(from,arc,t),Vector2.Lerp(arc,to,t),t);
                Stamp(hollows,point,width*(.85f+.15f*Mathf.Sin(t*Mathf.PI)));
            }
        }
    }

    private static void CullSmallPits(HashSet<Vector2Int> pits)
    {
        var remaining = new HashSet<Vector2Int>(pits);
        while (remaining.Count > 0)
        {
            var component = Connected(remaining.First(),remaining.Contains);
            if (component.Count < 24) pits.ExceptWith(component);
            remaining.ExceptWith(component);
        }
    }

    private static Dictionary<Vector2Int,int> Depths(HashSet<Vector2Int> mask)
    {
        var depth = new Dictionary<Vector2Int,int>();
        var queue = new Queue<Vector2Int>();
        foreach (var cell in mask)
            if (Steps.Any(step => !mask.Contains(cell+step)))
            {
                depth.Add(cell,0);
                queue.Enqueue(cell);
            }
        while (queue.Count != 0)
        {
            var cell = queue.Dequeue();
            foreach (var step in Steps)
                if (mask.Contains(cell+step) && depth.TryAdd(cell+step,depth[cell]+1)) queue.Enqueue(cell+step);
        }
        return depth;
    }

    private static HashSet<Vector2Int> Connected(Vector2Int origin,Func<Vector2Int,bool> accepts)
    {
        var visited = new HashSet<Vector2Int> { origin };
        var queue = new Queue<Vector2Int>();
        queue.Enqueue(origin);
        while (queue.Count > 0)
        {
            var cell = queue.Dequeue();
            foreach (var step in Steps)
                if (accepts(cell+step) && visited.Add(cell+step)) queue.Enqueue(cell+step);
        }
        return visited;
    }

    private static Vector2 AddAnchor(Terrain terrain,HashSet<Vector2Int> reachable,Vector2 wish,float clearance,
        float min,float max,List<Vector2> taken,float separation)
    {
        Vector2 position = Anchor(terrain,reachable,wish,clearance,min,max,taken,separation);
        taken.Add(position);
        return position;
    }

    private static Vector2 Anchor(Terrain terrain,HashSet<Vector2Int> reachable,Vector2 wish,float clearance,
        float min,float max,List<Vector2> taken,float separation)
    {
        return Cells().Where(cell => terrain.Floor.Contains(cell) && reachable.Contains(cell))
            .Select(Center).Where(p => p.sqrMagnitude >= min*min && p.sqrMagnitude < max*max)
            .OrderBy(p => (p-wish).sqrMagnitude)
            .First(p => Clear(terrain.Pits,p,clearance) && taken.All(other => (other-p).sqrMagnitude > separation*separation));
    }

    private static bool Clear(HashSet<Vector2Int> solid,Vector2 point,float radius)
    {
        for (int y = Mathf.FloorToInt(point.y-radius); y <= Mathf.FloorToInt(point.y+radius); y++)
            for (int x = Mathf.FloorToInt(point.x-radius); x <= Mathf.FloorToInt(point.x+radius); x++)
                if (solid.Contains(new Vector2Int(x,y))) return false;
        return true;
    }

    private static void Stamp(HashSet<Vector2Int> target,Vector2 point,float radius)
    {
        for (int y = Mathf.FloorToInt(point.y-radius); y <= Mathf.FloorToInt(point.y+radius); y++)
            for (int x = Mathf.FloorToInt(point.x-radius); x <= Mathf.FloorToInt(point.x+radius); x++)
            {
                var cell = new Vector2Int(x,y);
                if (Within(cell) && (Center(cell)-point).sqrMagnitude < radius*radius) target.Add(cell);
            }
    }

    private static IEnumerable<Vector2Int> Cells()
    {
        for (int y = -40; y < 40; y++)
            for (int x = -50; x < 50; x++) yield return new Vector2Int(x,y);
    }

    private static bool Within(Vector2Int cell) => cell.x >= -50 && cell.x < 50 && cell.y >= -40 && cell.y < 40;
    private static Vector2 Center(Vector2Int cell) => (Vector2)cell + Vector2.one*.5f;
    private static Vector2Int Cell(Vector2 point) => Vector2Int.FloorToInt(point);
    private static Vector2 Direction(float radians) => new(Mathf.Cos(radians),Mathf.Sin(radians));
    private static float Range(ref ExpeditionRandom random,float min,float max) =>
        Mathf.Lerp(min,max,(float)(random.NextUInt64() >> 40)/16777216);
    private static Vector2 Outside(float angle) => Direction(angle) *
        Mathf.Min(54/Mathf.Max(.001f,Mathf.Abs(Mathf.Cos(angle))),44/Mathf.Max(.001f,Mathf.Abs(Mathf.Sin(angle))));
    private static float Noise(Vector2 p,Vector2 offset) => .68f*Mathf.PerlinNoise((p.x+offset.x)*.105f,(p.y+offset.y)*.105f)
        + .32f*Mathf.PerlinNoise((p.x-offset.y)*.224f,(p.y+offset.x)*.224f);

    private static Vector2 Curve(Vector2 start,Vector2 first,Vector2 second,Vector2 end,float t)
    {
        var from = Vector2.Lerp(Vector2.Lerp(start,first,t),Vector2.Lerp(first,second,t),t);
        var to = Vector2.Lerp(Vector2.Lerp(first,second,t),Vector2.Lerp(second,end,t),t);
        return Vector2.Lerp(from,to,t);
    }

    private static void Paint(Tilemap map,HashSet<Vector2Int> mask,Func<Vector2Int,Tile> getTile)
    {
        var cells = mask.OrderBy(cell=>cell.y).ThenBy(cell=>cell.x).ToArray();
        map.ClearAllTiles();
        map.SetTiles(cells.Select(cell=>new Vector3Int(cell.x,cell.y,0)).ToArray(),
            cells.Select(cell=>(TileBase)getTile(cell)).ToArray());
        map.CompressBounds();
    }

    private static void Move(Transform point,Vector2 position) =>
        point.localPosition = new Vector3(position.x,position.y,point.localPosition.z);
}

internal sealed class VolcanoTerrainWindow : EditorWindow
{
    [SerializeField] private int seed = 101;
    private string message;

    [MenuItem("Rotline/Expedition/Bake Volcano Terrain")]
    private static void Open() => GetWindow<VolcanoTerrainWindow>("Volcano Terrain");

    private void OnGUI()
    {
        var stage = PrefabStageUtility.GetCurrentPrefabStage();
        var pattern = Selection.activeGameObject != null ? Selection.activeGameObject.GetComponent<ExpeditionPatternSockets>() : null;
        if (VolcanoTerrainBaker.IsRuntimeTemplate(pattern))
        {
            EditorGUILayout.HelpBox(VolcanoTerrainBaker.RuntimeTemplateMessage,MessageType.Info);
            return;
        }

        bool canBake = CanRebake(stage,pattern);
        EditorGUILayout.LabelField("Open Volcano.prefab and select one saved pattern.", EditorStyles.wordWrappedLabel);
        seed = EditorGUILayout.IntField("Terrain seed",seed);
        using (new EditorGUI.DisabledScope(!canBake))
        {
            if (GUILayout.Button("Rebake Selected Pattern"))
            {
                try
                {
                    Rebake(stage,pattern,seed);
                    message = $"Baked {pattern.name} from seed {seed}. Save the prefab after review.";
                }
                catch (InvalidOperationException exception) { message = exception.Message; }
            }
        }
        if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message,MessageType.Info);
    }

    internal static bool CanRebake(PrefabStage stage,ExpeditionPatternSockets pattern) =>
        stage?.assetPath == VolcanoTerrainBaker.PrefabPath && pattern != null
        && !VolcanoTerrainBaker.IsRuntimeTemplate(pattern)
        && pattern.transform.parent == stage.prefabContentsRoot.transform && pattern.transform.Find("Terrain Floor") != null;

    internal static void Rebake(PrefabStage stage,ExpeditionPatternSockets pattern,int seed)
    {
        if (VolcanoTerrainBaker.IsRuntimeTemplate(pattern))
            throw new InvalidOperationException(VolcanoTerrainBaker.RuntimeTemplateMessage);
        if (!CanRebake(stage,pattern))
            throw new InvalidOperationException("Select a saved Volcano pattern in Prefab Mode.");
        var terrain = VolcanoTerrainBaker.Generate(seed);
        Undo.RegisterFullObjectHierarchyUndo(pattern.gameObject,"Bake Volcano Terrain");
        VolcanoTerrainBaker.Apply(pattern,terrain);
        EditorSceneManager.MarkSceneDirty(pattern.gameObject.scene);
    }

    private void OnSelectionChange() => Repaint();
}
