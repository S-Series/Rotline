using System;
using UnityEngine;

public enum IsaacAdvancedKind { Brimstone, TechX, MomsKnife, Technology, Technology2, MonstrosLung,
    ChocolateMilk, SoyMilk, AlmondMilk, CSection, Ipecac, Godhead, Parasite, Haemolacria,
    DrFetus, EpicFetus, CricketsBody, RubberCement, JacobsLadder, Continuum, FruitCake }

[CreateAssetMenu(menuName="Game/Items/Isaac/Advanced Attack Contribution")]
public sealed class IsaacAdvancedAttackModifier : AttackRecipeModifier
{
    [SerializeField] private IsaacAdvancedKind kind;
    [SerializeField] private ProjectileShapeDefinition projectile;
    [SerializeField] private BeamShapeDefinition beam;
    [SerializeField] private RingShapeDefinition ring;
    [SerializeField] private HomingTrajectoryDefinition homing;
    [SerializeField] private LinearTrajectoryDefinition linear;
    [SerializeField] private GameObject visualPrefab;
    [SerializeField] private int patternSeed=12345;
    public IsaacAdvancedKind Kind => kind;
    public override void Apply(AttackRecipe recipe,int stacks)
    {
        if(!Enum.IsDefined(typeof(IsaacAdvancedKind),kind))throw new ArgumentException("Unknown advanced kind.");
        if(stacks<=0)return;
        base.Apply(recipe,stacks);
        recipe.advanced ??=new IsaacAdvancedContributions();
        recipe.advanced.bits |= 1UL<<(int)kind;
        recipe.advanced.patternSeed=patternSeed;
        if(projectile!=null)recipe.advanced.projectile=projectile;
        if(beam!=null)recipe.advanced.beam=beam;
        if(ring!=null)recipe.advanced.ring=ring;
        if(homing!=null)recipe.advanced.homing=homing;
        if(linear!=null)recipe.advanced.linear=linear;
        if(visualPrefab!=null)recipe.advanced.visualPrefab=visualPrefab;
    }
}
[Serializable] public sealed class IsaacAdvancedContributions
{
    public ulong bits;
    public int patternSeed=12345;
    public ProjectileShapeDefinition projectile;
    public BeamShapeDefinition beam;
    public RingShapeDefinition ring;
    public HomingTrajectoryDefinition homing;
    public LinearTrajectoryDefinition linear;
    public GameObject visualPrefab;
    public bool Has(IsaacAdvancedKind kind)=>(bits&(1UL<<(int)kind))!=0;
    public IsaacAdvancedContributions Copy()=>(IsaacAdvancedContributions)MemberwiseClone();
    public void Resolve(AttackRecipe recipe)
    {
        if(bits==0)return;
        if(projectile==null||beam==null||ring==null||homing==null||linear==null||visualPrefab==null||
            visualPrefab.GetComponent<LineRenderer>()==null)throw new ArgumentException("Advanced attacks need authored module/prefab bindings.");
        if(Has(IsaacAdvancedKind.Godhead)){recipe.flatDamageBonus+=.5f;recipe.attackSpeedMultiplier*=.9f;recipe.projectileSpeedMultiplier*=.7f;}
        if(Has(IsaacAdvancedKind.Haemolacria)){recipe.flatDamageBonus+=1;recipe.damageMultiplier*=1.5f;recipe.attackSpeedMultiplier*=.4f;}
        if(Has(IsaacAdvancedKind.Ipecac)){recipe.attackSpeedMultiplier/=3;recipe.projectileSpeedMultiplier*=.8f;}
        if(Has(IsaacAdvancedKind.DrFetus))recipe.attackSpeedMultiplier*=.4f;
        if(Has(IsaacAdvancedKind.Technology2))recipe.attackSpeedMultiplier*=2f/3f;
        if(Has(IsaacAdvancedKind.AlmondMilk)){recipe.attackSpeedMultiplier*=4;recipe.damageMultiplier*=.3f;recipe.knockbackMultiplier*=.2f;recipe.attackSpeedCap=30;}
        else if(Has(IsaacAdvancedKind.SoyMilk)){recipe.attackSpeedMultiplier*=5.5f;recipe.damageMultiplier*=.2f;recipe.knockbackMultiplier*=.2f;recipe.attackSpeedCap=30;}
    }
}
public enum AttackBranchKind { Standard, Melee, Brimstone, TechX, KnifeHeld, KnifeThrown, Technology,
    Technology2, Pellet, Fetus, Ipecac, Haemolacria, Bomb, Airstrike, Explosion, Electric, Status }
[Serializable] public sealed class AdvancedBodySpec
{
    public AttackBranchKind kind;
    public bool homing,poison,burn,aura,parasite,cricketsBody,ladder,bounce,wrap,fruitCake,almond;
    public bool noProcs;
    public int splitGeneration;
    public float explosionDamage,selfDamage,explosionRadius=1.25f;
    public float charge=1f;
    public int seed;
    [NonSerialized] public EnemyActor target;
    public uint targetVersion;
    public Vector2 targetPosition;
    public AdvancedBodySpec Copy()=>(AdvancedBodySpec)MemberwiseClone();
}

