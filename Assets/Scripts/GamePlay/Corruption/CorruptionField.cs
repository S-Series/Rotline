using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

public sealed partial class CorruptionField : MonoBehaviour
{
    [Header("Tilemaps")]
    [SerializeField] private Tilemap groundTilemap;
    [SerializeField] private Tilemap obstacleTilemap;
    [SerializeField] private Tilemap corruptionTilemap;
    [SerializeField] private TileBase corruptionTile;
    [Header("Initial Corruption (paint on the corruption tilemap)")]
    [SerializeField, Min(0)] private int seedRadius = 1;
    [Header("Spread")]
    [SerializeField] private bool spreadEnabled = true;
    [SerializeField, Min(0.05f)] private float spreadInterval = 1f;
    [SerializeField, Min(1)] private int spreadPerTick = 2;
    [Tooltip("Expedition only. Above 0, the amount per tick is ignored: every spread, each clean cell next to full corruption is " +
        "taken with this chance, so every patch grows at its own pace with no map-wide amount. 0 = the fixed amount per tick.")]
    [SerializeField, Range(0, 1), UnityEngine.Serialization.FormerlySerializedAs("spreadFrontierShare")] private float spreadChance;
    [SerializeField, Min(0.05f)] private float spreadGrowthSeconds = 1.5f;
    [Tooltip("0 = no limit.")]
    [SerializeField, Min(0)] private int maxCorruptedCells = 1000;
    [Header("Purification")]
    [SerializeField, Min(0.01f)] private float resistancePerCell = 0.2f;
    [SerializeField, Min(0)] private float protectionSeconds = 5f;
    [SerializeField, Tooltip("Off: every corrupted cell under the brush receives the full power.")]
    private bool sharePowerAcrossCells = true;
    [Header("Purified land (optional; leave the tilemap empty to disable)")]
    [SerializeField] private Tilemap purifiedTilemap;
    [SerializeField] private TileBase purifiedTile;
    [SerializeField, Min(0.1f)] private float purifiedSeconds = 15f;
    [SerializeField, Min(0)] private float purifiedFadeSeconds = 5f;
    [SerializeField] private Color purifiedColor = new(0.55f, 1f, 0.6f, 0.45f);
    // Cleansed cells belong to the player for a while: they cannot be corrupted again until they expire.
    private readonly Dictionary<Vector3Int, float> purifiedUntil = new();
    private float purifiedTimer, purifiedClock; // own clock: counts active play only
    // A finer Grid keeps every "cell" setting in world units: one authored cell is unit × unit Grid cells.
    private int unit, purifiedRemainder;
    private int Unit => unit > 0 ? unit : unit = Mathf.Max(1, Mathf.RoundToInt(1f / Mathf.Max(.01f,
        (groundTilemap.GetCellCenterWorld(Vector3Int.right) - groundTilemap.GetCellCenterWorld(Vector3Int.zero)).x)));
    private int Limit => maxCorruptedCells > 0 ? maxCorruptedCells * Unit * Unit : int.MaxValue;
    internal int CellsPerUnit => Unit;
    public int PurifiedCellCount => Mathf.CeilToInt(purifiedUntil.Count / (float)(Unit * Unit));
    public float PurifiedSeconds => purifiedSeconds;
    public bool IsPurified(Vector2 position) => groundTilemap != null && purifiedUntil.ContainsKey(Cell(position));
    private static readonly Vector3Int[] Directions = { Vector3Int.up, Vector3Int.down, Vector3Int.left, Vector3Int.right };
    private readonly HashSet<Vector3Int> infectedSet = new();
    // Only untouched corruption can be selected as a spreading source.
    private readonly CellList spreadingCells = new();
    private readonly CellList growingCells = new();
    // The edge: spreading cells with a clean, walkable neighbour. The expedition spread looks only at these,
    // so its cost follows the length of the corruption edge, not the corrupted area.
    private readonly CellList frontier = new();

    // A list with O(1) add, remove and lookup; removal moves the last cell into the gap.
    private sealed class CellList
    {
        private readonly List<Vector3Int> cells = new();
        private readonly Dictionary<Vector3Int, int> indices = new();
        public int Count => cells.Count;
        public Vector3Int this[int index] => cells[index];
        public bool Contains(Vector3Int cell) => indices.ContainsKey(cell);
        public void Add(Vector3Int cell) { if (indices.TryAdd(cell, cells.Count)) cells.Add(cell); }
        public void Remove(Vector3Int cell)
        {
            if (!indices.Remove(cell, out int index)) return;
            int last = cells.Count - 1;
            if (index != last) { cells[index] = cells[last]; indices[cells[index]] = index; }
            cells.RemoveAt(last);
        }
    }

    // Puts a cell on the edge or takes it off, after it or one of its neighbours changed.
    private void UpdateFrontier(Vector3Int cell)
    {
        if (spreadingCells.Contains(cell))
            foreach (var step in Directions)
                if (!infectedSet.Contains(cell + step) && Walkable(cell + step)) { frontier.Add(cell); return; }
        frontier.Remove(cell);
    }
    private void UpdateFrontierAround(Vector3Int cell)
    {
        UpdateFrontier(cell);
        foreach (var step in Directions) UpdateFrontier(cell + step);
    }
    private readonly Dictionary<Vector3Int, float> remaining = new();
    private readonly Dictionary<Vector3Int, float> protectedUntil = new();
    private readonly List<Vector3Int> scratch = new();
    private float spreadTimer;
    private ExpeditionMap expeditionMap;
    private ExpeditionRun pressure;
    private float pressureTimer;
    private bool bonusPulse;
    private readonly List<Vector3Int>[] spreadDestinations = new List<Vector3Int>[5];
    private readonly HashSet<Vector3Int> queuedDestinations = new();
    private bool initialized;

    internal void BindExpeditionPressure(ExpeditionRun run)
    {
        pressure = run;
        pressureTimer = Mathf.Max(.05f, spreadInterval) * .5f;
        bonusPulse = true;
        for (int i = 0; i < spreadDestinations.Length; i++) spreadDestinations[i] ??= new List<Vector3Int>();
    }

    public bool TryBindExpeditionMap(ExpeditionMap map)
    {
        if (initialized || map == null || !map.IsReady || map.Ground != groundTilemap) return false;
        expeditionMap = map;
        return true;
    }
    public int CorruptedCellCount => Mathf.CeilToInt(infectedSet.Count / (float)(Unit * Unit));
    public int TotalPurifiedCells { get; private set; }
    public float ProtectionSeconds => protectionSeconds;
    public event Action<int> Purified;
    public bool IsCorrupted(Vector2 position) => groundTilemap != null && infectedSet.Contains(Cell(position));
    public float CorruptionLevel(Vector2 position)
    {
        if (groundTilemap == null) return 0f;
        return remaining.TryGetValue(Cell(position), out float value)
            ? Mathf.Clamp01(value / Mathf.Max(0.01f, resistancePerCell)) : 0f;
    }
    public bool IsProtected(Vector2 position) => groundTilemap != null && Protected(Cell(position));
    public Vector2 CellCenter(Vector2 position) => groundTilemap.GetCellCenterWorld(Cell(position));
    public bool HasCorruption(Vector2 position, int radiusCells) { Collect(position, radiusCells); return scratch.Count > 0; }
    public float Progress(Vector2 position, int radiusCells)
    {
        Collect(position, radiusCells);
        if(scratch.Count == 0)return 0;
        float total=0;
        foreach(var cell in scratch)total+=Mathf.Clamp01(1f-remaining[cell]/Mathf.Max(.01f,resistancePerCell));
        return total/scratch.Count;
    }
    public Vector3 AreaCorner(Vector2 position, int radius, int corner)
    {
        var center = Cell(position);
        int low = -radius * Unit, high = (radius + 1) * Unit;
        return groundTilemap.CellToWorld(center + new Vector3Int(corner == 0 || corner == 3 ? low : high, corner < 2 ? low : high, 0));
    }
    public float Progress(Vector2 position)
    {
        if (groundTilemap == null) return 0;
        var cell = Cell(position);
        return remaining.TryGetValue(cell, out float value) ? Mathf.Clamp01(1f - value / Mathf.Max(0.01f, resistancePerCell)) : 0f;
    }
    private void Awake()
    {
        initialized = true;
        if (!enabled) return;
        if (groundTilemap == null || corruptionTilemap == null || corruptionTile == null || groundTilemap == corruptionTilemap)
        { Debug.LogError($"{name}: CorruptionField tilemaps are not configured.", this); enabled = false; return; }
        // Respect pollution painted in the scene instead of erasing it on Play.
        foreach (var cell in corruptionTilemap.cellBounds.allPositionsWithin)
        {
            if (!corruptionTilemap.HasTile(cell)) continue;
            if (!Walkable(cell) || infectedSet.Count >= Limit) { corruptionTilemap.SetTile(cell, null); continue; }
            infectedSet.Add(cell); spreadingCells.Add(cell); remaining[cell] = Mathf.Max(0.01f, resistancePerCell);
        }
        for (int i = 0; i < spreadingCells.Count; i++) UpdateFrontier(spreadingCells[i]);
        if (expeditionMap != null && startPurifiedShare > 0) CorruptAllButStart();
        spreadTimer = Mathf.Max(0.05f, spreadInterval);
    }
    private void Update()
    {
        if (!spreadEnabled || Time.deltaTime <= 0 || (pressure != null && !pressure.IsActivePlay)) return;
        AdvancePurified(Time.deltaTime);
        AdvanceGrowth(Time.deltaTime);
        if (pressure != null)
        {
            TickExpeditionSpread(Time.deltaTime);
            return;
        }
        spreadTimer -= Time.deltaTime;
        if (spreadTimer > 0) return;
        spreadTimer = Mathf.Max(0.05f, spreadInterval);
        scratch.Clear();
        foreach (var entry in protectedUntil) if (entry.Value <= Time.time) scratch.Add(entry.Key);
        foreach (var cell in scratch) protectedUntil.Remove(cell);
        Spread();
    }

    private void TickExpeditionSpread(float deltaTime)
    {
        if (!pressure.IsActivePlay) return;
        pressureTimer -= deltaTime;
        if (pressureTimer > 0) return;
        // One normal spread opportunity each interval, with an additional half-interval for live nests.
        // Bound catch-up after a hitch so spread cannot monopolize the frame.
        float interval = Mathf.Max(.05f, spreadInterval) * .5f;
        int pulses = 0;
        while (pressureTimer <= 0 && pulses++ < 4)
        {
            SpreadExpedition(bonusPulse);
            bonusPulse = !bonusPulse;
            pressureTimer += interval;
        }
        if (pressureTimer <= 0) pressureTimer = interval;
    }

    private void SpreadExpedition(bool extra)
    {
        if (infectedSet.Count >= Limit) return;
        scratch.Clear();
        foreach (var entry in protectedUntil) if (entry.Value <= Time.time) scratch.Add(entry.Key);
        foreach (var cell in scratch) protectedUntil.Remove(cell);
        foreach (var list in spreadDestinations) list.Clear();
        queuedDestinations.Clear();
        for (int i = 0; i < frontier.Count; i++)
        foreach (var step in Directions)
        {
            var target = frontier[i] + step;
            if (infectedSet.Contains(target) || Protected(target) || !Walkable(target) || !queuedDestinations.Add(target)) continue;
            bool inside = expeditionMap.TryLocateNest(groundTilemap.GetCellCenterWorld(target), out var nest);
            if (extra && (!inside || pressure.CorruptionSpreadMultiplier(nest) < 2)) continue;
            spreadDestinations[inside ? (int)nest : 0].Add(target);
        }
        foreach (var list in spreadDestinations)
        {
            if (spreadChance > 0)
            {
                foreach (var target in list) if (UnityEngine.Random.value < spreadChance) TryInfect(target, true);
                continue;
            }
            int count = Mathf.Min(spreadPerTick * Unit * Unit, list.Count);
            for (int i = 0; i < count && infectedSet.Count < Limit; i++)
            {
                int chosen = UnityEngine.Random.Range(i, list.Count);
                (list[chosen], list[i]) = (list[i], list[chosen]);
                TryInfect(list[i], true);
            }
        }
    }
    public int Seed(Vector2 position)
    {
        if (!isActiveAndEnabled) return 0;
        var center = Cell(position); int added = 0;
        // Half a cell wider on a finer Grid, so the seeded patch keeps its world size.
        float reach = seedRadius * Unit + (Unit - 1) * .5f; int radius = Mathf.FloorToInt(reach);
        for (int x = -radius; x <= radius; x++) for (int y = -radius; y <= radius; y++)
            if (x*x+y*y <= reach*reach && TryInfect(center + new Vector3Int(x,y,0), x != 0 || y != 0)) added++;
        return added;
    }
    // One authored cell under a position, growing in: a footprint (enemy trail), where Seed leaves a patch.
    public int SeedCell(Vector2 position)
    {
        if (!isActiveAndEnabled) return 0;
        var center = Cell(position); int added = 0, low = -(Unit / 2);
        for (int x = low; x < low + Unit; x++) for (int y = low; y < low + Unit; y++)
            if (TryInfect(center + new Vector3Int(x,y,0), true)) added++;
        return added;
    }
    // Compatibility entry point for instant cleansing effects.
    public int Purify(Vector2 position, int radiusCells = 0)
    {
        if (!isActiveAndEnabled) return 0;
        Collect(position, radiusCells); int count = scratch.Count;
        foreach (var cell in scratch) Remove(cell);
        Complete(count); return count;
    }
    // Power is a finite work budget; a larger brush divides it across affected cells.
    public int ApplyPurification(Vector2 position, float power, int radiusCells = 0)
    {
        if (!isActiveAndEnabled || power <= 0 || float.IsNaN(power) || float.IsInfinity(power)) return 0;
        Collect(position, radiusCells);
        if (scratch.Count == 0) return 0;
        float share = sharePowerAcrossCells ? power / scratch.Count : power; int count = 0;
        foreach (var cell in scratch)
        {
            float previous = remaining[cell];
            float value = previous - share;
            if (value <= 0.00001f) { Remove(cell); count++; }
            else if (value < previous)
            {
                remaining[cell] = value;
                spreadingCells.Remove(cell);
                frontier.Remove(cell);
                growingCells.Remove(cell);
                RefreshTile(cell, value);
            }
        }
        Complete(count); return count;
    }
    private void Collect(Vector2 position, int radius)
    {
        scratch.Clear(); var center = Cell(position); radius = Mathf.Clamp(radius,0,16);
        int low = -radius * Unit, high = (radius + 1) * Unit - 1;
        for (int x=low;x<=high;x++) for(int y=low;y<=high;y++)
        {
            var cell = center + new Vector3Int(x,y,0);
            if(infectedSet.Contains(cell)) scratch.Add(cell);
        }
    }
    private void Remove(Vector3Int cell)
    {
        infectedSet.Remove(cell); spreadingCells.Remove(cell); growingCells.Remove(cell); remaining.Remove(cell);
        UpdateFrontierAround(cell);
        corruptionTilemap.SetTile(cell,null);
        if(protectionSeconds > 0) protectedUntil[cell] = Time.time + protectionSeconds;
        MarkPurified(cell, purifiedClock + purifiedSeconds);
        if (expeditionFlood != null) expeditionFlood.OnCellPurified(cell);
        VisualChanged?.Invoke(cell);
    }
    private void MarkPurified(Vector3Int cell, float until)
    {
        if (purifiedTilemap == null || purifiedTile == null) return;
        purifiedUntil[cell] = until;
        purifiedTilemap.SetTile(cell, purifiedTile);
        purifiedTilemap.SetTileFlags(cell, TileFlags.None);
        purifiedTilemap.SetColor(cell, purifiedColor);
    }
    private void Complete(int count)
    {
        if (count <= 0) return;
        // Report whole authored cells, carrying the remainder of a finer Grid.
        purifiedRemainder += count;
        int whole = purifiedRemainder / (Unit * Unit);
        purifiedRemainder -= whole * Unit * Unit;
        if (whole <= 0) return;
        TotalPurifiedCells += whole; Purified?.Invoke(whole);
    }
    // Expire purified land a few times a second, fading it out before it turns neutral again.
    private void AdvancePurified(float deltaTime)
    {
        purifiedClock += deltaTime;
        if (purifiedUntil.Count == 0 || (purifiedTimer -= deltaTime) > 0) return;
        purifiedTimer = .25f;
        scratch.Clear();
        foreach (var entry in purifiedUntil)
        {
            float left = entry.Value - purifiedClock;
            if (left <= 0) scratch.Add(entry.Key);
            else if (left < purifiedFadeSeconds)
            {
                var color = purifiedColor; color.a *= left / purifiedFadeSeconds;
                purifiedTilemap.SetColor(entry.Key, color);
                VisualChanged?.Invoke(entry.Key);
            }
        }
        foreach (var cell in scratch) { purifiedUntil.Remove(cell); purifiedTilemap.SetTile(cell, null); VisualChanged?.Invoke(cell); }
    }
    private bool Protected(Vector3Int cell) => purifiedUntil.ContainsKey(cell) || (protectedUntil.TryGetValue(cell,out float until) && until > Time.time) ||
        (expeditionFlood != null && expeditionFlood.Protects(cell));
    private Vector3Int Cell(Vector2 position) => expeditionMap != null
        ? NavigationGrid.WorldToGroundCell(groundTilemap, position)
        : groundTilemap.WorldToCell(position);
    private bool Walkable(Vector3Int cell) => expeditionMap != null ? expeditionMap.IsTerrainWalkable(cell) :
        groundTilemap.HasTile(cell) && (obstacleTilemap == null || !obstacleTilemap.HasTile(cell));
    private bool TryInfect(Vector3Int cell, bool grow = false)
    {
        if (infectedSet.Count >= Limit || infectedSet.Contains(cell) || Protected(cell) || !Walkable(cell)) return false;
        infectedSet.Add(cell);
        float strength = Mathf.Max(0.01f,resistancePerCell);
        remaining[cell] = grow ? strength * 0.01f : strength;
        if (grow) growingCells.Add(cell); else spreadingCells.Add(cell);
        UpdateFrontierAround(cell);
        corruptionTilemap.SetTile(cell,corruptionTile);
        RefreshTile(cell, remaining[cell]);
        return true;
    }
    private void AdvanceGrowth(float deltaTime)
    {
        float maximum = Mathf.Max(0.01f, resistancePerCell);
        float increase = maximum * deltaTime / Mathf.Max(0.05f, spreadGrowthSeconds);
        for (int i = growingCells.Count - 1; i >= 0; i--)
        {
            Vector3Int cell = growingCells[i];
            float strength = Mathf.Min(maximum, remaining[cell] + increase);
            remaining[cell] = strength;
            RefreshTile(cell, strength);
            if (strength < maximum) continue;
            growingCells.Remove(cell);
            spreadingCells.Add(cell);
            UpdateFrontier(cell);
        }
    }
    private void RefreshTile(Vector3Int cell, float strength)
    {
        float amount = Mathf.Clamp01(strength / Mathf.Max(0.01f, resistancePerCell));
        corruptionTilemap.SetTileFlags(cell, TileFlags.None); // here, so cells placed in bulk can be tinted too
        corruptionTilemap.SetColor(cell, Color.Lerp(new Color(0.3f, 1f, 0.85f, 0.08f), Color.white, amount));
        VisualChanged?.Invoke(cell);
    }
    private void Spread()
    {
        if(spreadingCells.Count == 0) return;
        int added=0, perTick=spreadPerTick*Unit*Unit, attempts=Mathf.Min(spreadingCells.Count*4,128*Unit*Unit);
        for(int i=0;i<attempts && added<perTick && infectedSet.Count<Limit;i++)
        {
            var source=spreadingCells[UnityEngine.Random.Range(0,spreadingCells.Count)];
            if(TryInfect(source+Directions[UnityEngine.Random.Range(0,Directions.Length)], true)) added++;
        }
    }
}
