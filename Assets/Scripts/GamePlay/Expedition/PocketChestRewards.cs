using System;
using System.Collections.Generic;
using UnityEngine;

// Puts a locked chest into the side rooms the generated terrain reports (ExpeditionRandomTerrain.Pockets).
// A guard appears when the player comes near; killing it unlocks the chest, and walking up to it opens it.
// Positions come from the map only, so this follows whatever terrain is generated. See Docs/CorruptionExpedition.md 4.5.
[DisallowMultipleComponent]
public sealed class PocketChestRewards : MonoBehaviour
{
    private static readonly Vector2[] GuardOffsets = { Vector2.right, Vector2.left, Vector2.up, Vector2.down, Vector2.zero };

    [SerializeField] private ExpeditionRun run;
    [SerializeField] private SpawnDirector spawner;
    [SerializeField, Tooltip("Saved inactive template. Every chest is a copy of it.")] private PocketChest chestTemplate;
    [Header("Placement")]
    [SerializeField, Range(0, 32)] private int maximumChests = 6;
    [SerializeField, Min(0), Tooltip("Pockets with less free space around their center are skipped.")] private float minimumPocketRadius = 1.5f;
    [SerializeField, Min(0), Tooltip("No chest this close to the start, return or shop.")] private float anchorClearance = 20f;
    [SerializeField, Min(0), Tooltip("Chests keep at least this distance from each other.")] private float minimumSpacing = 25f;
    [Header("Guard")]
    [SerializeField] private EnemyDefinition guardEnemy;
    [SerializeField, Min(1), Tooltip("The guard appears when the player comes this close. Keep it beyond the screen edge.")] private float wakeDistance = 28f;
    [SerializeField, Min(0), Tooltip("How far from the chest the guard stands.")] private float guardDistance = 1.5f;
    [Header("Reward (placeholder)")]
    [SerializeField, Min(0.1f)] private float openRadius = 1.5f;
    [SerializeField, Min(0)] private int coinReward = 20;
    [SerializeField, Tooltip("Opening offers a treasure choice, like a treasure drop.")] private bool treasureChoice = true;

    private readonly List<PocketChest> chests = new();
    private SurvivalRunController survival;
    private bool bound;

    public IReadOnlyList<PocketChest> Chests => chests;
    public int Opened { get; private set; }
    public float WakeDistance => wakeDistance;
    public float AnchorClearance => anchorClearance;
    public float MinimumSpacing => minimumSpacing;
    public event Action<PocketChest> ChestUnlocked;
    public event Action<PocketChest> ChestOpened;

    private void Awake() { if (run != null) run.ActiveTick += Tick; }
    private void OnDestroy() { if (run != null) run.ActiveTick -= Tick; }

    private void Bind()
    {
        bound = true;
        survival = run.GetComponent<SurvivalRunController>();
        var map = run.Map;
        if (chestTemplate == null || !map.TryGetComponent<ExpeditionRandomTerrain>(out var terrain)) return;
        // Widest pockets first, as the terrain lists them.
        foreach (var pocket in terrain.Pockets)
        {
            if (chests.Count >= maximumChests) break;
            if (pocket.Radius < minimumPocketRadius || !map.IsReachable(pocket.Center) ||
                Near(pocket.Center, map.StartPosition, anchorClearance) || Near(pocket.Center, map.ReturnPosition, anchorClearance) ||
                Near(pocket.Center, map.ShopPosition, anchorClearance)) continue;
            bool crowded = false;
            foreach (var other in chests) crowded |= Near(pocket.Center, other.transform.position, minimumSpacing);
            if (!crowded) PlaceChest(pocket.Center);
        }
    }

    private static bool Near(Vector2 a, Vector2 b, float distance) => (a - b).sqrMagnitude < distance * distance;

    // Checks place a chest directly; play places them from the terrain pockets.
    public PocketChest PlaceChest(Vector2 position)
    {
        var chest = Instantiate(chestTemplate, chestTemplate.transform.parent);
        chest.name = $"{chestTemplate.name} {chests.Count + 1}";
        chest.Place(position);
        chests.Add(chest);
        return chest;
    }

    private void Tick(float deltaTime)
    {
        if (!bound) Bind();
        Vector2 player = survival.Player.transform.position;
        foreach (var chest in chests)
        {
            if (chest.State == PocketChestState.Opened) continue;
            if (chest.State == PocketChestState.Locked)
            {
                if (!chest.HasGuard && Near(chest.transform.position, player, wakeDistance)) SpawnGuard(chest);
            }
            else if (Near(chest.transform.position, player, openRadius))
            {
                Open(chest);
                return; // the reward choice changes the run state; the other chests wait for the next tick
            }
        }
    }

    // A full enemy cap or a blocked spot returns null; the next tick tries again.
    private void SpawnGuard(PocketChest chest)
    {
        if (guardEnemy == null) { chest.Unlock(); return; }
        Vector2 center = chest.transform.position;
        EnemyActor guard = null;
        foreach (var offset in GuardOffsets)
            if ((guard = spawner.SpawnSpecific(guardEnemy, center + offset * guardDistance)) != null) break;
        if (guard == null) return;
        var table = run.CurrentTable;
        guard.ScaleDifficulty(table.health, table.damage);
        chest.SetGuard(guard);
        // The pool clears this subscription when it takes the actor back.
        guard.Died += (_, _) => { chest.Unlock(); ChestUnlocked?.Invoke(chest); };
    }

    private void Open(PocketChest chest)
    {
        if (!run.IsActivePlay) return;
        chest.Open();
        Opened++;
        survival.GetComponent<AlphaRunController>()?.GrantKillCoins(coinReward);
        ChestOpened?.Invoke(chest);
        if (treasureChoice) survival.QueueReward(true);
    }
}
