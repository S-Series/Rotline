using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// Uses the saved UI and real committed inventory operations in an isolated batch Editor.
[InitializeOnLoad]
public static class ItemInventoryUIChecks
{
    private const string Key = "Rotline.ItemInventoryUIChecks";
    private static readonly List<Object> fixtures = new();
    private static double next;
    private static int phase, assertions;
    private static bool errors;
    private static PlayerItemInventory inventory;
    private static AlphaSystemView view;

    static ItemInventoryUIChecks()
    {
        if (!SessionState.GetBool(Key, false)) return;
        BatchCheckGuard.RestoreProfile();
        next = EditorApplication.timeSinceStartup + 3;
        Application.logMessageReceived += OnLog;
        EditorApplication.update += Tick;
    }

    public static void RunBatch() => BatchCheckGuard.Run(Key, 75, () =>
    {
        BatchCheckGuard.Gameplay(); BatchCheckGuard.Menu();
        EditorApplication.isPlaying = true;
    });

    private static void Tick()
    {
        if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup < next) return;
        try
        {
            if (phase == 0)
            {
                Object.FindFirstObjectByType<AlphaMainMenu>().Launch();
                phase++; next = EditorApplication.timeSinceStartup + 2; return;
            }
            if (phase == 1)
            {
                Cases();
                // Destroy is deferred; check its event release on the next editor tick.
                Object.Destroy(view); phase++; next = EditorApplication.timeSinceStartup + .2; return;
            }
            Need(ObserverCount() == 0, "Destroying the view must release its inventory subscription.");
            Need(!errors, "No game errors may be logged.");
            Debug.Log($"[ItemInventoryUIChecks] {assertions} owned-list, count/removal, notification, lifecycle and saved-layout assertions passed.");
            Exit(0);
        }
        catch (Exception exception) { Debug.LogException(exception); Exit(1); }
    }

    private static void Cases()
    {
        var run = Object.FindFirstObjectByType<SurvivalRunController>();
        inventory = run.Player.GetComponent<PlayerItemInventory>();
        var spawner = Object.FindFirstObjectByType<SpawnDirector>();
        spawner.SuspendSpawning = true; spawner.ClearEnemies();
        Clear();
        var alpha = run.GetComponent<AlphaRunController>();
        view = (AlphaSystemView)Field(alpha, "ui");
        var rows = ((Text[])Field(view, "itemRows")).Concat((Text[])Field(view, "attackRows")).Distinct().ToArray();
        var heading = (Text)Field(view, "heading"); var stats = (Text)Field(view, "statsLabel");
        var hierarchy = view.GetComponentsInChildren<Transform>(true).Select(t => t.GetInstanceID()).ToArray();
        var rects = view.GetComponentsInChildren<RectTransform>(true);
        var buttons = view.GetComponentsInChildren<Button>(true);
        var events = buttons.Select(b => EditorJsonUtility.ToJson(new SerializedEventSnapshot(b))).ToArray();
        Need(rows.Length == 9, "Use the existing five item and four attack Text rows.");
        Need(ObserverCount() == 0, "Inactive saved pages must not subscribe.");
        alpha.OpenPage("inventory");
        // Let the saved CanvasScaler resolve its screen/camera-driven root geometry.
        Canvas.ForceUpdateCanvases();
        var geometry = rects.Select(RectState).ToArray();
        Need(ObserverCount() == 1 && Visible(rows).Length == 0 && heading.text.Contains("보유 없음"), "Empty inventory must show no catalogue or zero-count entries.");

        var outside = Item("outside-catalogue", "외부 획득품", 2);
        Need(!run.Definition.levelRewards.Contains(outside), "Fixture must be outside the reward catalogue.");
        var beforeStats = stats.text;
        Need(inventory.TryAcquire(outside, null, out var a), "Acquire the first source of an outside-catalogue definition.");
        Need(inventory.TryAcquire(outside, null, out var b), "Acquire the second source of the same definition.");
        Need(a.SourceId != b.SourceId && a.DefinitionKey == b.DefinitionKey, "Fixture must exercise source identity versus grouping identity.");
        Need(Visible(rows).Length == 1 && Visible(rows)[0].text.Contains("외부 획득품 ×2"), "Outside-catalogue acquisitions must group as one row with count two.");
        Need(stats.text != beforeStats, "Committed item changes must also refresh displayed stats.");
        Need(inventory.RemoveSource(a.SourceId) && Visible(rows).Single().text.Contains("×1"), "Two-to-one removal must immediately update the visible count.");
        Need(inventory.RemoveSource(b.SourceId) && Visible(rows).Length == 0 && rows.All(t => t.text == ""), "Final removal must hide and clear zero-count rows.");

        var multi = Asset<AttackRecipeModifier>("Assets/Data/CombatExamples/Item_Multishot.asset");
        var mixed = Item("mixed-owned", "복합 획득품", 1);
        Set(mixed, "attackModifiers", new[] { multi });
        Need(inventory.TryAcquire(mixed, null, out var mixedSource), "Acquire a source with stat and attack contributions.");
        Need(Visible(rows).Length == 1 && Visible(rows)[0].text.Contains("복합 획득품 ×1"), "Mixed contributions must render one definition, not two category rows.");
        Need(inventory.TryAcquire(null, multi, out var legacy), "Acquire an independently owned legacy attack source.");
        Need(Visible(rows).Length == 2 && Visible(rows).All(t => t.text.Contains("×1")), "Legacy attack source and mixed definition must remain two distinct owned definitions, not contribution totals.");
        Need(inventory.RemoveSource(legacy.SourceId) && inventory.RemoveSource(mixedSource.SourceId), "Remove both contribution fixtures.");

        var sameA = Item("same-name-a", "같은 이름", 0); var sameB = Item("same-name-b", "같은 이름", 0);
        Need(inventory.TryAcquire(sameA, null, out _) && inventory.TryAcquire(sameB, null, out _), "Acquire distinct IDs with the same name.");
        Need(Visible(rows).Length == 2 && Visible(rows).All(t => t.text.Contains("×1")), "Display names must not be used as grouping identity.");
        Clear();

        view.Show("settings"); Need(ObserverCount() == 0, "Changing away from equipment must unsubscribe.");
        Need(inventory.TryAcquire(outside, null, out var hidden), "Acquire while equipment is closed.");
        view.Show("inventory"); view.Show("inventory");
        Need(ObserverCount() == 1 && Visible(rows).Single().text.Contains("×1"), "Reopening/repeated Show must refresh and retain exactly one subscription.");
        view.Hide(); var closedText = rows.Select(t => t.text).ToArray();
        Need(ObserverCount() == 0 && inventory.RemoveSource(hidden.SourceId) && rows.Select(t => t.text).SequenceEqual(closedText), "Hidden views must not react to inventory notifications.");
        view.Show("inventory"); Need(Visible(rows).Length == 0 && ObserverCount() == 1, "Reopen must discard stale hidden text and rebind once.");
        view.enabled = false; Need(ObserverCount() == 0, "Component disable must unsubscribe.");
        Need(inventory.TryAcquire(outside, null, out _), "Acquire while the view component is disabled.");
        view.enabled = true;
        Need(ObserverCount() == 1 && Visible(rows).Single().text.Contains("×1"), "Re-enable must refresh owned data and rebind once.");
        Clear();

        for (int i = 0; i < rows.Length + 1; i++) Need(inventory.AddItem(Item("capacity-" + i, "보유품 " + i, 0)), "Acquire capacity fixture.");
        Need(Visible(rows).Length == rows.Length && heading.text.Contains($"{rows.Length}/{rows.Length + 1}종 표시"), "Overflow must explicitly disclose displayed/owned definition counts within the saved heading.");
        Canvas.ForceUpdateCanvases();
        Need(view.GetComponentsInChildren<Transform>(true).Select(t => t.GetInstanceID()).SequenceEqual(hierarchy), "Inventory updates must retain the exact saved UI objects.");
        Need(rects.Select(RectState).SequenceEqual(geometry), "Anchors, positions, sizes and scale must remain unchanged.");
        Need(buttons.Select(b => EditorJsonUtility.ToJson(new SerializedEventSnapshot(b))).SequenceEqual(events), "Inspector button events must remain unchanged.");
        Capture();
    }

    [Serializable]
    private sealed class SerializedEventSnapshot
    {
        public string[] methods;
        public int[] targets;
        public SerializedEventSnapshot(Button button)
        {
            methods = Enumerable.Range(0, button.onClick.GetPersistentEventCount()).Select(button.onClick.GetPersistentMethodName).ToArray();
            targets = Enumerable.Range(0, button.onClick.GetPersistentEventCount()).Select(i => button.onClick.GetPersistentTarget(i)?.GetInstanceID() ?? 0).ToArray();
        }
    }
    private static string RectState(RectTransform rect) => $"{rect.GetInstanceID()}:{rect.anchorMin:R}:{rect.anchorMax:R}:{rect.pivot:R}:{rect.anchoredPosition:R}:{rect.sizeDelta:R}:{rect.localScale:R}:{rect.localRotation:R}";
    private static Text[] Visible(Text[] rows) => rows.Where(t => t.gameObject.activeSelf).ToArray();
    private static int ObserverCount()
    {
        var handlers = (Action)typeof(PlayerItemInventory).GetField("Changed", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(inventory);
        return handlers == null ? 0 : handlers.GetInvocationList().Count(d => ReferenceEquals(d.Target, view));
    }
    private static void Clear() { foreach (var item in inventory.Items.ToArray()) Need(inventory.RemoveSource(item.SourceId), "Fixture source must remove cleanly."); }
    private static ItemDefinition Item(string id, string title, float power)
    {
        var item = ScriptableObject.CreateInstance<ItemDefinition>(); fixtures.Add(item);
        Set(item, "id", id); Set(item, "displayName", title); Set(item, "description", "획득 인벤토리 표시");
        Set(item, "modifiers", new[] { new ItemStatModifier { stat = StatKey.AttackPower, type = ModifierType.BaseFlat, amount = power } });
        return item;
    }
    private static T Asset<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path);
    private static object Field(object owner, string name) => owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(owner);
    private static void Set(object owner, string name, object value) => owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(owner, value);
    private static void Need(bool value, string message) { assertions++; if (!value) throw new InvalidOperationException(message); }
    private static void OnLog(string message, string stack, LogType type) { if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) errors = true; }
    private static void Capture()
    {
        Canvas.ForceUpdateCanvases(); var camera = Camera.main;
        var target = new RenderTexture(1280, 720, 24); var previous = camera.targetTexture; var active = RenderTexture.active;
        var image = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        try { camera.targetTexture = target; camera.Render(); RenderTexture.active = target; image.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); image.Apply(); File.WriteAllBytes("Logs/ItemInventoryUI.png", image.EncodeToPNG()); }
        finally { camera.targetTexture = previous; RenderTexture.active = active; target.Release(); Object.Destroy(target); Object.Destroy(image); }
    }
    private static void Exit(int code)
    {
        EditorApplication.update -= Tick; Application.logMessageReceived -= OnLog;
        if (view != null) view.Hide();
        if (inventory != null) foreach (var item in inventory.Items.ToArray()) inventory.RemoveSource(item.SourceId);
        foreach (var fixture in fixtures) if (fixture != null) Object.DestroyImmediate(fixture);
        BatchCheckGuard.Finish(Key, code);
    }
}
