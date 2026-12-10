using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Tilemaps;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// One-time creation of Assets/Scenes/CorruptionExpedition.unity from the saved OvalExpedition scene:
// the nests and reward slots are removed and the corruption expedition objects are added.
// It never touches an existing CorruptionExpedition scene; edit that scene by hand after this.
public static class CorruptionExpeditionSceneAuthoring
{
    private const string Source = "Assets/Scenes/OvalExpedition.unity";
    public const string Target = "Assets/Scenes/CorruptionExpedition.unity";

    [MenuItem("Tools/Rotline/Create Corruption Expedition Scene")]
    public static void Create()
    {
        if (File.Exists(Target)) throw new InvalidOperationException(Target + " already exists. This tool does not overwrite an authored scene.");
        if (!AssetDatabase.CopyAsset(Source, Target)) throw new InvalidOperationException("Could not copy " + Source);
        var scene = EditorSceneManager.OpenScene(Target);

        var map = Find<ExpeditionMap>();
        var run = Find<SurvivalRunController>();
        var field = Find<CorruptionField>();
        var spawner = Find<SpawnDirector>();
        var hud = run.GetComponent<SurvivalRunHUD>();
        var player = (PlayerCharacter)Ref(run, "player");

        var coreTemplate = MakeCoreTemplate(map);
        RemoveNests(map);
        var purified = MakePurifiedTilemap(field);
        Set(field, o =>
        {
            o.FindProperty("purifiedTilemap").objectReferenceValue = purified;
            o.FindProperty("purifiedTile").objectReferenceValue = o.FindProperty("corruptionTile").objectReferenceValue;
            o.FindProperty("resistancePerCell").floatValue = 0.5f;
            o.FindProperty("sharePowerAcrossCells").boolValue = false;
        });

        var hazard = player.GetComponent<AlphaCorruptionHazard>();
        if (hazard != null) Object.DestroyImmediate(hazard);
        var status = player.gameObject.AddComponent<PlayerCorruptionStatus>();
        Set(status, o => { o.FindProperty("field").objectReferenceValue = field; o.FindProperty("run").objectReferenceValue = run; });

        var shopView = MakeShopPanel(hud);
        var expedition = run.gameObject.AddComponent<CorruptionExpedition>();
        Set(expedition, o =>
        {
            o.FindProperty("field").objectReferenceValue = field;
            o.FindProperty("spawner").objectReferenceValue = spawner;
            o.FindProperty("coreTemplate").objectReferenceValue = coreTemplate;
        });
        var shop = run.gameObject.AddComponent<CorruptionShop>();
        Set(shop, o => o.FindProperty("view").objectReferenceValue = shopView);
        MakeHud(hud, run, expedition, status);
        AddRandomTerrain(map);
        RefineGrid(map);
        AddHitFeedback();

        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Could not save " + Target);
        var scenes = EditorBuildSettings.scenes.ToList();
        scenes.RemoveAll(entry => entry.path == Target);
        scenes.Add(new EditorBuildSettingsScene(Target, true));
        EditorBuildSettings.scenes = scenes.ToArray();
        AssetDatabase.SaveAssets();
        Debug.Log("[CorruptionExpeditionSceneAuthoring] Created " + Target);
    }

    // Batch entry: Unity.exe -batchmode -executeMethod CorruptionExpeditionSceneAuthoring.CreateBatch
    public static void CreateBatch()
    {
        try { Create(); EditorApplication.Exit(0); }
        catch (Exception exception) { Debug.LogException(exception); EditorApplication.Exit(1); }
    }

    // Adds the random terrain component to an existing scene. It only adds; saved values and layout stay as they are.
    // Batch entry: Unity.exe -batchmode -executeMethod CorruptionExpeditionSceneAuthoring.AddRandomTerrainBatch
    public static void AddRandomTerrainBatch()
    {
        try
        {
            var scene = EditorSceneManager.OpenScene(Target);
            if (AddRandomTerrain(Find<ExpeditionMap>()))
            {
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Could not save " + Target);
            }
            EditorApplication.Exit(0);
        }
        catch (Exception exception) { Debug.LogException(exception); EditorApplication.Exit(1); }
    }

    // Halves the Grid cells of an existing scene. Batch entry: -executeMethod CorruptionExpeditionSceneAuthoring.RefineGridBatch
    public static void RefineGridBatch()
    {
        try
        {
            var scene = EditorSceneManager.OpenScene(Target);
            var map = Find<ExpeditionMap>();
            bool changed = AddRandomTerrain(map);
            if (RefineGrid(map) || changed)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Could not save " + Target);
            }
            EditorApplication.Exit(0);
        }
        catch (Exception exception) { Debug.LogException(exception); EditorApplication.Exit(1); }
    }

    // Cells become CellScale world units: every Tilemap below the Grid is scaled, so its tiles, sprites and colliders shrink together
    // and the other children of the Grid stay where they are. The deep rim of the generated terrain gets its own Tilemap without a collider.
    private const float CellScale = .5f;

    private static bool RefineGrid(ExpeditionMap map)
    {
        var grid = map.Ground.layoutGrid.transform;
        bool changed = false;
        foreach (var tilemap in grid.GetComponentsInChildren<Tilemap>(true))
        {
            if (tilemap.transform.parent != grid || Mathf.Approximately(tilemap.transform.localScale.x, CellScale)) continue;
            Subdivide(tilemap, Mathf.RoundToInt(1 / CellScale));
            tilemap.transform.localScale = new Vector3(CellScale, CellScale, 1);
            EditorUtility.SetDirty(tilemap.transform);
            changed = true;
        }

        return SplitVisuals(map) || changed;
    }

    // Batch entry: -executeMethod CorruptionExpeditionSceneAuthoring.AddHitFeedbackBatch
    public static void AddHitFeedbackBatch()
    {
        try
        {
            var scene = EditorSceneManager.OpenScene(Target);
            if (AddHitFeedback())
            {
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Could not save " + Target);
            }
            EditorApplication.Exit(0);
        }
        catch (Exception exception) { Debug.LogException(exception); EditorApplication.Exit(1); }
    }

    // Hit feedback with placeholder pictures: a white square spark and a built-in font number, saved inactive as pool templates.
    private static bool AddHitFeedback()
    {
        if (Object.FindFirstObjectByType<HitFeedbackView>(FindObjectsInactive.Include) != null) return false;
        var square = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Resources/AlphaPlaceholder.png");
        var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (square == null || font == null) throw new InvalidOperationException("Missing the placeholder sprite or the built-in font.");

        var root = new GameObject("Hit Feedback", typeof(HitFeedbackView));
        var spark = new GameObject("Hit Spark", typeof(SpriteRenderer));
        spark.transform.SetParent(root.transform, false);
        var sparkRenderer = spark.GetComponent<SpriteRenderer>();
        sparkRenderer.sprite = square;
        sparkRenderer.sortingLayerName = "Front UI";
        sparkRenderer.sortingOrder = 30;
        spark.SetActive(false);

        var number = new GameObject("Damage Number", typeof(MeshRenderer), typeof(TextMesh));
        number.transform.SetParent(root.transform, false);
        var text = number.GetComponent<TextMesh>();
        text.font = font;
        text.fontSize = 64;
        text.characterSize = .09f;
        text.fontStyle = FontStyle.Bold;
        text.anchor = TextAnchor.MiddleCenter;
        text.alignment = TextAlignment.Center;
        text.text = "12";
        var numberRenderer = number.GetComponent<MeshRenderer>();
        numberRenderer.sharedMaterial = font.material;
        numberRenderer.sortingLayerName = "Front UI";
        numberRenderer.sortingOrder = 40;
        number.SetActive(false);

        Set(root.GetComponent<HitFeedbackView>(), o =>
        {
            o.FindProperty("spawner").objectReferenceValue = Find<SpawnDirector>();
            o.FindProperty("expedition").objectReferenceValue = Find<CorruptionExpedition>();
            o.FindProperty("sparkTemplate").objectReferenceValue = sparkRenderer;
            o.FindProperty("numberTemplate").objectReferenceValue = text;
        });
        return true;
    }

    // Batch entry: -executeMethod CorruptionExpeditionSceneAuthoring.SplitVisualsBatch
    public static void SplitVisualsBatch()
    {
        try
        {
            var scene = EditorSceneManager.OpenScene(Target);
            if (SplitVisuals(Find<ExpeditionMap>()))
            {
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Could not save " + Target);
            }
            AssetDatabase.SaveAssets();
            EditorApplication.Exit(0);
        }
        catch (Exception exception) { Debug.LogException(exception); EditorApplication.Exit(1); }
    }

    // Logic and picture apart: the obstacle, corruption and purified Tilemaps keep collision and data with their renderers off.
    // Walls are drawn by a dual-grid Tilemap, corruption and purified land by one mask quad.
    private static bool SplitVisuals(ExpeditionMap map)
    {
        var terrain = map.GetComponent<ExpeditionRandomTerrain>();
        var field = Find<CorruptionField>();
        if (terrain == null) return false;
        var grid = map.Ground.layoutGrid.transform;
        var obstacles = (Tilemap)Ref(map, "fixedObstacles");
        var corruption = (Tilemap)Ref(field, "corruptionTilemap");
        var purified = (Tilemap)Ref(field, "purifiedTilemap");
        bool changed = false;

        var terrainData = new SerializedObject(terrain);
        var wallVisual = (Tilemap)terrainData.FindProperty("wallVisual").objectReferenceValue;
        if (wallVisual == null)
        {
            var created = new GameObject("Terrain Visual Tilemap", typeof(Tilemap), typeof(TilemapRenderer));
            created.layer = obstacles.gameObject.layer;
            created.transform.SetParent(grid, false);
            created.transform.SetSiblingIndex(obstacles.transform.GetSiblingIndex() + 1);
            wallVisual = created.GetComponent<Tilemap>();
            var source = obstacles.GetComponent<TilemapRenderer>();
            var renderer = created.GetComponent<TilemapRenderer>();
            renderer.sharedMaterial = source.sharedMaterial;
            renderer.sortingLayerID = source.sortingLayerID;
            renderer.sortingOrder = source.sortingOrder;
        }
        if (terrainData.FindProperty("edgeTiles").arraySize != 16)
        {
            // Half a cell down and left: each visual cell is centered on a corner of the logic cells.
            wallVisual.name = "Terrain Visual Tilemap";
            wallVisual.color = Color.white;
            wallVisual.transform.localScale = obstacles.transform.localScale;
            wallVisual.transform.localPosition = obstacles.transform.localPosition - obstacles.transform.localScale * .5f + Vector3.forward * (obstacles.transform.localScale.z * .5f);
            Set(terrain, o =>
            {
                o.FindProperty("wallVisual").objectReferenceValue = wallVisual;
                Array(o.FindProperty("edgeTiles"), TerrainEdgeTileBaker.LoadOrBake());
            });
            changed = true;
        }

        foreach (var tilemap in new[] { obstacles, corruption, purified })
        {
            var renderer = tilemap.GetComponent<TilemapRenderer>();
            if (renderer == null || !renderer.enabled) continue;
            renderer.enabled = false;
            EditorUtility.SetDirty(renderer);
            changed = true;
        }

        if (Object.FindFirstObjectByType<CorruptionMaskView>(FindObjectsInactive.Include) == null)
        {
            const string materialPath = "Assets/Expedition/Visual/CorruptionMask.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null)
            {
                var shader = Shader.Find("Rotline/CorruptionMask");
                if (shader == null) throw new InvalidOperationException("Missing shader Rotline/CorruptionMask.");
                material = new Material(shader);
                material.SetColor("_PurifiedColor", new SerializedObject(field).FindProperty("purifiedColor").colorValue);
                AssetDatabase.CreateAsset(material, materialPath);
            }
            var view = new GameObject("Corruption Visual", typeof(MeshFilter), typeof(MeshRenderer), typeof(CorruptionMaskView));
            view.layer = corruption.gameObject.layer;
            view.transform.SetParent(map.transform, false);
            view.GetComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            var source = corruption.GetComponent<TilemapRenderer>();
            var renderer = view.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.sortingLayerID = source.sortingLayerID;
            renderer.sortingOrder = source.sortingOrder;
            Set(view.GetComponent<CorruptionMaskView>(), o =>
            {
                o.FindProperty("field").objectReferenceValue = field;
                o.FindProperty("map").objectReferenceValue = map;
            });
            changed = true;
        }
        return changed;
    }
    // Repaints every painted cell as factor × factor smaller cells, so saved tiles keep their world place and size.
    private static void Subdivide(Tilemap tilemap, int factor)
    {
        tilemap.CompressBounds();
        var painted = new List<(Vector3Int cell, TileBase tile, Color color, TileFlags flags)>();
        foreach (var cell in tilemap.cellBounds.allPositionsWithin)
            if (tilemap.HasTile(cell)) painted.Add((cell, tilemap.GetTile(cell), tilemap.GetColor(cell), tilemap.GetTileFlags(cell)));
        if (painted.Count == 0) return;
        tilemap.ClearAllTiles();
        foreach (var entry in painted)
            for (int x = 0; x < factor; x++)
                for (int y = 0; y < factor; y++)
                {
                    var cell = new Vector3Int(entry.cell.x * factor + x, entry.cell.y * factor + y, entry.cell.z);
                    tilemap.SetTile(cell, entry.tile);
                    tilemap.SetTileFlags(cell, entry.flags & ~TileFlags.LockColor);
                    tilemap.SetColor(cell, entry.color);
                    tilemap.SetTileFlags(cell, entry.flags);
                }
        tilemap.CompressBounds();
        EditorUtility.SetDirty(tilemap);
    }

    private static bool AddRandomTerrain(ExpeditionMap map)
    {
        if (map.GetComponent<ExpeditionRandomTerrain>() != null) return false;
        var tile = AssetDatabase.LoadAssetAtPath<TileBase>("Assets/Expedition/Tiles/Boundary.asset");
        if (tile == null) throw new InvalidOperationException("Missing Assets/Expedition/Tiles/Boundary.asset.");
        var terrain = map.gameObject.AddComponent<ExpeditionRandomTerrain>();
        Set(terrain, o => o.FindProperty("wallTile").objectReferenceValue = tile);
        return true;
    }

    private static CorruptionCore MakeCoreTemplate(ExpeditionMap map)
    {
        var source = Object.FindFirstObjectByType<ExpeditionCore>(FindObjectsInactive.Include);
        if (source == null) throw new InvalidOperationException("The source scene needs a saved ExpeditionCore to copy.");
        var parent = new GameObject("Corruption Cores").transform;
        parent.SetParent(map.transform, false);
        var copy = Object.Instantiate(source.gameObject, parent);
        copy.name = "Corruption Core";
        copy.transform.localPosition = Vector3.zero;
        Object.DestroyImmediate(copy.GetComponent<ExpeditionCore>());
        copy.SetActive(false);
        return copy.AddComponent<CorruptionCore>();
    }

    private static void RemoveNests(ExpeditionMap map)
    {
        var data = new SerializedObject(map);
        var doomed = new HashSet<GameObject>();
        var nests = data.FindProperty("nests");
        for (int i = 0; i < nests.arraySize; i++)
            if (nests.GetArrayElementAtIndex(i).FindPropertyRelative("center").objectReferenceValue is Transform center) doomed.Add(center.gameObject);
        var slots = data.FindProperty("slots");
        for (int i = 0; i < slots.arraySize; i++)
        {
            var candidates = slots.GetArrayElementAtIndex(i).FindPropertyRelative("candidates");
            for (int c = 0; c < candidates.arraySize; c++)
                if (candidates.GetArrayElementAtIndex(c).FindPropertyRelative("point").objectReferenceValue is Transform point) doomed.Add(point.gameObject);
        }
        nests.arraySize = 0;
        slots.arraySize = 0;
        data.ApplyModifiedPropertiesWithoutUndo();
        foreach (var item in doomed) if (item != null) Object.DestroyImmediate(item);

        // Nest mechanics, their HUD and rewards have nothing to bind to on an open field.
        foreach (Type type in new[] { typeof(ExpeditionMechanicHud), typeof(ExpeditionVolcanoReward), typeof(ExpeditionNestMechanic), typeof(VolcanoRuntimeTerrain) })
            foreach (var component in Object.FindObjectsByType(type, FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var behaviour = (Component)component;
                if (behaviour == null) continue;
                // A dedicated object goes entirely; a component on a shared object goes alone.
                bool dedicated = behaviour.GetComponents<MonoBehaviour>().Length == 1 && behaviour.GetComponent<SurvivalRunController>() == null;
                Object.DestroyImmediate(dedicated ? behaviour.gameObject : behaviour);
            }
        foreach (string leftover in new[] { "Reward Slot Candidates", "Nest Mechanic Status" })
        {
            var item = GameObject.Find(leftover);
            if (item != null) Object.DestroyImmediate(item);
        }
    }

    private static Tilemap MakePurifiedTilemap(CorruptionField field)
    {
        var corruption = (Tilemap)Ref(field, "corruptionTilemap");
        var copy = Object.Instantiate(corruption.gameObject, corruption.transform.parent);
        copy.name = "Purified Tilemap";
        var tilemap = copy.GetComponent<Tilemap>();
        tilemap.ClearAllTiles();
        var renderer = copy.GetComponent<TilemapRenderer>();
        renderer.sortingOrder = corruption.GetComponent<TilemapRenderer>().sortingOrder - 1;
        return tilemap;
    }

    private static void MakeHud(SurvivalRunHUD hud, SurvivalRunController run, CorruptionExpedition expedition, PlayerCorruptionStatus status)
    {
        var objectiveSource = (Text)Ref(hud, "objective");
        var healthFill = (Image)Ref(hud, "healthFill");
        var parent = objectiveSource.transform.parent;

        var panel = new GameObject("Corruption HUD", typeof(RectTransform)).GetComponent<RectTransform>();
        panel.SetParent(parent, false);
        panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 1f);
        panel.anchoredPosition = new Vector2(0, -12);
        panel.sizeDelta = new Vector2(760, 150);

        var objective = CopyText(objectiveSource, panel, "Objective", new Vector2(0, 0), new Vector2(760, 60), TextAnchor.UpperCenter);
        objective.text = "오염핵 파괴 0 · 활성 0";

        var gauge = Bar(healthFill, panel, "Corruption Gauge", new Vector2(0, -70), new Vector2(320, 18), out var gaugeFill);
        var gaugeLabel = CopyText(objectiveSource, panel, "Corruption Label", new Vector2(0, -90), new Vector2(420, 26), TextAnchor.UpperCenter);
        gaugeLabel.text = "오염도 0/100";
        var cast = Bar(healthFill, panel, "Return Cast", new Vector2(0, -122), new Vector2(240, 12), out var castFill);
        cast.SetActive(false);

        var display = new GameObject("Corruption Display");
        var arrow = new GameObject("Core Arrow");
        arrow.transform.SetParent(display.transform, false);
        var line = arrow.AddComponent<LineRenderer>();
        var ring = Object.FindFirstObjectByType<PurificationView>(FindObjectsInactive.Include);
        var ringLine = ring != null ? Ref(ring, "rangeRing") as LineRenderer : null;
        if (ringLine != null)
        {
            line.sharedMaterial = ringLine.sharedMaterial;
            line.sortingLayerID = ringLine.sortingLayerID;
            line.sortingOrder = ringLine.sortingOrder + 1;
        }
        line.useWorldSpace = false;
        line.positionCount = 3;
        line.SetPositions(new[] { new Vector3(-0.3f, 0.28f), new Vector3(0.25f, 0), new Vector3(-0.3f, -0.28f) });
        line.startWidth = line.endWidth = 0.1f;
        line.startColor = line.endColor = new Color(1f, 0.35f, 0.3f, 1f);
        arrow.SetActive(false);

        var view = display.AddComponent<CorruptionExpeditionHud>();
        Set(view, o =>
        {
            o.FindProperty("expedition").objectReferenceValue = expedition;
            o.FindProperty("run").objectReferenceValue = run;
            o.FindProperty("status").objectReferenceValue = status;
            o.FindProperty("panel").objectReferenceValue = panel.gameObject;
            o.FindProperty("objective").objectReferenceValue = objective;
            o.FindProperty("gaugeFill").objectReferenceValue = gaugeFill;
            o.FindProperty("gaugeLabel").objectReferenceValue = gaugeLabel;
            o.FindProperty("castBar").objectReferenceValue = cast;
            o.FindProperty("castFill").objectReferenceValue = castFill;
            o.FindProperty("arrowTemplate").objectReferenceValue = arrow.transform;
        });
    }

    private static CorruptionShopView MakeShopPanel(SurvivalRunHUD hud)
    {
        var objectiveSource = (Text)Ref(hud, "objective");
        var healthFill = (Image)Ref(hud, "healthFill");
        var buttonSource = (Button)new SerializedObject(hud).FindProperty("options").GetArrayElementAtIndex(0).objectReferenceValue;
        var parent = objectiveSource.transform.parent;

        var panel = new GameObject("Corruption Shop", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
        panel.SetParent(parent, false);
        // Below the player: the run keeps going while the panel is open.
        panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0f);
        panel.anchoredPosition = new Vector2(0, 16);
        panel.sizeDelta = new Vector2(1180, 340);
        panel.GetComponent<Image>().color = new Color(0.05f, 0.07f, 0.09f, 0.88f);

        var heading = CopyText(objectiveSource, panel, "Heading", new Vector2(-380, -10), new Vector2(380, 30), TextAnchor.UpperLeft);
        heading.text = "거점 상점 · 시간은 멈추지 않습니다";
        var coins = CopyText(objectiveSource, panel, "Coins", new Vector2(380, -10), new Vector2(380, 30), TextAnchor.UpperRight);
        coins.text = "동전 0";

        var offers = new Button[5];
        var labels = new Text[5];
        for (int i = 0; i < 5; i++)
        {
            offers[i] = CopyButton(buttonSource, panel, $"Offer {i}", new Vector2(-464 + i * 232, -48), new Vector2(220, 170), out labels[i]);
            labels[i].text = "물품";
        }
        var refresh = CopyButton(buttonSource, panel, "Refresh", new Vector2(-440, -232), new Vector2(260, 80), out var refreshLabel);
        refreshLabel.text = "새로고침";
        var invest = CopyButton(buttonSource, panel, "Invest", new Vector2(-60, -232), new Vector2(460, 80), out var investLabel);
        investLabel.text = "투자";
        Bar(healthFill, panel, "Invest Progress", new Vector2(-60, -320), new Vector2(460, 8), out var investFill);
        var close = CopyButton(buttonSource, panel, "Close", new Vector2(440, -232), new Vector2(260, 80), out var closeLabel);
        closeLabel.text = "닫기 (F)";

        var view = panel.gameObject.AddComponent<CorruptionShopView>();
        Set(view, o =>
        {
            o.FindProperty("coins").objectReferenceValue = coins;
            Array(o.FindProperty("offerButtons"), offers);
            Array(o.FindProperty("offerLabels"), labels);
            o.FindProperty("refreshButton").objectReferenceValue = refresh;
            o.FindProperty("refreshLabel").objectReferenceValue = refreshLabel;
            o.FindProperty("investButton").objectReferenceValue = invest;
            o.FindProperty("investLabel").objectReferenceValue = investLabel;
            o.FindProperty("investFill").objectReferenceValue = investFill;
            o.FindProperty("closeButton").objectReferenceValue = close;
        });
        return view;
    }

    // Layout helpers: children are placed from the panel's top centre.
    private static void Place(RectTransform rect, Transform parent, Vector2 position, Vector2 size)
    {
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 1f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        rect.localScale = Vector3.one;
    }

    private static Text CopyText(Text source, Transform parent, string name, Vector2 position, Vector2 size, TextAnchor anchor)
    {
        var copy = Object.Instantiate(source.gameObject).GetComponent<Text>();
        copy.name = name;
        copy.gameObject.SetActive(true);
        Place(copy.rectTransform, parent, position, size);
        copy.alignment = anchor;
        copy.horizontalOverflow = HorizontalWrapMode.Wrap;
        copy.verticalOverflow = VerticalWrapMode.Overflow;
        copy.raycastTarget = false;
        return copy;
    }

    private static Button CopyButton(Button source, Transform parent, string name, Vector2 position, Vector2 size, out Text label)
    {
        var copy = Object.Instantiate(source.gameObject).GetComponent<Button>();
        copy.name = name;
        copy.gameObject.SetActive(true);
        Place((RectTransform)copy.transform, parent, position, size);
        label = copy.GetComponentInChildren<Text>(true);
        // The source label keeps its own size; make it follow this button instead.
        label.rectTransform.anchorMin = Vector2.zero; label.rectTransform.anchorMax = Vector2.one;
        label.rectTransform.offsetMin = new Vector2(8, 6); label.rectTransform.offsetMax = new Vector2(-8, -6);
        label.alignment = TextAnchor.MiddleCenter;
        label.resizeTextForBestFit = true;
        label.resizeTextMinSize = 10;
        label.resizeTextMaxSize = Mathf.Max(12, label.fontSize);
        return copy;
    }

    // A dark track with a filled image that uses the health bar's sprite.
    private static GameObject Bar(Image fillSource, Transform parent, string name, Vector2 position, Vector2 size, out Image fill)
    {
        var track = new GameObject(name, typeof(RectTransform), typeof(Image));
        Place((RectTransform)track.transform, parent, position, size);
        track.GetComponent<Image>().color = new Color(0, 0, 0, 0.6f);
        track.GetComponent<Image>().raycastTarget = false;
        fill = new GameObject("Fill", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        var rect = fill.rectTransform;
        rect.SetParent(track.transform, false);
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = rect.offsetMax = Vector2.zero;
        fill.sprite = fillSource.sprite;
        fill.type = Image.Type.Filled;
        fill.fillMethod = Image.FillMethod.Horizontal;
        fill.fillAmount = 0;
        fill.color = new Color(0.55f, 0.9f, 0.8f);
        fill.raycastTarget = false;
        return track;
    }

    private static T Find<T>() where T : Component
    {
        var value = Object.FindFirstObjectByType<T>(FindObjectsInactive.Include);
        if (value == null) throw new InvalidOperationException($"The source scene has no saved {typeof(T).Name}.");
        return value;
    }

    private static Object Ref(Object owner, string field)
    {
        var value = new SerializedObject(owner).FindProperty(field)?.objectReferenceValue;
        if (value == null) throw new InvalidOperationException($"{owner.name}/{owner.GetType().Name}.{field} is not assigned in the source scene.");
        return value;
    }

    private static void Set(Object target, Action<SerializedObject> edit)
    {
        var data = new SerializedObject(target);
        edit(data);
        data.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void Array(SerializedProperty property, Object[] values)
    {
        property.arraySize = values.Length;
        for (int i = 0; i < values.Length; i++) property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
    }
}
