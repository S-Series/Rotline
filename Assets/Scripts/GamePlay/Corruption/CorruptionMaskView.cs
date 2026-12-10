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
    private bool dirty;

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
        dirty = true;
    }

    private void Write(Vector3Int cell)
    {
        int x = cell.x - bounds.xMin, y = cell.y - bounds.yMin;
        if (x < 0 || y < 0 || x >= bounds.size.x || y >= bounds.size.y) return;
        field.ReadVisual(cell, out float corruption, out float purified);
        pixels[y * bounds.size.x + x] = new Color32(
            (byte)(corruption > 0 ? Mathf.Lerp(140, 255, corruption) : 0),
            (byte)(purified > 0 ? 255 : 0), (byte)(purified * 255), 255);
        dirty = true;
    }

    private void LateUpdate()
    {
        if (!dirty) return;
        dirty = false;
        mask.SetPixels32(pixels);
        mask.Apply(false);
    }

    private void OnDestroy()
    {
        if (field != null) field.VisualChanged -= Write;
        if (mask != null) Destroy(mask);
        if (material != null) Destroy(material);
    }
}
