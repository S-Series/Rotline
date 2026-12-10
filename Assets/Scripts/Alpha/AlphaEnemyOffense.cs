using UnityEngine;

public sealed class AlphaEnemyOffense : MonoBehaviour
{
    private EnemyActor actor;
    private PlayerHealth target;
    private float remaining;
    [SerializeField] private LineRenderer warning;
    [SerializeField, Min(0)] private float warningRadius = 2.5f;
    // Attack telegraphs: an aimed shot can freeze its direction this long before it fires, so a shown aim line is true.
    // Zero (every spawn starts there) aims at the moment of the shot as before.
    public float AimLockSeconds { get; set; }
    private bool aimLocked;
    private Vector2 lockedAim;
    private bool AimsShots => actor != null && actor.Definition != null && !actor.IsDead && target != null && actor.Definition.rangedStyle == 1;
    // Seconds until the next aimed shot; infinite for enemies that do not aim.
    public float AimedShotIn => isActiveAndEnabled && AimsShots ? remaining : float.PositiveInfinity;
    public bool AimLocked => aimLocked;
    public Vector2 Aim => aimLocked ? lockedAim : ((Vector2)target.transform.position - (Vector2)transform.position).normalized;
    public void Initialize(EnemyActor owner, PlayerHealth player)
    {
        actor = owner; target = player; remaining = owner.Definition.shotInterval;
        AimLockSeconds = 0f; aimLocked = false;
        if (warning == null) { Debug.LogError("Enemy needs its authored attack warning.", this); enabled = false; return; }
        warning.enabled = false;
    }
    private void Update()
    {
        if (actor == null || actor.Definition == null || actor.IsDead || target == null || Time.deltaTime <= 0f) return;
        int style = actor.Definition.rangedStyle;
        if (style == 0) return;
        remaining -= Time.deltaTime * (target.GetComponent<IsaacPassiveRuntime>()?.EnemyTimeFactor ?? 1f);
        warning.enabled = style == 2 && remaining < 0.8f;
        if (warning.enabled)
            for (int i = 0; i < warning.positionCount; i++) { float angle = i * Mathf.PI * 2 / warning.positionCount; warning.SetPosition(i, transform.position + new Vector3(Mathf.Cos(angle), Mathf.Sin(angle)) * warningRadius); }
        if (style == 1 && !aimLocked && remaining > 0f && remaining <= AimLockSeconds) { lockedAim = Aim; aimLocked = true; }
        if (remaining > 0f) return;
        bool enraged = style == 2 && actor.CurrentHealth < actor.MaximumHealth * 0.5f;
        remaining = actor.Definition.shotInterval * (enraged ? 0.7f : 1f);
        Vector2 aim = Aim;
        aimLocked = false;
        int count = style == 2 ? (enraged ? 16 : 10) : 1;
        for (int i = 0; i < count; i++)
        {
            Vector2 direction = count == 1 ? aim : new Vector2(Mathf.Cos(i * Mathf.PI * 2 / count), Mathf.Sin(i * Mathf.PI * 2 / count));
            float damage = (style == 2 ? 8f : 4f) * (actor.ExpeditionSpawnPhase > 0 ? actor.SpawnDamageMultiplier : 1f);
            AlphaHostileShots.Instance?.Fire(transform.position, direction, style == 2 ? 5f : 7f, damage, actor);
        }
    }
    private void OnDisable() { if (warning != null) warning.enabled = false; }
}
