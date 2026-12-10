using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

// Adds the pocket chest objects to the saved CorruptionExpedition scene once. It only adds:
// if the scene already has a PocketChestRewards, nothing is touched. Edit the scene by hand after this.
// Batch entry: Unity.exe -batchmode -executeMethod PocketChestSceneAuthoring.AddBatch
public static class PocketChestSceneAuthoring
{
    private const string GuardPath = "Assets/Data/Alpha/PocketGuardian.asset";
    private const string GuardSource = "Assets/Data/Alpha/Hopper.asset";

    public static void AddBatch()
    {
        try
        {
            var scene = EditorSceneManager.OpenScene(CorruptionExpeditionSceneAuthoring.Target);
            if (Add())
            {
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Could not save the scene.");
            }
            AssetDatabase.SaveAssets();
            EditorApplication.Exit(0);
        }
        catch (Exception exception) { Debug.LogException(exception); EditorApplication.Exit(1); }
    }

    private static bool Add()
    {
        if (Object.FindFirstObjectByType<PocketChestRewards>(FindObjectsInactive.Include) != null) return false;
        var map = Object.FindFirstObjectByType<ExpeditionMap>(FindObjectsInactive.Include);
        var run = Object.FindFirstObjectByType<ExpeditionRun>(FindObjectsInactive.Include);
        var spawner = Object.FindFirstObjectByType<SpawnDirector>(FindObjectsInactive.Include);
        var square = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Resources/AlphaPlaceholder.png");
        if (map == null || run == null || spawner == null || square == null)
            throw new InvalidOperationException("The scene needs its map, expedition run, spawn director and the placeholder sprite.");

        var root = new GameObject("Pocket Chests", typeof(PocketChestRewards));
        root.transform.SetParent(map.transform, false);

        // Placeholder picture: a brown box with a grey lock on it.
        var chest = new GameObject("Pocket Chest", typeof(SpriteRenderer), typeof(PocketChest));
        chest.transform.SetParent(root.transform, false);
        chest.transform.localScale = new Vector3(1.3f, 1f, 1f);
        var body = Sprite(chest, square, new Color(.45f, .3f, .18f), 15);
        var mark = new GameObject("Lock", typeof(SpriteRenderer));
        mark.transform.SetParent(chest.transform, false);
        mark.transform.localScale = new Vector3(.3f, .4f, 1f);
        Sprite(mark, square, new Color(.75f, .78f, .82f), 16);
        Set(chest.GetComponent<PocketChest>(), o =>
        {
            o.FindProperty("body").objectReferenceValue = body;
            o.FindProperty("lockMark").objectReferenceValue = mark;
        });
        chest.SetActive(false);

        Set(root.GetComponent<PocketChestRewards>(), o =>
        {
            o.FindProperty("run").objectReferenceValue = run;
            o.FindProperty("spawner").objectReferenceValue = spawner;
            o.FindProperty("chestTemplate").objectReferenceValue = chest.GetComponent<PocketChest>();
            o.FindProperty("guardEnemy").objectReferenceValue = LoadOrCreateGuard();
        });
        return true;
    }

    // A mid-tier enemy between the field enemies (12–20 health) and the boss (500). Tune it in the asset.
    private static EnemyDefinition LoadOrCreateGuard()
    {
        var guard = AssetDatabase.LoadAssetAtPath<EnemyDefinition>(GuardPath);
        if (guard != null) return guard;
        if (!AssetDatabase.CopyAsset(GuardSource, GuardPath)) throw new InvalidOperationException("Could not copy " + GuardSource);
        guard = AssetDatabase.LoadAssetAtPath<EnemyDefinition>(GuardPath);
        guard.tint = new Color(.2f, .55f, .6f);
        guard.size = 1.7f;
        Set(guard, o =>
        {
            o.FindProperty("enemyId").stringValue = "PocketGuardian";
            o.FindProperty("maxHealth").floatValue = 150;
            o.FindProperty("moveSpeed").floatValue = 2;
            o.FindProperty("contactDamage").floatValue = 8;
        });
        EditorUtility.SetDirty(guard);
        return guard;
    }

    private static SpriteRenderer Sprite(GameObject target, Sprite sprite, Color color, int order)
    {
        var renderer = target.GetComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        renderer.color = color;
        renderer.sortingLayerName = "Play Field";
        renderer.sortingOrder = order;
        return renderer;
    }

    private static void Set(Object target, Action<SerializedObject> edit)
    {
        var data = new SerializedObject(target);
        edit(data);
        data.ApplyModifiedPropertiesWithoutUndo();
    }
}
