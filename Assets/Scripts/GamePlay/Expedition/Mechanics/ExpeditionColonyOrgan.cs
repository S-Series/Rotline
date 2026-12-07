using UnityEngine;

public enum ExpeditionColonyRole { Healing, Movement, Ranged }

[DisallowMultipleComponent, RequireComponent(typeof(EnemyActor))]
public sealed class ExpeditionColonyOrgan : MonoBehaviour
{
    [SerializeField] private GameObject healingVisual;
    [SerializeField] private GameObject movementVisual;
    [SerializeField] private GameObject rangedVisual;
    private ExpeditionColony owner;
    public EnemyActor Actor { get; private set; }
    public uint Version { get; private set; }
    public ExpeditionColonyRole Role { get; private set; }
    public bool IsLive => owner != null && isActiveAndEnabled && Actor != null && Actor.SpawnVersion == Version && !Actor.IsDead;

    internal bool CanBind => owner == null && healingVisual != null && movementVisual != null && rangedVisual != null &&
        GetComponent<Collider2D>() != null && gameObject.layer == 7;

    internal void Bind(ExpeditionColony colony, ExpeditionColonyRole role, float health)
    {
        Actor = GetComponent<EnemyActor>();
        if (Actor.SpawnVersion == 0) Actor.InitializeStationaryTarget(health, grantsCombatKillEffects: false);
        Version = Actor.SpawnVersion;
        owner = colony;
        Role = role;
        healingVisual.SetActive(role == ExpeditionColonyRole.Healing);
        movementVisual.SetActive(role == ExpeditionColonyRole.Movement);
        rangedVisual.SetActive(role == ExpeditionColonyRole.Ranged);
        Actor.Died += OnDeath;
        gameObject.SetActive(!Actor.IsDead);
    }

    private void OnDeath(EnemyActor actor, Vector2 position)
    {
        if (actor.SpawnVersion != Version || owner == null) return;
        gameObject.SetActive(false);
    }

    private void OnDisable()
    {
        if (owner != null) owner.OrganDeactivated(this);
    }

    internal void Detach(ExpeditionColony colony)
    {
        if (owner != colony) return;
        if (Actor != null) Actor.Died -= OnDeath;
        owner = null;
        gameObject.SetActive(false);
    }

    private void OnDestroy()
    {
        if (Actor != null) Actor.Died -= OnDeath;
    }
}
