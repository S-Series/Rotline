using UnityEngine;

// The ground inside this radius stays purified for the whole run of a corrupted start (see CorruptionField).
// Put it on a structure in the scene.
[DisallowMultipleComponent]
public sealed class PurifiedSanctuary : MonoBehaviour
{
    [SerializeField, Min(.5f)] private float radius = 8;

    public bool Contains(Vector2 point) => (point - (Vector2)transform.position).sqrMagnitude <= radius * radius;

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(.45f, 1f, .55f);
        Gizmos.DrawWireSphere(transform.position, radius);
    }
}
