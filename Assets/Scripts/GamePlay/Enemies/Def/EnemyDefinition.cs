using UnityEngine;

[CreateAssetMenu(
    fileName = "EnemyDefinition",
    menuName = "Game/Enemies/Enemy Definition"
)]
public sealed class EnemyDefinition : ScriptableObject
{
    [Header("Alpha presentation and attacks")]
    public Color tint = Color.white;
    [Min(0.2f)] public float size = 1f;
    [Range(0, 3), Tooltip("0 none, 1 aimed shot, 2 ring of shots, 3 lobbed shell.")] public int rangedStyle;
    [Min(0.2f)] public float shotInterval = 2.5f;
    [Header("Identity")]
    [SerializeField]
    private string enemyId;

    [SerializeField]
    private EnemyActor prefab;

    [Header("Stats")]
    [SerializeField]
    private float maxHealth = 10f;

    [SerializeField]
    private float moveSpeed = 2f;

    [SerializeField]
    private float contactDamage = 1f;

    [Header("Targeting and steering")]
    [SerializeField] private EnemyRangeBand rangeBand = EnemyRangeBand.Melee;
    [SerializeField, Min(0f)] private float minimumDistance = 1f;
    [SerializeField, Min(0f)] private float maximumDistance = 1.5f;
    [SerializeField, Min(0f)] private float separationRadius = 0.9f;
    [SerializeField, Range(0f, 1f)] private float separationWeight = 0.45f;
    [SerializeField, Min(0f)] private float meleeAttackRange = 1.5f;

    [Header("Self-destruct")]
    [SerializeField, Min(0f), Tooltip("0 = does not explode. Otherwise the enemy stops once the target is in melee range, " +
        "burns its fuse, then dies in a blast that deals contact damage to a target still inside this radius.")]
    private float explosionRadius;
    [SerializeField, Min(0.05f), Tooltip("Seconds between stopping and the blast. Killing it first prevents the blast.")]
    private float fuseSeconds = 0.9f;

    [Header("Split on death")]
    [SerializeField, Tooltip("Killing this enemy spawns Split Count of these where it died. Empty = does not split.")]
    private EnemyDefinition splitInto;
    [SerializeField, Min(0)] private int splitCount = 2;

    [Header("Corruption trail")]
    [SerializeField, Min(0f), Tooltip("Seconds between corrupting the cell it stands on. 0 = leaves no trail.")]
    private float trailSeconds;

    [Header("Behaviors")]
    [SerializeField]
    private EnemyMovementDefinition movement;

    public string EnemyId => enemyId;
    public EnemyActor Prefab => prefab;

    public float MaxHealth => maxHealth;
    public float MoveSpeed => moveSpeed;
    public float ContactDamage => contactDamage;
    public EnemyRangeBand RangeBand => rangeBand;
    public float MinimumDistance => minimumDistance;
    public float MaximumDistance => Mathf.Max(minimumDistance, maximumDistance);
    public float SeparationRadius => separationRadius;
    public float SeparationWeight => separationWeight;
    public float MeleeAttackRange => meleeAttackRange;
    public float ExplosionRadius => explosionRadius;
    public float FuseSeconds => fuseSeconds;
    public bool Explodes => explosionRadius > 0f;
    public EnemyDefinition SplitInto => splitInto;
    public int SplitCount => splitCount;
    public float TrailSeconds => trailSeconds;

    public EnemyMovementDefinition Movement => movement;

    [ContextMenu("Apply Range Band Distance Preset")]
    private void ApplyRangeBandDistancePreset()
    {
        Vector2 distances = EnemyRangeBands.DefaultDistances(rangeBand);
        minimumDistance = distances.x;
        maximumDistance = distances.y;
    }
}
