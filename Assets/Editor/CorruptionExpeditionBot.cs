using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// A crude autopilot for the saved corruption expedition. It plays up to ten minutes at 5x and logs the run every
// 30 seconds, so tuning has numbers to look at. It is a pacing sample, not a check: only runtime errors fail it,
// and the bot neither dodges nor shops, so read its results as a floor.
// Unity.exe -batchmode -projectPath <path> -executeMethod CorruptionExpeditionBot.RunCamp -logFile <log>
//   RunCamp      stays in the sanctuary and fights what comes
//   RunRoam      walks to the nearest core, comes home when hurt (never cleanses: aimed purification is a mode it does not use)
//   RunRoamWalk  the same with walk-over purification, so it cleans the ground it walks on
//   RunLong      RunRoamWalk that is healed to full whenever it drops under 30% ("refills"), so the whole ten minutes get measured
[InitializeOnLoad]
public static class CorruptionExpeditionBot
{
    private const string Key = "Rotline.CorruptionExpeditionBot";
    private const float Seconds = 600f, LogEvery = 30f;
    private static int phase;
    private static double next;
    private static float nextLog, stuckClock, sidestepUntil;
    private static Vector2 stuckFrom, sidestep;
    private static bool errors, pictured;
    private static int refills;
    private const float PictureAt = 150f;
    // Damage taken since the last log line, by enemy.
    private static readonly System.Collections.Generic.SortedDictionary<string, float> hurt = new();

    static CorruptionExpeditionBot()
    {
        if (!SessionState.GetBool(Key, false)) return;
        BatchCheckGuard.RestoreProfile();
        Application.logMessageReceived += OnLog;
        EditorApplication.update += Update;
        next = EditorApplication.timeSinceStartup + 1;
    }

    public static void RunCamp() => Begin("camp");
    public static void RunRoam() => Begin("roam");
    public static void RunRoamWalk() => Begin("roam-walk");
    public static void RunLong() => Begin("roam-walk-long");
    // The same bots against the density before 2026-12-12 (base rate 1, no ramp, no surges), for comparison.
    public static void RunCampOld() => Begin("camp-old");
    public static void RunRoamOld() => Begin("roam-old");

    private static void Begin(string mode) => BatchCheckGuard.Run(Key, 600, () =>
    {
        SessionState.SetString(Key + ".Mode", mode);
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
                AlphaSession.Begin(0, false, 42);
                SceneManager.LoadScene(ExpeditionScene.CorruptionSceneName);
                next = EditorApplication.timeSinceStartup + 1.25;
                return;
            }
            string mode = SessionState.GetString(Key + ".Mode", "camp");
            var run = Object.FindFirstObjectByType<SurvivalRunController>();
            var expedition = run.GetComponent<CorruptionExpedition>();
            var player = run.Player;
            if (phase == 2)
            {
                player.GetComponent<PlayerMovement>().enabled = false; // the bot drives the body itself
                if (mode.StartsWith("roam-walk")) player.GetComponent<PlayerPurificationController>().Variant = PurificationVariant.WalkOver;
                if (mode.EndsWith("-old"))
                    foreach (var (name, value) in new (string, object)[] { ("baseSpawnRate", 1f), ("spawnRatePerMinute", 0f), ("surgeInterval", 0f) })
                        typeof(CorruptionExpedition).GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(expedition, value);
                run.Health.Damaged += result =>
                {
                    string by = result.Context.Source is EnemyActor actor && actor.Definition != null ? actor.Definition.EnemyId : result.Context.Kind.ToString();
                    hurt[by] = (hurt.TryGetValue(by, out float sum) ? sum : 0) + result.Damage;
                };
                Time.timeScale = 5f;
            }
            if (run.State == SurvivalRunState.ChoosingReward) run.ChooseReward(0);
            if (mode.EndsWith("-long") && run.Health.Current < run.Health.Maximum * .3f) { run.Health.Heal(run.Health.Maximum); refills++; }
            bool over = run.State == SurvivalRunState.Lost || run.Elapsed >= Seconds;
            if (over || run.Elapsed >= nextLog)
            {
                nextLog += LogEvery;
                var status = player.GetComponent<PlayerCorruptionStatus>();
                Debug.Log($"[Bot {mode}] t={run.Elapsed:0} hp={run.Health.Current:0}/{run.Health.Maximum:0} kills={run.Kills} " +
                    $"coins={run.GetComponent<AlphaRunController>().Coins} cores={expedition.CoresDestroyed} live={expedition.LiveCores} " +
                    $"sanctuary={expedition.SanctuaryRadius:0.0} enemies={Object.FindFirstObjectByType<SpawnDirector>().ActiveCount} " +
                    $"gauge={status.Corruption:0} phase={run.Expedition.Phase} items={run.Acquired.Count}" + (refills > 0 ? $" refills={refills}" : "") + (over ? $" END {run.State}" : "") +
                    (hurt.Count > 0 ? " hurt by " + string.Join(", ", hurt.Select(entry => $"{entry.Key} {entry.Value:0}")) : ""));
                hurt.Clear();
            }
            if (!pictured && run.Elapsed >= PictureAt && run.State == SurvivalRunState.Running)
            {
                pictured = true;
                Picture($"Logs/corruption-expedition-bot-{mode}.png");
            }
            if (over)
            {
                if (errors) throw new InvalidOperationException("The bot run logged a runtime error.");
                Finish(0);
                return;
            }
            if (run.State == SurvivalRunState.Running) Steer(run, expedition, mode.StartsWith("roam"));
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            Finish(1);
        }
    }

    private static void Steer(SurvivalRunController run, CorruptionExpedition expedition, bool roam)
    {
        var body = run.Player.GetComponent<Rigidbody2D>();
        Vector2 position = body.position, home = expedition.Sanctuary.transform.position;
        var enemy = Object.FindObjectsByType<EnemyActor>(FindObjectsSortMode.None)
            .Where(e => e.isActiveAndEnabled && !e.IsDead && e.GetComponent<CorruptionCore>() == null)
            .OrderBy(e => ((Vector2)e.transform.position - position).sqrMagnitude).FirstOrDefault();
        var core = expedition.Cores.Where(c => c.Alive)
            .OrderBy(c => ((Vector2)c.transform.position - position).sqrMagnitude).FirstOrDefault();
        bool hurt = run.Health.Current < run.Health.Maximum * .3f;

        Vector2 goal = home, aim = enemy != null ? (Vector2)enemy.transform.position : position + Vector2.right;
        if (roam && core != null && !hurt)
        {
            goal = core.transform.position;
            // Hit the core once the escorts are not in its face.
            if ((goal - position).magnitude < 4f && (enemy == null || ((Vector2)enemy.transform.position - position).magnitude > 1.5f)) aim = goal;
        }
        Vector2 move = goal - position;
        float stop = goal == home ? 3f : 2.2f;
        move = move.magnitude > stop ? move.normalized : Vector2.zero;
        // Nothing to walk to: step up to an enemy that hangs back out of reach (shooters hold 4 to 6 away).
        if (move == Vector2.zero && enemy != null && (aim - position).magnitude > 2.6f && (aim - home).magnitude < 10f) move = (aim - position).normalized;
        // Keep the nearest enemy at sword's length: the sword reaches 3, most enemies strike within 1.4.
        if (enemy != null && (aim - position).magnitude < 2f && aim != goal) move = (move + (position - aim).normalized * 1.5f).normalized;

        // Walking into a rock: after a second without progress, slide sideways for a moment.
        if (move != Vector2.zero && run.Elapsed - stuckClock > 1f)
        {
            if ((position - stuckFrom).magnitude < .5f)
            {
                sidestep = new Vector2(-move.y, move.x) * (UnityEngine.Random.value < .5f ? 1 : -1);
                sidestepUntil = run.Elapsed + .8f;
            }
            stuckClock = run.Elapsed;
            stuckFrom = position;
        }
        if (run.Elapsed < sidestepUntil) move = sidestep;
        body.linearVelocity = move * run.Player.Stats.MoveSpeed;

        var mouse = Mouse.current ?? InputSystem.AddDevice<Mouse>();
        InputSystem.QueueStateEvent(mouse, new MouseState { position = Camera.main.WorldToScreenPoint(aim) });
    }

    // What the player sees at that moment, for a look at density and the sanctuary's edge.
    private static void Picture(string path)
    {
        var camera = Camera.main;
        var texture = new RenderTexture(1280, 720, 24);
        camera.targetTexture = texture;
        camera.Render();
        RenderTexture.active = texture;
        var image = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
        camera.targetTexture = null;
        RenderTexture.active = null;
        System.IO.File.WriteAllBytes(path, image.EncodeToPNG());
        Object.Destroy(texture);
        Object.Destroy(image);
    }

    private static void OnLog(string message, string stack, LogType type)
    {
        if ((stack == null || !stack.Contains("UnityEditor.Search")) && type is LogType.Error or LogType.Exception or LogType.Assert) errors = true;
    }

    private static void Finish(int code)
    {
        EditorApplication.update -= Update;
        Application.logMessageReceived -= OnLog;
        BatchCheckGuard.Finish(Key, code);
    }
}
