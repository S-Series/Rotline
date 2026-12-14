using UnityEngine;

// A movement that stops to aim, then commits to a straight dash (charger).
// The actor reads Dashing to hit on touch; the attack telegraphs read the rest to draw the lane.
public interface IEnemyDash
{
    bool Aiming { get; }
    // The aim no longer follows the target. Step aside now.
    bool AimLocked { get; }
    // 0 when the aim starts, 1 when the dash leaves.
    float AimProgress { get; }
    Vector2 Aim { get; }
    float Length { get; }
    bool Dashing { get; }
}
