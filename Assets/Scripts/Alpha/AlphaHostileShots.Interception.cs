using System.Collections.Generic;
using UnityEngine;

public readonly struct HostileShotSnapshot
{
    public readonly long ShotId;
    public readonly uint Generation;
    public readonly Vector2 Position, Velocity;
    public readonly float RemainingLife;
    public readonly PlayerDamageContext Damage;
    internal HostileShotSnapshot(long id, uint generation, Vector2 position, Vector2 velocity, float life, PlayerDamageContext damage)
    { ShotId=id; Generation=generation; Position=position; Velocity=velocity; RemainingLife=life; Damage=damage; }
}

public sealed partial class AlphaHostileShots
{
    private static long nextShotId;
    public IReadOnlyList<HostileShotSnapshot> CaptureShots()
    {
        var result = new List<HostileShotSnapshot>(active.Count);
        foreach (var shot in active)
            if (shot.view != null && shot.life > 0)
                result.Add(new HostileShotSnapshot(shot.id,shot.generation,shot.view.position,shot.velocity,shot.life,shot.damage));
        return result.AsReadOnly();
    }
    // ID identifies a pooled slot; generation identifies one launch. Retire before any caller continues.
    public bool TryIntercept(long shotId, uint generation)
    {
        int index = active.FindIndex(shot => shot.id == shotId && shot.generation == generation);
        if (index < 0) return false;
        var shot = active[index];
        active.RemoveAt(index); shot.view.gameObject.SetActive(false); pooled.Push(shot);
        clearVersion++; // Also ends a projectile update if interception occurred inside a synchronous damage callback.
        return true;
    }
}
