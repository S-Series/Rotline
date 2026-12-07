using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

[InitializeOnLoad] public static partial class IsaacAdvancedChecks
{
    const string Key="Rotline.IsaacAdvancedChecks";
    static readonly List<Object> fixtures=new();static readonly List<object> unused=new();
    static SurvivalRunController run;static PlayerItemInventory inventory;static PlayerCombatController combat;static SpawnDirector spawner;
    static EnemyDefinition enemyDefinition;static WeaponAttackDefinition weapon;static IsaacAdvancedProbe probe;
    static readonly List<AttackObservation> observations=new();static readonly List<IsaacAdvancedRecord> records=new();
    static readonly HashSet<AdvancedWeaponAttackRuntime> observedRuntimes=new();
    static IEnumerator cases;static bool started,errors;static int assertions;static double next;
    static IsaacAdvancedChecks()
    {
        if(!SessionState.GetBool(Key,false))return;BatchCheckGuard.RestoreProfile();next=EditorApplication.timeSinceStartup+2;
        Application.logMessageReceived+=OnLog;EditorApplication.update+=Tick;
    }
    public static void RunBatch()=>BatchCheckGuard.Run(Key,240,()=>{SessionState.SetBool(Key+".BoundaryOnly",false);BatchCheckGuard.Gameplay();EditorApplication.isPlaying=true;});
    public static void RunBoundaryBatch()=>BatchCheckGuard.Run(Key,100,()=>{SessionState.SetBool(Key+".BoundaryOnly",true);BatchCheckGuard.Gameplay();EditorApplication.isPlaying=true;});
    static void OnLog(string message,string trace,LogType kind){if(kind==LogType.Error||kind==LogType.Exception||kind==LogType.Assert)errors=true;}
    static void Tick()
    {
        if(!EditorApplication.isPlaying||EditorApplication.timeSinceStartup<next)return;
        try{if(!started){Prepare();cases=SessionState.GetBool(Key+".BoundaryOnly",false)?BoundaryCases():Cases();started=true;}if(!cases.MoveNext()){Need(!errors,"No game errors.");Finish(0);}}
        catch(Exception error){Debug.LogException(error);Finish(1);}
    }
    static void Prepare()
    {
        run=Object.FindFirstObjectByType<SurvivalRunController>();inventory=run.Player.GetComponent<PlayerItemInventory>();combat=run.Player.GetComponent<PlayerCombatController>();
        spawner=Object.FindFirstObjectByType<SpawnDirector>();spawner.SuspendSpawning=true;spawner.ClearEnemies();
        run.Player.GetComponent<PlayerMovement>().enabled=false;run.Player.GetComponent<Rigidbody2D>().linearVelocity=Vector2.zero;
        run.Player.GetComponent<AlphaCorruptionHazard>().enabled=false;Mode(PlayerMode.Purification);
        foreach(var source in new List<ItemAcquisition>(inventory.Items))inventory.RemoveSource(source.SourceId);
        var stats=run.Player.Stats;
        foreach(var pair in new[]{(StatKey.AttackPower,10f),(StatKey.AttackSpeed,10f),(StatKey.CriticalChance,0f),(StatKey.KnockbackPower,0f),(StatKey.HealthRegen,0f),(StatKey.DamageReduction,0f)})
            stats.AddModifier(pair.Item1,ModifierType.BaseFlat,pair.Item2-stats.GetValue(pair.Item1));
        enemyDefinition=Object.Instantiate(Asset<EnemyDefinition>("Assets/Data/Enemies/Def/EnemySlime.asset"));fixtures.Add(enemyDefinition);
        JsonUtility.FromJsonOverwrite("{\"maxHealth\":100000,\"contactDamage\":0,\"moveSpeed\":0,\"meleeAttackRange\":0}",enemyDefinition);
        Debug.Log("[IsaacAdvanced] Controlled isolated checks; no normal-play or balance claim.");
    }
    static IEnumerator Cases()
    {
        foreach(IsaacAdvancedKind kind in Enum.GetValues(typeof(IsaacAdvancedKind)))
        {
            Single(kind);Record(kind);Debug.Log("[IsaacAdvanced] PASS single "+kind);yield return null;
        }
        Compound();yield return null;
        BundleAndPermit();yield return null;
        Cancellation();yield return null;
        ReverseOrder();yield return null;
        Safety();yield return null;
        BoundaryChecks();yield return null;
        PassiveCombinations();yield return null;
        foreach(var step in PairMatrix())yield return step;
        Mode(PlayerMode.Purification);Clear();
    }
    static void Single(IsaacAdvancedKind kind)
    {
        Setup(kind);var target=Target(new Vector2(2,0));
        switch(kind)
        {
            case IsaacAdvancedKind.Brimstone:
                Shoot();Advance(.7f);Need(Hits(AttackBranchKind.Brimstone).Count==9,"Brimstone exactly nine actual hits.");Near(Hits(AttackBranchKind.Brimstone)[0].Result.ResolvedDamage,10,"Brimstone tick damage.");break;
            case IsaacAdvancedKind.TechX:
                spawner.ClearEnemies();var inner=Target(Vector2.zero);var outer=Target(new Vector2(0,1.5f));
                Shoot();Advance(.001f);Need(Hits(AttackBranchKind.TechX).Exists(x=>x.Target==outer),"Ring circumference hits outer target.");
                Need(!Hits(AttackBranchKind.TechX).Exists(x=>x.Target==inner),"Ring center has no hit.");break;
            case IsaacAdvancedKind.MomsKnife:
                spawner.ClearEnemies();Target(new Vector2(.8f,0));Ready();Runtime.PrimaryStarted(Vector2.right);Advance(.2f);
                Need(Hits(AttackBranchKind.KnifeHeld).Count>=2,"Held knife contact damages.");Runtime.PrimaryReleased(Vector2.right);Advance(.65f);
                Need(Hits(AttackBranchKind.KnifeThrown).Exists(x=>Mathf.Abs(x.Result.ResolvedDamage-60)<.01),"Knife forward sixfold.");
                Need(Hits(AttackBranchKind.KnifeThrown).Exists(x=>Mathf.Abs(x.Result.ResolvedDamage-20)<.01),"Knife return twofold.");
                Need(State.Attacks.Count==1,"Knife charge/throw one root admission.");break;
            case IsaacAdvancedKind.Technology:
                Shoot();Advance(.03f);Need(Hits(AttackBranchKind.Technology).Count==1,"Technology one piercing hit.");break;
            case IsaacAdvancedKind.Technology2:
                Mode(PlayerMode.Combat);Shoot();Advance(.61f);Need(Hits(AttackBranchKind.Technology2).Count>=9,"Technology2 continuous segments.");
                Near(Hits(AttackBranchKind.Technology2)[0].Result.ResolvedDamage,1.3f,"Technology2 13 percent.");Mode(PlayerMode.Purification);break;
            case IsaacAdvancedKind.MonstrosLung:
                Shoot();Advance(.6f);Need(Emits(AttackBranchKind.Pellet)==14&&Hits(AttackBranchKind.Pellet).Count>0,"Monstro fourteen real pellets.");break;
            case IsaacAdvancedKind.ChocolateMilk:
                Shoot(.25f);Advance(.4f);Near(State.Hits[0].Result.ResolvedDamage,10.75f,"Quarter chocolate charge.");
                Setup(kind);Target(new Vector2(2,0));Shoot();Advance(.4f);Near(State.Hits[0].Result.ResolvedDamage,40,"Full chocolate charge.");break;
            case IsaacAdvancedKind.SoyMilk:
                Shoot();Advance(.4f);Near(State.Hits[0].Result.ResolvedDamage,2,"Soy low damage.");Near(Runtime.NextAttackTime-Time.time,1f/30,"Soy actual rate cap.");Need(!Runtime.RequiresChargeInput,"Soy automatic.");break;
            case IsaacAdvancedKind.AlmondMilk:
                Setup(kind,0);Shoot();Advance(.4f);Need(Runtime.Execution.GetBranchSamples().Count>0&&Mathf.Abs(Runtime.Execution.GetBranchSamples()[0].Position.y-run.Player.transform.position.y)>.01f,"Almond actual non-linear trajectory.");
                Setup(kind,0);Target(new Vector2(2,0),100000,1);Shoot();Advance(.4f);Need(State.Hits.Count>0,"Almond actual damage.");Near(State.Hits[0].Result.ResolvedDamage,3,"Almond low damage.");break;
            case IsaacAdvancedKind.CSection:
                Ready();Runtime.PrimaryHeld(Vector2.right);Need(State.Attacks.Count==0,"C Section delayed auto charge.");Advance(.31f);Runtime.PrimaryHeld(Vector2.right);Advance(1.1f);
                Need(Hits(AttackBranchKind.Fetus).Count>=2,"Fetus repeats while inside.");Near(Hits(AttackBranchKind.Fetus)[0].Result.ResolvedDamage,7.5f,"Fetus damage.");break;
            case IsaacAdvancedKind.Ipecac:
                spawner.ClearEnemies();Target(new Vector2(.8f,0));Set(run.Health,"immuneUntil",0f);float hp=run.Health.Current;
                Shoot();Advance(.7f);Need(Hits(AttackBranchKind.Explosion).Exists(x=>Mathf.Abs(x.Result.ResolvedDamage-50)<.01),"Ipecac real fifty damage explosion.");
                Near(hp-run.Health.Current,6,"Ipecac self harm.");Advance(3.1f);Need(Hits(AttackBranchKind.Status).Count>=6,"Ipecac poison ticks.");break;
            case IsaacAdvancedKind.Godhead:
                spawner.ClearEnemies();Target(new Vector2(2,.9f));Shoot();Advance(.7f);Need(State.Hits.Exists(x=>x.OriginKind==CombatEventOrigin.Proc&&Mathf.Abs(x.Result.ResolvedDamage-2)<.01),"Godhead aura real fixed damage.");break;
            case IsaacAdvancedKind.Parasite:
                Shoot();Advance(.4f);Need(observations.Exists(x=>x.Kind==AttackObservationKind.Split&&x.Value==2),"Parasite real two-way split.");
                Need(State.Emits.Exists(x=>x.ChainDepth>0),"Parasite child emitted.");break;
            case IsaacAdvancedKind.Haemolacria:
                Shoot();Advance(.7f);Need(observations.Exists(x=>x.Kind==AttackObservationKind.Split&&x.Value>=6&&x.Value<=11),"Haemolacria six to eleven burst.");
                Need(State.Emits.Exists(x=>x.ChainDepth>0&&x.Attack.Damage>=8.24f&&x.Attack.Damage<=13.76f),"Haemolacria child damage range.");break;
            case IsaacAdvancedKind.DrFetus:
                Setup(kind,12345,new Rect(-1,-1,2,2));Target(new Vector2(.8f,0));Set(run.Health,"immuneUntil",0f);hp=run.Health.Current;
                Shoot();Advance(.9f);Need(Hits(AttackBranchKind.Explosion).Count==0,"Bomb does not explode early.");Advance(.2f);
                Need(Hits(AttackBranchKind.Explosion).Exists(x=>Mathf.Abs(x.Result.ResolvedDamage-80)<.01),"Bomb damage formula.");Near(hp-run.Health.Current,6,"Bomb self harm.");break;
            case IsaacAdvancedKind.EpicFetus:
                spawner.ClearEnemies();Target(new Vector2(5,3));Runtime.SetAimPoint((Vector2)run.Player.transform.position+new Vector2(5,3));Shoot(1,false);
                Advance(1.4f);Need(Hits(AttackBranchKind.Explosion).Count==0,"Airstrike delayed.");Advance(.2f);
                Need(Hits(AttackBranchKind.Explosion).Exists(x=>Mathf.Abs(x.Result.ResolvedDamage-200)<.01),"Airstrike at mouse point.");break;
            case IsaacAdvancedKind.CricketsBody:
                Setup(kind,12345,new Rect(-4,-4,8,8));Target(new Vector2(3.9f,.8f));Shoot();Advance(.8f);
                Need(observations.Exists(x=>x.Kind==AttackObservationKind.Split&&x.Value==4),"Cricket four-way natural burst.");
                Need(State.Hits.Exists(x=>x.ChainDepth>0&&Mathf.Abs(x.Result.ResolvedDamage-5)<.01),"Cricket children actual half damage.");break;
            case IsaacAdvancedKind.RubberCement:
                Setup(kind,12345,new Rect(-1,-1,2,2));Target(new Vector2(-.8f,0));Shoot();Advance(.5f);
                Need(observations.Exists(x=>x.Kind==AttackObservationKind.Bounce)&&State.Hits.Count>0,"Bounce reaches rear target.");break;
            case IsaacAdvancedKind.JacobsLadder:
                var secondary=Target(new Vector2(3.5f,0));Shoot();Advance(.6f);
                Need(Hits(AttackBranchKind.Electric).Count==4,"Four real chain sparks.");Near(100000-secondary.CurrentHealth,20,"Electric damage on nearby target.");break;
            case IsaacAdvancedKind.Continuum:
                Setup(kind,12345,new Rect(-1,-1,2,2));Target(new Vector2(-.6f,0));Shoot();Advance(.4f);
                Need(observations.Exists(x=>x.Kind==AttackObservationKind.Wrap)&&State.Hits.Count>0,"Wrap hits opposite side.");
                Need(State.Hits[0].BodySample.TravelDistance<2,"Wrap does not add teleport distance.");break;
            case IsaacAdvancedKind.FruitCake:FruitEffects();break;
        }
        Need(State.Attacks.Count>=1,"Real accepted action for "+kind);
    }
    static void FruitEffects()
    {
        for(int choice=0;choice<8;choice++)
        {
            int seed=0;while(new System.Random(seed).Next(8)!=choice)seed++;
            Setup(IsaacAdvancedKind.FruitCake,seed,choice==2?new Rect(-1,-1,2,2):(Rect?)null);
            if(choice==0)Target(new Vector2(2,1));
            else if(choice==2)Target(new Vector2(-.8f,0));
            else Target(new Vector2(choice==7?.8f:2,0));
            if(choice==1)Target(new Vector2(4,0));if(choice==4)Target(new Vector2(3.5f,0));
            Set(run.Health,"immuneUntil",0f);float hp=run.Health.Current;
            Shoot();Advance(choice>=5&&choice<=6?3.6f:.7f);
            Need(observations.Exists(x=>x.Kind==AttackObservationKind.FruitEffect&&Math.Abs(x.Value-choice)<.01),"Fruit selects seeded actual temporary effect.");
            switch(choice)
            {
                case 0:Need(State.Hits.Count>0,"Fruit homing hits off-axis.");break;
                case 1:Need(State.Hits.Count>=2,"Fruit pierces two targets.");break;
                case 2:Need(observations.Exists(x=>x.Kind==AttackObservationKind.Bounce)&&State.Hits.Count>0,"Fruit bounce actual hit.");break;
                case 3:Need(observations.Exists(x=>x.Kind==AttackObservationKind.Split),"Fruit split children.");break;
                case 4:Need(Hits(AttackBranchKind.Electric).Count>0,"Fruit actual chain damage.");break;
                case 5:Need(Hits(AttackBranchKind.Status).Count>=6,"Fruit poison actual ticks.");break;
                case 6:Need(Hits(AttackBranchKind.Status).Exists(x=>Math.Abs(x.Result.ResolvedDamage-3.75f)<.01),"Fruit burn actual damage.");break;
                case 7:Need(Hits(AttackBranchKind.Explosion).Count>0,"Fruit actual explosion.");Near(hp-run.Health.Current,6,"Fruit retains explosion downside.");break;
            }
            Need(Recipe.advanced.bits==(1UL<<(int)IsaacAdvancedKind.FruitCake),"Temporary effects never alter owned recipe.");
        }
    }
    static void Compound()
    {
        Setup(IsaacAdvancedKind.Brimstone);Acquire(Item(IsaacAdvancedKind.TechX));Target(new Vector2(2,0));Shoot();Advance(.8f);
        Need(State.Attacks.Count==1&&Hits(AttackBranchKind.Brimstone).Count==9&&Hits(AttackBranchKind.TechX).Count>0,"Brimstone and TechX coexist and both damage.");
        long root=State.Attacks[0].RootAttackId;Need(State.Hits.TrueForAll(x=>x.RootAttackId==root),"Different shapes one root.");
        Setup(IsaacAdvancedKind.Brimstone);Acquire(Item(IsaacAdvancedKind.MomsKnife));Target(new Vector2(.8f,0));Shoot();Advance(.8f);
        Need(State.Attacks.Count==1&&Hits(AttackBranchKind.KnifeHeld).Count>0&&Hits(AttackBranchKind.KnifeThrown).Count>0&&Hits(AttackBranchKind.Brimstone).Count>0,"Held and released phase share one action.");
        Setup(IsaacAdvancedKind.Brimstone);Acquire(Item(IsaacAdvancedKind.MomsKnife));Ready();Runtime.PrimaryStarted(Vector2.right);Advance(.1f);
        Runtime.SetAimPoint((Vector2)run.Player.transform.position+Vector2.up*8);Runtime.PrimaryReleased(Vector2.up);var changedAimTarget=Target(new Vector2(0,2));Advance(.7f);
        Need(State.Attacks.Count==1&&Emits(AttackBranchKind.KnifeThrown)>0&&Emits(AttackBranchKind.Brimstone)==0,"Partial knife release is admitted while incomplete Brimstone is withheld.");
        Need(Hits(AttackBranchKind.KnifeThrown).Exists(x=>x.Target==changedAimTarget),"Knife release uses current mouse aim under original admitted root.");
        Setup(IsaacAdvancedKind.Brimstone);Acquire(Item(IsaacAdvancedKind.TechX));Target(new Vector2(2,0));Shoot(.25f);Advance(.8f);
        Need(State.Attacks.Count==1&&Emits(AttackBranchKind.TechX)>0&&Emits(AttackBranchKind.Brimstone)==0,"Partial TechX remains functional with incomplete Brimstone.");
        Setup(IsaacAdvancedKind.Ipecac);foreach(var k in new[]{IsaacAdvancedKind.Haemolacria,IsaacAdvancedKind.DrFetus,IsaacAdvancedKind.EpicFetus})Acquire(Item(k));
        Target(new Vector2(2,0));Target(new Vector2(8,0));Target(new Vector2(5,3));Runtime.SetAimPoint((Vector2)run.Player.transform.position+new Vector2(5,3));Shoot(1,false);Advance(2.1f);
        Need(Emits(AttackBranchKind.Ipecac)>0&&Emits(AttackBranchKind.Haemolacria)>0&&Emits(AttackBranchKind.Bomb)>0&&Emits(AttackBranchKind.Airstrike)>0,"All explosive forms coexist.");
        Need(observations.Exists(x=>x.Kind==AttackObservationKind.Split)&&Hits(AttackBranchKind.Explosion).Count>0,"Compound burst and explosion executed.");
        Debug.Log("[IsaacAdvanced] PASS compound shapes / phase / shared roots.");
    }
    static void BundleAndPermit()
    {
        Clear();weapon=Weapon();combat.EquipWeapon(weapon);probe=AddProbe();
        var multi=New<AttackRecipeModifier>();JsonUtility.FromJsonOverwrite("{\"id\":\"bundle-four\",\"extraProjectiles\":3,\"extraSpread\":0}",multi);
        var item=New<ItemDefinition>();Set(item,"id","bundle-four");Set(item,"attackModifiers",new[]{multi});Acquire(item);
        AttackEmissionBundle bundle=null;RuntimeBase.EmissionBundleReady+=b=>bundle=b;
        Ready();RuntimeBase.RequestAttack(Vector2.right);Need(bundle!=null&&bundle.PacketCount==4,"Capture four-shot bundle already fanned.");
        bundle.Packets[0].Recipe.projectileCount=32;
        Need(bundle.TryReplicate((Vector2)run.Player.transform.position+new Vector2(-3,0),90,.75f,out var result)&&result.Admitted==4,"Clone exactly four, never sixteen.");
        var replicaTarget=Target(new Vector2(-3,2));var primaryTarget=Target(new Vector2(2,0));Advance(.5f);
        Need(State.Attacks.Count==1&&State.Emits.FindAll(x=>x.OriginKind==CombatEventOrigin.Replica).Count==4,"Replica no OnAttack or re-publication.");
        Need(State.Hits.Exists(x=>x.OriginKind==CombatEventOrigin.Replica&&Math.Abs(x.Result.ResolvedDamage-7.5f)<.01),"Replica origin/rotation/damage actual.");
        bool ran=false;Need(bundle.Authority.TrySchedule(.2f,p=>{ran=true;},out _),"Reserve bounded delayed work.");
        RuntimeBase.CancelAttack();Advance(.4f);Need(!ran&&!bundle.Authority.IsAlive,"Cancel generation invalidates retained work.");
        Need(!bundle.TryReplicate(Vector2.zero,0,1,out result)&&result.Admitted==0,"Cancelled bundle rejects without fallback.");
        Debug.Log("[IsaacAdvanced] PASS bundle copies / stable authority / cancellation.");
    }
    static void Cancellation()
    {
        foreach(var kind in new[]{IsaacAdvancedKind.Ipecac,IsaacAdvancedKind.Haemolacria,IsaacAdvancedKind.DrFetus,IsaacAdvancedKind.EpicFetus,IsaacAdvancedKind.CricketsBody})
        {
            Setup(kind);Target(new Vector2(5,0));Shoot();Advance(.03f);int events=observations.FindAll(x=>x.Kind==AttackObservationKind.Explosion||x.Kind==AttackObservationKind.Split).Count;
            Runtime.CancelAttack();Advance(3);
            Need(observations.FindAll(x=>x.Kind==AttackObservationKind.Explosion||x.Kind==AttackObservationKind.Split).Count==events,"Cancel never triggers burst/explosion "+kind);
        }
        Setup(IsaacAdvancedKind.Ipecac);var target=Target(new Vector2(2,0));Shoot();Advance(.4f);Need(observations.Exists(x=>x.Kind==AttackObservationKind.PoisonApplied),"Status applied before removal.");
        float health=target.CurrentHealth;var acquisition=inventory.Items[inventory.Items.Count-1];inventory.RemoveSource(acquisition.SourceId);Advance(3.2f);Near(target.CurrentHealth,health,"Source removal cancels outstanding DOT.");
        Debug.Log("[IsaacAdvanced] PASS cancellation and status ownership.");
    }
    static void ReverseOrder()
    {
        foreach(bool reverse in new[]{false,true})
        {
            Setup(IsaacAdvancedKind.Brimstone);
            var all=new List<IsaacAdvancedKind>();foreach(IsaacAdvancedKind k in Enum.GetValues(typeof(IsaacAdvancedKind)))if(k!=IsaacAdvancedKind.Brimstone)all.Add(k);
            if(reverse)all.Reverse();foreach(var k in all)Acquire(Item(k));
            Target(new Vector2(2,0),100000,1);Target(new Vector2(8,0),100000,1);Target(new Vector2(5,3),100000,1);
            Shoot();
            Advance(2.1f);
            Need(State.Attacks.Count==1,"All21 one accepted root.");Need(State.Hits.Count>0&&Emits(AttackBranchKind.Brimstone)>0&&Emits(AttackBranchKind.TechX)>0&&Emits(AttackBranchKind.Pellet)>0,"All21 primary forms retained.");
            Need(Runtime.ActiveBodyCount<=256&&Runtime.Execution.PendingCount<=256,"All21 bounded bodies.");
            Need(Recipe.advanced.bits==(1UL<<21)-1,"All21 flags retained independent of acquisition order.");
        }
        Debug.Log("[IsaacAdvanced] PASS all21 forward/reverse bounded composition.");
    }
    static void Record(IsaacAdvancedKind kind)=>records.Add(new IsaacAdvancedRecord{Kind=kind.ToString(),Attacks=State.Attacks.Count,Emits=State.Emits.Count,Hits=State.Hits.Count,Observations=observations.Count});
    static void Setup(IsaacAdvancedKind kind,int seed=12345,Rect? bounds=null)
    {
        Clear();weapon=Weapon(bounds);combat.EquipWeapon(weapon);Acquire(Item(kind,seed));probe=AddProbe();observations.Clear();
    }
    static WeaponAttackDefinition Weapon(Rect? bounds=null)
    {
        var value=New<WeaponAttackDefinition>();Set(value,"baseRange",8f);
        Set(value,"recipe",new AttackRecipe{shape=Asset<ProjectileShapeDefinition>("Assets/IsaacBatch1Candidates/WaveShape.asset"),trajectory=Asset<LinearTrajectoryDefinition>("Assets/IsaacBatch1Candidates/Linear.asset"),
            visualPrefab=Asset<GameObject>("Assets/IsaacBatch1Candidates/Wave.prefab"),speed=8,lifetime=1,radius=.2f,unlimitedTargets=false,worldBounds=bounds??new Rect(-20,-15,40,30)});
        return value;
    }
    static ItemDefinition Item(IsaacAdvancedKind kind,int seed=12345)
    {
        var mod=New<IsaacAdvancedAttackModifier>();Set(mod,"id","advanced-"+kind);Set(mod,"kind",kind);Set(mod,"patternSeed",seed);
        Set(mod,"projectile",Asset<ProjectileShapeDefinition>("Assets/IsaacBatch1Candidates/WaveShape.asset"));Set(mod,"linear",Asset<LinearTrajectoryDefinition>("Assets/IsaacBatch1Candidates/Linear.asset"));
        Set(mod,"homing",Asset<HomingTrajectoryDefinition>("Assets/IsaacBatch1Candidates/Homing.asset"));Set(mod,"beam",Asset<BeamShapeDefinition>("Assets/Data/CombatExamples/Shape_Beam.asset"));Set(mod,"ring",Asset<RingShapeDefinition>("Assets/Data/CombatExamples/Shape_Ring.asset"));
        Set(mod,"visualPrefab",Asset<GameObject>("Assets/IsaacBatch1Candidates/Wave.prefab"));
        var item=New<ItemDefinition>();Set(item,"id","isaac-advanced-"+kind);Set(item,"maximumStacks",1);Set(item,"attackModifiers",new AttackRecipeModifier[]{mod});return item;
    }
    static IsaacAdvancedProbe AddProbe(){var p=New<IsaacAdvancedProbe>();var item=New<ItemDefinition>();Set(item,"id","advanced-probe");Set(item,"combatEffects",new CombatEffectDefinition[]{p});Acquire(item);return p;}
    static ItemAcquisition Acquire(ItemDefinition item){Need(inventory.TryAcquire(item,null,out var source),"Acquire "+item.Id+": "+inventory.Error);if(RuntimeBase is AdvancedWeaponAttackRuntime advanced&&observedRuntimes.Add(advanced))advanced.Execution.Observed+=x=>observations.Add(x);return source;}
    static EnemyActor Target(Vector2 offset,float health=100000,float radius=.15f)
    {var actor=spawner.SpawnSpecific(enemyDefinition,(Vector2)run.Player.transform.position+offset);Set(actor,"currentHealth",health);actor.GetComponent<AlphaEnemyOffense>().enabled=false;var collider=actor.GetComponent<CircleCollider2D>();if(collider!=null)collider.radius=radius;Physics2D.SyncTransforms();return actor;}
    static void Shoot(float q=1,bool setAim=true)
    {
        Ready();if(setAim)RuntimeBase.SetAimPoint((Vector2)run.Player.transform.position+Vector2.right*8);
        if(RuntimeBase.RequiresChargeInput)
        {
            RuntimeBase.PrimaryStarted(Vector2.right);float full=Mathf.Clamp(AdvancedAttackBuilder.ChargeFactor(Recipe)/(run.Player.Stats.AttackSpeed*Recipe.attackSpeedMultiplier),.05f,3);
            Advance(full*q+.00001f);RuntimeBase.PrimaryReleased(Vector2.right);
        }
        else{if(Recipe.advanced?.Has(IsaacAdvancedKind.CSection)==true)Advance(Mathf.Min(3,3/(run.Player.Stats.AttackSpeed*Recipe.attackSpeedMultiplier))+.001f);RuntimeBase.PrimaryHeld(Vector2.right);}
    }
    static void Ready(){RuntimeBase.CancelAttack();Set(RuntimeBase,"nextAttackTime",0f);Set(combat,"nextAttackTime",0f);}
    static void Advance(float seconds){int n=Mathf.Max(1,Mathf.CeilToInt(seconds/.01f));for(int i=0;i<n;i++)RuntimeBase.Tick(seconds/n);}
    static void Clear(){if(run==null)return;Mode(PlayerMode.Purification);spawner.ClearEnemies();RuntimeBase?.CancelAttack();foreach(var source in new List<ItemAcquisition>(inventory.Items))Need(inventory.RemoveSource(source.SourceId),"Clear source.");observations.Clear();}
    static void Mode(PlayerMode mode)=>run.Player.GetComponent<PlayerModeController>().SetMode(mode);
    static AdvancedWeaponAttackRuntime Runtime=>(AdvancedWeaponAttackRuntime)RuntimeBase;
    static WeaponAttackRuntime RuntimeBase=>(WeaponAttackRuntime)Field(combat,"weaponRuntime");
    static AttackRecipe Recipe=>(AttackRecipe)Field(combat,"currentRecipe");
    static IsaacAdvancedProbe.State State=>probe.Created[0];
    static List<CombatEvent> Hits(AttackBranchKind kind)=>State.Hits.FindAll(x=>x.BodyKind==kind);
    static int Emits(AttackBranchKind kind)=>State.Emits.FindAll(x=>x.BodyKind==kind).Count;
    static T New<T>()where T:ScriptableObject{var value=ScriptableObject.CreateInstance<T>();fixtures.Add(value);return value;}
    static T Asset<T>(string path)where T:Object{var value=AssetDatabase.LoadAssetAtPath<T>(path);if(value==null)throw new Exception("Missing "+path);return value;}
    static FieldInfo Find(object value,string name){for(var t=value.GetType();t!=null;t=t.BaseType){var f=t.GetField(name,BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public);if(f!=null)return f;}throw new MissingFieldException(name);}
    static object Field(object value,string name)=>Find(value,name).GetValue(value);static void Set(object value,string name,object data)=>Find(value,name).SetValue(value,data);
    static void Need(bool condition,string message){assertions++;if(!condition)throw new InvalidOperationException(message);}
    static void Near(float actual,float expected,string message)=>Need(Math.Abs(actual-expected)<.01,message+" ("+actual+"/"+expected+")");
    static void Finish(int code)
    {
        EditorApplication.update-=Tick;Application.logMessageReceived-=OnLog;RuntimeBase?.CancelAttack();spawner?.ClearEnemies();
        System.IO.Directory.CreateDirectory("Logs");System.IO.File.WriteAllText("Logs/IsaacAdvanced-observations.json",JsonUtility.ToJson(new IsaacAdvancedRecords{ExitCode=code,Assertions=assertions,Items=records.ToArray()},true));
        Debug.Log("[IsaacAdvanced] "+assertions+" assertions; "+records.Count+"/21 item mappings; exit "+code+".");BatchCheckGuard.Finish(Key,code);
    }
}
[Serializable]public sealed class IsaacAdvancedRecords{public int ExitCode,Assertions;public IsaacAdvancedRecord[] Items;}
[Serializable]public sealed class IsaacAdvancedRecord{public string Kind;public int Attacks,Emits,Hits,Observations;}
public sealed class IsaacAdvancedProbe:CombatEffectDefinition
{
    public readonly List<State> Created=new();public override CombatEffectRuntime CreateRuntime(){var state=new State();Created.Add(state);return state;}
    public sealed class State:CombatEffectRuntime
    {
        public readonly List<CombatEvent> Attacks=new(),Emits=new(),Hits=new(),Kills=new();
        public readonly List<AttackExecutionPermit> KillPermits=new();
        public override void OnAttack(CombatEvent x)=>Attacks.Add(x);public override void OnEmit(CombatEvent x)=>Emits.Add(x);public override void OnHit(CombatEvent x)=>Hits.Add(x);
        public override void OnKill(CombatEvent x){Kills.Add(x);KillPermits.Add(x.RetainAuthority());}
    }
}

