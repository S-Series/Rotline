using UnityEngine;

public sealed class EnemyTargeting
{
    public Transform Target { get; }
    public float PreferredDistance { get; }
    public float DistanceTolerance { get; }
    public float MinimumDistance { get; }
    public float MaximumDistance { get; }

    public EnemyTargeting(Transform target, float minimumDistance, float maximumDistance)
    {
        Target = target;
        MinimumDistance = Mathf.Max(0f, minimumDistance);
        MaximumDistance = Mathf.Max(MinimumDistance, maximumDistance);
        PreferredDistance = (MinimumDistance + MaximumDistance) * 0.5f;
        DistanceTolerance = (MaximumDistance - MinimumDistance) * 0.5f;
    }

    public Vector2 Approach(Vector2 position)
    {
        if (Target == null) return Vector2.zero;
        Vector2 toTarget = (Vector2)Target.position - position;
        float distance = toTarget.magnitude;
        if (distance <= 0.0001f)
            return MinimumDistance > 0f ? Vector2.right : Vector2.zero;
        // Aim inside the band and keep corrections above steering's small-vector cutoff.
        if (distance > MaximumDistance)
            return toTarget / distance * Mathf.Clamp((distance - PreferredDistance) / 0.5f, 0.02f, 1f);
        if (distance < MinimumDistance)
            return -toTarget / distance * Mathf.Clamp((PreferredDistance - distance) / 0.5f, 0.02f, 1f);
        return Vector2.zero;
    }

    // Straight at the target, ignoring the distance band.
    public Vector2 Toward(Vector2 position)
        => Target != null ? ((Vector2)Target.position - position).normalized : Vector2.zero;

    public bool IsApproaching(Vector2 position)
    {
        return Target != null &&
            ((Vector2)Target.position - position).sqrMagnitude > MaximumDistance * MaximumDistance;
    }
}
