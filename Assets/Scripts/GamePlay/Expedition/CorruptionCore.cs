using System;
using UnityEngine;

// A field corruption core. The objects are saved in the scene as an inactive pool;
// CorruptionExpedition places and revives them.
[RequireComponent(typeof(EnemyActor))]
[DisallowMultipleComponent]
public sealed class CorruptionCore : MonoBehaviour
{
    private bool subscribed;
    internal float CorruptTimer;
    public EnemyActor Actor { get; private set; }
    public float Age { get; internal set; }
    public bool Alive => gameObject.activeSelf && Actor != null && !Actor.IsDead;
    internal event Action<CorruptionCore> Destroyed;

    internal void Activate(Vector2 position, float health)
    {
        transform.position = new Vector3(position.x, position.y, transform.position.z);
        Actor = GetComponent<EnemyActor>();
        Actor.InitializeStationaryTarget(health, false);
        if (!subscribed) { Actor.Died += OnDied; subscribed = true; }
        Age = 0;
        gameObject.SetActive(true);
    }

    private void OnDied(EnemyActor actor, Vector2 position)
    {
        gameObject.SetActive(false);
        Destroyed?.Invoke(this);
    }

    private void OnDestroy() { if (subscribed && Actor != null) Actor.Died -= OnDied; }
}
