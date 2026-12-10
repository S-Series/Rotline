using UnityEngine;

// Draws the corruption field as one mask texture, one texel per logic cell, through the CorruptionMask shader.
// The field's Tilemaps keep the data; their renderers are off in a scene that uses this view.
[DisallowMultipleComponent, RequireComponent(typeof(MeshRenderer))]
public sealed class CorruptionMaskView : MonoBehaviour
{
    private static readonly int MaskTex = Shader.PropertyToID("_MaskTex");

    [SerializeField] private CorruptionField field;
    [SerializeField] private ExpeditionMap map;

    private Texture2D mask;
    private Color32[] pixels;
    private Material material;
    private BoundsInt bounds;
    // The mask uploads in blocks of this many texels a side; only blocks with a changed cell are sent.
    private const int Block = 64;
    private Texture2D blockTexture;
    private Color32[] blockPixels;
    private readonly System.Collections.Generic.HashSet<int> dirtyBlocks = new();
    private int blocksAcross, blocksUp;
    private bool uploadAll;

    private void Start()
    {
        var terrain = map != null ? map.GetComponent<ExpeditionRandomTerrain>() : null;
        if (field == null || terrain == null || terrain.CellBounds.size.x <= 0)
        {
            Debug.LogError($"{name}: the corruption mask needs the field and a map with generated terrain.", this);
            enabled = false;
            return;
        }

        bounds = terrain.CellBounds;
        mask = new Texture2D(bounds.size.x, bounds.size.y, TextureFormat.RGBA32, false, true)
        {
            name = "Corruption Mask", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
        };
        pixels = new Color32[bounds.size.x * bounds.size.y];
        blocksAcross = (bounds.size.x + Block - 1) / Block;
        blocksUp = (bounds.size.y + Block - 1) / Block;
        if ((SystemInfo.copyTextureSupport & UnityEngine.Rendering.CopyTextureSupport.Basic) != 0)
        {
            blockTexture = new Texture2D(Block, Block, TextureFormat.RGBA32, false, true) { name = "Corruption Mask Block" };
            blockPixels = new Color32[Block * Block];
        }
        material = GetComponent<MeshRenderer>().material;
        material.SetTexture(MaskTex, mask);

        // Stretch the unit quad over the generated cells.
        Vector3 min = map.Ground.CellToWorld(bounds.min), max = map.Ground.CellToWorld(bounds.max);
        transform.position = new Vector3((min.x + max.x) * .5f, (min.y + max.y) * .5f, transform.position.z);
        transform.rotation = Quaternion.identity;
        Vector3 parentScale = transform.parent != null ? transform.parent.lossyScale : Vector3.one;
        transform.localScale = new Vector3((max.x - min.x) / parentScale.x, (max.y - min.y) / parentScale.y, 1);

        field.VisualChanged += Write;
        foreach (var cell in field.VisualCells) Write(cell);
        uploadAll = true;
    }

    private void Write(Vector3Int cell)
    {
        int x = cell.x - bounds.xMin, y = cell.y - bounds.yMin;
        if (x < 0 || y < 0 || x >= bounds.size.x || y >= bounds.size.y) return;
        field.ReadVisual(cell, out float corruption, out float purified);
        pixels[y * bounds.size.x + x] = new Color32(
            (byte)(corruption > 0 ? Mathf.Lerp(140, 255, corruption) : 0),
            (byte)(purified > 0 ? 255 : 0), (byte)(purified * 255), 255);
        dirtyBlocks.Add(y / Block * blocksAcross + x / Block);
    }

    private void LateUpdate()
    {
        if (!uploadAll && dirtyBlocks.Count == 0) return;
        // Everything at once on the first frame, without block copies, or when most of the mask changed anyway.
        if (uploadAll || blockTexture == null || dirtyBlocks.Count > blocksAcross * blocksUp / 2)
        {
            mask.SetPixels32(pixels);
            mask.Apply(false);
        }
        else
            foreach (int block in dirtyBlocks)
            {
                int left = block % blocksAcross * Block, bottom = block / blocksAcross * Block;
                int width = Mathf.Min(Block, bounds.size.x - left), height = Mathf.Min(Block, bounds.size.y - bottom);
                for (int row = 0; row < height; row++)
                    System.Array.Copy(pixels, (bottom + row) * bounds.size.x + left, blockPixels, row * Block, width);
                blockTexture.SetPixels32(blockPixels);
                blockTexture.Apply(false);
                Graphics.CopyTexture(blockTexture, 0, 0, 0, 0, width, height, mask, 0, 0, left, bottom);
            }
        uploadAll = false;
        dirtyBlocks.Clear();
    }

    private void OnDestroy()
    {
        if (field != null) field.VisualChanged -= Write;
        if (mask != null) Destroy(mask);
        if (blockTexture != null) Destroy(blockTexture);
        if (material != null) Destroy(material);
    }
}
