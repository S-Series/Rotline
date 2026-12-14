using UnityEngine;

// Walks into range, stops to aim, dashes in a straight line, then rests.
// The aim follows the target until it locks shortly before the dash, so stepping aside after the lock dodges it.
// Range is the enemy's maximum distance; a wall on the line keeps it walking instead of aiming.
[CreateAssetMenu(
    fileName = "ChargeMovement",
    menuName = "Game/Enemies/Movement/Charge"
)]
public sealed class ChargeMovementDefinition
    : EnemyMovementDefinition
{
    [SerializeField, Min(0.05f)]
    private float aimSeconds = 0.8f;

    [SerializeField, Min(0f), Tooltip("The aim stops following the target this long before the dash.")]
    private float aimLockSeconds = 0.3f;

    [SerializeField, Min(1f)]
    private float dashSpeedMultiplier = 6f;

    [SerializeField, Min(0.05f)]
    private float dashSeconds = 0.5f;

    [SerializeField, Min(0f)]
    private float restSeconds = 1.2f;

    public override IEnemyMovementRuntime CreateRuntime(
        EnemyMovementContext context)
    {
        return new Runtime(context, this);
    }

    private sealed class Runtime : IEnemyMovementRuntime, IEnemyDash
    {
        private enum Phase { Approach, Aim, Dash, Rest }

        private readonly EnemyMovementContext context;
        private readonly ChargeMovementDefinition settings;

        private Phase phase;
        private float remaining;
        private bool dashMoved;

        public Runtime(EnemyMovementContext context, ChargeMovementDefinition settings)
        {
            this.context = context;
            this.settings = settings;
        }

        public bool Aiming => phase == Phase.Aim;
        public bool AimLocked => Aiming && remaining <= settings.aimLockSeconds;
        public float AimProgress => Aiming ? 1f - Mathf.Clamp01(remaining / settings.aimSeconds) : 0f;
        public Vector2 Aim { get; private set; }
        public float Length => DashSpeed * settings.dashSeconds;
        public bool Dashing => phase == Phase.Dash;

        private float DashSpeed => context.MoveSpeed * settings.dashSpeedMultiplier;

        public void Tick(float deltaTime) { }

        public void FixedTick(float fixedDeltaTime)
        {
            if (context.Target == null)
            {
                phase = Phase.Approach;
                context.Motor.Stop();
                return;
            }

            Vector2 position = context.Motor.Position;
            switch (phase)
            {
                case Phase.Approach:
                    if (!context.Targeting.IsApproaching(position) &&
                        context.Steering.HasClearLine(position))
                    {
                        Enter(Phase.Aim, settings.aimSeconds);
                        break;
                    }
                    context.Motor.SetVelocity(
                        context.Steering.Direction(position, context.Targeting.Toward(position), true) *
                        context.MoveSpeed);
                    return;

                case Phase.Dash:
                    // A wall took the speed away: the dash is over.
                    bool stopped = dashMoved &&
                        context.Motor.Velocity.sqrMagnitude < DashSpeed * DashSpeed * 0.25f;
                    remaining -= fixedDeltaTime;
                    if (stopped || remaining <= 0f)
                    {
                        Enter(Phase.Rest, settings.restSeconds);
                        break;
                    }
                    context.Motor.SetVelocity(Aim * DashSpeed);
                    dashMoved = true;
                    return;

                case Phase.Rest:
                    remaining -= fixedDeltaTime;
                    if (remaining <= 0f) phase = Phase.Approach;
                    break;
            }

            context.Motor.Stop();
            if (phase != Phase.Aim) return;
            if (!AimLocked) Aim = context.Targeting.Toward(position);
            remaining -= fixedDeltaTime;
            if (remaining <= 0f) Enter(Phase.Dash, settings.dashSeconds);
        }

        private void Enter(Phase next, float seconds)
        {
            phase = next;
            remaining = seconds;
            dashMoved = false;
        }
    }
}
