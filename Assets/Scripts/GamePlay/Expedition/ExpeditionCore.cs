using UnityEngine;

[RequireComponent(typeof(EnemyActor))]
[DisallowMultipleComponent]
public sealed class ExpeditionCore : MonoBehaviour
{
    private ExpeditionRun owner;
    private uint version;
    public ExpeditionNestId NestId { get; private set; }
    public EnemyActor Actor { get; private set; }

    internal bool CanBind => owner == null && GetComponent<EnemyActor>() != null && GetComponent<Collider2D>() != null;

    internal void Bind(ExpeditionRun run, ExpeditionNestId id, float health)
    {
        owner = run;
        NestId = id;
        Actor = GetComponent<EnemyActor>();
        Actor.InitializeStationaryTarget(health);
        version = Actor.SpawnVersion;
        Actor.Died += OnDeath;
    }

    private void OnDeath(EnemyActor actor, Vector2 position)
    {
        if (actor.SpawnVersion == version && owner != null) owner.CoreDestroyed(this);
    }

    private void OnDestroy()
    {
        if (Actor != null) Actor.Died -= OnDeath;
    }
}
