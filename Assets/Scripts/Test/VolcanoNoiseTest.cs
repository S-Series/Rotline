using UnityEngine;
using UnityEngine.Tilemaps;

// Scene driver for VolcanoNoiseMap: paints one tile per cell, centred on this object's Grid.
// Rock goes on the collidable walls Tilemap; everything else on ground.
// Right-click the component for "Regenerate" / "Random Seed" (works in Play Mode).
public class VolcanoNoiseTest : MonoBehaviour
{
    [Tooltip("6-char run seed code (0-9, A-Z), same as the game's RunSeedCode.")]
    [SerializeField] private string seedCode = "A518V9";
    [SerializeField] private VolcanoNoiseSettings settings = new();
    [SerializeField] private Tilemap ground;
    [SerializeField] private Tilemap walls;
    [Tooltip("Indexed by VolcanoBiome: Floor, Ash, Rock, Lava.")]
    [SerializeField] private TileBase[] biomeTiles = new TileBase[4];

    private Vector3 core, entry;

    private void Start() => Regenerate();

    [ContextMenu("Random Seed")]
    private void RandomSeed()
    {
        RunSeedCode.TryFormat(RunSeedCode.Generate(), out seedCode);
        Regenerate();
    }

    [ContextMenu("Regenerate")]
    public void Regenerate()
    {
        if (!RunSeedCode.TryParse(seedCode, out int seed))
        {
            Debug.LogError($"[VolcanoNoiseTest] '{seedCode}' is not a {RunSeedCode.Length}-char seed code (0-9, A-Z).", this);
            return;
        }

        var map = VolcanoNoiseMap.Generate(seed, settings);
        var groundTiles = new TileBase[map.Cells.Length];
        var wallTiles = new TileBase[map.Cells.Length];
        for (int i = 0; i < map.Cells.Length; i++)
        {
            var biome = map.Cells[i];
            (biome == VolcanoBiome.Rock ? wallTiles : groundTiles)[i] = biomeTiles[(int)biome];
        }

        var bounds = new BoundsInt(-map.Width / 2, -map.Height / 2, 0, map.Width, map.Height, 1);
        Paint(ground, bounds, groundTiles);
        Paint(walls, bounds, wallTiles);
        core = ground.GetCellCenterWorld((Vector3Int)map.Core + bounds.min);
        entry = ground.GetCellCenterWorld((Vector3Int)map.Entry + bounds.min);

        Debug.Log($"[VolcanoNoiseTest] seed {seedCode.ToUpperInvariant()}: {map.Structures.Count} structures, core reachable from entry: {map.CoreReachable()}");
    }

    private static void Paint(Tilemap tilemap, BoundsInt bounds, TileBase[] tiles)
    {
        tilemap.ClearAllTiles();
        tilemap.SetTilesBlock(bounds, tiles);
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = Color.white;
        Gizmos.DrawWireSphere(core, 4f);
        Gizmos.color = Color.green;
        Gizmos.DrawWireSphere(entry, 4f);
    }
}
