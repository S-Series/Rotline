using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

// Generates the volcano maze from the run seed and paints it into the saved tilemaps,
// before the expedition snapshots its walls.
[DisallowMultipleComponent]
public sealed class VolcanoRuntimeTerrain : MonoBehaviour
{
    private static readonly Vector2Int[] Steps = { Vector2Int.left, Vector2Int.right, Vector2Int.down, Vector2Int.up };

    [SerializeField] private VolcanoLayoutSettings layoutSettings = new();
    [SerializeField] private Tilemap floor;
    [SerializeField] private Tilemap pits;
    [Tooltip("Rim, dark basalt, basalt, ash.")]
    [SerializeField] private TileBase[] floorPalette = Array.Empty<TileBase>();
    [Tooltip("Lit rim, shadow rim, then six depth shades.")]
    [SerializeField] private TileBase[] pitPalette = Array.Empty<TileBase>();

    private VolcanoNestLayout layout;
    private Grid grid;
    private Vector3 originLocal;
    private VolcanoNestRoomInfo[] rooms = Array.Empty<VolcanoNestRoomInfo>();

    public bool HasNestLayout => layout != null;
    public float RouteLength => layout != null ? layout.RouteLength : 0;
    public IReadOnlyList<VolcanoNestSocket> MeteorSockets { get; private set; } = Array.Empty<VolcanoNestSocket>();

    public bool TryGetZone(Vector2 worldPosition, out VolcanoNestZone zone)
    {
        zone = default;
        return layout != null && float.IsFinite(worldPosition.x) && float.IsFinite(worldPosition.y) &&
            layout.TryGetZone(ToLocal(worldPosition), out zone);
    }

    public bool TryGetRoom(int roomId, out VolcanoNestRoomInfo room)
    {
        bool found = roomId >= 0 && roomId < rooms.Length;
        room = found ? rooms[roomId] : default;
        return found;
    }

    internal bool ContainsFootprint(Vector2 worldPosition) => layout != null && layout.ContainsFootprint(ToLocal(worldPosition));

    internal void Paint(int seed, int layoutVersion, ExpeditionNestAuthoring nest, ExpeditionPatternAuthoring pattern,
        IReadOnlyList<Transform> detours, ExpeditionBoundary boundary)
    {
        if (!Application.isPlaying) throw new ArgumentException("Generate volcano terrain on a live scene instance.");
        grid = pits != null ? pits.GetComponentInParent<Grid>(true) : null;
        if (grid == null || floor == null || floor == pits || pits != pattern.obstacles ||
            floor.transform.parent != grid.transform || pits.transform.parent != grid.transform ||
            floor.TryGetComponent<Collider2D>(out _) || !pits.TryGetComponent<TilemapCollider2D>(out _) ||
            floorPalette.Length != 4 || pitPalette.Length != 8 ||
            Array.Exists(floorPalette, tile => tile == null) || Array.Exists(pitPalette, tile => tile == null))
            throw new ArgumentException("The volcano template needs aligned floor and solid pit Tilemaps and their palettes.");

        int width = Mathf.RoundToInt(nest.size.x), height = Mathf.RoundToInt(nest.size.y);
        Vector3Int origin = grid.WorldToCell(nest.center.position);
        originLocal = grid.CellToLocal(origin);
        if (width != nest.size.x || height != nest.size.y || width % 2 != 0 || height % 2 != 0 ||
            ((Vector2)nest.center.position - (Vector2)pattern.core.position).sqrMagnitude > .000001f)
            throw new ArgumentException("Keep the volcano core centered on an even-sized, cell-aligned template.");
        var sockets = GetComponent<ExpeditionPatternSockets>();
        if (sockets == null || detours.Count == 0)
            throw new ArgumentException("The volcano template needs its pattern sockets and detour points.");

        // A cell may hold cave only if its whole square lies in the field and in the volcano's quadrant.
        var allowed = new bool[width * height];
        for (int i = 0; i < allowed.Length; i++)
        {
            Vector2 center = ToWorld(new Vector2(i % width - width / 2 + .5f, i / width - height / 2 + .5f));
            Vector2 min = center - Vector2.one * .505f, max = center + Vector2.one * .505f;
            allowed[i] = max.x < boundary.Center.x && center.y > boundary.Center.y &&
                boundary.Contains(min) && boundary.Contains(max) &&
                boundary.Contains(new Vector2(min.x, max.y)) && boundary.Contains(new Vector2(max.x, min.y));
        }

        ulong terrainSeed = ExpeditionSeed.Derive(seed, layoutVersion, "volcano-terrain", "volcano", "maze");
        Vector2 towardHub = (boundary.Center - (Vector2)nest.center.position).normalized;
        layout = VolcanoNestLayout.Generate(width, height, allowed, terrainSeed, towardHub,
            pattern.reinforcementPoints.Length, detours.Count, layoutSettings);
        PaintTiles(origin, terrainSeed);
        PlaceAnchors(pattern, sockets, detours);
    }

    internal void RefreshCollision()
    {
        pits.GetComponent<TilemapCollider2D>().ProcessTilemapChanges();
        var composite = pits.GetComponent<CompositeCollider2D>();
        if (composite != null && composite.generationType == CompositeCollider2D.GenerationType.Manual) composite.GenerateGeometry();
        Physics2D.SyncTransforms();
    }

    private void PlaceAnchors(ExpeditionPatternAuthoring pattern, ExpeditionPatternSockets sockets, IReadOnlyList<Transform> detours)
    {
        Move(pattern.entry, layout.Entry);
        Move(pattern.drop, layout.Drop);
        for (int i = 0; i < detours.Count; i++) Move(detours[i], layout.Detours[i]);
        for (int i = 0; i < layout.Spawns.Length; i++) Move(pattern.reinforcementPoints[i], layout.Spawns[i]);

        rooms = new VolcanoNestRoomInfo[layout.Rooms.Count];
        var meteors = new List<VolcanoNestSocket>();
        for (int id = 0; id < rooms.Length; id++)
        {
            var room = layout.Rooms[id];
            rooms[id] = new VolcanoNestRoomInfo(layout.ZoneOf(id), room.Role, ToWorld(room.Center));
            if (room.Kind != VolcanoNestRoomKind.Entry) meteors.Add(new VolcanoNestSocket(ToWorld(room.Center), layout.ZoneOf(id)));
        }
        MeteorSockets = meteors.AsReadOnly();
        // Saved meteor points are only a fallback for patterns without a layout. Park them on the core.
        foreach (var point in sockets.MeteorPoints) Move(point, Vector2.zero);
    }

    private void PaintTiles(Vector3Int origin, ulong seed)
    {
        int size = layout.Width * layout.Height;
        var floorTiles = new TileBase[size];
        var pitTiles = new TileBase[size];
        var grain = new ExpeditionRandom(seed);
        for (int i = 0; i < size; i++)
        {
            if (!layout.Hull[i]) continue;
            int roll = grain.NextIndex(100);
            floorTiles[i] = floorPalette[layout.TryGetZone(layout.CellOf(i), out var zone) ? FloorShade(zone, roll) : 0];
            if (!layout.Open[i]) pitTiles[i] = pitPalette[PitShade(layout.CellOf(i))];
        }
        var bounds = new BoundsInt(origin.x - layout.Width / 2, origin.y - layout.Height / 2, origin.z, layout.Width, layout.Height, 1);
        floor.ClearAllTiles();
        floor.SetTilesBlock(bounds, floorTiles);
        floor.CompressBounds();
        pits.ClearAllTiles();
        pits.SetTilesBlock(bounds, pitTiles);
        pits.CompressBounds();
    }

    // Rock along open ground is a rim, lit on its top face. Deeper rock darkens over six shades.
    private int PitShade(Vector2Int cell)
    {
        for (int distance = 1; distance <= 6; distance++)
            foreach (var step in Steps)
                if (!IsRock(cell + step * distance))
                    return distance > 1 ? distance + 1 : IsRock(cell + Vector2Int.up) ? 1 : 0;
        return 7;
    }

    private bool IsRock(Vector2Int cell)
    {
        int i = layout.IndexOf(cell);
        return i >= 0 && layout.Hull[i] && !layout.Open[i];
    }

    // Ash near the entrances, darker basalt toward the core.
    private static int FloorShade(VolcanoNestZone zone, int roll)
    {
        const int dark = 1, basalt = 2, ash = 3;
        return zone.Kind switch
        {
            VolcanoNestRoomKind.Entry => roll < 70 ? ash : basalt,
            VolcanoNestRoomKind.Core => roll < 80 ? dark : basalt,
            _ => roll < Mathf.Clamp(30 - 2 * zone.Depth, 0, 20) ? ash : roll < 35 ? dark : basalt,
        };
    }

    private Vector2 ToLocal(Vector2 world) => (Vector2)grid.transform.InverseTransformPoint(world) - (Vector2)originLocal;
    private Vector2 ToWorld(Vector2 local) => grid.transform.TransformPoint(originLocal + (Vector3)local);

    private void Move(Transform anchor, Vector2 local)
    {
        if (anchor == null || !anchor.IsChildOf(transform)) throw new ArgumentException("Keep volcano anchors below the template root.");
        Vector2 world = ToWorld(local);
        anchor.position = new Vector3(world.x, world.y, anchor.position.z);
    }
}
