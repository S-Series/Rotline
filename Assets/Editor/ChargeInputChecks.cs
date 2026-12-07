using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// Input regression fixtures, NOT evidence of a normal playthrough. No assets are installed/saved.
// Only public state transitions are arranged; action edges always enter via real InputSystem devices.
[InitializeOnLoad]
public static class ChargeInputChecks
{
    const string Key = "Rotline.ChargeInputChecks";
    static readonly string[] Cases = { "Q/E while held", "Pause/held resume", "Release while paused",
        "Reward selection", "Inventory return", "Shop return", "Victory/restart", "Death/restart",
        "Restart while held", "Automatic modes and aim", "Simultaneous press and E",
        "Active body/pause", "Active body/reward", "Active body/inventory", "Active body/shop",
        "Active body/victory", "Active body/death" };
    static readonly Stack<IEnumerator> steps = new();
    static readonly List<string> results = new();
    static int index, shots, assertions, failures, indexingErrors;
    static double next;
    static bool caseActive, gameErrors;
    static bool held;
    static Vector2 aim;
    static SurvivalRunController run;
    static PlayerCombatController combat;
    static WeaponAttackRuntime weapon;
    static EnemyActor victim;
    static Mouse mouse;
    static Keyboard keyboard;
    static InputSettings originalSettings;

    static ChargeInputChecks()
    {
        if (!SessionState.GetBool(Key, false)) return;
        BatchCheckGuard.RestoreProfile();
        next = EditorApplication.timeSinceStartup + 3;
        Application.logMessageReceived += OnLog;
        EditorApplication.update += Tick;
    }

    public static void RunBatch()
    {
        BatchCheckGuard.Run(Key, 240, () =>
        {
            BatchCheckGuard.Gameplay(); BatchCheckGuard.Menu();
            EditorApplication.isPlaying = true;
        });
    }

    static void OnLog(string message, string trace, LogType type)
    {
        if (trace.Contains("UnityEditor.Search.SearchDatabase")) { indexingErrors++; return; }
        if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) gameErrors = true;
    }

    static void Tick()
    {
        if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup < next) return;
        try
        {
            if (mouse == null)
            {
                originalSettings = InputSystem.settings;
                InputSystem.settings = Object.Instantiate(originalSettings);
                InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                mouse = InputSystem.AddDevice<Mouse>(); keyboard = InputSystem.AddDevice<Keyboard>();
                Debug.Log("[ChargeInput] Fixtures suppress spawns and use an inert durable target. Rewards, pages, victory/death/restart are arranged for regression coverage; this is not normal-play evidence.");
            }
            if (!caseActive)
            {
                if (index == Cases.Length) { Finish(); return; }
                caseActive = true;
                steps.Push(Scenario());
            }
            if (steps.Count == 0) { Complete(true, ""); return; }
            var step = steps.Peek();
            if (!step.MoveNext()) { (steps.Pop() as IDisposable)?.Dispose(); return; }
            if (step.Current is IEnumerator child) steps.Push(child);
            else if (step.Current is float delay) next = EditorApplication.timeSinceStartup + delay;
        }
        catch (Exception exception) { Complete(false, exception.Message); }
    }

    static IEnumerator Scenario()
    {
        yield return Prepare();
        if (index == 9) { yield return AutomaticModes(); yield break; }
        if (index >= 11) { yield return ActiveBodyInterruption(index - 11); yield break; }
        if (index == 10)
        {
            Input(true, UnityEngine.InputSystem.Key.E); yield return .3f;
            Require(run.Player.GetComponent<PlayerModeController>().CurrentMode == PlayerMode.Purification, "Same-frame E must win over primary start.");
            NoShot("same-frame press/E");
            yield return Tap(UnityEngine.InputSystem.Key.Q);
            NoShot("same-frame cancellation must wait for release");
            Input(false); yield return .2f;
            yield return FreshShot();
            yield break;
        }
        yield return StartCharge();
        if (index == 0)
        {
            yield return Tap(KeyCodeForMode(false));
            Require(run.Player.GetComponent<PlayerModeController>().CurrentMode == PlayerMode.Purification, "E must select purification.");
            NoShot("E cancels charging");
            yield return Tap(UnityEngine.InputSystem.Key.Q);
            Require(run.Player.GetComponent<PlayerModeController>().CurrentMode == PlayerMode.Combat, "Q must select combat.");
            NoShot("Q while held must not restart charge");
            Input(false); yield return .2f;
            NoShot("release after mode cancellation must not fire");
            yield return FreshShot();
            // The valid shot is still alive when E is pressed: mode changes must clear it.
            yield return Tap(UnityEngine.InputSystem.Key.E);
            Require(BodyCount == 0, "Mode change must remove remaining attack bodies.");
            float afterHit = victim.CurrentHealth;
            yield return .3f;
            Require(victim.CurrentHealth == afterHit, "Canceled bodies must not deal later damage.");
            yield break;
        }
        if (index == 1 || index == 2)
        {
            yield return Tap(UnityEngine.InputSystem.Key.Escape);
            Require(run.State == SurvivalRunState.Paused, "Escape must pause through the Global input map.");
            NoShot("pause cancellation");
            if (index == 2) { Input(false); yield return .2f; }
            yield return Tap(UnityEngine.InputSystem.Key.Escape);
            Require(run.IsRunning, "Escape must resume.");
            NoShot(index == 1 ? "held resume must await a new press" : "release while paused must not fire on resume");
        }
        else if (index == 3)
        {
            run.QueueReward(false); yield return .2f;
            Require(run.State == SurvivalRunState.ChoosingReward, "Reward fixture must open selection.");
            NoShot("reward cancellation");
            var options = new SerializedObject(run.GetComponent<SurvivalRunHUD>()).FindProperty("options");
            yield return Click((Button)options.GetArrayElementAtIndex(0).objectReferenceValue);
            Require(run.IsRunning, "Real pointer click must select a reward and resume.");
            NoShot("reward return must not leak pointer input into a charge");
        }
        else if (index == 4 || index == 5)
        {
            run.GetComponent<AlphaRunController>().OpenPage(index == 4 ? "inventory" : "shop");
            yield return .2f;
            Require(run.State == SurvivalRunState.SystemMenu, "System/shop fixture must pause.");
            NoShot("system/shop cancellation");
            var view = Object.FindFirstObjectByType<AlphaSystemView>(FindObjectsInactive.Include);
            yield return Click((Button)new SerializedObject(view).FindProperty("backButton").objectReferenceValue);
            Require(run.IsRunning, "Real pointer click on Back must resume.");
            NoShot("system/shop return must not leak pointer input into a charge");
        }
        else
        {
            if (index == 6) run.Finish(true);
            else if (index == 7) Require(run.Health.TakeDamage(float.MaxValue), "Death fixture must apply lethal damage.");
            if (index != 8)
            {
                yield return .2f;
                Require(run.State == (index == 6 ? SurvivalRunState.Won : SurvivalRunState.Lost), "Terminal state must be reached.");
                NoShot("terminal cancellation");
                yield return Click((Button)new SerializedObject(run.GetComponent<SurvivalRunHUD>()).FindProperty("restart").objectReferenceValue);
            }
            else run.Restart();
            var previousWeapon = weapon;
            yield return 2f;
            Require(previousWeapon.IsDisposed && !previousWeapon.IsCharging, "Restart must dispose the old charge runtime.");
            yield return BindFixture();
            NoShot("restart must have no old charge or attack bodies");
        }
        Input(false); yield return .2f;
        NoShot("release after interruption must not fire");
        yield return FreshShot();
    }

    static IEnumerator ActiveBodyInterruption(int interruption)
    {
        yield return FreshShot();
        Require(BodyCount > 0, "Interruption fixture must start with a real live attack body.");
        if (interruption == 0) Input(false, UnityEngine.InputSystem.Key.Escape);
        else if (interruption == 1) run.QueueReward(false);
        else if (interruption == 2 || interruption == 3)
            run.GetComponent<AlphaRunController>().OpenPage(interruption == 2 ? "inventory" : "shop");
        else if (interruption == 4) run.Finish(true);
        else Require(run.Health.TakeDamage(float.MaxValue), "Active-body death fixture must apply lethal damage.");
        yield return .08f;
        Require(!run.IsRunning && !weapon.IsCharging && BodyCount == 0 && shots == 1,
            "The interruption must remove a live body before its natural lifetime ends, without another shot.");
        float healthAfterCancellation = victim.CurrentHealth;
        Input(false); yield return .2f;
        if (interruption == 0) yield return Tap(UnityEngine.InputSystem.Key.Escape);
        else if (interruption == 1)
        {
            var options = new SerializedObject(run.GetComponent<SurvivalRunHUD>()).FindProperty("options");
            yield return Click((Button)options.GetArrayElementAtIndex(0).objectReferenceValue);
        }
        else if (interruption == 2 || interruption == 3)
        {
            var view = Object.FindFirstObjectByType<AlphaSystemView>(FindObjectsInactive.Include);
            yield return Click((Button)new SerializedObject(view).FindProperty("backButton").objectReferenceValue);
        }
        if (interruption < 4) Require(run.IsRunning, "Returning from the interruption must resume.");
        yield return .35f;
        Require(BodyCount == 0 && shots == 1 && victim.CurrentHealth == healthAfterCancellation,
            "Canceled attack bodies must stay removed and deal no later damage, including after resume.");
    }

    // Returns a real keyboard key; no private action events are invoked anywhere in this suite.
    static UnityEngine.InputSystem.Key KeyCodeForMode(bool combatMode) => combatMode ? UnityEngine.InputSystem.Key.Q : UnityEngine.InputSystem.Key.E;

    static IEnumerator Prepare()
    {
        Input(false);
        AlphaSession.Begin(0, false, 41016);
        SceneManager.LoadScene("Gameplay");
        yield return 1.2f;
        yield return BindFixture();
    }

    static IEnumerator BindFixture()
    {
        run = Object.FindFirstObjectByType<SurvivalRunController>();
        Require(run != null && run.IsRunning, "Fresh Gameplay must be running.");
        var spawner = Object.FindFirstObjectByType<SpawnDirector>();
        spawner.SuspendSpawning = true; spawner.ClearEnemies();
        combat = run.Player.GetComponent<PlayerCombatController>();
        combat.EquipWeapon(AssetDatabase.LoadAssetAtPath<WeaponAttackDefinition>("Assets/Data/CombatExamples/Weapon_ChargedBeam.asset"));
        weapon = Runtime(); shots = 0; weapon.AttackActiveStarted += CountShot;
        aim = (Vector2)run.Player.transform.position + Vector2.right * 2;
        var navigation = Object.FindFirstObjectByType<NavigationService>();
        Require(navigation.IsWalkable(aim), "Fixture needs a walkable target position.");
        // Keep the sentinel outside encounter pools: closing a shop intentionally clears those.
        var enemyDefinition = AlphaSession.Catalog.enemies[0];
        victim = Object.Instantiate(enemyDefinition.Prefab, aim, Quaternion.identity);
        victim.Initialize(enemyDefinition, run.Player.transform, navigation);
        victim.ScaleDifficulty(100f, 1f);
        var offense = victim.GetComponent<AlphaEnemyOffense>(); if (offense != null) offense.enabled = false;
        var body = victim.GetComponent<Rigidbody2D>();
        if (body != null) { body.linearVelocity = Vector2.zero; body.constraints = RigidbodyConstraints2D.FreezeAll; }
        Input(held);
        while (Time.time < weapon.NextAttackTime) yield return .05f;
        yield return .15f;
        victimHealth = victim.CurrentHealth;
    }

    static float victimHealth;
    static int BodyCount => weapon is ModularWeaponAttackRuntime modular ? modular.ActiveBodyCount : 0;
    static WeaponAttackRuntime Runtime() => (WeaponAttackRuntime)typeof(PlayerCombatController).GetField("weaponRuntime", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(combat);
    static void CountShot(AttackSnapshot snapshot) { shots++; }

    static IEnumerator StartCharge()
    {
        Input(false); yield return .15f;
        Input(true); yield return .45f;
        Require(weapon.IsCharging && shots == 0, "A real mouse press/hold must charge without firing.");
        Require(victim.CurrentHealth == victimHealth, "Holding alone must not deal damage.");
    }

    static void NoShot(string label)
    {
        Require(!weapon.IsCharging && shots == 0 && BodyCount == 0 && victim.CurrentHealth == victimHealth,
            label + $" (state={run.State}, held={held}, charging={weapon.IsCharging}, shots={shots}, bodies={BodyCount}, health={victim.CurrentHealth}/{victimHealth}).");
    }

    static IEnumerator FreshShot()
    {
        Input(false); yield return .15f;
        Input(true); yield return 1.1f;
        Require(weapon.IsCharging && shots == 0, "A fresh valid press must recover charging.");
        Input(false); yield return .12f;
        Require(!weapon.IsCharging && shots == 1 && BodyCount > 0, "A fresh release must emit exactly one live attack.");
        Require(victim.CurrentHealth < victimHealth, "The valid attack must reach the aimed target and deal damage.");
    }

    static IEnumerator AutomaticModes()
    {
        combat.EquipWeapon(AssetDatabase.LoadAssetAtPath<WeaponAttackDefinition>("Assets/Data/CombatExamples/Weapon_Projectile.asset"));
        weapon = Runtime(); shots = 0;
        var directions = new List<Vector2>();
        weapon.AttackActiveStarted += shot => { shots++; directions.Add(shot.Direction); };
        Input(false); yield return 1.8f;
        Require(shots >= 2 && directions.All(d => d.x > .5f), "Normal attacks must repeat without clicking and aim right.");
        aim = (Vector2)run.Player.transform.position + Vector2.left * 2;
        directions.Clear(); Input(false); yield return 1.2f;
        Require(directions.Count > 0 && directions.All(d => d.x < -.5f), "Mouse movement must redirect automatic attacks left.");
        var field = Object.FindFirstObjectByType<CorruptionField>();
        Require(field.Seed(aim) > 0, "Fixture needs corruption at a reachable left-hand target.");
        yield return Tap(UnityEngine.InputSystem.Key.E);
        int before = shots; yield return 1f;
        Require(shots == before && !field.IsCorrupted(aim), "E must stop normal attacks and automatically purify without clicking.");
        yield return Tap(UnityEngine.InputSystem.Key.Q); yield return 1f;
        Require(shots > before, "Q must restore automatic attacks without clicking.");
    }

    static IEnumerator Tap(UnityEngine.InputSystem.Key key)
    {
        Input(held, key); yield return .12f;
        Input(held); yield return .18f;
    }

    static IEnumerator Click(Button button)
    {
        Require(button != null && button.gameObject.activeInHierarchy && button.interactable, "Authored UI button must be clickable.");
        var rect = (RectTransform)button.transform;
        var canvas = button.GetComponentInParent<Canvas>();
        Vector2 screen = RectTransformUtility.WorldToScreenPoint(canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera,
            rect.TransformPoint(rect.rect.center));
        Pointer(false, screen); yield return .12f;
        Pointer(true, screen); yield return .12f;
        Pointer(false, screen); yield return .3f;
    }

    static void Input(bool down, params UnityEngine.InputSystem.Key[] keys)
    {
        if (mouse == null) return;
        Pointer(down, Camera.main != null ? (Vector2)Camera.main.WorldToScreenPoint(aim) : Vector2.zero, keys);
    }
    static void Pointer(bool down, Vector2 position, params UnityEngine.InputSystem.Key[] keys)
    {
        held = down;
        var state = new MouseState { position = position };
        if (down) state = state.WithButton(MouseButton.Left);
        InputSystem.QueueStateEvent(mouse, state);
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
    }
    static void Require(bool value, string message) { assertions++; if (!value) throw new InvalidOperationException(message); }
    static void Complete(bool passed, string message)
    {
        if (gameErrors) { passed = false; message += " Runtime logged an error."; }
        if (!passed) failures++;
        string line = $"{(passed ? "PASS" : "FAIL")} {Cases[index]}: {message}";
        results.Add(line); Debug.LogWarning("[ChargeInput] " + line);
        while (steps.Count > 0) (steps.Pop() as IDisposable)?.Dispose();
        Input(false); caseActive = false; gameErrors = false; index++;
        next = EditorApplication.timeSinceStartup + .2f;
    }
    static void Finish()
    {
        File.WriteAllLines("Logs/ChargeInputResults.txt", results);
        Debug.Log($"[ChargeInput] {Cases.Length - failures}/{Cases.Length} cases passed; {assertions} assertions; failures={failures}; unrelated SearchDatabase errors={indexingErrors}.");
        Input(false);
        InputSystem.RemoveDevice(mouse); InputSystem.RemoveDevice(keyboard);
        InputSystem.settings = originalSettings;
        EditorApplication.update -= Tick; Application.logMessageReceived -= OnLog;
        BatchCheckGuard.Finish(Key, failures == 0 ? 0 : 1);
    }
}
