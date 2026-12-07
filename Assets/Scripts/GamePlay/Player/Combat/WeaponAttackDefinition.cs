using UnityEngine;

[CreateAssetMenu(
    fileName = "AttackDefinition",
    menuName = "Game/Combat/Attack Definition"
)]
public class WeaponAttackDefinition : ScriptableObject
{
    [SerializeField] private AttackRecipe recipe = new();
    [SerializeField] private System.Collections.Generic.List<AttackCompositionRule> compositionRules = new();
    public AttackRecipe BaseRecipe => recipe.Copy();
    public AttackRecipe ResolveRecipe(System.Collections.Generic.IReadOnlyDictionary<AttackRecipeModifier, int> sources) =>
        AttackRecipeResolver.Resolve(recipe, sources, compositionRules);
    [Header("Attack Components")]
    [SerializeField]
    private GameObject hitboxPrefab;

    [SerializeField]
    private AttackMotionDefinition motion;

    [Header("Stats")]
    [SerializeField, Min(0.01f)]
    private float baseRange = 3f;

    [Header("Timing")]
    [SerializeField, Range(0f, 0.8f)]
    private float windupRatio = 0.2f;

    [SerializeField, Range(0.1f, 0.8f)]
    private float activeRatio = 0.5f;

    public GameObject HitboxPrefab => hitboxPrefab;
    public AttackMotionDefinition Motion => motion;

    public float BaseRange => baseRange;
    public float WindupRatio => windupRatio;

    public float ActiveRatio =>
        Mathf.Min(activeRatio, 1f - windupRatio);


    public virtual WeaponAttackRuntime CreateRuntime(
        PlayerStats stats,
        Transform owner,
        LayerMask enemyLayers,
        AttackRecipe resolvedRecipe = null,
        CombatEffectStateStore effectStates = null)
    {
        AttackRecipe configuration = (resolvedRecipe ?? recipe).Copy();
        configuration.Validate();
        if(configuration.advanced!=null&&configuration.advanced.bits!=0)
            return new AdvancedWeaponAttackRuntime(this,stats,owner,enemyLayers,configuration,effectStates);
        if (configuration.shape != null)
            return new ModularWeaponAttackRuntime(this, stats, owner, enemyLayers, configuration, effectStates);

        if (motion == null || hitboxPrefab == null)
        {
            Debug.LogError(
                $"{name}: 공격 구성 요소가 누락되었습니다.",
                this
            );

            return null;
        }

        if (hitboxPrefab.GetComponent<AttackHitbox>() == null ||
            hitboxPrefab.GetComponent<Collider2D>() == null)
        {
            Debug.LogError(
                $"{name}: Hitbox Prefab 루트에 " +
                "AttackHitbox와 Collider2D가 필요합니다.",
                this
            );

            return null;
        }

        return new ComposedWeaponAttackRuntime(
            this,
            stats,
            owner,
            enemyLayers,
            configuration,
            effectStates
        );
    }
}
