using System;
using System.Collections.Generic;
using UnityEngine;

public enum ExpeditionCoreState { Alive, Dropped, Collected }

[DisallowMultipleComponent]
public sealed class ExpeditionRun : MonoBehaviour
{
    private static readonly ExpeditionNestId[] NestIds =
    {
        ExpeditionNestId.Volcano, ExpeditionNestId.Maze, ExpeditionNestId.Flood, ExpeditionNestId.Colony
    };

    [SerializeField] private ExpeditionRunSettings settings;

    private sealed class Nest
    {
        public ExpeditionNestPlacement Placement;
        public ExpeditionCore Core;
        public Transform Drop;
        public ExpeditionCoreState State;
        public float ReinforcementTimer;
        public int InitialRemaining;
        public ExpeditionRandom Random;
    }

    private readonly Dictionary<ExpeditionNestId, Nest> nests = new();
    private SurvivalRunController survival;
    private SpawnDirector spawner;
    private PlayerActionController actions;
    private ExpeditionRandom fieldRandom;
    private float returnElapsed;
    private int warnedPhase;
    private bool winning;
    private readonly ExpeditionRunSettings.SpawnPhase endlessPhase = new();

    // An open-field map has no nests: no core pieces, no return hold, no win.
    public bool OpenField => IsReady && nests.Count == 0;
    // Extra field spawn pressure from other systems (live corruption cores).
    public float FieldSpawnRate { get; set; } = 1f;
    internal ExpeditionRunSettings.SpawnPhase CurrentTable => settings.PhaseTable(Phase, endlessPhase);

    public ExpeditionMap Map { get; private set; }
    public bool IsReady { get; private set; }
    public bool IsActivePlay => IsReady && survival.IsRunning;
    public int Phase { get; private set; } = 1;
    public float ActiveSeconds => survival != null ? survival.Elapsed : 0;
    public float SecondsToPhase => settings != null ? Mathf.Max(0, (float)((double)Phase * settings.phaseSeconds - ActiveSeconds)) : 0;
    public bool PhaseWarningActive => IsReady && settings.warningSeconds > 0 && SecondsToPhase <= settings.warningSeconds;
    public int CollectedCount { get; private set; }
    public int RequiredCount => NestIds.Length;
    public bool Returning { get; private set; }
    public float ReturnProgress => Returning ? Mathf.Clamp01(returnElapsed / settings.returnSeconds) : 0;
    public float ReturnSecondsLeft => Returning ? Mathf.Max(0, settings.returnSeconds - returnElapsed) : 0;
    public bool NearShop => IsReady && Within(Map.ShopPosition, settings.shopRadius);
    internal int ReservedNestCapacity
    {
        get
        {
            int reserved = 0;
            foreach (var id in NestIds)
                if (IsCoreAlive(id)) reserved += Mathf.Max(0, settings.maximumNestEnemies - spawner.CountNestEnemies(id));
            return reserved;
        }
    }
    internal bool CanFinish => winning;

    public event Action<ExpeditionNestId> CoreBroken;
    public event Action<ExpeditionNestId> CoreDropCollected;
    public event Action<int> PhaseChanged;
    public event Action<int> PhaseWarning;
    public event Action<float> ActiveTick;
    public event Action FieldInteractRequested;

    internal bool TryBind(SurvivalRunController run, ExpeditionScene scene, SpawnDirector director, out string error)
    {
        error = "Invalid expedition run settings or scene references.";
        if (IsReady || scene == null || !scene.IsReady || settings == null || !settings.IsValid()) return false;
        survival = run;
        spawner = director;
        Map = scene.Map;
        actions = run.Player.GetComponent<PlayerActionController>();
        if (actions == null || run.Health == null) return false;
        var pending = new Dictionary<ExpeditionNestId, Nest>();
        bool openField = true;
        foreach (var id in NestIds) openField &= !Map.TryGetNest(id, out _);
        foreach (var id in NestIds)
        {
            if (openField) break;
            if (!Map.TryGetNest(id, out var placement) || placement.ReinforcementPoints.Count < 2 ||
                !Map.TryGetSafeDrop(id, placement.SafeDrop, out var safeDrop)) return false;
            var cores = placement.CoreAnchor.GetComponentsInChildren<ExpeditionCore>(true);
            if (cores.Length != 1 || !cores[0].CanBind || !cores[0].gameObject.activeInHierarchy || placement.DropAnchor == null)
            {
                error = $"Expedition nest {id} needs one active saved ExpeditionCore and a saved drop anchor.";
                return false;
            }

            pending.Add(id, new Nest
            {
                Placement = placement,
                Core = cores[0],
                Drop = placement.DropAnchor,
                InitialRemaining = settings.initialNestEnemies,
                Random = new ExpeditionRandom(ExpeditionSeed.Derive(Map.Seed, Map.LayoutVersion, "reinforcement", id.ToString(), "spawn"))
            });
            if ((safeDrop - (Vector2)placement.DropAnchor.position).sqrMagnitude > .0001f)
            {
                error = $"Expedition nest {id} drop anchor is not on its validated position.";
                return false;
            }
        }

        foreach (var entry in pending)
        {
            nests.Add(entry.Key, entry.Value);
            entry.Value.Core.Bind(this, entry.Key, settings.coreHealth);
            entry.Value.Drop.gameObject.SetActive(false);
        }

        fieldRandom = new ExpeditionRandom(ExpeditionSeed.Derive(Map.Seed, Map.LayoutVersion, "field", "global", "spawn"));
        spawner.BindExpedition(this, settings.maximumEnemies);
        scene.Corruption.BindExpeditionPressure(this);
        actions.InteractRequested += OnInteract;
        survival.StateChanged += OnRunState;
        IsReady = true;
        error = null;
        return true;
    }

    public bool TryGetCoreState(ExpeditionNestId id, out ExpeditionCoreState state)
    {
        state = default;
        if (!nests.TryGetValue(id, out var nest)) return false;
        state = nest.State;
        return true;
    }

    public bool IsCoreAlive(ExpeditionNestId id) => TryGetCoreState(id, out var state) && state == ExpeditionCoreState.Alive;
    public int CorruptionSpreadMultiplier(ExpeditionNestId id) => IsCoreAlive(id) ? 2 : 1;

    internal void CoreDestroyed(ExpeditionCore core)
    {
        if (!IsReady || survival.State == SurvivalRunState.Lost || survival.State == SurvivalRunState.Won ||
            !nests.TryGetValue(core.NestId, out var nest) || nest.Core != core || nest.State != ExpeditionCoreState.Alive) return;
        nest.State = ExpeditionCoreState.Dropped;
        core.gameObject.SetActive(false);
        nest.Drop.gameObject.SetActive(true);
        CoreBroken?.Invoke(core.NestId);
    }

    private void OnInteract()
    {
        if (!IsActivePlay) return;
        foreach (var entry in nests)
        {
            var id = entry.Key;
            var nest = entry.Value;
            if (nest.State != ExpeditionCoreState.Dropped || !Within(nest.Drop.position, settings.pickupRadius) ||
                Physics2D.Linecast(survival.Player.transform.position, nest.Drop.position, 1 << 8).collider != null) continue;
            nest.State = ExpeditionCoreState.Collected;
            CollectedCount++;
            nest.Drop.gameObject.SetActive(false);
            CoreDropCollected?.Invoke(id);
            return;
        }
        if (!Returning && CollectedCount == RequiredCount && Within(Map.ReturnAnchor.position, settings.returnRadius))
        {
            returnElapsed = 0;
            Returning = true;
            return;
        }
        FieldInteractRequested?.Invoke();
    }

    private bool Within(Vector2 target, float radius) => ((Vector2)survival.Player.transform.position - target).sqrMagnitude <= radius * radius;

    internal void TickActive(float deltaTime)
    {
        if (!IsActivePlay || deltaTime <= 0) return;
        int phase = 1 + (int)Math.Min(int.MaxValue - 2d, Math.Floor(ActiveSeconds / (double)settings.phaseSeconds));
        // Account for a frame that crosses the warning and phase boundary together.
        if (phase > Phase && settings.warningSeconds > 0) Warn(phase);
        if (phase != Phase)
        {
            Phase = phase;
            PhaseChanged?.Invoke(Phase);
        }
        if (PhaseWarningActive) Warn(Phase + 1);
        if (!IsActivePlay) return;
        TickReturn(deltaTime);
        if (!IsActivePlay) return;

        var table = CurrentTable;
        foreach (var entry in nests) TickNest(entry.Value, entry.Key, table, deltaTime);
        // Holding the return zone speeds up the same seeded field spawns.
        float rate = Mathf.Max(.1f, FieldSpawnRate) * (Returning ? settings.returnSpawnRate : 1);
        spawner.TickExpeditionField(deltaTime * rate, table, ref fieldRandom);
        ActiveTick?.Invoke(deltaTime);
    }

    private void Warn(int phase)
    {
        if (warnedPhase >= phase) return;
        warnedPhase = phase;
        PhaseWarning?.Invoke(phase);
    }

    private void TickNest(Nest nest, ExpeditionNestId id, ExpeditionRunSettings.SpawnPhase table, float deltaTime)
    {
        if (nest.State != ExpeditionCoreState.Alive) return;
        nest.ReinforcementTimer -= deltaTime;
        if (nest.ReinforcementTimer > 0) return;
        int count = spawner.CountNestEnemies(id);
        int wanted = Mathf.Min(settings.maximumNestEnemies - count, Mathf.Max(1, nest.InitialRemaining));
        var points = nest.Placement.ReinforcementPoints;
        int offset = nest.Random.NextIndex(points.Count);
        for (int i = 0; i < points.Count && wanted > 0; i++)
        {
            if (!spawner.TryExpeditionReinforcement(id, points[(offset + i) % points.Count],
                settings.reinforcementPlayerClearance, table, ref nest.Random)) continue;
            wanted--;
            nest.InitialRemaining = Mathf.Max(0, nest.InitialRemaining - 1);
        }
        nest.ReinforcementTimer = Mathf.Max(.1f, settings.reinforcementInterval / table.spawnRate);
    }

    private void TickReturn(float deltaTime)
    {
        if (!Returning) return;
        // The player may move and fight inside the zone. Leaving it resets the hold.
        if (!Within(Map.ReturnAnchor.position, settings.returnRadius))
        {
            CancelReturn();
            return;
        }
        returnElapsed += deltaTime;
        if (returnElapsed < settings.returnSeconds) return;
        winning = true;
        CancelReturn();
        survival.Finish(true);
    }

    private void CancelReturn() { Returning = false; returnElapsed = 0; }
    // Pauses and reward choices keep the hold; only the end of the run clears it.
    private void OnRunState() { if (survival.State is SurvivalRunState.Won or SurvivalRunState.Lost) CancelReturn(); }

    public string ObjectiveText
    {
        get
        {
            if (!IsReady) return "원정 목표를 불러오지 못했습니다.";
            if (nests.Count == 0) return "";
            string progress = $"핵 조각 {CollectedCount}/{RequiredCount} · " +
                $"좌상 화산 {NestLabel(ExpeditionNestId.Volcano)} · 우상 미로 {NestLabel(ExpeditionNestId.Maze)}\n" +
                $"좌하 범람 {NestLabel(ExpeditionNestId.Flood)} · 우하 군체 {NestLabel(ExpeditionNestId.Colony)}";
            string hint = Returning ? $"귀환 버티는 중 {Mathf.CeilToInt(ReturnSecondsLeft)}초 · 구역을 벗어나면 취소" : CollectedCount == RequiredCount ?
                $"귀환 지점에서 F · {settings.returnSeconds:0}초 버티기" : "핵을 파괴하고 가까이에서 F로 조각 수집";
            if (NearShop) hint += " · F: 상점";
            if (PhaseWarningActive) hint += $" · {Mathf.CeilToInt(SecondsToPhase)}초 후 페이즈 {Phase + 1}";
            return progress + "\n" + hint;
        }
    }

    private string NestLabel(ExpeditionNestId id) => nests[id].State switch
    {
        ExpeditionCoreState.Dropped => "수집 가능",
        ExpeditionCoreState.Collected => "완료",
        _ => "핵 생존"
    };

    private void OnDestroy()
    {
        if (!IsReady) return;
        if (actions != null) actions.InteractRequested -= OnInteract;
        if (survival != null) survival.StateChanged -= OnRunState;
        IsReady = false;
    }
}
