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

    [SerializeField, Tooltip("Half size of the assumed screen when the scene has no camera.")]
    private float spawnDistance = 12f;

    // Minecraft-style ring. Every distance is measured outward from the screen edge.
    [Header("Off-screen ring")]
    [SerializeField, Min(0f)] private float spawnMargin = 2f;
    [SerializeField, Min(0f)] private float spawnBand = 6f;
    [SerializeField, Min(0f)] private float softDespawnDistance = 16f;
    [SerializeField, Range(0f, 1f)] private float softDespawnChance = 0.1f; // per second
    [SerializeField, Min(0f)] private float hardDespawnDistance = 32f;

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
    // Ring spawns only. Nest reinforcements and SpawnSpecific actors never despawn.
    private readonly System.Collections.Generic.HashSet<EnemyActor> roamers = new();
    private readonly System.Collections.Generic.List<EnemyActor> despawning = new();
    // Enemies that corrupt the ground they walk over (spreader), each with the time to its next footprint.
    private struct Trail { public EnemyActor Enemy; public float Left; }
    private readonly System.Collections.Generic.List<Trail> trails = new();
    private Camera view;
    private float despawnTimer;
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
    public event System.Action<EnemyActor> EnemySpawned; // after Initialize, before activation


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
        if (expedition != null || Time.deltaTime <= 0f || player == null) return;
        TickTrails(Time.deltaTime);
        DespawnRoamers(ViewRect(), Time.deltaTime);
        if (SuspendSpawning) return;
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
        if (!isActiveAndEnabled) return;
        TickTrails(deltaTime);
        Rect screen = ViewRect();
        DespawnRoamers(screen, deltaTime);
        if (SuspendSpawning) return;
        spawnTimer -= deltaTime;
        if (spawnTimer > 0) return;
        spawnTimer = Mathf.Max(0.05f, spawnInterval / phase.spawnRate);
        if (activeEnemies.Count >= maximumEnemies - expedition.ReservedNestCapacity) return;
        var selected = phase.enemies[random.NextIndex(phase.enemies.Length)];

        // Walk the off-screen ring from a seeded offset. Nest reinforcements own the interior locations.
        float offset = random.NextIndex(360) * Mathf.Deg2Rad;
        float depth = spawnMargin + spawnBand * random.NextIndex(101) / 100f;
        for (int i = 0; i < 32; i++)
        {
            Vector2 point = RingPoint(screen, offset + i * (Mathf.PI * 2 / 32), depth);
            if (expedition.Map.TryLocateNest(point, out _) || !expedition.Map.IsReachable(point) ||
                !CanSpawnAt(selected, point, 0)) continue;
            var enemy = SpawnExpeditionEnemy(selected, phase, point, null);
            if (enemy != null) roamers.Add(enemy);
            return;
        }
    }

    // A pack: up to count roamers off screen on one side. A side without room (wall, coast) passes to the next one.
    internal int SpawnExpeditionPack(int count, ExpeditionRunSettings.SpawnPhase phase, ref ExpeditionRandom random)
    {
        if (!isActiveAndEnabled || SuspendSpawning) return 0;
        Rect screen = ViewRect();
        float side = random.NextIndex(360) * Mathf.Deg2Rad;
        int spawned = 0;
        for (int attempt = 0; attempt < count * 8 && spawned < count && activeEnemies.Count < maximumEnemies; attempt++)
        {
            if (spawned == 0 && attempt > 0 && attempt % count == 0) side += Mathf.PI * .5f;
            var selected = phase.enemies[random.NextIndex(phase.enemies.Length)];
            float angle = side + (random.NextIndex(61) - 30) * Mathf.Deg2Rad;
            Vector2 point = RingPoint(screen, angle, spawnMargin + spawnBand * random.NextIndex(101) / 100f);
            if (!expedition.Map.IsReachable(point) || !CanSpawnAt(selected, point, 0)) continue;
            var enemy = SpawnExpeditionEnemy(selected, phase, point, null);
            if (enemy == null) continue;
            roamers.Add(enemy);
            spawned++;
        }
        return spawned;
    }

    // World rectangle the player can see. Without a camera, a square around the player.
    private Rect ViewRect()
    {
        if (view == null) view = Camera.main;
        bool visible = view != null && view.orthographic;
        Vector2 center = visible ? view.transform.position : player.position;
        Vector2 half = visible ? new Vector2(view.orthographicSize * view.aspect, view.orthographicSize) : Vector2.one * spawnDistance;
        return new Rect(center - half, half * 2);
    }

    // Point on the border of the screen grown by depth, so it is at least depth out of view.
    private static Vector2 RingPoint(Rect screen, float angle, float depth)
    {
        var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        Vector2 half = screen.size * .5f + Vector2.one * depth;
        float reach = Mathf.Min(half.x / Mathf.Max(Mathf.Abs(direction.x), 1e-4f), half.y / Mathf.Max(Mathf.Abs(direction.y), 1e-4f));
        return screen.center + direction * reach;
    }

    // Zero while the point is on screen.
    private static float DistanceOffScreen(Rect screen, Vector2 point)
        => Vector2.Max(Vector2.zero, Vector2.Max(screen.min - point, point - screen.max)).magnitude;

    // Once a second: roamers left far behind vanish at once, mid-range ones by chance. No kill, no drops.
    private void DespawnRoamers(Rect screen, float deltaTime)
    {
        despawnTimer -= deltaTime;
        if (despawnTimer > 0f) return;
        despawnTimer = 1f;
        foreach (var enemy in roamers)
        {
            float distance = DistanceOffScreen(screen, enemy.transform.position);
            if (distance > hardDespawnDistance || (distance > softDespawnDistance && Random.value < softDespawnChance))
                despawning.Add(enemy);
        }
        foreach (var enemy in despawning)
        {
            enemy.Died -= OnEnemyDied;
            Forget(enemy);
            pools[enemy.Definition].Release(enemy);
        }
        despawning.Clear();
    }

    private void Forget(EnemyActor enemy)
    {
        activeEnemies.Remove(enemy);
        nestEnemies.Remove(enemy);
        roamers.Remove(enemy);
        for (int i = trails.Count - 1; i >= 0; i--)
            if (trails[i].Enemy == enemy) trails.RemoveAt(i);
    }

    private void TickTrails(float deltaTime)
    {
        for (int i = 0; i < trails.Count; i++)
        {
            var trail = trails[i];
            trail.Left -= deltaTime;
            if (trail.Left <= 0f)
            {
                trail.Left = trail.Enemy.Definition.TrailSeconds;
                corruptionField.SeedCell(trail.Enemy.transform.position);
            }
            trails[i] = trail;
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
        Rect screen = ViewRect();
        for (int attempt = 0; attempt < 32; attempt++)
        {
            spawnPosition = RestrictToRoom
                ? new Vector2(Random.Range(SpawnBounds.xMin, SpawnBounds.xMax), Random.Range(SpawnBounds.yMin, SpawnBounds.yMax))
                : RingPoint(screen, Random.value * Mathf.PI * 2, spawnMargin + Random.value * spawnBand);
            if (RestrictToRoom && Vector2.Distance(spawnPosition, player.position) < 5f) continue;
            if (expeditionMap != null ? CanFitExpeditionEnemy(selected, spawnPosition) : navigation.IsWalkable(spawnPosition))
            {
                found = true;
                break;
            }
        }
        if (!found) return;

        if (expeditionMap == null) selected = ChooseLegacyEnemy();
        var enemy = SpawnSpecific(selected, spawnPosition);
        if (enemy != null && !RestrictToRoom) roamers.Add(enemy);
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
        if (selected.TrailSeconds > 0f && corruptionField != null) trails.Add(new Trail { Enemy = enemy, Left = selected.TrailSeconds });
        EnemySpawned?.Invoke(enemy);
        enemy.gameObject.SetActive(true);
        return enemy;
    }


    private void OnEnemyDied(
        EnemyActor enemy,
        Vector2 deathPosition)
    {
        enemy.Died -= OnEnemyDied;
        // The pool resets the actor, so read first what the kill and any split children need.
        var definition = enemy.Definition;
        bool selfDestructed = enemy.SelfDestructed, roamer = roamers.Contains(enemy);
        ExpeditionNestId? nest = nestEnemies.TryGetValue(enemy, out var id) ? id : null;
        float health = enemy.SpawnHealthMultiplier, damage = enemy.SpawnContactMultiplier, movement = enemy.SpawnMovementMultiplier;
        int phase = enemy.ExpeditionSpawnPhase;
        Forget(enemy);

        int added = 0;

        try
        {
            if (corruptionField != null) added = corruptionField.Seed(deathPosition);
        }
        finally { pools[definition].Release(enemy); }

        Debug.Log(
            $"[Enemy] Died at {deathPosition}, " +
            $"New corruption cells={added}",
            this
        );

        // Blowing itself up is not a kill: no reward and no split.
        if (selfDestructed) return;
        // Children first: a kill listener that clears the field (room cleared) takes them along.
        Split(definition, deathPosition, health, damage, movement, phase, nest, roamer);
        EnemyKilled?.Invoke(deathPosition);
    }

    // A killed enemy that splits leaves its children around the spot, scaled, nested and roaming as it was.
    private void Split(EnemyDefinition parent, Vector2 position, float health, float damage, float movement, int phase,
        ExpeditionNestId? nest, bool roamer)
    {
        var child = parent.SplitInto;
        for (int i = 0; child != null && i < parent.SplitCount && activeEnemies.Count < maximumEnemies; i++)
        {
            float angle = i * Mathf.PI * 2f / parent.SplitCount;
            Vector2 point = position + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * .5f;
            // A side inside a wall falls back to where the parent stood.
            if (!(expeditionMap != null ? CanFitExpeditionEnemy(child, point) : navigation.IsWalkable(point))) point = position;
            var enemy = SpawnFromPool(child, point, health, damage, movement, phase, nest);
            if (enemy != null && roamer) roamers.Add(enemy);
        }
    }

    public void ClearEnemies()
    {
        foreach (var enemy in activeEnemies)
            if (enemy != null && enemy.Definition != null) pools[enemy.Definition].Release(enemy);
        activeEnemies.Clear();
        nestEnemies.Clear();
        roamers.Clear();
        trails.Clear();
        spawnTimer = 0f;
    }
    private void OnDisable() => ClearEnemies();

    private void OnDestroy() { foreach (var pool in pools.Values) pool.Dispose(); }
}
