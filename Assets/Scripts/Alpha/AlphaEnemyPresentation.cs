using UnityEngine;

// Only explicitly opted-in renderers receive per-enemy data; authored sprites are retained.
public sealed class AlphaEnemyPresentation : MonoBehaviour
{
    [SerializeField] private SpriteRenderer body;
    [SerializeField] private SpriteRenderer regularBody;
    [SerializeField] private bool useDefinitionTint;
    [SerializeField] private Transform sizeTarget;
    [SerializeField] private bool useDefinitionSize;

    internal Vector3 SpawnScale(Transform part, EnemyDefinition definition)
        => useDefinitionSize && sizeTarget == part ? Vector3.one * definition.size : part.localScale;

    public void Apply(EnemyDefinition definition)
    {
        if (body != null) body.enabled = true;
        if (regularBody != null) regularBody.enabled = false;
        if (useDefinitionTint && body != null) body.color = definition.tint;
        if (useDefinitionSize && sizeTarget != null) sizeTarget.localScale = Vector3.one * definition.size;
    }
}
