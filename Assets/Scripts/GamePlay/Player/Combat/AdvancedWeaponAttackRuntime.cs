using System;
using System.Collections.Generic;
using UnityEngine;

public sealed class AdvancedWeaponAttackRuntime : WeaponAttackRuntime
{
    private readonly AttackRecipe recipe;
    private readonly WeaponAttackDefinition definition;
    private readonly AttackExecutionRuntime execution;
    private AttackExecutionRuntime.AttackContext root;
    private AttackExecutionPermit permit;
    private AttackSnapshot rootShot;
    private Vector2 aim=Vector2.right;
    private Vector2? aimPoint;
    private float elapsed,recovery,worldTime,nextTech2;
    private float charge=1f;
    private bool charging,holdAdmission;
    private int ordinal;
    protected override AttackRecipe Configuration=>recipe;
    public override bool IsCharging=>charging;
    public override bool RequiresChargeInput=>AdvancedAttackBuilder.Manual(recipe);
    public int ActiveBodyCount=>execution.ActiveBodyCount;
    public int PendingWorkCount=>execution.DeferredWorkCount;
    public AttackExecutionRuntime Execution=>execution;
    public AdvancedWeaponAttackRuntime(WeaponAttackDefinition definition,PlayerStats stats,Transform owner,LayerMask layers,
        AttackRecipe recipe,CombatEffectStateStore effects=null):base(definition,stats,owner,layers,effects)
    {this.definition=definition;this.recipe=recipe.Copy();execution=new AttackExecutionRuntime(owner,layers,EffectStates);}
    public override void SetAimPoint(Vector2 point){if(!float.IsFinite(point.x)||!float.IsFinite(point.y))return;base.SetAimPoint(point);aimPoint=point;Vector2 d=point-(Vector2)Owner.position;if(d.sqrMagnitude>.0001f){aim=d.normalized;execution.AimBranches(aim);}}
    private float FullCharge=>Mathf.Clamp(AdvancedAttackBuilder.ChargeFactor(recipe)/Mathf.Max(.01f,Stats.AttackSpeed*recipe.attackSpeedMultiplier),.05f,3f);
    public override void PrimaryStarted(Vector2 direction)
    {
        if(IsDisposed||direction.sqrMagnitude<.0001f)return;aim=direction.normalized;
        if(!RequiresChargeInput){PrimaryHeld(direction);return;}
        if(!CanStart||charging)return;
        charging=true;elapsed=0;
        if(recipe.advanced.Has(IsaacAdvancedKind.MomsKnife)){holdAdmission=true;charge=0;RequestAttack(aim);}
    }
    public override void PrimaryHeld(Vector2 direction)
    {
        if(IsDisposed||direction.sqrMagnitude<.0001f)return;aim=direction.normalized;execution.AimBranches(aim);
        if(RequiresChargeInput)return;
        float delay=recipe.advanced.Has(IsaacAdvancedKind.CSection)?3f/Mathf.Max(.01f,Stats.AttackSpeed*recipe.attackSpeedMultiplier):0;
        if(elapsed<Mathf.Min(3f,delay))return;
        charge=1;holdAdmission=false;if(RequestAttack(aim))elapsed=0;
    }
    public override void PrimaryReleased(Vector2 direction)
    {
        if(!charging)return;charging=false;aim=direction.sqrMagnitude>.0001f?direction.normalized:aim;
        charge=Mathf.Clamp01(elapsed/FullCharge);execution.EndHeldBranches();
        bool partial=recipe.advanced.Has(IsaacAdvancedKind.MomsKnife)||recipe.advanced.Has(IsaacAdvancedKind.TechX)||recipe.advanced.Has(IsaacAdvancedKind.ChocolateMilk);
        float minimum=!partial&&(recipe.advanced.Has(IsaacAdvancedKind.Brimstone)||recipe.advanced.Has(IsaacAdvancedKind.MonstrosLung))?1f:.05f;
        if(charge+1e-5f<minimum){recovery=0;return;}
        if(holdAdmission&&permit!=null&&permit.IsAlive)
        {rootShot=new AttackSnapshot(aim,rootShot.Damage,rootShot.Range,rootShot.Duration,charge,rootShot.ProjectileSpeedMultiplier,aimPoint);
            Emit(AttackBundlePhase.Release,false);recovery=rootShot.Duration;}
        else{holdAdmission=false;RequestAttack(aim);}
    }
    public override AttackExecutionRuntime.ExternalAttack CreateProjectileAttack(AttackSnapshot shot)=>
        permit!=null&&permit.TryCreateExternal(recipe,shot,out var handle)?handle:null;
    protected override void StartAttack(AttackSnapshot attack)
    {
        rootShot=new AttackSnapshot(attack.Direction,attack.Damage*recipe.damageMultiplier*(Owner.GetComponent<IsaacPassiveRuntime>()?.OutgoingDamageMultiplier??1f)+recipe.postDamageBonus,attack.Range,
            attack.Duration,charge,attack.ProjectileSpeedMultiplier,attack.HasAimPosition?attack.AimPosition:(Vector2?)null);
        root=execution.CreateAttack(recipe,rootShot);permit=execution.RetainPermit(root);recovery=attack.Duration;
        execution.Activate(root,Owner.position);
        if(!IsAttacking||!permit.IsAlive)return;
        Emit(holdAdmission?AttackBundlePhase.Held:RequiresChargeInput?AttackBundlePhase.Release:AttackBundlePhase.Automatic,holdAdmission);
        NotifyAttackActiveStarted(rootShot);
    }
    private void Emit(AttackBundlePhase phase,bool held)
    {
        var packets=AdvancedAttackBuilder.Build(recipe,definition,rootShot,charge,Owner.position,held,ordinal++);
        if(worldTime<nextTech2)packets.RemoveAll(packet=>packet.Recipe.advancedBody?.kind==AttackBranchKind.Technology2);
        var accepted=new List<AttackEmissionPacket>();
        execution.EmitPackets(permit,packets,Owner.position,0,1,CombatEventOrigin.Primary,true,out _,accepted);
        if(permit.IsAlive&&accepted.Count>0)PublishBundle(new AttackEmissionBundle(permit,accepted,Owner.position,rootShot,phase));
        if(!held&&packets.Exists(packet=>packet.Recipe.advancedBody?.kind==AttackBranchKind.Technology2))nextTech2=worldTime+.2f;
    }
    protected override void TickPersistent(float deltaTime)
    {
        elapsed+=deltaTime;worldTime+=deltaTime;execution.Tick(deltaTime);
        var mode=Owner.GetComponent<PlayerModeController>();
        if(recipe.advanced.Has(IsaacAdvancedKind.Technology2)&&worldTime>=nextTech2&&mode!=null&&mode.IsMode(PlayerMode.Combat)&&!(Owner.GetComponent<IsaacPassiveRuntime>()?.SuppressMainActions??false))
        {
            if(permit==null||!permit.IsAlive)
            {
                var snapshot=new AttackSnapshot(aim,(Stats.AttackPower+recipe.flatDamageBonus)*recipe.damageMultiplier*(Owner.GetComponent<IsaacPassiveRuntime>()?.OutgoingDamageMultiplier??1f)+recipe.postDamageBonus,
                    Stats.AttackRange,.2f,1,Stats.ProjectileSpeedMultiplier*recipe.projectileSpeedMultiplier*(Owner.GetComponent<IsaacPassiveRuntime>()?.SnapshotProjectileSpeedMultiplier??1f),(Vector2)Owner.position+aim*Stats.AttackRange);
                root=execution.CreateAttack(recipe,snapshot);rootShot=snapshot;permit=execution.RetainPermit(root);
            }
            var currentShot=new AttackSnapshot(aim,(Stats.AttackPower+recipe.flatDamageBonus)*recipe.damageMultiplier*(Owner.GetComponent<IsaacPassiveRuntime>()?.OutgoingDamageMultiplier??1f)+recipe.postDamageBonus,
                Stats.AttackRange,.2f,1,Stats.ProjectileSpeedMultiplier*recipe.projectileSpeedMultiplier*(Owner.GetComponent<IsaacPassiveRuntime>()?.SnapshotProjectileSpeedMultiplier??1f),(Vector2)Owner.position+aim*Stats.AttackRange);
            var packet=AdvancedAttackBuilder.Technology2(recipe,currentShot,Owner.position);
            execution.EmitPackets(permit,new[]{packet},Owner.position,0,1,CombatEventOrigin.Primary,true,out var emitted);
            if(emitted.Admitted>0&&permit.IsAlive)PublishBundle(new AttackEmissionBundle(permit,new[]{packet},Owner.position,currentShot,AttackBundlePhase.Secondary));
            nextTech2=worldTime+.2f;
        }
    }
    protected override bool UpdateAttack(float dt){recovery-=dt;return charging||recovery>0;}
    protected override void UpdatePhysics(){}
    protected override void CancelCurrentAttack(){charging=false;elapsed=0;recovery=0;holdAdmission=false;execution?.Cancel();permit=null;}
    protected override void ReleaseAttack()=>execution.Dispose();
}

public static class AdvancedAttackBuilder
{
    public static bool Manual(AttackRecipe r)
    {
        var a=r.advanced;if(a.Has(IsaacAdvancedKind.SoyMilk)||a.Has(IsaacAdvancedKind.AlmondMilk))return false;
        if(r.trigger==AttackTrigger.ChargeRelease||r.triggerModule is StandardTriggerDefinition standard&&standard.Mode==AttackTrigger.ChargeRelease)return true;
        return a.Has(IsaacAdvancedKind.Brimstone)||a.Has(IsaacAdvancedKind.TechX)||a.Has(IsaacAdvancedKind.MomsKnife)||
            a.Has(IsaacAdvancedKind.MonstrosLung)||a.Has(IsaacAdvancedKind.ChocolateMilk);
    }
    public static float ChargeFactor(AttackRecipe r)
    {var a=r.advanced;return a.Has(IsaacAdvancedKind.MonstrosLung)?4.3f:a.Has(IsaacAdvancedKind.Brimstone)||a.Has(IsaacAdvancedKind.TechX)?3:1;}
    public static Rect Bounds(Transform owner,AttackRecipe recipe)
    {
        if(recipe.worldBounds.width>0&&recipe.worldBounds.height>0)return recipe.worldBounds;
        var arena=UnityEngine.Object.FindFirstObjectByType<AlphaArena>();
        if(arena!=null&&arena.RoomCount>0)
        {
            int nearest=0;float distance=float.MaxValue;
            for(int i=0;i<arena.Centers.Count;i++){float d=((Vector2)owner.position-arena.Centers[i]).sqrMagnitude;if(d<distance){distance=d;nearest=i;}}
            return arena.RoomBounds(nearest);
        }
        var camera=Camera.main;Vector2 center=camera!=null?(Vector2)camera.transform.position:(Vector2)owner.position;
        float height=camera!=null&&camera.orthographic?camera.orthographicSize:7;float width=camera!=null?height*camera.aspect:12;
        return new Rect(center-new Vector2(width,height),new Vector2(width*2,height*2));
    }
    public static AdvancedBodySpec Flags(AttackRecipe r,AttackBranchKind kind)
    {
        var a=r.advanced;return new AdvancedBodySpec{kind=kind,homing=a.Has(IsaacAdvancedKind.Godhead)||
            (r.isaac!=null&&(r.isaac.SpoonBender>0||r.isaac.SacredHeart>0)),aura=a.Has(IsaacAdvancedKind.Godhead),
            parasite=a.Has(IsaacAdvancedKind.Parasite),cricketsBody=a.Has(IsaacAdvancedKind.CricketsBody),
            ladder=a.Has(IsaacAdvancedKind.JacobsLadder),bounce=a.Has(IsaacAdvancedKind.RubberCement),
            wrap=a.Has(IsaacAdvancedKind.Continuum),fruitCake=a.Has(IsaacAdvancedKind.FruitCake),almond=a.Has(IsaacAdvancedKind.AlmondMilk)};
    }
    public static List<AttackEmissionPacket> Build(AttackRecipe r,WeaponAttackDefinition weapon,AttackSnapshot shot,float q,
        Vector2 origin,bool held,int ordinal)
    {
        var result=new List<AttackEmissionPacket>();var a=r.advanced;
        if(held){Add(result,r,shot,AttackBranchKind.KnifeHeld,1,0,q,ordinal,weapon);return result;}
        var baseRecipe=r.Copy();baseRecipe.bodyLayers.Clear();
        baseRecipe.advancedBody=Flags(r,r.shape==null?AttackBranchKind.Melee:AttackBranchKind.Standard);
        AddFan(result,baseRecipe,shot,weapon,r.projectileCount,r.spreadDegrees,ordinal,q);
        foreach(var layer in r.bodyLayers)
        {
            var layerRecipe=layer.Build(r,shot);layerRecipe.advancedBody=Flags(r,AttackBranchKind.Standard);
            AddFan(result,layerRecipe,shot,weapon,r.projectileCount,r.spreadDegrees,ordinal,q);
        }
        bool projectileOnly=a.Has(IsaacAdvancedKind.SoyMilk)||a.Has(IsaacAdvancedKind.AlmondMilk)||
            a.Has(IsaacAdvancedKind.ChocolateMilk)||a.Has(IsaacAdvancedKind.Godhead)||a.Has(IsaacAdvancedKind.FruitCake);
        if((r.shape==null||r.shape is BeamShapeDefinition||r.shape is RingShapeDefinition)&&r.bodyLayers.Count==0&&projectileOnly)Add(result,r,shot,AttackBranchKind.Standard,r.projectileCount,r.spreadDegrees,q,ordinal,weapon);
        if(a.Has(IsaacAdvancedKind.Brimstone)&&q+1e-5f>=1)Add(result,r,shot,AttackBranchKind.Brimstone,r.projectileCount,r.spreadDegrees,q,ordinal,weapon);
        if(a.Has(IsaacAdvancedKind.TechX))Add(result,r,shot,AttackBranchKind.TechX,r.projectileCount,r.spreadDegrees,q,ordinal,weapon);
        if(a.Has(IsaacAdvancedKind.MomsKnife))Add(result,r,shot,AttackBranchKind.KnifeThrown,r.projectileCount,r.spreadDegrees,q,ordinal,weapon);
        if(a.Has(IsaacAdvancedKind.Technology))Add(result,r,shot,AttackBranchKind.Technology,r.projectileCount,r.spreadDegrees,q,ordinal,weapon);
        if(a.Has(IsaacAdvancedKind.Technology2))result.Add(Technology2(r,shot,origin));
        if(a.Has(IsaacAdvancedKind.MonstrosLung)&&q+1e-5f>=1)Add(result,r,shot,AttackBranchKind.Pellet,Mathf.Min(224,14*r.projectileCount),60,q,ordinal,weapon);
        if(a.Has(IsaacAdvancedKind.CSection))Add(result,r,shot,AttackBranchKind.Fetus,r.projectileCount,r.spreadDegrees,q,ordinal,weapon);
        if(a.Has(IsaacAdvancedKind.Ipecac))Add(result,r,shot,AttackBranchKind.Ipecac,r.projectileCount,r.spreadDegrees,q,ordinal,weapon);
        if(a.Has(IsaacAdvancedKind.Haemolacria))Add(result,r,shot,AttackBranchKind.Haemolacria,r.projectileCount,r.spreadDegrees,q,ordinal,weapon);
        if(a.Has(IsaacAdvancedKind.DrFetus))Add(result,r,shot,AttackBranchKind.Bomb,r.projectileCount,r.spreadDegrees,q,ordinal,weapon);
        if(a.Has(IsaacAdvancedKind.EpicFetus))Add(result,r,shot,AttackBranchKind.Airstrike,r.projectileCount,r.spreadDegrees,q,ordinal,weapon);
        return result;
    }
    private static void Add(List<AttackEmissionPacket> output,AttackRecipe root,AttackSnapshot shot,AttackBranchKind kind,int count,
        float spread,float q,int ordinal,WeaponAttackDefinition weapon)
    {
        var r=root.Copy();r.bodyLayers.Clear();r.shape=root.advanced.projectile;r.trajectory=root.advanced.linear;r.visualPrefab=root.advanced.visualPrefab;
        r.advancedBody=Flags(root,kind);r.advancedBody.charge=q;
        if(kind==AttackBranchKind.Brimstone||kind==AttackBranchKind.Technology||kind==AttackBranchKind.Technology2)r.shape=root.advanced.beam;
        if(kind==AttackBranchKind.TechX)r.shape=root.advanced.ring;
        r.radius=kind==AttackBranchKind.TechX?.3f+1.2f*q:root.radius;r.speed=8;
        r.lifetime=kind==AttackBranchKind.Brimstone?.63f:kind==AttackBranchKind.Technology?.01f:
            kind==AttackBranchKind.Technology2?.2f:kind==AttackBranchKind.KnifeThrown?.6f:
            kind==AttackBranchKind.KnifeHeld?6:kind==AttackBranchKind.Bomb?1:kind==AttackBranchKind.Airstrike?1.5f:
            kind==AttackBranchKind.Ipecac||kind==AttackBranchKind.Haemolacria?.6f:Mathf.Min(6,shot.Range/Mathf.Max(.01f,8*shot.ProjectileSpeedMultiplier));
        r.unlimitedTargets=kind==AttackBranchKind.Brimstone||kind==AttackBranchKind.Technology||kind==AttackBranchKind.Technology2||
            kind==AttackBranchKind.TechX||kind==AttackBranchKind.Fetus||kind==AttackBranchKind.KnifeThrown||kind==AttackBranchKind.KnifeHeld||root.unlimitedTargets;
        if(kind==AttackBranchKind.Fetus)r.advancedBody.homing=true;
        if(kind==AttackBranchKind.Ipecac){r.advancedBody.poison=true;r.advancedBody.explosionDamage=shot.Damage+40;r.advancedBody.selfDamage=6;}
        if(kind==AttackBranchKind.Bomb){r.advancedBody.explosionDamage=shot.Damage<=6?shot.Damage*10:shot.Damage*5+30;r.advancedBody.selfDamage=6;}
        if(kind==AttackBranchKind.Airstrike){r.advancedBody.explosionDamage=shot.Damage*20;r.advancedBody.selfDamage=12;r.advancedBody.explosionRadius=1.5f;}
        AddFan(output,r,shot,weapon,count,spread,ordinal,q);
    }
    private static void AddFan(List<AttackEmissionPacket> output,AttackRecipe recipe,AttackSnapshot shot,WeaponAttackDefinition weapon,
        int count,float spread,int ordinal,float q)
    {
        for(int i=0;i<count;i++)
        {
            var r=recipe.Copy();r.projectileCount=1;r.advancedBody??=new AdvancedBodySpec();
            r.advancedBody.seed=recipe.advanced.patternSeed+ordinal*997+(int)r.advancedBody.kind*101+i*31;r.advancedBody.charge=q;
            Vector2 d=Quaternion.Euler(0,0,count==1?0:-spread*.5f+spread*i/Mathf.Max(1,count-1))*shot.Direction;
            float damage=shot.Damage;
            if(r.advancedBody.kind==AttackBranchKind.TechX)damage*=.25f+.75f*q;
            if(r.advancedBody.kind==AttackBranchKind.Fetus)damage*=.75f;
            if(recipe.advanced.Has(IsaacAdvancedKind.ChocolateMilk)&&r.advancedBody.kind!=AttackBranchKind.Technology2)damage*=.1f+3.9f*q;
            var s=new AttackSnapshot(d,damage,shot.Range+(recipe.advanced.Has(IsaacAdvancedKind.Continuum)?3:0),r.lifetime,q,shot.ProjectileSpeedMultiplier,shot.HasAimPosition?shot.AimPosition:(Vector2?)null);
            output.Add(new AttackEmissionPacket(r,s,default,0,r.advancedBody.kind==AttackBranchKind.Melee?weapon:null));
        }
    }
    public static AttackEmissionPacket Technology2(AttackRecipe recipe,AttackSnapshot shot,Vector2 origin)
    {
        var r=recipe.Copy();r.bodyLayers.Clear();r.advancedBody=Flags(recipe,AttackBranchKind.Technology2);
        r.shape=recipe.advanced.beam;r.visualPrefab=recipe.advanced.visualPrefab;r.lifetime=.2f;r.unlimitedTargets=true;
        return new AttackEmissionPacket(r,new AttackSnapshot(shot.Direction,shot.Damage*.13f,shot.Range,.2f,1,
            shot.ProjectileSpeedMultiplier,shot.HasAimPosition?shot.AimPosition:origin+shot.Direction*shot.Range));
    }
}

