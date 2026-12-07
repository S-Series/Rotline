using System.Collections.Generic;
using UnityEngine;

// Capture the generation of every query result before any damage callback can return/reuse a pooled actor.
public readonly struct EnemyHitCandidate
{
    public readonly EnemyActor Enemy;
    public readonly uint Version;
    private EnemyHitCandidate(EnemyActor enemy) { Enemy = enemy; Version = enemy.SpawnVersion; }
    public bool IsCurrent => Enemy != null && Enemy.SpawnVersion == Version && !Enemy.IsDead && Enemy.isActiveAndEnabled;
    public static void Capture(IReadOnlyList<Collider2D> overlaps, List<EnemyHitCandidate> output, Collider2D exclude = null)
    {
        output.Clear();
        foreach (var collider in overlaps)
        {
            if (collider == null || collider == exclude) continue;
            var enemy = collider.GetComponentInParent<EnemyActor>();
            if (enemy != null && !enemy.IsDead && enemy.isActiveAndEnabled) output.Add(new EnemyHitCandidate(enemy));
        }
    }
}

