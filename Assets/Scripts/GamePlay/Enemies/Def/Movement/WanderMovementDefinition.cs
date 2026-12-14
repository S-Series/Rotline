using UnityEngine;

// Roams instead of hunting: walks to a random walkable point nearby, then picks another.
// A target inside the enemy's minimum distance makes it run, until it is past the maximum distance.
[CreateAssetMenu(
    fileName = "WanderMovement",
    menuName = "Game/Enemies/Movement/Wander"
)]
public sealed class WanderMovementDefinition
    : EnemyMovementDefinition
{
    [SerializeField, Min(1f)]
    private float wanderRadius = 6f;

    [SerializeField, Min(0.5f), Tooltip("A point not reached in this time is given up, so a blocked way does not hold it.")]
    private float retargetSeconds = 4f;

    public override IEnemyMovementRuntime CreateRuntime(
        EnemyMovementContext context)
    {
        return new Runtime(context, this);
    }

    private sealed class Runtime : IEnemyMovementRuntime
    {
        private const float ArriveDistance = 0.4f;

        private readonly EnemyMovementContext context;
        private readonly WanderMovementDefinition settings;

        private Vector2 destination;
        private float remaining;
        private bool fleeing;

        public Runtime(EnemyMovementContext context, WanderMovementDefinition settings)
        {
            this.context = context;
            this.settings = settings;
        }

        public void Tick(float deltaTime) { }

        public void FixedTick(float fixedDeltaTime)
        {
            Vector2 position = context.Motor.Position;
            Vector2 heading;
            if (Flees(position))
            {
                heading = -context.Targeting.Toward(position);
                remaining = 0f; // roam from wherever the run ends
            }
            else
            {
                remaining -= fixedDeltaTime;
                if (remaining <= 0f || (destination - position).sqrMagnitude < ArriveDistance * ArriveDistance)
                    Pick(position);
                heading = (destination - position).normalized;
            }
            context.Motor.SetVelocity(context.Steering.Direction(position, heading, false) * context.MoveSpeed);
        }

        private bool Flees(Vector2 position)
        {
            if (context.Target == null) return fleeing = false;
            float distance = Vector2.Distance(context.Target.position, position);
            return fleeing = distance < context.Targeting.MinimumDistance ||
                (fleeing && distance < context.Targeting.MaximumDistance);
        }

        private void Pick(Vector2 position)
        {
            remaining = settings.retargetSeconds;
            destination = position; // tries again next step when no walkable point turns up
            for (int i = 0; i < 8; i++)
            {
                Vector2 point = position + Random.insideUnitCircle * settings.wanderRadius;
                if (context.Navigation != null && !context.Navigation.IsWalkable(point)) continue;
                destination = point;
                return;
            }
        }
    }
}
