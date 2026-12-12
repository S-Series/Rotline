using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

// The corruption expedition loop on an open-field map: enemies are stronger on corruption,
// corruption cores keep appearing away from the player, and the player can recall to the start.
// There is no win; the run ends when the player dies. See Docs/CorruptionExpedition.md.
[RequireComponent(typeof(ExpeditionRun), typeof(SurvivalRunController))]
[DisallowMultipleComponent]
public sealed class CorruptionExpedition : MonoBehaviour
{
    [SerializeField] private CorruptionField field;
    [SerializeField] private SpawnDirector spawner;
    [SerializeField, Tooltip("Saved inactive template. Cores are pooled copies of it; there is no limit on live cores.")]
    private CorruptionCore coreTemplate;
    [SerializeField, Min(0), Tooltip("How long the objective line announces a new or destroyed core.")]
    private float coreNoticeSeconds = 5f;
    private string coreNotice;
    private float coreNoticeLeft;
    private readonly List<CorruptionCore> cores = new();
    [SerializeField, Min(0), Tooltip("Coins for a kill in this mode. The field is denser here than in the other modes, which pay 2.")]
    private int killCoins = 1;
    [Header("Enemies standing on corruption")]
    [SerializeField, Min(1)] private float enemyMoveFactor = 1.2f;
    [SerializeField, Min(1)] private float enemyDamageFactor = 1.25f;
    [Header("Field density")]
    [SerializeField, Min(0.1f), Tooltip("Field spawn speed of this mode against the shared run settings.")]
    private float baseSpawnRate = 2.5f;
    [SerializeField, Min(0), Tooltip("Added to the base for every minute played.")] private float spawnRatePerMinute = 0.15f;
    [SerializeField, Min(0.1f)] private float maximumSpawnRate = 6f;
    [Header("Surges: a pack from one side")]
    [SerializeField, Min(0), Tooltip("Seconds between surges. 0 = no surges.")] private float surgeInterval = 45f;
    [SerializeField, Min(1)] private int surgeSize = 8;
    [SerializeField, Min(0), Tooltip("Added to the size for every minute played.")] private float surgeSizePerMinute = 1.5f;
    [SerializeField, Min(1)] private int maximumSurgeSize = 30;
    [SerializeField, Min(0), Tooltip("How long the objective line announces a surge.")] private float surgeNoticeSeconds = 4f;
    [Header("Purification")]
    [SerializeField, Min(0), Tooltip("Cleansed ground (in world-unit cells) that pays one coin. 0 = cleansing pays nothing.")]
    private int purifiedCellsPerCoin = 40;
    [Header("Core spawning")]
    [SerializeField, Min(0)] private float firstCoreSeconds = 90f;
    [SerializeField, Min(1)] private float coreInterval = 75f;
    [SerializeField, Min(0)] private float intervalStepPerPhase = 15f;
    [SerializeField, Min(1)] private float minimumInterval = 45f;
    [SerializeField, Min(1)] private float minimumDistance = 25f;
    [SerializeField, Min(1)] private float maximumDistance = 45f;
    [SerializeField, Min(0)] private float anchorClearance = 10f;
    [Header("Live core")]
    [SerializeField, Min(1)] private float coreHealth = 150f;
    [SerializeField, Min(0.5f)] private float corruptSeconds = 8f;
    [SerializeField, Min(1)] private float corruptRadius = 6f;
    [SerializeField, Min(0)] private int corruptCells = 4;
    [SerializeField, Min(0)] private int escorts = 4;
    [SerializeField, Min(0)] private float spawnRatePerCore = 0.1f;
    [Header("Destroyed core")]
    [SerializeField, Range(0, 16)] private int purifyRadiusCells = 6;
    [SerializeField, Range(0, 100), Tooltip("Share of maximum health a destroyed core gives back.")]
    private float healPercent = 15f;
    [SerializeField, Min(0)] private int coinReward = 15;
    [SerializeField, Tooltip("A destroyed core opens a pick of three basic rewards: the in-run growth of this mode.")]
    private bool rewardChoice = true;
    [SerializeField, Min(0), Tooltip("Every this many destroyed cores the choice is a treasure choice. 0 = never.")]
    private int treasureEvery = 3;
    [Header("Sanctuary under siege (leave empty to disable)")]
    [SerializeField] private PurifiedSanctuary sanctuary;
    [SerializeField, Min(0), Tooltip("Radius the sanctuary loses every second for each live core.")]
    private float sanctuaryLossPerCore = 0.02f;
    [SerializeField, Min(0), Tooltip("Radius it wins back for each destroyed core.")] private float sanctuaryGainPerCore = 2f;
    [SerializeField, Min(0)] private float sanctuaryMinimumRadius = 2f;
    [SerializeField, Min(0)] private float sanctuaryMaximumRadius = 12f;
    [SerializeField, Tooltip("Off: kills pay no coins while the player stands in the sanctuary.")]
    private bool sanctuaryKillCoins;
    [Header("Return to start")]
    [SerializeField] private Key returnKey = Key.B;
    [SerializeField, Min(0)] private float returnCooldown = 120f;
    [SerializeField, Min(0.1f)] private float returnCastSeconds = 10f;

    private ExpeditionRun run;
    private SurvivalRunController survival;
    private CorruptionShop shop;
    private ExpeditionRandom random;
    private bool bound;
    private float coreTimer, castElapsed, surgeTimer, surgeNotice;
    private int unpaidCells;
    private bool coreBurst;
    // Exact size; the ground follows in half-unit steps.
    public float SanctuaryRadius { get; private set; }

    public IReadOnlyList<CorruptionCore> Cores => cores;
    public int CoresDestroyed { get; private set; }
    // Cores still to destroy until the next treasure choice; 0 when there is none.
    public int CoresToTreasure => rewardChoice && treasureEvery > 0 ? treasureEvery - CoresDestroyed % treasureEvery : 0;
    public int LiveCores { get { int count = 0; foreach (var core in cores) if (core != null && core.Alive) count++; return count; } }
    public float DensityRate => Mathf.Min(maximumSpawnRate, baseSpawnRate + spawnRatePerMinute * run.ActiveSeconds / 60f);
    public PurifiedSanctuary Sanctuary => sanctuary;
    public bool InSanctuary => field != null && field.IsSanctuary(survival.Player.transform.position);
    public float SecondsToNextCore => Mathf.Max(0, coreTimer);
    public bool Casting { get; private set; }
    public float CastProgress => Casting ? Mathf.Clamp01(castElapsed / returnCastSeconds) : 0;
    public float CastSecondsLeft => Casting ? Mathf.Max(0, returnCastSeconds - castElapsed) : 0;
    public float ReturnCooldownLeft { get; private set; }
    public event Action<CorruptionCore> CoreSpawned;
    public event Action<CorruptionCore> CoreDestroyed;
    public event Action Returned;

    private void Awake()
    {
        run = GetComponent<ExpeditionRun>();
        survival = GetComponent<SurvivalRunController>();
        shop = GetComponent<CorruptionShop>();
        coreTimer = firstCoreSeconds;
        surgeTimer = surgeInterval;
        run.ActiveTick += Tick;
        run.FieldInteractRequested += OnInteract;
        if (spawner != null) spawner.EnemySpawned += OnEnemySpawned;
        if (field != null) field.Purified += OnPurified;
    }

    // The return key is read here; the shared input asset has no action for it yet.
    private void Update()
    {
        if (run.IsActivePlay && Keyboard.current != null && Keyboard.current[returnKey].wasPressedThisFrame) TryStartReturn();
    }

    private void OnEnemySpawned(EnemyActor enemy)
    {
        if (field != null) enemy.SetGroundBuff(field.IsCorrupted, enemyMoveFactor, enemyDamageFactor);
    }

    // Cleansing pays; the burst of a destroyed core is covered by its own reward.
    private void OnPurified(int cells)
    {
        if (purifiedCellsPerCoin <= 0 || coreBurst || !run.IsActivePlay) return;
        unpaidCells += cells;
        GetComponent<AlphaRunController>()?.GrantKillCoins(unpaidCells / purifiedCellsPerCoin);
        unpaidCells %= purifiedCellsPerCoin;
    }

    private void Bind()
    {
        bound = true;
        random = new ExpeditionRandom(ExpeditionSeed.Derive(run.Map.Seed, run.Map.LayoutVersion, "corruption", "core", "spawn"));
        if (sanctuary != null) SanctuaryRadius = sanctuary.Radius;
        if (!sanctuaryKillCoins) survival.KillCoinsWithheld = () => InSanctuary;
        survival.KillCoins = killCoins;
        survival.Health.Damaged += OnPlayerDamaged;
        survival.StateChanged += OnRunState;
    }

    private void Tick(float deltaTime)
    {
        if (!bound) Bind();
        int live = 0;
        foreach (var core in cores)
        {
            if (core == null || !core.Alive) continue;
            live++;
            core.Age += deltaTime;
            core.CorruptTimer -= deltaTime;
            if (core.CorruptTimer > 0) continue;
            core.CorruptTimer = corruptSeconds;
            Corrupt(core.transform.position);
        }
        if (live > 0) ResizeSanctuary(-sanctuaryLossPerCore * live * deltaTime);
        run.FieldSpawnRate = DensityRate * (1f + spawnRatePerCore * live);

        surgeNotice -= deltaTime;
        if (surgeInterval > 0 && (surgeTimer -= deltaTime) <= 0)
        {
            surgeTimer = surgeInterval;
            int size = Mathf.Min(maximumSurgeSize, surgeSize + Mathf.FloorToInt(surgeSizePerMinute * run.ActiveSeconds / 60f));
            if (spawner.SpawnExpeditionPack(size, run.CurrentTable, ref random) > 0) surgeNotice = surgeNoticeSeconds;
        }

        coreTimer -= deltaTime;
        if (coreTimer <= 0)
        {
            // A blocked position skips this spawn; the pressure stays on the live cores.
            TrySpawnCore();
            coreTimer = Mathf.Max(minimumInterval, coreInterval - intervalStepPerPhase * (run.Phase - 1));
        }

        coreNoticeLeft -= deltaTime;
        ReturnCooldownLeft = Mathf.Max(0, ReturnCooldownLeft - deltaTime);
        if (!Casting) return;
        castElapsed += deltaTime;
        if (castElapsed >= returnCastSeconds) CompleteReturn();
    }

    private float Next01() => random.NextIndex(10001) / 10000f;

    public bool TrySpawnCore()
    {
        if (!bound) Bind();
        if (coreTemplate == null) return false;
        Vector2 player = survival.Player.transform.position;
        var map = run.Map;
        for (int attempt = 0; attempt < 24; attempt++)
        {
            float angle = Next01() * Mathf.PI * 2;
            float distance = Mathf.Lerp(minimumDistance, maximumDistance, Next01());
            Vector2 point = field.ExpeditionCellCenter(field.ExpeditionCell(player + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * distance));
            if (!map.Boundary.Contains(point) || TooClose(point, map.StartPosition) || TooClose(point, map.ShopPosition) ||
                TooClose(point, map.ReturnPosition) || map.TryLocateNest(point, out _) || !map.IsReachable(point) || field.IsSanctuary(point) ||
                Physics2D.OverlapCircle(point, 1f, 1 << 8) != null) continue;
            SpawnCoreAt(point);
            return true;
        }
        return false;
    }

    private bool TooClose(Vector2 point, Vector2 anchor) => (point - anchor).sqrMagnitude < anchorClearance * anchorClearance;

    // Checks place a core directly; play goes through TrySpawnCore.
    public CorruptionCore SpawnCoreAt(Vector2 point)
    {
        if (!bound) Bind();
        CorruptionCore core = null;
        foreach (var pooled in cores) if (!pooled.Alive) { core = pooled; break; }
        if (core == null)
        {
            core = Instantiate(coreTemplate, coreTemplate.transform.parent);
            core.name = $"{coreTemplate.name} {cores.Count + 1}";
            core.Destroyed += OnCoreDestroyed;
            cores.Add(core);
        }
        var table = run.CurrentTable;
        core.Activate(point, coreHealth * table.health); // cores toughen with the phase like the enemies around them
        core.CorruptTimer = 0;
        for (int i = 0; i < escorts; i++)
        {
            float angle = (i + Next01()) * (Mathf.PI * 2 / escorts);
            spawner.SpawnSpecific(table.enemies[random.NextIndex(table.enemies.Length)],
                point + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * 2.5f);
        }
        Announce(sanctuary != null ? "오염핵 출현! 부수기 전까지 성역이 줄어든다" : "오염핵 출현!");
        CoreSpawned?.Invoke(core);
        return core;
    }

    private void Corrupt(Vector2 center)
    {
        int added = 0, cells = corruptCells * field.CellsPerUnit * field.CellsPerUnit;
        for (int attempt = 0; attempt < cells * 6 && added < cells; attempt++)
        {
            float angle = Next01() * Mathf.PI * 2;
            Vector2 point = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (Mathf.Sqrt(Next01()) * corruptRadius);
            if (field.TrySeedExpeditionCell(field.ExpeditionCell(point))) added++;
        }
    }

    private void ResizeSanctuary(float change)
    {
        if (sanctuary == null) return;
        SanctuaryRadius = Mathf.Clamp(SanctuaryRadius + change, sanctuaryMinimumRadius, sanctuaryMaximumRadius);
        if (Mathf.Abs(SanctuaryRadius - sanctuary.Radius) >= .5f) field.ResizeSanctuary(sanctuary, SanctuaryRadius);
    }

    private void Announce(string text) { coreNotice = text; coreNoticeLeft = coreNoticeSeconds; }

    private void OnCoreDestroyed(CorruptionCore core)
    {
        if (!bound || survival.State is SurvivalRunState.Won or SurvivalRunState.Lost) return;
        CoresDestroyed++;
        survival.Health.Heal(survival.Health.Maximum * healPercent * .01f);
        Vector2 position = core.transform.position;
        coreBurst = true;
        field.Purify(position, purifyRadiusCells);
        coreBurst = false;
        ResizeSanctuary(sanctuaryGainPerCore);
        GetComponent<AlphaRunController>()?.GrantKillCoins(coinReward);
        Announce(sanctuary != null ? $"오염핵 파괴! 성역 회복 · 동전 +{coinReward}" : $"오염핵 파괴! 동전 +{coinReward}");
        CoreDestroyed?.Invoke(core);
        if (rewardChoice) survival.QueueReward(treasureEvery > 0 && CoresDestroyed % treasureEvery == 0);
    }

    private void OnInteract()
    {
        if (!run.IsActivePlay) return;
        if (run.NearShop && shop != null) shop.Toggle();
    }

    public bool TryStartReturn()
    {
        if (!run.IsActivePlay || Casting || ReturnCooldownLeft > 0) return false;
        if (!bound) Bind();
        Casting = true;
        castElapsed = 0;
        return true;
    }

    public void CancelReturn() { Casting = false; castElapsed = 0; }

    private void OnPlayerDamaged(PlayerDamageResult result) { if (result.Damage > 0) CancelReturn(); }
    private void OnRunState() { if (survival.State is SurvivalRunState.Won or SurvivalRunState.Lost) CancelReturn(); }

    private void CompleteReturn()
    {
        CancelReturn();
        ReturnCooldownLeft = returnCooldown;
        var player = survival.Player.transform;
        Vector2 start = run.Map.StartPosition;
        player.position = new Vector3(start.x, start.y, player.position.z);
        if (player.TryGetComponent<Rigidbody2D>(out var body)) { body.position = start; body.linearVelocity = Vector2.zero; }
        Returned?.Invoke();
    }

    public string ObjectiveText
    {
        get
        {
        string next = $"다음 오염핵 {Mathf.CeilToInt(SecondsToNextCore)}초";
        string hint = Casting ? $"귀환 중 {Mathf.CeilToInt(CastSecondsLeft)}초 · 맞으면 취소"
            : run.NearShop && shop != null ? (shop.IsOpen ? "F: 상점 닫기" : "F: 상점")
            : ReturnCooldownLeft > 0 ? $"귀환 대기 {Mathf.CeilToInt(ReturnCooldownLeft)}초"
            : $"{returnKey}: 귀환 ({returnCastSeconds:0}초)";
        if (surgeNotice > 0) hint = "적 무리가 몰려온다! · " + hint;
        if (coreNoticeLeft > 0) hint = coreNotice + " · " + hint;
        if (run.PhaseWarningActive) hint += $" · {Mathf.CeilToInt(run.SecondsToPhase)}초 후 페이즈 {run.Phase + 1}";
        string home = sanctuary == null ? "" : $" · 성역 {SanctuaryRadius:0.0}" + (LiveCores > 0 ? " ▼" : "") +
            (!sanctuaryKillCoins && InSanctuary ? " (안에서는 처치 동전 없음)" : "");
        string treasure = CoresToTreasure > 0 ? $" (보물까지 {CoresToTreasure})" : "";
        return $"오염핵 파괴 {CoresDestroyed}{treasure} · 활성 {LiveCores} · {next}{home}\n{hint}";
        }
    }

    private void OnDestroy()
    {
        if (run != null) { run.ActiveTick -= Tick; run.FieldInteractRequested -= OnInteract; }
        if (spawner != null) spawner.EnemySpawned -= OnEnemySpawned;
        if (field != null) field.Purified -= OnPurified;
        if (!bound) return;
        if (survival != null && survival.Health != null) survival.Health.Damaged -= OnPlayerDamaged;
        if (survival != null) survival.StateChanged -= OnRunState;
    }
}
