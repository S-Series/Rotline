using System;
using UnityEngine;

[CreateAssetMenu(menuName = "Game/Expedition/Run Settings")]
public sealed class ExpeditionRunSettings : ScriptableObject
{
    [Serializable]
    public sealed class SpawnPhase
    {
        [Min(0.01f)] public float health = 1, damage = 1, movement = 1, spawnRate = 1;
        public EnemyDefinition[] enemies = Array.Empty<EnemyDefinition>();
    }

    [Min(1)] public float phaseSeconds = 600;
    [Min(0)] public float warningSeconds = 30;
    [Min(1)] public float coreHealth = 100;
    [Min(0.1f)] public float pickupRadius = 1;
    [Min(0.1f)] public float returnRadius = 6; // hold zone around the return anchor
    [Min(0.1f)] public float shopRadius = 3;
    [Min(0.1f)] public float returnSeconds = 30;
    [Min(1)] public float returnSpawnRate = 2; // field spawn multiplier while holding
    [Min(0.5f)] public float reinforcementInterval = 6;
    [Min(0)] public float reinforcementPlayerClearance = 2;
    [Min(2)] public int initialNestEnemies = 4;
    [Min(2)] public int maximumNestEnemies = 10;
    [Range(8, 512)] public int maximumEnemies = 96;
    public SpawnPhase[] phases = Array.Empty<SpawnPhase>();
    [Header("After the last authored phase (endless runs)")]
    [Min(0)] public float endlessHealthPerPhase = .25f;
    [Min(0)] public float endlessDamagePerPhase = .15f;
    [Min(0)] public float endlessSpawnRatePerPhase = .15f;

    // The authored table, or the last one scaled up for every phase past the end.
    internal SpawnPhase PhaseTable(int phase, SpawnPhase scratch)
    {
        var last = phases[Mathf.Min(phase, phases.Length) - 1];
        int extra = phase - phases.Length;
        if (extra <= 0) return last;
        scratch.health = last.health * (1 + endlessHealthPerPhase * extra);
        scratch.damage = last.damage * (1 + endlessDamagePerPhase * extra);
        scratch.movement = last.movement;
        scratch.spawnRate = last.spawnRate * (1 + endlessSpawnRatePerPhase * extra);
        scratch.enemies = last.enemies;
        return scratch;
    }

    internal bool IsValid()
    {
        if (!Positive(phaseSeconds) || !float.IsFinite(warningSeconds) || warningSeconds < 0 || warningSeconds >= phaseSeconds ||
            !Positive(coreHealth) || !Positive(pickupRadius) || !Positive(returnRadius) || !Positive(shopRadius) || !Positive(returnSeconds) || !Positive(returnSpawnRate) ||
            !Positive(reinforcementInterval) || !float.IsFinite(reinforcementPlayerClearance) || reinforcementPlayerClearance < 0 ||
            initialNestEnemies < 2 || maximumNestEnemies < initialNestEnemies || maximumEnemies <= 4L * maximumNestEnemies ||
            maximumEnemies > 512 || phases == null || phases.Length == 0) return false;

        foreach (var phase in phases)
        {
            if (phase == null || !Positive(phase.health) || !Positive(phase.damage) || !Positive(phase.movement) ||
                !Positive(phase.spawnRate) || phase.enemies == null || phase.enemies.Length == 0) return false;
            foreach (var enemy in phase.enemies)
                if (enemy == null || enemy.Prefab == null || enemy.Movement == null) return false;
        }
        return true;
    }

    private static bool Positive(float value) => float.IsFinite(value) && value > 0;
}
