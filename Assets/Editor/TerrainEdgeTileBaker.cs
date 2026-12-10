using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

// Placeholder art for the dual-grid wall visual: 16 tiles, one per combination of the four logic cells around a corner.
// Index = bottom-left 1 + bottom-right 2 + top-left 4 + top-right 8. Real art replaces the PNGs in place;
// this tool only creates files that are missing.
public static class TerrainEdgeTileBaker
{
    private const string Folder = "Assets/Expedition/Tiles/TerrainEdge";
    private const int Size = 16;

    [MenuItem("Tools/Rotline/Bake Missing Terrain Edge Tiles")]
    private static void BakeMenu() => LoadOrBake();

    public static TileBase[] LoadOrBake()
    {
        Directory.CreateDirectory(Folder);
        var tiles = new TileBase[16];
        for (int index = 1; index < 16; index++)
        {
            string texturePath = $"{Folder}/edge_{index:00}.png", tilePath = $"{Folder}/Edge {index:00}.asset";
            if (!File.Exists(texturePath))
            {
                File.WriteAllBytes(texturePath, Draw(index));
                AssetDatabase.ImportAsset(texturePath);
                var importer = (TextureImporter)AssetImporter.GetAtPath(texturePath);
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.spritePixelsPerUnit = Size;
                importer.filterMode = FilterMode.Point;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.mipmapEnabled = false;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.SaveAndReimport();
            }
            var tile = AssetDatabase.LoadAssetAtPath<Tile>(tilePath);
            if (tile == null)
            {
                tile = ScriptableObject.CreateInstance<Tile>();
                tile.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(texturePath);
                tile.colliderType = Tile.ColliderType.None;
                if (tile.sprite == null) throw new InvalidOperationException("Could not import " + texturePath);
                AssetDatabase.CreateAsset(tile, tilePath);
            }
            tiles[index] = tile;
        }
        AssetDatabase.SaveAssets();
        return tiles;
    }

    // Marching squares on the corner values, blended across the tile: wall where the blend passes one half.
    private static byte[] Draw(int index)
    {
        float bottomLeft = index & 1, bottomRight = (index >> 1) & 1, topLeft = (index >> 2) & 1, topRight = (index >> 3) & 1;
        var body = new Color32(40, 47, 54, 255);
        var speck = new Color32(48, 56, 64, 255);
        var edge = new Color32(92, 130, 115, 255);
        var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float u = (x + .5f) / Size, v = (y + .5f) / Size;
                // The four cell centers sit at the tile corners.
                float value = Mathf.Lerp(Mathf.Lerp(bottomLeft, bottomRight, u), Mathf.Lerp(topLeft, topRight, u), v);
                Color32 color = default;
                if (value > .5f) color = value < .62f ? edge : (x * 7 + y * 13 + index * 5) % 11 == 0 ? speck : body;
                texture.SetPixel(x, y, color);
            }
        byte[] png = texture.EncodeToPNG();
        UnityEngine.Object.DestroyImmediate(texture);
        return png;
    }
}
