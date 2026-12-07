using UnityEngine;

public sealed class ComposedWeaponAttackRuntime
    : WeaponAttackRuntime
{
    // 현재 검의 회전 판정용 임시 샘플링 해상도.
    // 추후 Motion별 충돌 검사 정책으로 분리할 예정.
    private const int FullSweepSampleCount = 24;

    private readonly WeaponAttackDefinition settings;
    private readonly AttackRecipe recipe;
    protected override AttackRecipe Configuration => recipe;
    private readonly AttackTriggerRuntime input;
    private readonly AttackExecutionRuntime execution;
    private AttackExecutionRuntime.AttackContext attackContext;
    private float charge = 1f;
    public override bool IsCharging => !IsDisposed && input != null && input.IsCharging;
    public override bool RequiresChargeInput => input != null && input.RequiresChargeInput;

    private readonly GameObject attackObject;
    private readonly AttackHitbox hitbox;
    private sealed class Blade
    {
        public GameObject Object;
        public AttackHitbox Hitbox;
        public AttackSnapshot Shot;
        public AttackTrajectoryRuntime Trajectory;
        public AttackExecutionRuntime.ExternalAttack Context;
    }
    private readonly System.Collections.Generic.List<Blade> blades = new();
    public int ActiveBodyCount => execution.ActiveBodyCount;
    public override AttackExecutionRuntime.ExternalAttack CreateProjectileAttack(AttackSnapshot shot) =>
        IsAttacking ? execution.CreateExternal(attackContext, shot) : null;

    private AttackSnapshot currentAttack;
    private float layerRange;

    private float elapsed;

    private bool reverseNextAttack;
    private bool reverseCurrentAttack;

    private bool activationNotified;


    public ComposedWeaponAttackRuntime(
        WeaponAttackDefinition definition,
        PlayerStats stats,
        Transform owner,
        LayerMask enemyLayers,
        AttackRecipe recipe = null,
        CombatEffectStateStore effects = null)
        : base(definition, stats, owner, enemyLayers, effects)
    {
        settings = definition;
        this.recipe = (recipe ?? new AttackRecipe()).Copy();
        execution = new AttackExecutionRuntime(owner, enemyLayers, EffectStates);

        try
        {
            input = this.recipe.CreateTrigger(request =>
            {
                charge = request.Charge;
                return RequestAttack(request.Direction);
            }, CancelAttack);
            for (int i = 0; i < this.recipe.projectileCount; i++)
            {
                var body = new Blade { Object = Object.Instantiate(definition.HitboxPrefab, owner) };
                blades.Add(body);
                body.Object.name = "AttackInstance";
                body.Object.transform.localPosition = Vector3.zero;
                body.Object.transform.localRotation = Quaternion.identity;
                body.Object.transform.localScale = Vector3.one;
                body.Hitbox = body.Object.GetComponent<AttackHitbox>();
                body.Hitbox.Initialize(body.Object.GetComponent<Collider2D>(), enemyLayers);
            }
            attackObject = blades[0].Object;
            hitbox = blades[0].Hitbox;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public override void PrimaryHeld(Vector2 direction)
    {
        if (!IsDisposed) input.Held(direction);
    }
    public override void PrimaryStarted(Vector2 direction)
    { if (CanStart && !IsCharging) input.Started(direction); }
    public override void PrimaryReleased(Vector2 direction)
    { if (!IsDisposed) input.Released(direction); }
    protected override void TickPersistent(float deltaTime)
    {
        input.Tick(deltaTime);
        execution.Tick(deltaTime);
    }


    protected override void StartAttack(
        AttackSnapshot attack)
    {
        float scale = recipe.radius / Mathf.Max(.01f, settings.BaseRecipe.radius);
        layerRange = attack.Range;
        if (recipe.radiusScalesWithCharge) scale *= Mathf.Max(.05f, charge);
        currentAttack = new AttackSnapshot(attack.Direction, attack.Damage * recipe.damageMultiplier *
            (Owner.GetComponent<IsaacPassiveRuntime>()?.OutgoingDamageMultiplier ?? 1f) + recipe.postDamageBonus,
            attack.Range * scale, attack.Duration, charge, attack.ProjectileSpeedMultiplier,attack.HasAimPosition?attack.AimPosition:(Vector2?)null);
        attackContext = execution.CreateAttack(recipe, currentAttack);
        var fan = new System.Collections.Generic.List<AttackEmission>();
        AttackEmissionDefinition.Fan(recipe, fan);
        for (int i = 0; i < blades.Count; i++)
        {
            var body = blades[i];
            Vector2 direction = Quaternion.Euler(0, 0, fan[i].Angle) * attack.Direction;
            body.Shot = new AttackSnapshot(direction, currentAttack.Damage, currentAttack.Range,
                currentAttack.Duration, charge, attack.ProjectileSpeedMultiplier,attack.HasAimPosition?attack.AimPosition:(Vector2?)null);
            body.Context = execution.CreateExternal(attackContext, body.Shot, false);
            body.Context?.BindCancel(body.Hitbox.End);
            body.Trajectory = recipe.trajectory?.CreateRuntime(Owner, EnemyLayers, Owner.position,
                direction, recipe.speed * attack.ProjectileSpeedMultiplier);
            body.Hitbox.End();
            body.Object.transform.localScale = Vector3.one * currentAttack.Range;
        }

        elapsed = 0f;
        activationNotified = false;

        // 현재 공격의 방향을 확정한다.
        // 다음 공격의 방향은 미리 반전해 둔다.
        if (settings.Motion.AlternateDirection)
        {
            reverseCurrentAttack = reverseNextAttack;
            reverseNextAttack = !reverseNextAttack;
        }
        else
        {
            reverseCurrentAttack = false;
        }

        ApplyProgress(0f, 0f);
    }


    protected override bool UpdateAttack(
        float deltaTime)
    {
        float duration = currentAttack.Duration;
        var context = attackContext;

        if (duration <= 0f)
        {
            foreach (var body in blades) body.Hitbox.End();
            return false;
        }

        float previousElapsed = elapsed;

        elapsed = Mathf.Min(
            duration,
            elapsed + Mathf.Max(0f, deltaTime)
        );

        float windupEnd =
            duration * settings.WindupRatio;

        float activeEnd =
            duration * (
                settings.WindupRatio +
                settings.ActiveRatio
            );

        // 이번 프레임에 활성 구간 일부라도
        // 통과했다면 판정을 실행한다.
        bool crossesActiveWindow =
            previousElapsed < activeEnd &&
            elapsed >= windupEnd &&
            elapsed > previousElapsed &&
            activeEnd > windupEnd;

        if (crossesActiveWindow)
        {
            float fromTime = Mathf.Clamp(
                previousElapsed,
                windupEnd,
                activeEnd
            );

            float toTime = Mathf.Clamp(
                elapsed,
                windupEnd,
                activeEnd
            );

            float fromProgress = Mathf.InverseLerp(
                windupEnd,
                activeEnd,
                fromTime
            );

            float toProgress = Mathf.InverseLerp(
                windupEnd,
                activeEnd,
                toTime
            );

            bool newlyActivated = !activationNotified;

            if (newlyActivated)
            {
                // 공격 시작 자세를 먼저 적용한다.
                ApplyProgress(fromProgress, fromTime);

                foreach (var body in blades)
                {
                    var handle = body.Context;
                    if (handle == null || !handle.IsAlive) continue;
                    body.Hitbox.Begin(new DamageContext(Owner, body.Shot.Damage, body.Shot.Direction),
                        recipe.CreateHitPolicy(), target => handle.Hit(target));
                }

                activationNotified = true;
                execution.Activate(attackContext, Owner.position);
                if (!IsAttacking || IsDisposed || attackContext != context) return false;
                execution.EmitLayers(attackContext, Owner.position, layerRange);
                if (!IsAttacking || IsDisposed || attackContext != context) return false;
                foreach (var body in blades)
                {
                    body.Context?.Emit(body.Object.transform.position);
                    if (!IsAttacking || IsDisposed || attackContext != context) return false;
                }

                // 검기는 공격당 정확히 한 번 발사한다.
                PublishBundle(execution.CaptureBasicBundle(attackContext,Owner.position,settings,layerRange));
                NotifyAttackActiveStarted(currentAttack);

                // 유물 효과 실행 도중 공격이 취소되거나
                // 소유자가 비활성화됐을 수 있다.
                if (!IsAttacking || IsDisposed || attackContext != context)
                {
                    return false;
                }
            }

            // 활성 구간을 지나가는 비율만큼
            // 회전 경로를 나눠 검사한다.
            int steps = Mathf.Max(
                1,
                Mathf.CeilToInt(
                    (toProgress - fromProgress) *
                    FullSweepSampleCount
                )
            );
            foreach (var body in blades)
                if (body.Trajectory != null) steps = Mathf.Max(steps, Mathf.CeilToInt(
                    (toTime - fromTime) * body.Trajectory.MaximumSpeed / Mathf.Max(.05f, currentAttack.Range * .1f)));
            steps = Mathf.Min(2048, steps);

            // 첫 활성화 시에는 시작 지점도 검사.
            // 계속 진행 중이었다면 지난 프레임의
            // 마지막 지점이 이미 검사됐으므로 생략.
            int firstStep = newlyActivated ? 0 : 1;

            for (int i = firstStep; i <= steps; i++)
            {
                if (!IsAttacking || IsDisposed || attackContext != context)
                {
                    return false;
                }

                float interpolation =
                    i / (float)steps;

                float progress = Mathf.Lerp(
                    fromProgress,
                    toProgress,
                    interpolation
                );

                float age = Mathf.Lerp(fromTime, toTime, interpolation);
                ApplyProgress(progress, age);
                foreach (var body in blades)
                {
                    body.Hitbox.Scan(age);
                    if (!IsAttacking || IsDisposed || attackContext != context) return false;
                }
            }
        }

        // 활성 구간을 통과한 프레임에서도
        // 위의 경로 검사를 끝낸 뒤 Collider 종료.
        if (elapsed >= activeEnd)
        {
            foreach (var body in blades) body.Hitbox.End();
        }

        // 공격 전체 시간이 끝났는지 검사.
        if (elapsed >= duration)
        {
            foreach (var body in blades)
            {
                body.Context?.End(body.Object.transform.position, true);
                if (!IsAttacking || IsDisposed || attackContext != context) return false;
            }
            context.Finished = true;
        }
        return elapsed < duration;
    }


    protected override void UpdatePhysics()
    {
        // 현재 근접 공격은 UpdateAttack에서
        // 위치 갱신과 명중 판정을 수행한다.
    }


    protected override void CancelCurrentAttack()
    {
        activationNotified = false;
        input?.Cancel();
        execution?.Cancel();

        foreach (var body in blades) body.Hitbox?.End();
    }


    protected override void ReleaseAttack()
    {
        execution?.Dispose();
        foreach (var body in blades)
        {
            body.Hitbox?.End();
            if (body.Object == null) continue;
            if (Application.isPlaying) Object.Destroy(body.Object);
            else Object.DestroyImmediate(body.Object);
        }
    }


    private void ApplyProgress(float progress, float age)
    {
        // 역방향 공격에서는 진행도만 반전한다.
        float motionProgress = reverseCurrentAttack
            ? 1f - progress
            : progress;

        foreach (var body in blades)
        {
            settings.Motion.ApplyPose(body.Object.transform, body.Shot, motionProgress);
            if (body.Trajectory != null)
            {
                var pose = body.Trajectory.Evaluate(age);
                body.Object.transform.position += (Vector3)pose.Position - Owner.position;
                float aim = Mathf.Atan2(body.Shot.Direction.y, body.Shot.Direction.x) * Mathf.Rad2Deg;
                body.Object.transform.rotation = pose.Rotation * Quaternion.Euler(0, 0, -aim) * body.Object.transform.rotation;
            }
            body.Context?.UpdateMotion(age, body.Object.transform.position);
        }
    }
}
