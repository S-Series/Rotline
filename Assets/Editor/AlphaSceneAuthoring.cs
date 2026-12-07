using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// Explicit, additive migration; running the game never constructs these services/layouts.
public static class AlphaSceneAuthoring
{
    [MenuItem("ROTLINE/Alpha/Author Scene Services Once")]
    public static void Author()
    {
        var scene = RunUIRepair.OpenGameplay();
        using var activeScene = RunUIRepair.ActivateForAuthoring(scene);
        var root = RunUIRepair.FindRunRoot(scene);
        var plan = RunUIRepair.Inspect(root);
        var arena = RunUIRepair.Unique<AlphaArena>(scene);
        var player = RunUIRepair.Unique<PlayerCharacter>(scene);
        var existingAudio = RunUIRepair.OptionalUnique<AlphaAudio>(scene);
        var bindingsBefore = root.GetComponent<RunUIBindings>();
        var audio = bindingsBefore != null ? bindingsBefore.audioRoot : null;
        RunUIRepair.RequireObjectInScene(audio, scene, "Run audio owner");
        if (audio == null) audio = existingAudio != null ? existingAudio.gameObject : scene.GetRootGameObjects().SingleOrDefault(x => x.name == "Run Audio");
        if (audio != null && existingAudio != null && audio != existingAudio.gameObject)
            throw new InvalidOperationException("Gameplay audio owner conflicts with its saved binding. Restore the intended reference before authoring.");
        var arenaData = new SerializedObject(arena);
        var gates = arenaData.FindProperty("gates");
        bool hasProps = gates.arraySize != 0 || arena.transform.Find("Alpha Arena Props") != null;
        if (hasProps && (gates.arraySize != 4 || Enumerable.Range(0, gates.arraySize).Any(i => gates.GetArrayElementAtIndex(i).objectReferenceValue == null) ||
            arenaData.FindProperty("treasureMarker").objectReferenceValue == null || arenaData.FindProperty("shopMarker").objectReferenceValue == null))
            throw new InvalidOperationException("Arena props are partial. Restore their existing references; no replacement layout was created.");
        var enemyPath = "Assets/Prefabs/Enemies/Slime.prefab";
        var enemyAsset = AssetDatabase.LoadAssetAtPath<GameObject>(enemyPath);
        if (enemyAsset == null) throw new InvalidOperationException("Existing enemy prefab is missing.");
        var existingOffense = enemyAsset.GetComponent<AlphaEnemyOffense>();
        if (existingOffense != null && new SerializedObject(existingOffense).FindProperty("warning").objectReferenceValue == null)
            throw new InvalidOperationException("Enemy warning reference is missing; restore it rather than generating a duplicate.");
        if (existingOffense == null && enemyAsset.transform.Find("Attack warning") != null)
            throw new InvalidOperationException("Enemy warning already exists without its controller; restore its component/reference rather than duplicating it.");
        if (enemyAsset.GetComponent<AlphaEnemyPresentation>() == null && enemyAsset.transform.Find("Alpha Body") != null)
            throw new InvalidOperationException("Existing enemy presentation needs its component restored; no replacement was generated.");
        if (player.GetComponent<AlphaPlayerPresentation>() == null && player.transform.Find("Alpha Body") != null)
            throw new InvalidOperationException("Existing player presentation needs its component restored; no replacement was generated.");
        var oldView = plan.pagesCanvas.GetComponent<AlphaSystemView>();
        if (oldView != null && new SerializedObject(oldView).FindProperty("errorLabel").objectReferenceValue == null && !plan.bindings.Any(x => x.role == "Pages" && x.field == "errorLabel"))
        {
            var existingSettings = (GameObject)new SerializedObject(oldView).FindProperty("settingsPage").objectReferenceValue;
            if (existingSettings != null && existingSettings.transform.Find("Save Error") != null)
                throw new InvalidOperationException("Existing settings error label needs reconnection; no replacement was generated.");
        }

        var square = Square();
        var run = RunUIRepair.Apply(plan);
        var pickups = Ensure<RunPickupField>(root); SetMissing(pickups, "sprite", square);
        var shots = Ensure<AlphaHostileShots>(root); SetMissing(shots, "sprite", square);
        SetMissing(arena, "tileSprite", square);
        if (!hasProps)
        {
            var props = new GameObject("Alpha Arena Props"); props.transform.SetParent(arena.transform, false);
            var doors = new GameObject[4];
            for (int i = 0; i < 4; i++)
            {
                var renderer = Visual("Locked door " + (i + 1), props.transform, square, new Color(.9f, .5f, .15f), new Vector3(1, 3, 1), 30);
                doors[i] = renderer.gameObject; doors[i].layer = 8;
                doors[i].AddComponent<BoxCollider2D>().size = Vector2.one;
                doors[i].SetActive(false);
            }
            var treasure = Visual("Treasure pedestal", props.transform, square, Color.yellow, Vector3.one * 1.4f, 10);
            var shop = Visual("Shop counter", props.transform, square, Color.cyan, Vector3.one * 1.4f, 10);
            treasure.gameObject.SetActive(false); shop.gameObject.SetActive(false);
            SetArray(arena, "gates", doors); Set(arena, "treasureMarker", treasure.transform); Set(arena, "shopMarker", shop.transform);
        }
        var bindings = root.GetComponent<RunUIBindings>();
        if (audio == null)
        {
            audio = new GameObject("Run Audio", typeof(AudioSource), typeof(AlphaAudio));
            audio.GetComponent<AudioSource>().playOnAwake = false;
        }
        else { Ensure<AudioSource>(audio); Ensure<AlphaAudio>(audio); }
        Set(bindings, "audioRoot", audio);
        if (player.GetComponent<AlphaPlayerPresentation>() == null)
        {
            var presentation = player.gameObject.AddComponent<AlphaPlayerPresentation>();
            var body = Visual("Alpha Body", player.transform, square, new Color(.35f, .8f, 1f), Vector3.one, 1);
            body.enabled = false;
            Set(presentation, "regularBody", player.GetComponent<SpriteRenderer>());
            Set(presentation, "alphaBody", body);
        }
        var view = plan.pagesCanvas.GetComponent<AlphaSystemView>();
        var settings = (GameObject)new SerializedObject(view).FindProperty("settingsPage").objectReferenceValue;
        if (new SerializedObject(view).FindProperty("errorLabel").objectReferenceValue == null)
        {
            if (settings.transform.Find("Save Error") != null) throw new InvalidOperationException("Existing settings error label needs manual reconnection; nothing was replaced.");
            var obj = new GameObject("Save Error", typeof(RectTransform), typeof(Text)); obj.layer = 5;
            obj.transform.SetParent(settings.transform, false);
            var text = obj.GetComponent<Text>(); var rect = text.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(76, -535); rect.sizeDelta = new Vector2(1100, 62);
            text.font = AssetDatabase.LoadAssetAtPath<Font>("Assets/Resources/NanumGothic-Regular.ttf");
            text.fontSize = 18; text.color = new Color(1, .45f, .4f); text.raycastTarget = false;
            Set(view, "errorLabel", text); obj.SetActive(false);
        }
        RunUIRepair.Apply(RunUIRepair.Inspect(root));
        if (scene.isDirty) EditorSceneManager.SaveScene(scene);
        if (existingOffense == null || enemyAsset.GetComponent<AlphaEnemyPresentation>() == null)
        {
            var enemy = PrefabUtility.LoadPrefabContents(enemyPath);
            try
            {
                if (enemy.GetComponent<AlphaEnemyPresentation>() == null)
                {
                    var presentation = enemy.AddComponent<AlphaEnemyPresentation>();
                    var body = Visual("Alpha Body", enemy.transform, square, Color.white, Vector3.one, 1); body.enabled = false;
                    Set(presentation, "body", body); Set(presentation, "regularBody", enemy.GetComponent<SpriteRenderer>());
                    Set(presentation, "sizeTarget", enemy.transform); SetBool(presentation, "useDefinitionSize", true); SetBool(presentation, "useDefinitionTint", true);
                }
                if (enemy.GetComponent<AlphaEnemyOffense>() == null)
                {
                    var offense = enemy.AddComponent<AlphaEnemyOffense>();
                    var warning = new GameObject("Attack warning", typeof(LineRenderer)); warning.transform.SetParent(enemy.transform, false);
                    var line = warning.GetComponent<LineRenderer>();
                    line.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Resources/PurificationLine.mat");
                    line.startWidth = line.endWidth = .07f; line.startColor = line.endColor = new Color(1f, .3f, .15f);
                    line.sortingLayerName = "Play Field"; line.sortingOrder = 50; line.loop = true; line.positionCount = 32; line.enabled = false;
                    Set(offense, "warning", line);
                }
                PrefabUtility.SaveAsPrefabAsset(enemy, enemyPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(enemy); }
        }
        AssetDatabase.SaveAssets();
        Debug.Log("[SceneAuthoring] Saved additive services, props, presentations, warning and settings feedback; existing layouts retained.");
    }

    private static Sprite Square()
    {
        const string path = "Assets/Resources/AlphaPlaceholder.png";
        var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
        if (sprite != null) return sprite;
        var texture = new Texture2D(1, 1); texture.SetPixel(0, 0, Color.white); texture.Apply();
        File.WriteAllBytes(path, texture.EncodeToPNG()); Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(path);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path); importer.textureType = TextureImporterType.Sprite;
        importer.spritePixelsPerUnit = 1; importer.filterMode = FilterMode.Point; importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }
    private static SpriteRenderer Visual(string name, Transform parent, Sprite sprite, Color color, Vector3 scale, int order)
    {
        var obj = new GameObject(name, typeof(SpriteRenderer)); obj.transform.SetParent(parent, false); obj.transform.localScale = scale;
        var renderer = obj.GetComponent<SpriteRenderer>(); renderer.sprite = sprite; renderer.color = color; renderer.sortingLayerName = "Play Field"; renderer.sortingOrder = order;
        return renderer;
    }
    private static T Ensure<T>(GameObject owner) where T : Component => owner.GetComponent<T>() ?? owner.AddComponent<T>();
    private static void Set(Object owner, string field, Object value) { var data = new SerializedObject(owner); data.FindProperty(field).objectReferenceValue = value; data.ApplyModifiedPropertiesWithoutUndo(); }
    private static void SetMissing(Object owner, string field, Object value) { if (new SerializedObject(owner).FindProperty(field).objectReferenceValue == null) Set(owner, field, value); }
    private static void SetBool(Object owner, string field, bool value) { var data = new SerializedObject(owner); data.FindProperty(field).boolValue = value; data.ApplyModifiedPropertiesWithoutUndo(); }
    private static void SetArray(Object owner, string field, Object[] values) { var data = new SerializedObject(owner); var property = data.FindProperty(field); property.arraySize = values.Length; for (int i = 0; i < values.Length; i++) property.GetArrayElementAtIndex(i).objectReferenceValue = values[i]; data.ApplyModifiedPropertiesWithoutUndo(); }
}
