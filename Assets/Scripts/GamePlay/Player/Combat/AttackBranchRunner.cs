using System;
using System.Collections.Generic;
using UnityEngine;

public enum AttackObservationKind { Spawn, Impact, Explosion, PoisonApplied, BurnApplied, StatusTick, Bounce, Wrap, Split, Chain, Rejected, FruitEffect }
public readonly struct AttackObservation
{
    public readonly AttackObservationKind Kind;public readonly AttackBranchKind BodyKind;
    public readonly long RootAttackId,AttackId;public readonly Vector2 Position;public readonly float Value;
    public readonly string Reason;
    public AttackObservation(AttackObservationKind kind,AttackBranchKind body,long root,long attack,Vector2 position,float value=0,string reason=null)
    {Kind=kind;BodyKind=body;RootAttackId=root;AttackId=attack;Position=position;Value=value;Reason=reason;}
}

// A reserved body always uses the common external damage/proc context; cancellation never falls back to raw damage.
public sealed class AttackBranchRunner : IDisposable
{
    readonly AttackExecutionRuntime execution;readonly AttackExecutionRuntime.ExternalAttack handle;
    readonly AttackExecutionRuntime.ExternalAttack reservedBlast;
    readonly bool originalPrimary;
    readonly AttackExecutionPermit permit;readonly AttackRecipe recipe;readonly AttackSnapshot shot;
    readonly Transform owner;readonly LayerMask layers;readonly Vector2 origin;readonly double born;
    readonly Vector2 ownerOffset;
    readonly AdvancedBodySpec spec;readonly Rect bounds;readonly WeaponAttackDefinition melee;
    readonly List<Collider2D> overlaps=new();readonly List<EnemyHitCandidate> candidates=new();
    readonly Dictionary<(EnemyActor,uint),float> hitAt=new();readonly Dictionary<(EnemyActor,uint),int> hitCount=new();
    readonly System.Random random;readonly GameObject view;readonly LineRenderer line;readonly AttackHitbox hitbox;
    readonly AttackTrajectoryRuntime preservedTrajectory;
    Vector2 position,direction,baseDirection;float age,travelled,nextAura,nextStatus;bool ended,started,terminalProc,turned,meleeActive;
    double statusExpires;
    double lastClock;float projectedAge;
    public AttackBranchKind Kind=>spec.kind;
    public AttackBodySample MotionSample=>new AttackBodySample(age,travelled,position,origin);
    public bool IsAlive=>!ended&&handle.IsAlive&&permit.IsAlive;
    public bool IsPrepared{get;private set;}=true;
    public AttackBranchRunner(AttackExecutionRuntime execution,AttackExecutionRuntime.ExternalAttack handle,AttackExecutionPermit permit,
        AttackRecipe recipe,AttackSnapshot shot,Transform owner,LayerMask layers,Vector2 origin,WeaponAttackDefinition melee,double born,bool originalPrimary=false)
    {
        this.execution=execution;this.handle=handle;this.permit=permit;this.recipe=recipe.Copy();this.shot=shot;
        this.owner=owner;this.layers=layers;this.origin=origin;this.born=born;this.melee=melee;ownerOffset=origin-(Vector2)owner.position;
        this.originalPrimary=originalPrimary;
        spec=this.recipe.advancedBody??new AdvancedBodySpec{kind=melee!=null?AttackBranchKind.Melee:AttackBranchKind.Standard};
        position=origin;direction=baseDirection=shot.Direction;bounds=AdvancedAttackBuilder.Bounds(owner,recipe);random=new System.Random(spec.seed);
        statusExpires=born+3;
        lastClock=born;
        if(spec.fruitCake&&!spec.noProcs)
        {
            int choice=random.Next(8);Observe(AttackObservationKind.FruitEffect,choice);
            switch(choice)
            {
                case 0:spec.homing=true;break;case 1:this.recipe.unlimitedTargets=true;break;
                case 2:spec.bounce=true;break;case 3:spec.parasite=true;break;case 4:spec.ladder=true;break;
                case 5:spec.poison=true;break;case 6:spec.burn=true;break;
                case 7:spec.explosionDamage=shot.Damage;spec.selfDamage=6;break;
            }
        }
        if(spec.almond&&Math.Abs(spec.seed%6)==4)spec.bounce=true;
        if(spec.explosionDamage>0)
        {
            var blastRecipe=this.recipe.Copy();blastRecipe.bodyLayers.Clear();blastRecipe.distanceDamagePerUnit=0;blastRecipe.ageDamageSeconds=0;
            blastRecipe.advancedBody=spec.Copy();blastRecipe.advancedBody.kind=AttackBranchKind.Explosion;blastRecipe.advancedBody.noProcs=true;blastRecipe.advancedBody.explosionDamage=0;
            // Explosion is the original bomb's primary damage form. Reserve its slot before replica listeners run.
            if(!execution.ReserveExternal(permit,blastRecipe,new AttackSnapshot(direction,spec.explosionDamage,shot.Range,.01f),
                originalPrimary?CombatEventOrigin.Primary:CombatEventOrigin.Proc,originalPrimary,out reservedBlast))
            {IsPrepared=false;return;}
        }
        if(spec.kind==AttackBranchKind.Standard&&!spec.homing&&!spec.bounce&&!spec.wrap&&!spec.almond)
            preservedTrajectory=recipe.trajectory?.CreateRuntime(owner,layers,origin,shot.Direction,recipe.speed*shot.ProjectileSpeedMultiplier);
        if(melee!=null&&melee.HitboxPrefab!=null)
        {
            view=new GameObject("Attack branch anchor");view.transform.position=origin;
            var blade=UnityEngine.Object.Instantiate(melee.HitboxPrefab,view.transform);
            hitbox=blade.GetComponent<AttackHitbox>();hitbox.Initialize(blade.GetComponent<Collider2D>(),layers);
            blade.transform.localScale=Vector3.one*shot.Range;
        }
        else
        {
            view=recipe.visualPrefab!=null?UnityEngine.Object.Instantiate(recipe.visualPrefab):new GameObject("Attack branch",typeof(LineRenderer));
            line=view.GetComponent<LineRenderer>();line.useWorldSpace=true;line.positionCount=2;
        }
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(view,owner.gameObject.scene);
        view.name="Attack branch "+spec.kind;view.SetActive(false);handle.BindCancel(Dispose);
    }
    public void SetAim(Vector2 aim){if(spec.kind==AttackBranchKind.KnifeHeld||spec.kind==AttackBranchKind.Technology2)direction=aim.normalized;}
    public void RefreshStatus(double clock){statusExpires=Math.Min(born+12,clock+3);}
    public bool Tick(double clock)
    {
        if(!IsAlive)return false;if(clock<born)return true;
        if(!started){started=true;view.SetActive(true);handle.Emit(position);Observe(AttackObservationKind.Spawn);}
        if(spec.kind==AttackBranchKind.Status)return TickStatus(clock);
        float factor=owner.GetComponent<IsaacPassiveRuntime>()?.LiveProjectileTimeFactor??1f;
        bool moving=!IsBeam&&spec.kind!=AttackBranchKind.Melee&&spec.kind!=AttackBranchKind.Airstrike&&spec.kind!=AttackBranchKind.KnifeHeld&&spec.kind!=AttackBranchKind.Bomb;
        projectedAge+=(float)Math.Max(0,clock-lastClock)*(moving?factor:1f);lastClock=clock;
        float end=Mathf.Min(recipe.lifetime,projectedAge);
        int steps=Mathf.Clamp(Mathf.CeilToInt((end-age)*120),1,2048);float start=age;
        for(int i=0;i<=steps&&IsAlive;i++)
        {
            float time=Mathf.Lerp(start,end,i/(float)steps);
            float dt=Mathf.Max(0,time-age);age=time;
            Sample(time,dt);
        }
        if(!IsAlive)return false;
        if(age>=recipe.lifetime)
        {
            if(spec.kind==AttackBranchKind.Bomb||spec.kind==AttackBranchKind.Airstrike||spec.kind==AttackBranchKind.Ipecac)Explode();
            Terminate(true);return false;
        }
        return true;
    }
    private void Sample(float time,float dt)
    {
        if(spec.kind==AttackBranchKind.Melee){Melee(time);return;}
        if(spec.kind==AttackBranchKind.Airstrike){position=shot.HasAimPosition?shot.AimPosition:origin+direction*shot.Range;DrawCircle(position,.3f);Motion();return;}
        if(spec.kind==AttackBranchKind.Electric)
        {
            DrawLine(origin,spec.targetPosition);if(!terminalProc&&spec.target!=null&&spec.target.SpawnVersion==spec.targetVersion){terminalProc=true;HitDirect(spec.target);}
            return;
        }
        if(spec.kind==AttackBranchKind.KnifeHeld){position=(Vector2)owner.position+ownerOffset+direction*.8f;Motion();DrawLine(position-direction*.35f,position+direction*.35f);ScanCircle(.4f);return;}
        if(IsBeam)
        {
            if(spec.homing)Home(dt);
            position=(Vector2)owner.position+ownerOffset;Motion();DrawLine(position,position+direction*shot.Range);
            AttackAreaTrace.ReportBody(this,position,position+direction*shot.Range,.05f);ScanBeam(position,position+direction*shot.Range);
            if(spec.bounce||spec.wrap)BeamBoundary();
            return;
        }
        Vector2 old=position;
        if(preservedTrajectory!=null)
        {var pose=preservedTrajectory.Evaluate(time);position=pose.Position;direction=pose.Rotation*Vector2.right;}
        else if(spec.kind==AttackBranchKind.KnifeThrown)
        {
            float t=Mathf.Clamp01(time/.6f);float distance=shot.Range*(.25f+.75f*spec.charge);
            position=t<=.5f?origin+baseDirection*distance*(t*2):Vector2.Lerp(origin+baseDirection*distance,(Vector2)owner.position+ownerOffset,(t-.5f)*2);
        }
        else
        {
            if(spec.homing)Home(dt);
            float speed=recipe.speed*shot.ProjectileSpeedMultiplier;
            if(spec.kind==AttackBranchKind.Bomb)speed*=owner.GetComponent<IsaacPassiveRuntime>()?.LiveProjectileTimeFactor??1f;
            if(spec.almond)
            {
                int pattern=Math.Abs(spec.seed%6);
                if(pattern==0)direction=Quaternion.Euler(0,0,Mathf.Sin(time*12)*25)*baseDirection;
                if(pattern==1)direction=Quaternion.Euler(0,0,((int)(time/.15f)%2==0?35:-35))*baseDirection;
                if(pattern==2&&time<.25f)direction=Quaternion.Euler(0,0,time*720)*baseDirection;
                if(pattern==3&&time>.35f&&!turned){direction=-direction;turned=true;}
                if(pattern==5)speed*=1+.5f*Mathf.Sin(time*16);
            }
            if(spec.kind==AttackBranchKind.Fetus&&NearTarget(position,.8f))speed*=.15f;
            position+=direction*speed*dt;
            if(spec.kind==AttackBranchKind.Ipecac||spec.kind==AttackBranchKind.Haemolacria)
                position+=new Vector2(-baseDirection.y,baseDirection.x)*Mathf.Cos(time/recipe.lifetime*Mathf.PI)*dt*2;
        }
        travelled+=Vector2.Distance(old,position);
        if(spec.kind!=AttackBranchKind.KnifeThrown&&!WorldCollision(old))return;
        Motion();
        AttackAreaTrace.ReportBody(this,position,position,spec.kind==AttackBranchKind.KnifeThrown?.4f:spec.kind==AttackBranchKind.Bomb?.25f:recipe.radius);
        if(IsRing){DrawCircle(position,recipe.radius);ScanRing();}
        else if(spec.kind==AttackBranchKind.KnifeThrown){DrawLine(position-baseDirection*.4f,position+baseDirection*.4f);ScanCircle(.4f);}
        else if(spec.kind==AttackBranchKind.Bomb){DrawCircle(position,.25f);}
        else
        {
            float scale=recipe.ageDamageSeconds>0?Mathf.Clamp01(1-time/recipe.ageDamageSeconds):1;
            if(recipe.shape is ScytheShapeDefinition)
            {
                var points=new List<Vector2>();recipe.shape.BuildPoints(points,shot.Range,recipe.radius*scale);line.positionCount=points.Count;
                var rotation=Quaternion.Euler(0,0,Mathf.Atan2(direction.y,direction.x)*Mathf.Rad2Deg);
                for(int i=0;i<points.Count;i++)line.SetPosition(i,position+(Vector2)(rotation*points[i]));
                for(int i=0;i+1<points.Count;i++)ScanBeam(position+(Vector2)(rotation*points[i]),position+(Vector2)(rotation*points[i+1]));
            }
            else{DrawCircle(position,Mathf.Max(.01f,recipe.radius*scale));ScanCircle(recipe.radius*scale);}
        }
        if(spec.aura&&time>=nextAura)
        {
            nextAura=time+.1f;if(!IsBeam)PulseAura();
        }
    }
    private bool IsBeam=>spec.kind==AttackBranchKind.Brimstone||spec.kind==AttackBranchKind.Technology||spec.kind==AttackBranchKind.Technology2||spec.kind==AttackBranchKind.Standard&&recipe.shape is BeamShapeDefinition;
    private bool IsRing=>spec.kind==AttackBranchKind.TechX||spec.kind==AttackBranchKind.Standard&&recipe.shape is RingShapeDefinition;
    private void Motion()=>handle.SetMotion(new AttackBodySample(age,travelled,position,origin));
    private void Melee(float time)
    {
        float duration=Mathf.Max(.01f,shot.Duration);float start=duration*melee.WindupRatio,end=duration*(melee.WindupRatio+melee.ActiveRatio);
        var blade=hitbox.transform;melee.Motion.ApplyPose(blade,shot,Mathf.InverseLerp(start,end,time));
        position=blade.position;handle.UpdateMotion(time,position);
        if(time>=start&&time<=end)
        {
            if(!meleeActive){meleeActive=true;hitbox.Begin(new DamageContext(owner,shot.Damage,shot.Direction),recipe.CreateHitPolicy(),HitDirect);}
            hitbox.Scan(time);
        }
        else if(time>end)hitbox.End();
        if(spec.aura&&time>=nextAura){nextAura=time+.1f;PulseAura();}
    }
    private void Home(float dt)
    {
        var target=Closest(position,6,null,0);if(target==null)return;
        Vector2 delta=(Vector2)target.transform.position-position;
        float yaw=Mathf.MoveTowardsAngle(Mathf.Atan2(direction.y,direction.x)*Mathf.Rad2Deg,Mathf.Atan2(delta.y,delta.x)*Mathf.Rad2Deg,180*dt);
        direction=new Vector2(Mathf.Cos(yaw*Mathf.Deg2Rad),Mathf.Sin(yaw*Mathf.Deg2Rad));
    }
    private bool NearTarget(Vector2 center,float radius)=>Closest(center,radius,null,0)!=null;
    private EnemyActor Closest(Vector2 center,float radius,EnemyActor excluded,uint excludedVersion)
    {
        var found=Physics2D.OverlapCircleAll(center,radius,layers);EnemyActor best=null;float distance=float.MaxValue;
        foreach(var collider in found)
        {
            var enemy=collider.GetComponentInParent<EnemyActor>();
            if(enemy==null||enemy.IsDead||!enemy.isActiveAndEnabled||(enemy==excluded&&enemy.SpawnVersion==excludedVersion))continue;
            float d=((Vector2)enemy.transform.position-center).sqrMagnitude;if(d<distance){distance=d;best=enemy;}
        }
        return best;
    }
    private void QueryCircle(Vector2 at,float radius)
    {
        overlaps.Clear();var filter=new ContactFilter2D{useTriggers=true};filter.SetLayerMask(layers);
        Physics2D.OverlapCircle(at,Mathf.Max(.001f,radius),filter,overlaps);EnemyHitCandidate.Capture(overlaps,candidates);
        var unique=new HashSet<(EnemyActor,uint)>();candidates.RemoveAll(c=>!unique.Add((c.Enemy,c.Version)));
    }
    private void ScanCircle(float radius)
    {QueryCircle(position,radius);var snapshot=candidates.ToArray();foreach(var c in snapshot){if(!IsAlive)return;if(c.IsCurrent)Contact(c.Enemy,c.Version);}}
    private void ScanRing()
    {
        QueryCircle(position,recipe.radius+.75f);var snapshot=candidates.ToArray();
        foreach(var c in snapshot)
        {
            if(!IsAlive)return;if(!c.IsCurrent)continue;
            var collider=c.Enemy.GetComponent<Collider2D>();Vector2 delta=(Vector2)c.Enemy.transform.position-position;
            Vector2 boundary=position+(delta.sqrMagnitude>0?delta.normalized:Vector2.right)*recipe.radius;
            if(collider!=null&&Vector2.Distance(collider.ClosestPoint(boundary),boundary)<=.08f)Contact(c.Enemy,c.Version);
        }
    }
    private void ScanBeam(Vector2 a,Vector2 b)
    {
        overlaps.Clear();var delta=b-a;var filter=new ContactFilter2D{useTriggers=true};filter.SetLayerMask(layers);
        Physics2D.OverlapCapsule((a+b)*.5f,new Vector2(delta.magnitude+.1f,.1f),CapsuleDirection2D.Horizontal,
            Mathf.Atan2(delta.y,delta.x)*Mathf.Rad2Deg,filter,overlaps);EnemyHitCandidate.Capture(overlaps,candidates);
        var snapshot=candidates.ToArray();foreach(var c in snapshot){if(!IsAlive)return;if(c.IsCurrent)Contact(c.Enemy,c.Version);}
    }
    private void Contact(EnemyActor target,uint version)
    {
        var key=(target,version);float interval=spec.kind==AttackBranchKind.Brimstone||spec.kind==AttackBranchKind.TechX||spec.kind==AttackBranchKind.Technology2?1f/15:
            spec.kind==AttackBranchKind.Fetus?.267f:spec.kind==AttackBranchKind.KnifeHeld||spec.kind==AttackBranchKind.KnifeThrown?.15f:recipe.repeatHitSeconds;
        if(hitAt.TryGetValue(key,out float previous)&&(interval<=0||age+1e-5f<previous+interval))return;
        hitCount.TryGetValue(key,out int count);
        if(spec.kind==AttackBranchKind.Brimstone&&count>=9||spec.kind==AttackBranchKind.Technology2&&count>=3)return;
        hitAt[key]=age;hitCount[key]=count+1;
        if(spec.kind==AttackBranchKind.Ipecac||spec.explosionDamage>0&&spec.kind!=AttackBranchKind.Bomb&&spec.kind!=AttackBranchKind.Airstrike)
        {Impact(target,version);Explode();Terminate(true);return;}
        var result=HitDirect(target);
        if(!IsAlive)return;
        Impact(target,version);
        if(spec.kind==AttackBranchKind.Haemolacria){Terminate(true);return;}
        if(spec.bounce&&!IsBeam&&spec.kind!=AttackBranchKind.KnifeThrown&&spec.kind!=AttackBranchKind.KnifeHeld)
        {
            direction=Quaternion.Euler(0,0,90+random.Next(180))*direction;hitAt.Clear();hitCount.Clear();Observe(AttackObservationKind.Bounce);return;
        }
        bool carry=recipe.overkillCarry&&result.Killed&&result.ResolvedDamage>result.HealthBefore;
        if(result.AppliedDamage>0&&!recipe.unlimitedTargets&&!carry)Terminate(true);
    }
    private DamageResult HitDirect(EnemyActor target)
    {
        if(!IsAlive||target==null||target.IsDead)return default;
        uint version=target.SpawnVersion;Vector2 saved=target.transform.position;
        float damage=shot.Damage;
        if(spec.kind==AttackBranchKind.KnifeHeld)damage*=2;
        if(spec.kind==AttackBranchKind.KnifeThrown)damage*=age<.3f?(spec.charge>=.33f?6:2):2;
        var result=handle.HitWithDamage(target,damage,spec.kind==AttackBranchKind.Status?DamageCriticalPolicy.Never:DamageCriticalPolicy.Live);
        if(!IsAlive)return result;
        if(result.AppliedDamage>0)
        {
            if(target!=null&&target.SpawnVersion==version&&!target.IsDead)
            {
                if(spec.poison)execution.ApplyStatus(permit,recipe,shot,target,version,false,originalPrimary);
                if(spec.burn)execution.ApplyStatus(permit,recipe,shot,target,version,true,originalPrimary);
            }
            if(spec.ladder&&!spec.noProcs)Chain(saved,target,version);
        }
        return result;
    }
    private void Impact(EnemyActor target,uint version)
    {
        Observe(AttackObservationKind.Impact);if(spec.noProcs)return;
        if(spec.parasite&&shot.Damage>1)Split(2,.5f,true);
        if(spec.ladder&&target==null)Chain(position,null,0);
    }
    private void Split(int count,float scale,bool parasite)
    {
        float childRange=parasite?Mathf.Max(0,shot.Range-travelled)*.5f:shot.Range*.5f;
        float childLife=parasite?Mathf.Max(0,recipe.lifetime-age)*.5f:Mathf.Min(3,recipe.lifetime*.5f);
        if(childRange<=0||childLife<=0)return;
        for(int i=0;i<count;i++)
        {
            var r=recipe.Copy();r.bodyLayers.Clear();r.shape=recipe.advanced?.projectile??recipe.shape;
            r.advancedBody=spec.Copy();r.advancedBody.kind=AttackBranchKind.Standard;r.advancedBody.cricketsBody=false;
            r.advancedBody.explosionDamage=0;r.advancedBody.selfDamage=0;r.advancedBody.splitGeneration++;
            r.advancedBody.parasite=parasite&&spec.parasite;r.advancedBody.noProcs=false;r.radius*=.5f;r.lifetime=childLife;
            float angle=parasite?(i==0?90:-90):360f*i/count;
            Vector2 d=Quaternion.Euler(0,0,angle)*direction;
            float multiplier=spec.kind==AttackBranchKind.Haemolacria?.5f+(float)random.NextDouble()/3:scale;
            var s=new AttackSnapshot(d,shot.Damage*multiplier,childRange,r.lifetime,shot.Charge,shot.ProjectileSpeedMultiplier);
            AttackExecutionRuntime.CoreFamily? core=originalPrimary&&spec.splitGeneration==0?(parasite?AttackExecutionRuntime.CoreFamily.Parasite:spec.kind==AttackBranchKind.Haemolacria?AttackExecutionRuntime.CoreFamily.Haemolacria:AttackExecutionRuntime.CoreFamily.CricketsBody):(AttackExecutionRuntime.CoreFamily?)null;
            execution.EmitPackets(permit,new[]{new AttackEmissionPacket(r,s)},position,0,1,CombatEventOrigin.Proc,false,out _,null,core);
        }
        Observe(AttackObservationKind.Split,count);
    }
    private void Chain(Vector2 from,EnemyActor excluded,uint excludedVersion)
    {
        for(int i=0;i<4&&IsAlive;i++)
        {
            var target=Closest(from,2,excluded,excludedVersion);if(target==null)break;
            var r=recipe.Copy();r.bodyLayers.Clear();r.distanceDamagePerUnit=0;r.ageDamageSeconds=0;r.lifetime=.08f;
            r.advancedBody=new AdvancedBodySpec{kind=AttackBranchKind.Electric,noProcs=true,target=target,targetVersion=target.SpawnVersion,targetPosition=target.transform.position};
            var s=new AttackSnapshot(direction,shot.Damage*.5f,shot.Range,.08f);
            execution.EmitPackets(permit,new[]{new AttackEmissionPacket(r,s)},from,0,1,CombatEventOrigin.Proc,false,out _,null,
                originalPrimary?AttackExecutionRuntime.CoreFamily.Ladder:(AttackExecutionRuntime.CoreFamily?)null);
            Observe(AttackObservationKind.Chain);from=target.transform.position;
        }
    }
    private void PulseAura()
    {
        QueryCircle(position,.65f);var snapshot=candidates.ToArray();
        foreach(var c in snapshot)
        {
            if(!IsAlive)return;if(!c.IsCurrent)continue;
            var r=recipe.Copy();r.distanceDamagePerUnit=0;r.ageDamageSeconds=0;r.knockbackMultiplier=0;
            if(!execution.ReserveExternal(permit,r,new AttackSnapshot(direction,2,shot.Range,.01f),CombatEventOrigin.Proc,false,out var aura,
                originalPrimary?AttackExecutionRuntime.CoreFamily.Aura:(AttackExecutionRuntime.CoreFamily?)null))return;
            aura.Emit(position);aura.HitWithDamage(c.Enemy,2,DamageCriticalPolicy.Never);aura.End(position);
        }
    }
    private void Explode()
    {
        if(terminalProc||!IsAlive)return;terminalProc=true;
        float damage=spec.explosionDamage>0?spec.explosionDamage:shot.Damage;
        var blast=reservedBlast;if(blast==null||!blast.IsAlive)return;
        blast.Emit(position);Observe(AttackObservationKind.Explosion,damage);
        QueryCircle(position,spec.explosionRadius);var snapshot=candidates.ToArray();
        foreach(var c in snapshot)
        {
            if(!blast.IsAlive||!permit.IsAlive)break;if(!c.IsCurrent)continue;
            blast.HitWithDamage(c.Enemy,damage);
            if(c.IsCurrent&&spec.poison)execution.ApplyStatus(permit,recipe,shot,c.Enemy,c.Version,false,originalPrimary);
        }
        if(blast.IsAlive&&permit.IsAlive&&spec.selfDamage>0&&Vector2.Distance(owner.position,position)<=spec.explosionRadius)
            owner.GetComponent<PlayerHealth>()?.TakeDamage(new PlayerDamageContext(spec.selfDamage,PlayerDamageKind.ItemSelfDamage,
                owner,"attack:"+blast.RootAttackId,PlayerDamageTags.Explosion,"explosion:"+blast.AttackId));
        blast.End(position,true);
    }
    private bool WorldCollision(Vector2 old)
    {
        bool outside=!bounds.Contains(position);var wall=Physics2D.Linecast(old,position,1<<8);
        if(!outside&&wall.collider==null)return true;
        if(spec.bounce)
        {
            Vector2 normal=wall.collider!=null?wall.normal:position.x<bounds.xMin?Vector2.right:position.x>bounds.xMax?Vector2.left:position.y<bounds.yMin?Vector2.up:Vector2.down;
            position=wall.collider!=null?wall.point+normal*.03f:old;direction=Vector2.Reflect(direction,normal);
            Observe(AttackObservationKind.Bounce);Impact(null,0);return true;
        }
        if(spec.wrap&&outside)
        {
            if(position.x<bounds.xMin)position.x=bounds.xMax-.02f;else if(position.x>bounds.xMax)position.x=bounds.xMin+.02f;
            if(position.y<bounds.yMin)position.y=bounds.yMax-.02f;else if(position.y>bounds.yMax)position.y=bounds.yMin+.02f;
            Observe(AttackObservationKind.Wrap);return true;
        }
        bool spectral=spec.wrap||spec.kind==AttackBranchKind.Fetus||spec.kind==AttackBranchKind.TechX;
        if(!outside&&spectral)return true;
        if(spec.kind==AttackBranchKind.Bomb){position=old;return true;}
        // Burst children start on the playable side of the surface rather than inside its collider.
        position=wall.collider!=null?wall.point+wall.normal*.02f:new Vector2(
            Mathf.Clamp(position.x,bounds.xMin+.02f,bounds.xMax-.02f),
            Mathf.Clamp(position.y,bounds.yMin+.02f,bounds.yMax-.02f));
        Impact(null,0);if(spec.kind==AttackBranchKind.Ipecac)Explode();Terminate(true);return false;
    }
    private void BeamBoundary()
    {
        Vector2 end=position+direction*shot.Range;if(bounds.Contains(end))return;
        float t=float.MaxValue;
        if(direction.x>0)t=Mathf.Min(t,(bounds.xMax-position.x)/direction.x);if(direction.x<0)t=Mathf.Min(t,(bounds.xMin-position.x)/direction.x);
        if(direction.y>0)t=Mathf.Min(t,(bounds.yMax-position.y)/direction.y);if(direction.y<0)t=Mathf.Min(t,(bounds.yMin-position.y)/direction.y);
        if(t<0||t>shot.Range)return;
        Vector2 edge=position+direction*t,second=edge;
        if(spec.bounce)
        {
            Vector2 normal=Mathf.Abs(edge.x-bounds.xMin)<.05f||Mathf.Abs(edge.x-bounds.xMax)<.05f?Vector2.right:Vector2.up;
            Vector2 reflected=Vector2.Reflect(direction,normal);ScanBeam(edge,edge+reflected*(shot.Range-t));Observe(AttackObservationKind.Bounce);
        }
        else
        {
            if(Mathf.Abs(edge.x-bounds.xMax)<.05f)second.x=bounds.xMin;if(Mathf.Abs(edge.x-bounds.xMin)<.05f)second.x=bounds.xMax;
            if(Mathf.Abs(edge.y-bounds.yMax)<.05f)second.y=bounds.yMin;if(Mathf.Abs(edge.y-bounds.yMin)<.05f)second.y=bounds.yMax;
            ScanBeam(second,second+direction*(shot.Range-t));Observe(AttackObservationKind.Wrap);
        }
    }
    private void DrawLine(Vector2 a,Vector2 b){if(line==null)return;line.positionCount=2;line.startWidth=line.endWidth=.12f;line.SetPosition(0,a);line.SetPosition(1,b);}
    private void DrawCircle(Vector2 center,float radius)
    {
        if(line==null)return;line.positionCount=33;line.startWidth=line.endWidth=.08f;
        for(int i=0;i<=32;i++){float a=i*Mathf.PI/16;line.SetPosition(i,center+new Vector2(Mathf.Cos(a),Mathf.Sin(a))*radius);}
    }
    private void Observe(AttackObservationKind kind,float value=0)=>execution.Observe(new AttackObservation(kind,spec.kind,handle.RootAttackId,handle.AttackId,position,value));
    private bool TickStatus(double clock)
    {
        if(spec.target==null||spec.target.SpawnVersion!=spec.targetVersion||spec.target.IsDead)return false;
        while(born+nextStatus+.5f<=statusExpires+1e-6&&clock-born+1e-6>=nextStatus+.5f)
        {
            nextStatus+=.5f;position=spec.target.transform.position;handle.SetMotion(new AttackBodySample(nextStatus,0,position,position));
            handle.HitWithDamage(spec.target,shot.Damage,DamageCriticalPolicy.Never);Observe(AttackObservationKind.StatusTick,shot.Damage);
            if(!IsAlive||spec.target.SpawnVersion!=spec.targetVersion||spec.target.IsDead)return false;
        }
        return clock<statusExpires;
    }
    public void Terminate(bool natural)
    {
        if(ended)return;
        if(natural&&IsAlive&&!spec.noProcs)
        {
            if(spec.kind==AttackBranchKind.Haemolacria&&!terminalProc){terminalProc=true;Split(6+random.Next(6),.66f,false);}
            if(spec.cricketsBody)Split(4,.5f,false);
        }
        ended=true;AttackAreaTrace.ReportEnded(this);reservedBlast?.End(position);handle.End(position,natural);if(view!=null)view.SetActive(false);
    }
    public void Dispose(){if(!ended)Terminate(false);if(view!=null){view.SetActive(false);if(Application.isPlaying)UnityEngine.Object.Destroy(view);else UnityEngine.Object.DestroyImmediate(view);}}
}

