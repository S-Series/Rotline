using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

// Adds a sanctuary at the start of the saved CorruptionExpedition scene once. It only adds:
// if the scene already has a PurifiedSanctuary, nothing is touched. Edit the scene by hand after this.
// Batch entry: Unity.exe -batchmode -executeMethod SanctuarySceneAuthoring.AddBatch
public static class SanctuarySceneAuthoring
{
    public static void AddBatch()
    {
        try
        {
            var scene = EditorSceneManager.OpenScene(CorruptionExpeditionSceneAuthoring.Target);
            if (Object.FindFirstObjectByType<PurifiedSanctuary>(FindObjectsInactive.Include) == null)
            {
                var map = Object.FindFirstObjectByType<ExpeditionMap>(FindObjectsInactive.Include);
                if (map == null || map.StartAnchor == null) throw new InvalidOperationException("The scene needs its map and start anchor.");
                new GameObject("Sanctuary", typeof(PurifiedSanctuary)).transform.SetParent(map.StartAnchor, false);
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Could not save the scene.");
            }
            EditorApplication.Exit(0);
        }
        catch (Exception exception) { Debug.LogException(exception); EditorApplication.Exit(1); }
    }
}
