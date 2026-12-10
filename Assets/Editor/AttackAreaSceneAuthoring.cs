using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

// Adds the attack area view to the saved corruption expedition scene once. It only adds: a scene that already has
// the view is left alone, so its colours, timings and sorting stay as edited in the Inspector.
public static class AttackAreaSceneAuthoring
{
    private const string Material = "Assets/Resources/PurificationLine.mat"; // the plain vertex-colour material the range lines use

    // Batch entry: Unity.exe -batchmode -executeMethod AttackAreaSceneAuthoring.AddBatch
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
            EditorApplication.Exit(0);
        }
        catch (Exception exception) { Debug.LogException(exception); EditorApplication.Exit(1); }
    }

    [MenuItem("Tools/Rotline/Add Attack Area View To Open Scene")]
    private static void AddToOpenScene()
    {
        if (Add()) EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
    }

    private static bool Add()
    {
        if (Object.FindFirstObjectByType<AttackAreaView>(FindObjectsInactive.Include) != null) return false;
        var material = AssetDatabase.LoadAssetAtPath<Material>(Material);
        if (material == null) throw new InvalidOperationException("Missing " + Material);
        var view = new GameObject("Attack Area", typeof(MeshFilter), typeof(MeshRenderer), typeof(AttackAreaView));
        var renderer = view.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        // On the play field, above the floor (-1) and below the characters (1).
        renderer.sortingLayerName = "Play Field";
        renderer.sortingOrder = 0;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return true;
    }
}
