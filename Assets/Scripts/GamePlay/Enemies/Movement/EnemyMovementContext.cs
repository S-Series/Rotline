using UnityEngine;

public sealed class EnemyMovementContext
{
    public Transform Self { get; }
    public Transform Target { get; }
    public EnemyMovementMotor Motor { get; }
    public NavigationService Navigation { get; }
    public EnemyTargeting Targeting { get; }
    public EnemySteering Steering { get; }

    private readonly float baseMoveSpeed;
    private readonly EnemyActor actor;
    public float MoveSpeed => baseMoveSpeed * (actor != null ? actor.ExpeditionMovementModifier : 1f) *
        (Target != null ? Target.GetComponent<IsaacPassiveRuntime>()?.EnemyTimeFactor ?? 1f : 1f);


    public EnemyMovementContext(
        Transform self,
        Transform target,
        EnemyMovementMotor motor,
        NavigationService navigation,
        EnemyDefinition definition,
        Collider2D bodyCollider,
        float movementMultiplier = 1f)
    {
        Self = self;
        Target = target;
        Motor = motor;
        Navigation = navigation;
        actor = self != null ? self.GetComponent<EnemyActor>() : null;
        baseMoveSpeed = definition.MoveSpeed * movementMultiplier;
        Targeting = new EnemyTargeting(target, definition.MinimumDistance, definition.MaximumDistance);
        Steering = new EnemySteering(self, bodyCollider, navigation,
            definition.SeparationRadius, definition.SeparationWeight, target);
    }
}
