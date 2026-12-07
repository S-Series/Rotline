using UnityEngine;

[RequireComponent(typeof(NavigationService))]
public sealed class SpawnDirector : MonoBehaviour
{
    [Header("References")]
    [SerializeField]
    private Transform player;

    [SerializeField]
    private EnemyDefinition enemyDefinition;

    [SerializeField]
    private CorruptionField corruptionField;

    [Header("Spawn")]
    [SerializeField]
    private float spawnInterval = 2f;

    [SerializeField]
    private float spawnDistance = 12f;

    private EnemyPool enemyPool;
    private readonly System.Collections.Generic.Dictionary<EnemyDefinition, EnemyPool> pools = new();
    public bool SuspendSpawning { get; set; }
    public bool RestrictToRoom { get; set; }
    public Rect SpawnBounds { get; set; }
    private NavigationService navigation;

    private float spawnTimer;
    private float spawnRate = 1f;
    private float healthMultiplier = 1f;
    private float damageMultiplier = 1f;
    private int maximumEnemies = 160;
    private ExpeditionRun expedition;
    private ExpeditionMap expeditionMap;
    private readonly System.Collections.Generic.Dictionary<EnemyActor, ExpeditionNestId> nestEnemies = new();
    private readonly System.Collections.Generic.Dictionary<EnemyDefinition, Rect> footprints = new();
    private readonly Collider2D[] worldOverlap = new Collider2D[1];
    public int ActiveCount => activeEnemies.Count;
    public void ConfigureDifficulty(float rate, float health, float damage, int limit)
    {
        spawnRate = Mathf.Max(0.1f, rate);
        healthMultiplier = Mathf.Max(1f, health);
        damageMultiplier = Mathf.Max(1f, damage);
        maximumEnemies = Mathf.Clamp(limit, 1, 512);
    }
    private readonly System.Collections.Generic.HashSet<EnemyActor> activeEnemies = new();
    public event System.Action<Vector2> EnemyKilled;


    private void Awake()
    {
        navigation =
            GetComponent<NavigationService>();

        enemyPool =
            new EnemyPool(
                enemyDefinition,
                transform
            );
        pools[enemyDefinition] = enemyPool;
    }


    private void Update()
    {
        if (expedition != null || Time.deltaTime <= 0f || SuspendSpawning) return;
        spawnTimer -= Time.deltaTime;

        if (spawnTimer > 0f)
            return;

        SpawnEnemy();

        spawnTimer = Mathf.Max(0.05f, spawnInterval / spawnRate);
    }

    internal void BindExpedition(ExpeditionRun run, int limit)
    {
        expedition = run;
        maximumEnemies = limit;
        spawnTimer = 0;
    }

    internal void BindExpeditionTerrain(ExpeditionMap map) => expeditionMap = map;

    internal void TickExpeditionField(float deltaTime, ExpeditionRunSettings.SpawnPhase phase, ref ExpeditionRandom random)
    {
        if (SuspendSpawning || !isActiveAndEnabled) return;
        spawnTimer -= deltaTime;
        if (spawnTimer > 0) return;
        spawnTimer = Mathf.Max(0.05f, spawnInterval / phase.spawnRate);
        if (activeEnemies.Count >= maximumEnemies - expedition.ReservedNestCapacity) return;
        var selected = phase.enemies[random.NextIndex(phase.enemies.Length)];

        // Walk the ring from a seeded offset. Nest reinforcements own the interior locations.
        float offset = random.NextIndex(360) * Mathf.Deg2Rad;
        for (int i = 0; i < 32; i++)
        {
            float angle = offset + i * (Mathf.PI * 2 / 32);
            Vector2 point = (Vector2)player.position + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * spawnDistance;
            if (expedition.Map.TryLocateNest(point, out _) || !CanSpawnAt(selected, point, 0)) continue;
            SpawnExpeditionEnemy(selected, phase, point, null);
            return;
        }
    }

    public int CountNestEnemies(ExpeditionNestId id)
    {
        int count = 0;
        foreach (var entry in nestEnemies) if (entry.Value == id) count++;
        return count;
    }

    public bool TryGetSpawnNest(EnemyActor actor, uint version, out ExpeditionNestId id)
    {
        id = default;
        return actor != null && actor.SpawnVersion == version && nestEnemies.TryGetValue(actor, out id);
    }

    internal bool TryExpeditionReinforcement(ExpeditionNestId id, Vector2 point, float clearance,
        ExpeditionRunSettings.SpawnPhase phase, ref ExpeditionRandom random)
    {
        if (expedition == null || !expedition.IsCoreAlive(id) || !isActiveAndEnabled || SuspendSpawning ||
            activeEnemies.Count >= maximumEnemies || !expedition.Map.TryLocateNest(point, out var region) ||
            region != id) return false;
        var selected = phase.enemies[random.NextIndex(phase.enemies.Length)];
        return CanSpawnAt(selected, point, clearance) && SpawnExpeditionEnemy(selected, phase, point, id) != null;
    }

    private bool CanSpawnAt(EnemyDefinition selected, Vector2 point, float clearance)
    {
        return CanFitExpeditionEnemy(selected, point) && (point - (Vector2)player.position).sqrMagnitude >= clearance * clearance &&
            Physics2D.OverlapCircle(point, .55f, 1 << 7) == null;
    }

    public bool CanFitExpeditionEnemy(EnemyDefinition selected, Vector2 position)
    {
        if (expeditionMap == null || selected == null || selected.Prefab == null || !navigation.IsWalkable(position)) return false;
        if (!footprints.TryGetValue(selected, out var footprint))
        {
            if (!EnemySpawnFootprint.TryRead(selected, transform, out footprint)) return false;
            footprints.Add(selected, footprint);
        }
        var minimum = position + footprint.min - Vector2.one * .005f;
        var maximum = position + footprint.max + Vector2.one * .005f;
        var boundary = expeditionMap.Boundary;
        if (!boundary.Contains(minimum) || !boundary.Contains(maximum) ||
            !boundary.Contains(new Vector2(minimum.x, maximum.y)) || !boundary.Contains(new Vector2(maximum.x, minimum.y))) return false;
        var first = NavigationGrid.WorldToGroundCell(expeditionMap.Ground, minimum);
        var last = NavigationGrid.WorldToGroundCell(expeditionMap.Ground, maximum);
        for (int y = first.y; y <= last.y; y++)
        for (int x = first.x; x <= last.x; x++)
            if (!expeditionMap.IsTerrainWalkable(new Vector3Int(x, y, first.z))) return false;

        var filter = new ContactFilter2D { useTriggers = false };
        filter.SetLayerMask(1 << 8);
        return Physics2D.OverlapBox((minimum + maximum) * .5f, maximum - minimum, 0, filter, worldOverlap) == 0;
    }

    private EnemyActor SpawnExpeditionEnemy(EnemyDefinition selected, ExpeditionRunSettings.SpawnPhase phase,
        Vector2 point, ExpeditionNestId? id)
    {
        return SpawnFromPool(selected, point, phase.health, phase.damage, phase.movement, expedition.Phase, id);
    }


    private void SpawnEnemy()
    {
        if (activeEnemies.Count >= maximumEnemies) return;
        if (player == null || enemyDefinition == null || enemyDefinition.Prefab == null ||
            enemyDefinition.Movement == null) return;
        var selected = expeditionMap == null ? enemyDefinition : ChooseLegacyEnemy();
        Vector2 spawnPosition = default;
        bool found = false;
        for (int attempt = 0; attempt < 32; attempt++)
        {
            Vector2 direction = Random.insideUnitCircle.normalized;
            spawnPosition = RestrictToRoom
                ? new Vector2(Random.Range(SpawnBounds.xMin, SpawnBounds.xMax), Random.Range(SpawnBounds.yMin, SpawnBounds.yMax))
                : (Vector2)player.position + direction * spawnDistance;
            if (RestrictToRoom && Vector2.Distance(spawnPosition, player.position) < 5f) continue;
            if (expeditionMap != null ? CanFitExpeditionEnemy(selected, spawnPosition) : navigation.IsWalkable(spawnPosition))
            {
                found = true;
                break;
            }
        }
        if (!found) return;

        if (expeditionMap == null) selected = ChooseLegacyEnemy();
        SpawnSpecific(selected, spawnPosition);
    }

    private EnemyDefinition ChooseLegacyEnemy()
    {
        if (!AlphaSession.Active || AlphaSession.Catalog.enemies.Length == 0) return enemyDefinition;
        return AlphaSession.Catalog.enemies[Random.Range(0, AlphaSession.Catalog.enemies.Length)];
    }

    public EnemyActor SpawnSpecific(EnemyDefinition selected, Vector2 spawnPosition)
    {
        if (expeditionMap != null && !CanFitExpeditionEnemy(selected, spawnPosition)) return null;
        if (expedition != null && activeEnemies.Count >= maximumEnemies) return null;
        return SpawnFromPool(selected, spawnPosition, healthMultiplier, damageMultiplier, 1f, 0, null);
    }

    private EnemyActor SpawnFromPool(EnemyDefinition selected, Vector2 spawnPosition, float health, float damage,
        float movement, int phase, ExpeditionNestId? nest)
    {
        if (selected == null || selected.Prefab == null) return null;
        if (!pools.TryGetValue(selected, out var pool)) pools[selected] = pool = new EnemyPool(selected, transform);
        EnemyActor enemy = pool.Get();

        enemy.transform.position =
            spawnPosition;

        enemy.Died += OnEnemyDied;

        try
        {
            enemy.Initialize(selected, player, navigation, health, damage, movement, phase);
        }
        catch
        {
            pool.Release(enemy);
            throw;
        }
        activeEnemies.Add(enemy);
        if (nest.HasValue) nestEnemies.Add(enemy, nest.Value);
        enemy.gameObject.SetActive(true);
        return enemy;
    }


    private void OnEnemyDied(
        EnemyActor enemy,
        Vector2 deathPosition)
    {
        enemy.Died -= OnEnemyDied;
        activeEnemies.Remove(enemy);
        nestEnemies.Remove(enemy);

        int added = 0;

        try
        {
            if (corruptionField != null) added = corruptionField.Seed(deathPosition);
        }
        finally { pools[enemy.Definition].Release(enemy); }

        Debug.Log(
            $"[Enemy] Died at {deathPosition}, " +
            $"New corruption cells={added}",
            this
        );

        EnemyKilled?.Invoke(deathPosition);
    }

    public void ClearEnemies()
    {
        foreach (var enemy in activeEnemies)
            if (enemy != null && enemy.Definition != null) pools[enemy.Definition].Release(enemy);
        activeEnemies.Clear();
        nestEnemies.Clear();
        spawnTimer = 0f;
    }
    private void OnDisable() => ClearEnemies();

    private void OnDestroy() { foreach (var pool in pools.Values) pool.Dispose(); }
}
