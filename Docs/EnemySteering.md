# Enemy distance bands

Enemy definitions select one of five range categories. The values below are starting points; tune `Minimum Distance` and `Maximum Distance` on each `EnemyDefinition` to match its collider and attack range. The asset context menu **Apply Range Band Distance Preset** copies the category defaults when wanted.

| Category | Inspector value | Default distance |
| --- | --- | --- |
| 근접 | Melee | 1.0–1.5 |
| 근거리 | Close | 2.0–3.0 |
| 중거리 | Medium | 4.0–6.0 |
| 원거리 | Long | 6.0–8.0 |
| 저격 | Sniper | 9.0–12.0 |

The current slime and Chaser use Melee distance-band movement, Shooter uses Medium, and Boss uses Long. Close and Sniper are ready for later enemy definitions. Hopper retains its hop movement, which ignores the distance band while hopping. Each hop takes its heading from the same steering, so hoppers also route around walls.

`EnemyTargeting` computes approach or retreat outside the distance band. `EnemySteering` adds weak local separation from nearby Enemy colliders and steers around walls (see below). `DistanceBandMovementRuntime` applies the result through `EnemyMovementMotor`. Enemies stop approaching inside the band, but may shift gently to separate. There is no slot reservation or orbit behavior.

Enemy–Enemy collision is disabled in the Physics 2D layer matrix. Enemy–World remains enabled. Enemy–Player is currently disabled for crowd movement; `EnemyActor` evaluates melee range or collider contact and deals damage through `PlayerHealth` instead. Player attacks still query Enemy colliders independently of the collision matrix.

For a melee enemy, set `Melee Attack Range` at least as large as `Maximum Distance` if it should hit while stopped. Ranged enemies can use zero to retain contact damage only on physical overlap. `Separation Radius` and `Separation Weight` control crowd spreading without Rigidbody repulsion. The separation query uses a fixed 24-collider buffer; dense crowds may need a spatial index if profiling shows this query becoming expensive.

## Walls

An approaching enemy walks straight at the target while the next 3 units of that line are clear for its body width. When a wall is closer, it follows the navigation route (`NavigationService.GetDirection`: the A* route in an expedition, the flow field elsewhere) and returns to the straight line only once the whole line to the target is clear. The asymmetry keeps an enemy from flipping between the two beside a wall. The line is re-checked every 0.25 s per enemy, not every physics step. The flow field averages equally cheap neighbours, except when they lie on opposite sides (straight behind a symmetric wall), where it picks one.

Every heading, including retreat and separation, is then tested against the grid with the body's box 0.25 units ahead. If the box would enter a wall, the blocked axis is dropped and the enemy runs along the wall at full speed. Friction is not involved: the enemy collider already uses `NoFriction` (friction 0, combine Minimum). The old slowdown came from pressing into the wall at an angle, where physics keeps only the sideways part of the velocity.

The constants are at the top of `EnemySteering`. `EnemyMovementChecks.RunWallBatch` builds a three-cell wall between a slime and the player and requires arrival within 6 s.

## Charge movement

`ChargeMovementDefinition` (Charger) walks toward the target with the same steering until it is within the enemy's `Maximum Distance` and the straight line is clear for its body (`EnemySteering.HasClearLine`). It then stands still and aims for `Aim Seconds`; the aim follows the target until the last `Aim Lock Seconds`, then freezes. The dash runs along the frozen aim at `Move Speed x Dash Speed Multiplier` for `Dash Seconds`, or until a wall takes the speed away, and is followed by `Rest Seconds` standing still. Set `Minimum Distance` to 0 on the enemy so it never backs away.

The runtime implements `IEnemyDash`. `EnemyActor` reads it so a dash hurts on touch at once instead of starting a melee wind-up, and `EnemyAttackTelegraphs` draws the aim line over the dash length, bright once locked. `EnemyMovementChecks.RunChargeBatch` requires a hit on a target that stands still and none on one that steps aside after the lock.
