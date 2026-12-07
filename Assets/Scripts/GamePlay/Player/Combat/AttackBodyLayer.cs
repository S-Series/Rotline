using System;
using UnityEngine;

// An authored branch under one accepted action/root, not another input/cooldown or recursive attack.
[Serializable]
public sealed class AttackBodyLayer
{
    public AttackShapeDefinition shape;
    public AttackTrajectoryDefinition trajectory;
    public GameObject visualPrefab;
    public float radius = .2f;
    public float speed = 8f;
    public float maximumLifetime = 6f;
    public float damageScale = 1f;
    public bool unlimitedTargets;
    public bool overkillCarry;
    public AttackBodyLayer Copy() => (AttackBodyLayer)MemberwiseClone();
    public AttackRecipe Build(AttackRecipe parent, AttackSnapshot shot)
    {
        var value = parent.Copy();
        value.bodyLayers.Clear();
        value.shape = shape; value.trajectory = trajectory; value.visualPrefab = visualPrefab;
        value.radius = radius; value.speed = speed; value.unlimitedTargets = unlimitedTargets;
        value.pierceCount = 0; value.overkillCarry = overkillCarry;
        value.emission = null;
        value.lifetime = Mathf.Min(maximumLifetime, shot.Range / Mathf.Max(.01f, speed * shot.ProjectileSpeedMultiplier));
        value.damageMultiplier = damageScale; // parent damage was already resolved into the snapshot
        value.Validate();
        return value;
    }
    public void Validate()
    {
        if (shape == null || trajectory == null || visualPrefab == null || visualPrefab.GetComponent<LineRenderer>() == null)
            throw new ArgumentException("Body layer needs saved shape, trajectory and LineRenderer prefab.");
        if (!float.IsFinite(radius) || radius <= 0 || !float.IsFinite(speed) || speed <= 0 ||
            !float.IsFinite(maximumLifetime) || maximumLifetime <= 0 || !float.IsFinite(damageScale) || damageScale <= 0)
            throw new ArgumentException("Invalid body layer dimensions.");
    }
}

public readonly struct AttackBodySample
{
    public readonly float Age, TravelDistance;
    public readonly Vector2 Position, Origin;
    public AttackBodySample(float age, float travelDistance, Vector2 position, Vector2 origin)
    { Age = age; TravelDistance = travelDistance; Position = position; Origin = origin; }
}

