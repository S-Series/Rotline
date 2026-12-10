using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

// Adds the enemy attack telegraphs to the saved CorruptionExpedition scene once. It only adds: when the scene already has
// an EnemyAttackTelegraphs it changes nothing, so hand edits stay. Pictures are placeholders; replace the PNGs in place.
public static class EnemyAttackTelegraphAuthoring
{
    private const string Folder = "Assets/Expedition/Visual/Telegraph";

    // Batch entry: Unity.exe -batchmode -executeMethod EnemyAttackTelegraphAuthoring.AddBatch
    public static void AddBatch()
    {
        try
        {
            var scene = EditorSceneManager.OpenScene(CorruptionExpeditionSceneAuthoring.Target);
            if (Add())
            {
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Could not save " + scene.path);
            }
            AssetDatabase.SaveAssets();
            EditorApplication.Exit(0);
        }
        catch (Exception exception) { Debug.LogException(exception); EditorApplication.Exit(1); }
    }

    private static bool Add()
    {
        if (Object.FindFirstObjectByType<EnemyAttackTelegraphs>(FindObjectsInactive.Include) != null) return false;
        var spawner = Object.FindFirstObjectByType<SpawnDirector>(FindObjectsInactive.Include);
        var square = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Resources/AlphaPlaceholder.png");
        if (spawner == null || square == null) throw new InvalidOperationException("Missing the saved SpawnDirector or the placeholder sprite.");
        var ring = LoadOrBake("Ring", 128, .9f);
        var disc = LoadOrBake("Disc", 64, 0f);

        var root = new GameObject("Enemy Attack Telegraphs", typeof(EnemyAttackTelegraphs));
        var melee = Marker("Melee Area", root.transform, ring, new Color(1f, .32f, .2f, .9f), 0);
        Marker("Fill", melee.transform, disc, new Color(1f, .25f, .15f, .4f), -1).gameObject.SetActive(true);
        var strike = Marker("Strike Flash", root.transform, disc, new Color(1f, .9f, .75f, .65f), 0);
        var aim = Marker("Aim Line", root.transform, square, new Color(1f, .32f, .2f, .6f), 0);

        var data = new SerializedObject(root.GetComponent<EnemyAttackTelegraphs>());
        data.FindProperty("spawner").objectReferenceValue = spawner;
        data.FindProperty("meleeTemplate").objectReferenceValue = melee;
        data.FindProperty("strikeTemplate").objectReferenceValue = strike;
        data.FindProperty("aimTemplate").objectReferenceValue = aim;
        data.ApplyModifiedPropertiesWithoutUndo();
        return true;
    }

    // Drawn on the ground of the play field, under the enemies (order 1).
    private static SpriteRenderer Marker(string name, Transform parent, Sprite sprite, Color color, int order)
    {
        var marker = new GameObject(name, typeof(SpriteRenderer));
        marker.transform.SetParent(parent, false);
        var renderer = marker.GetComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        renderer.color = color;
        renderer.sortingLayerName = "Play Field";
        renderer.sortingOrder = order;
        marker.SetActive(false);
        return renderer;
    }

    // A white circle two units wide: a disc, or a ring when inner (a fraction of the radius) is above zero.
    private static Sprite LoadOrBake(string name, int size, float inner)
    {
        string path = $"{Folder}/Telegraph{name}.png";
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(Folder);
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float radius = size * .5f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float distance = new Vector2(x + .5f - radius, y + .5f - radius).magnitude;
                    // One pixel of soft edge on both sides.
                    float alpha = Mathf.Clamp01(radius - distance) * (inner > 0 ? Mathf.Clamp01(distance - radius * inner) : 1f);
                    texture.SetPixel(x, y, new Color(1, 1, 1, alpha));
                }
            File.WriteAllBytes(path, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);
            AssetDatabase.ImportAsset(path);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = size * .5f;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
        }
        var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
        if (sprite == null) throw new InvalidOperationException("Could not import " + path);
        return sprite;
    }
}
