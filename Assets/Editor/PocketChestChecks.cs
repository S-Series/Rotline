using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// Play Mode checks for the locked pocket chests of the saved CorruptionExpedition scene.
// Unity.exe -batchmode -projectPath <path> -executeMethod PocketChestChecks.RunBatch -logFile <log>
[InitializeOnLoad]
public static class PocketChestChecks
{
    private const string Key = "Rotline.PocketChestChecks";
    private const int Seed = 16; // a seed whose terrain has pockets
    private static int phase, checks;
    private static double next;
    private static bool errors;
    private static string firstError;

    static PocketChestChecks()
    {
        if (!SessionState.GetBool(Key, false)) return;
        BatchCheckGuard.RestoreProfile();
        Application.logMessageReceived += OnLog;
        EditorApplication.update += Update;
        next = EditorApplication.timeSinceStartup + 1;
    }

    public static void RunBatch() => BatchCheckGuard.Run(Key, 150, () =>
    {
        BatchCheckGuard.Menu();
        EditorApplication.isPlaying = true;
    });

    private static void Update()
    {
        if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup < next) return;
        try
        {
            if (phase++ == 0)
            {
                AlphaSession.Begin(0, false, Seed);
                SceneManager.LoadScene(ExpeditionScene.CorruptionSceneName);
                next = EditorApplication.timeSinceStartup + 1.25;
                return;
            }

            var run = Object.FindFirstObjectByType<SurvivalRunController>();
            Need(run != null && run.Expedition != null && run.Expedition.OpenField && run.IsRunning, "The saved corruption scene starts an open-field run.");
            var rewards = Object.FindFirstObjectByType<PocketChestRewards>();
            var spawner = Object.FindFirstObjectByType<SpawnDirector>();
            var alpha = run.GetComponent<AlphaRunController>();
            var map = run.Expedition.Map;
            var terrain = map.GetComponent<ExpeditionRandomTerrain>();
            Need(rewards != null && terrain != null, "The scene has saved pocket chest rewards on generated terrain.");
            var template = (PocketChest)new SerializedObject(rewards).FindProperty("chestTemplate").objectReferenceValue;
            var guardEnemy = (EnemyDefinition)new SerializedObject(rewards).FindProperty("guardEnemy").objectReferenceValue;
            Need(template != null && !template.gameObject.activeSelf && guardEnemy != null && guardEnemy.Prefab != null,
                "The chest template is saved inactive and a guard enemy is assigned.");

            spawner.SuspendSpawning = true;
            spawner.ClearEnemies();
            run.Player.GetComponent<PlayerMovement>().enabled = false;
            run.Player.GetComponent<Rigidbody2D>().linearVelocity = Vector2.zero;
            run.Health.GrantInvulnerability(100000f);
            Vector2 home = map.StartPosition;
            Move(run, home);
            Tick(run, .1f);

            // Placement follows the terrain's pockets.
            Debug.Log($"[PocketChestChecks] seed {Seed}: {terrain.Pockets.Count} pockets, {rewards.Chests.Count} chests.");
            Need(terrain.Pockets.Count > 0, "This seed's terrain has pockets (retune pocketNeckWidth or pick another seed if generation changed).");
            Need(rewards.Chests.Count > 0 && rewards.Chests.Count <= terrain.Pockets.Count, "Chests stand in pockets only.");
            for (int i = 0; i < rewards.Chests.Count; i++)
            {
                var placed = rewards.Chests[i];
                Vector2 at = placed.transform.position;
                bool inPocket = false;
                foreach (var pocket in terrain.Pockets) inPocket |= (pocket.Center - at).sqrMagnitude < .0001f;
                Need(inPocket && placed.gameObject.activeSelf && placed.State == PocketChestState.Locked && !placed.HasGuard,
                    "A chest starts locked at a pocket center, with no guard yet.");
                Need(map.IsReachable(at) && Vector2.Distance(at, home) >= rewards.AnchorClearance, "A chest is reachable and away from the start.");
                for (int j = 0; j < i; j++)
                    Need(Vector2.Distance(at, rewards.Chests[j].transform.position) >= rewards.MinimumSpacing, "Chests keep their spacing.");
            }
            Need(spawner.ActiveCount == 0, "No guard appears while the player is far away.");

            // The guard appears when the player comes near and keeps the chest locked.
            var chest = rewards.Chests[0];
            Vector2 spot = chest.transform.position;
            Move(run, spot + Vector2.right * (rewards.WakeDistance - 1));
            Tick(run, .1f);
            Need(chest.HasGuard && chest.Guard.Definition == guardEnemy && spawner.ActiveCount == 1, "Coming near wakes one guard.");
            Need(Vector2.Distance(chest.Guard.transform.position, spot) <= 3f, "The guard stands by the chest.");
            Tick(run, .1f);
            Need(spawner.ActiveCount == 1, "A chest has one guard at a time.");
            Move(run, spot);
            Tick(run, .1f);
            Need(chest.State == PocketChestState.Locked && rewards.Opened == 0, "A guarded chest does not open.");
            Capture(run);

            // A guard that vanishes without dying (cleared enemies) does not unlock anything.
            spawner.ClearEnemies();
            Need(!chest.HasGuard && chest.State == PocketChestState.Locked, "A cleared guard leaves the chest locked.");
            Tick(run, .1f);
            Need(chest.HasGuard && spawner.ActiveCount == 1, "A new guard takes its place.");

            // Killing the guard unlocks; walking up opens and pays once.
            Move(run, spot + Vector2.right * 6);
            chest.Guard.TakeDamage(float.MaxValue);
            Need(chest.State == PocketChestState.Unlocked && !chest.HasGuard, "Killing the guard unlocks the chest.");
            Tick(run, .1f);
            Need(chest.State == PocketChestState.Unlocked, "An unlocked chest waits for the player.");
            int coins = alpha.Coins;
            Move(run, spot);
            Tick(run, .1f);
            Need(chest.State == PocketChestState.Opened && !chest.gameObject.activeSelf && rewards.Opened == 1, "Walking up opens the chest.");
            Need(alpha.Coins == coins + 20, $"The chest pays 20 coins ({alpha.Coins - coins}).");
            Need(run.State == SurvivalRunState.ChoosingReward && run.Choices.Count > 0, "The chest offers a treasure choice.");
            Need(run.ChooseReward(0) && run.State == SurvivalRunState.Running, "Choosing resumes the run.");
            Tick(run, .1f);
            Need(rewards.Opened == 1 && alpha.Coins == coins + 20 && spawner.ActiveCount == 0, "An opened chest is finished.");
            for (int i = 1; i < rewards.Chests.Count; i++)
                Need(rewards.Chests[i].State == PocketChestState.Locked, "The other chests stay locked.");

            Need(!errors, "No Unity runtime errors: " + firstError);
            Finish(0);
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            Finish(1);
        }
    }

    // A picture of a guarded chest for review; never fails the check.
    private static void Capture(SurvivalRunController run)
    {
        try
        {
            var camera = Camera.main;
            camera.transform.position = new Vector3(run.Player.transform.position.x, run.Player.transform.position.y, camera.transform.position.z);
            var texture = new RenderTexture(1280, 720, 24);
            camera.targetTexture = texture;
            camera.Render();
            RenderTexture.active = texture;
            var image = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            image.Apply();
            camera.targetTexture = null;
            RenderTexture.active = null;
            Directory.CreateDirectory("Logs");
            File.WriteAllBytes("Logs/pocket-chest.png", image.EncodeToPNG());
        }
        catch (Exception exception) { Debug.LogWarning("Capture skipped: " + exception.Message); }
    }

    private static void Tick(SurvivalRunController run, float delta)
        => ((Action<float>)typeof(ExpeditionRun).GetField("ActiveTick", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(run.Expedition))?.Invoke(delta);

    private static void Move(SurvivalRunController run, Vector2 position)
    {
        run.Player.transform.position = position;
        Physics2D.SyncTransforms();
    }

    private static void Need(bool pass, string message) { checks++; if (!pass) throw new InvalidOperationException(message); }
    private static void OnLog(string message, string stack, LogType type)
    {
        // Editor search indexing fails on its own in batch mode.
        if ((stack == null || !stack.Contains("UnityEditor.Search")) && type is LogType.Error or LogType.Exception or LogType.Assert)
        {
            errors = true;
            firstError ??= message;
        }
    }
    private static void Finish(int code)
    {
        EditorApplication.update -= Update;
        Application.logMessageReceived -= OnLog;
        Debug.Log($"[PocketChestChecks] {checks} assertions, exit {code}.");
        BatchCheckGuard.Finish(Key, code);
    }
}
