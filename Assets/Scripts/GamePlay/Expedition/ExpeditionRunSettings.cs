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
