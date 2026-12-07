using UnityEngine;

public sealed class AlphaEnemyOffense : MonoBehaviour
{
    private EnemyActor actor;
    private PlayerHealth target;
    private float remaining;
    [SerializeField] private LineRenderer warning;
    [SerializeField, Min(0)] private float warningRadius = 2.5f;
    public void Initialize(EnemyActor owner, PlayerHealth player)
    {
        actor = owner; target = player; remaining = owner.Definition.shotInterval;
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
        if (remaining > 0f) return;
        bool enraged = style == 2 && actor.CurrentHealth < actor.MaximumHealth * 0.5f;
        remaining = actor.Definition.shotInterval * (enraged ? 0.7f : 1f);
        Vector2 aim = ((Vector2)target.transform.position - (Vector2)transform.position).normalized;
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
