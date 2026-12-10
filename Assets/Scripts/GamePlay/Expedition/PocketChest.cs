using UnityEngine;

public enum PocketChestState { Locked, Unlocked, Opened }

// One reward chest in a terrain pocket. It stays locked while its guard lives.
// PocketChestRewards places copies of the saved inactive template and drives them.
[DisallowMultipleComponent]
public sealed class PocketChest : MonoBehaviour
{
    [SerializeField] private SpriteRenderer body;
    [SerializeField, Tooltip("Shown only while the chest is locked.")] private GameObject lockMark;
    [SerializeField] private Color lockedColor = new(.45f, .3f, .18f);
    [SerializeField] private Color unlockedColor = new(1f, .8f, .3f);

    private uint guardVersion;

    public PocketChestState State { get; private set; }
    public EnemyActor Guard { get; private set; }
    // False once the guard died or was taken away without dying (cleared enemies).
    public bool HasGuard => Guard != null && Guard.SpawnVersion == guardVersion && Guard.gameObject.activeSelf && !Guard.IsDead;

    internal void Place(Vector2 position)
    {
        transform.position = new Vector3(position.x, position.y, transform.position.z);
        Guard = null;
        Show(PocketChestState.Locked);
        gameObject.SetActive(true);
    }

    internal void SetGuard(EnemyActor guard)
    {
        Guard = guard;
        guardVersion = guard.SpawnVersion;
    }

    internal void Unlock() { if (State == PocketChestState.Locked) Show(PocketChestState.Unlocked); }

    internal void Open()
    {
        Show(PocketChestState.Opened);
        gameObject.SetActive(false);
    }

    private void Show(PocketChestState state)
    {
        State = state;
        if (body != null) body.color = state == PocketChestState.Locked ? lockedColor : unlockedColor;
        if (lockMark != null) lockMark.SetActive(state == PocketChestState.Locked);
    }
}
