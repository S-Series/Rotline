using UnityEngine;

// Prefab collider AABB in world axes, relative to the spawned actor's origin.
internal static class EnemySpawnFootprint
{
    internal static bool TryRead(EnemyDefinition definition, Transform poolParent, out Rect footprint)
    {
        footprint = default;
        var prefab = definition.Prefab;
        var root = prefab.transform;
        var presentation = AlphaSession.Active ? prefab.GetComponent<AlphaEnemyPresentation>() : null;
        var parentMatrix = poolParent.localToWorldMatrix;
        Vector2 minimum = new(float.PositiveInfinity, float.PositiveInfinity);
        Vector2 maximum = new(float.NegativeInfinity, float.NegativeInfinity);
        foreach (var collider in prefab.GetComponentsInChildren<Collider2D>(true))
        {
            if (!collider.enabled || !ActiveBelowRoot(collider.transform, root)) continue;
            if (!TryLocalRect(collider, out var local)) return false;
            Matrix4x4 toRoot = Matrix4x4.identity;
            for (Transform part = collider.transform;; part = part.parent)
            {
                Vector3 scale = presentation != null ? presentation.SpawnScale(part, definition) : part.localScale;
                Vector3 position = part == root ? Vector3.zero : part.localPosition;
                toRoot = Matrix4x4.TRS(position, part.localRotation, scale) * toRoot;
                if (part == root) break;
            }
            Include(local.min);
            Include(local.max);
            Include(new Vector2(local.xMin, local.yMax));
            Include(new Vector2(local.xMax, local.yMin));

            void Include(Vector2 corner)
            {
                Vector2 offset = parentMatrix.MultiplyVector(toRoot.MultiplyPoint3x4(corner));
                minimum = Vector2.Min(minimum, offset);
                maximum = Vector2.Max(maximum, offset);
            }
        }
        if (!float.IsFinite(minimum.x) || maximum.x <= minimum.x || maximum.y <= minimum.y) return false;
        footprint = Rect.MinMaxRect(minimum.x, minimum.y, maximum.x, maximum.y);
        return true;
    }

    private static bool ActiveBelowRoot(Transform part, Transform root)
    {
        for (; part != root; part = part.parent) if (!part.gameObject.activeSelf) return false;
        return true;
    }

    private static bool TryLocalRect(Collider2D collider, out Rect rect)
    {
        Vector2 extent;
        switch (collider)
        {
            case BoxCollider2D box:
                extent = box.size * .5f + Vector2.one * box.edgeRadius;
                break;
            case CircleCollider2D circle:
                extent = Vector2.one * circle.radius;
                break;
            case CapsuleCollider2D capsule:
                extent = capsule.size * .5f;
                break;
            default:
                rect = default;
                return false;
        }
        rect = new Rect(collider.offset - extent, extent * 2);
        return true;
    }
}
