using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// Extends the one authored passive service. Uses its existing prefab/shape/trajectory; no extra scene service/refs.
public sealed partial class IsaacPassiveRuntime
{
    private readonly List<IsaacCompanionState> companionStates = new();
    private readonly List<CompanionUnit> companionUnits = new();
    private readonly Stack<GameObject> companionViews = new();
    private readonly HashSet<int> pooledCompanionViews = new();
    private readonly Dictionary<int,uint> companionLeases = new();
    private readonly HashSet<(int,uint)> companionKills = new();
    private readonly List<Collider2D> companionOverlaps = new();
    private Transform companionOwner;
    private bool companionDisposed;
    private int companionEncounter;
    private long nextCompanionUnit;
    private AttackExecutionRuntime companionExecution;
    private CombatEffectStateStore companionEffects;
    private ContactFilter2D companionFilter;
    public event Action<CompanionEmissionObservation> CompanionEmitted;
    public int CompanionViewsAllocated => companionLeases.Count;
    public int ActiveSpiders { get { int count=0; foreach(var unit in companionUnits) if(unit.Alive&&unit.State.Kind==IsaacCompanionKind.Infestation2) count++; return count; } }
    public float CompanionOwnerDamageMultiplier
    {
        get
        {
            foreach(var unit in companionUnits)
                if(unit.Alive && CompanionUsable(unit.State) && unit.State.Kind==IsaacCompanionKind.Succubus &&
                    ((Vector2)transform.position-unit.Position).sqrMagnitude<=SuccubusRadius*SuccubusRadius) return 1.5f;
            return 1;
        }
    }
    public string CompanionValidationError => CounterValidationError ??
        (counterPrefab.GetComponentInChildren<SpriteRenderer>(true)==null?"Companion template needs its authored SpriteRenderer.":null);
    public bool HasCompanion(IsaacCompanionKind kind)
    {foreach(var state in companionStates)if(state.Kind==kind&&CompanionUsable(state))return true;return false;}
    public IsaacCompanionState FindCompanionState(string sourceId)
    {foreach(var state in companionStates)if(state.Context.SourceId==sourceId)return state;return null;}
    public IReadOnlyList<CompanionUnitSnapshot> CaptureCompanions()
    {
        var result=new List<CompanionUnitSnapshot>();
        foreach(var unit in companionUnits) if(unit.Alive)
            result.Add(new CompanionUnitSnapshot(unit,UnitDamage(unit),UnitRadius(unit),UnitVisualScale(unit)));
        return result.AsReadOnly();
    }
    private void CompanionAwake()
    {companionOwner=transform; companionFilter=new ContactFilter2D{useTriggers=true};companionFilter.SetLayerMask(enemyLayers);}
    private void CompanionStart(){companionEncounter=encounter;}
    private void CompanionEnable()
    {
        combat.EmissionBundleReady+=OnCompanionBundle;
        GetComponent<PlayerModeController>().ModeChanged+=OnCompanionMode;
        foreach(var state in companionStates.ToArray())if(state.Active){state.CancelIssued=false;BindCompanion(state);}
    }
    private bool CompanionUsable(IsaacCompanionState state)=>!companionDisposed&&isActiveAndEnabled&&!ended&&state.Active&&!state.Removed&&
        (state.Context.Acquisition==null||state.Context.Acquisition.IsActive);
    internal IsaacCompanionState CreateCompanionState(in ItemAcquisitionContext context, IsaacCompanionKind kind,
        IsaacCompanionKillEffectDefinition killEffect)
    {var state=new IsaacCompanionState(context,kind,this,killEffect);companionStates.Add(state);return state;}
    internal void ForgetCompanion(IsaacCompanionState state)=>companionStates.Remove(state);
    internal void BindCompanion(IsaacCompanionState state)
    {
        if(!CompanionUsable(state))return;
        int slots=state.Kind==IsaacCompanionKind.TwistedPair?2:
            state.Kind==IsaacCompanionKind.PsyFly||state.Kind==IsaacCompanionKind.Incubus||state.Kind==IsaacCompanionKind.Succubus?1:0;
        for(int slot=0;slot<slots;slot++)
        {
            CompanionUnit existing=null;
            foreach(var unit in state.Units)if(!unit.Retired&&unit.Slot==slot){existing=unit;break;}
            if(existing!=null)
            {
                if(!existing.Alive)
                {if(existing.View==null)throw new InvalidOperationException("Uncertain familiar creation is not automatically repaid.");ConfigureCompanion(existing);}
                continue;
            }
            var created=new CompanionUnit{State=state,Slot=slot,Id=++nextCompanionUnit,Direction=new Vector2(1,.65f).normalized,NextDamage=state.Clock};
            created.Position=DefaultCompanionPosition(created);
            state.Units.Add(created);companionUnits.Add(created);
            try{created.View=AcquireCompanionView();ConfigureCompanion(created);}
            catch(Exception error){state.Error="Uncertain familiar creation: "+error;throw;}
        }
        if(state.Kind==IsaacCompanionKind.Infestation2)RefreshAutonomousCompanionEffects();
        RefreshCompanionVisuals();
    }
    internal void UnbindCompanion(IsaacCompanionState state)
    {
        // Structural emitter removal cancels the common accepted roots, preserving normal recovery.
        // Claim once before callbacks so a failed cleanup retry cannot cancel a newer unrelated attack.
        if(!state.CancelIssued&&(state.Kind==IsaacCompanionKind.Incubus||state.Kind==IsaacCompanionKind.TwistedPair||state.Kind==IsaacCompanionKind.Infestation2))
        {state.CancelIssued=true;if(combat!=null)combat.CancelCombat();}
        foreach(var unit in state.Units.ToArray())RetireCompanion(unit);
        if(state.Kind==IsaacCompanionKind.Infestation2)RefreshAutonomousCompanionEffects();
        RefreshCompanionVisuals();
    }
    private GameObject AcquireCompanionView()
    {
        GameObject view=null;
        while(companionViews.Count>0&&view==null){view=companionViews.Pop();if(view!=null)pooledCompanionViews.Remove(view.GetInstanceID());}
        if(view==null)view=Instantiate(counterPrefab);
        view.SetActive(false);
        // This authored projectile is also the visual template. Familiar collision/damage is manual.
        foreach(var projectile in view.GetComponentsInChildren<AttackProjectile>(true))projectile.enabled=false;
        foreach(var collider in view.GetComponentsInChildren<Collider2D>(true))collider.enabled=false;
        view.transform.SetParent(null,true);SceneManager.MoveGameObjectToScene(view,gameObject.scene);
        return view;
    }
    private void ConfigureCompanion(CompanionUnit unit)
    {
        var view=unit.View;if(view==null)throw new InvalidOperationException("Missing claimed familiar view.");
        int id=view.GetInstanceID();companionLeases.TryGetValue(id,out uint lease);unit.Lease=lease+1;companionLeases[id]=unit.Lease;
        float size=unit.State.Kind==IsaacCompanionKind.PsyFly?.2f:unit.State.Kind==IsaacCompanionKind.Infestation2?.15f:
            unit.State.Kind==IsaacCompanionKind.Succubus?.35f:.25f;
        unit.BaseScale=counterPrefab.transform.localScale*size;
        view.name="Familiar "+unit.State.Kind+" "+unit.Id;
        foreach(var renderer in view.GetComponentsInChildren<SpriteRenderer>(true))
        {renderer.color=CompanionColor(unit.State.Kind);renderer.sortingLayerName="Play Field";renderer.sortingOrder=35;}
        unit.Alive=true;unit.Retired=false;view.transform.position=unit.Position;RefreshCompanionVisual(unit);view.SetActive(true);
    }
    private static Color CompanionColor(IsaacCompanionKind kind)=>kind switch
    {
        IsaacCompanionKind.PsyFly=>new Color(.3f,1,.5f),IsaacCompanionKind.Infestation2=>new Color(.2f,.5f,1),
        IsaacCompanionKind.Incubus=>new Color(.7f,.3f,1),IsaacCompanionKind.TwistedPair=>new Color(1,.4f,.6f),
        IsaacCompanionKind.Succubus=>new Color(.65f,.15f,.8f),_=>Color.white
    };
    private void RetireCompanion(CompanionUnit unit,bool endAttack=true)
    {
        if(unit.Retired)return;
        unit.Retired=true;unit.Alive=false;companionUnits.Remove(unit);unit.State.Units.Remove(unit);
        var view=unit.View;unit.View=null;
        if(view!=null)
        {
            int id=view.GetInstanceID();view.SetActive(false);
            if(companionDisposed||companionOwner==null)Destroy(view);
            else{view.transform.SetParent(companionOwner,false);if(!pooledCompanionViews.Add(id))throw new InvalidOperationException("Familiar view returned twice.");companionViews.Push(view);}
        }
        var attack=unit.Attack;unit.Attack=null;unit.Authority=null;
        if(endAttack)attack?.End(unit.Position);
    }
    private Vector2 DefaultCompanionPosition(CompanionUnit unit)
    {
        Vector2 owner=transform.position;
        if(unit.State.Kind==IsaacCompanionKind.Incubus)return owner+new Vector2(-.8f,-.35f);
        if(unit.State.Kind==IsaacCompanionKind.TwistedPair)return owner+new Vector2(0,unit.Slot==0?-.65f:.65f);
        if(unit.State.Kind==IsaacCompanionKind.Succubus)return owner+Vector2.right;
        return owner+new Vector2(-.6f,.6f);
    }
    private float UnitVisualScale(CompanionUnit unit)
    {
        if(unit.State.Kind==IsaacCompanionKind.Infestation2)return 1;
        bool enhanced=HasCompanion(IsaacCompanionKind.Bffs)||(unit.State.Kind==IsaacCompanionKind.PsyFly&&HasCompanion(IsaacCompanionKind.HiveMind));
        return enhanced?1.25f:1;
    }
    private float CompanionDamageScale(IsaacCompanionKind kind)
    {
        if(kind==IsaacCompanionKind.Succubus)return 1;
        if(kind==IsaacCompanionKind.Infestation2)return HasCompanion(IsaacCompanionKind.HiveMind)?2:1;
        return HasCompanion(IsaacCompanionKind.Bffs)||(kind==IsaacCompanionKind.PsyFly&&HasCompanion(IsaacCompanionKind.HiveMind))?2:1;
    }
    private float SuccubusRadius=>HasCompanion(IsaacCompanionKind.Bffs)?2:1.5f;
    private float UnitRadius(CompanionUnit unit)=>unit.State.Kind==IsaacCompanionKind.Succubus?SuccubusRadius:
        unit.State.Kind==IsaacCompanionKind.Infestation2?.2f:.28f;
    private float UnitDamage(CompanionUnit unit)=>unit.State.Kind==IsaacCompanionKind.PsyFly?CompanionDamageScale(unit.State.Kind):
        unit.State.Kind==IsaacCompanionKind.Succubus?2.5f:unit.Damage;
    private void RefreshCompanionVisual(CompanionUnit unit)
    {if(unit.View!=null)unit.View.transform.localScale=unit.BaseScale*UnitVisualScale(unit);}
    private void RefreshCompanionVisuals(){foreach(var unit in companionUnits)if(unit.Alive)RefreshCompanionVisual(unit);}
    private List<CombatEffectDefinition> CompanionKillEffects()
    {
        var result=new List<CombatEffectDefinition>();
        foreach(var state in companionStates)if(state.Kind==IsaacCompanionKind.Infestation2&&CompanionUsable(state)&&state.KillEffect!=null&&!result.Contains(state.KillEffect))result.Add(state.KillEffect);
        return result;
    }
    private void RefreshAutonomousCompanionEffects()
    {
        foreach(var unit in companionUnits.ToArray())
            if(unit.State.Kind==IsaacCompanionKind.PsyFly||unit.State.Kind==IsaacCompanionKind.Succubus)
            {unit.Attack?.End(unit.Position);unit.Attack=null;unit.Authority=null;}
    }
    private sealed class CompanionReplicaRequest
    {internal CompanionUnit Unit;internal float Scale;}
    private void OnCompanionBundle(AttackEmissionBundle bundle)
    {
        if(bundle==null||bundle.Authority==null||!bundle.Authority.IsAlive||ended)return;
        var requests=new List<CompanionReplicaRequest>();
        foreach(var state in companionStates.ToArray())
        {
            if(!CompanionUsable(state)||(state.Kind!=IsaacCompanionKind.Incubus&&state.Kind!=IsaacCompanionKind.TwistedPair)||!state.SeenBundles.Add(bundle))continue;
            foreach(var unit in state.Units.ToArray())if(unit.Alive)
                requests.Add(new CompanionReplicaRequest{Unit=unit,Scale=(state.Kind==IsaacCompanionKind.Incubus?.75f:.375f)*CompanionDamageScale(state.Kind)});
        }
        DispatchCompanionReplicas(bundle,requests);
    }
    // One admission call owns every simultaneous origin, so the shared budget is fair across all three.
    // Packets are already expanded by the main weapon; the consumer never fans or retries them.
    private void DispatchCompanionReplicas(AttackEmissionBundle bundle,List<CompanionReplicaRequest> requests)
    {
        requests.RemoveAll(request=>!request.Unit.Alive||!CompanionUsable(request.Unit.State));
        if(requests.Count==0)return;
        var group=new List<AttackReplicaRequest>(requests.Count);
        foreach(var request in requests)group.Add(new AttackReplicaRequest(request.Unit.Position,0,request.Scale));
        try
        {
            bundle.TryReplicateGroup(group,out var results);
            for(int i=0;i<requests.Count;i++)
            {
                var request=requests[i];var unit=request.Unit;var result=results[i];
                if(result.Suppressed>0)unit.State.LastSuppression=result.Reason??"ReservationRejected";
                var observed=new CompanionEmissionObservation(unit,bundle,request.Scale,result);CompanionEmitted?.Invoke(observed);
            }
        }
        catch(Exception error)
        {foreach(var request in requests)request.Unit.State.Error="Uncertain replica emission: "+error;Debug.LogException(error,this);}
    }
    private void TickCompanions(float deltaTime)
    {
        if(companionDisposed||ended)return;
        companionEffects?.Advance(deltaTime);companionExecution?.Tick(deltaTime);
        if(companionEncounter!=encounter)
        {
            companionEncounter=encounter;
            foreach(var unit in companionUnits.ToArray())if(unit.Alive)
            {unit.Position=DefaultCompanionPosition(unit);unit.Target=null;SetCompanionPosition(unit);}
        }
        foreach(var state in companionStates.ToArray())if(CompanionUsable(state))
        {
            state.Clock+=deltaTime;state.PursuitRest=Mathf.Max(0,state.PursuitRest-deltaTime);
            foreach(var old in new List<AttackEmissionBundle>(state.SeenBundles))if(!old.Authority.IsAlive)state.SeenBundles.Remove(old);
        }
        foreach(var unit in companionUnits.ToArray())
        {
            if(!unit.Alive||!CompanionUsable(unit.State))continue;
            unit.Age+=deltaTime;RefreshCompanionVisual(unit);
            if(unit.State.Kind==IsaacCompanionKind.Infestation2)
            {
                if(unit.Age>=10||unit.Authority==null||!unit.Authority.IsAlive||unit.Attack==null||!unit.Attack.IsAlive){RetireCompanion(unit);continue;}
                TickSpider(unit,deltaTime);continue;
            }
            if(unit.State.Kind==IsaacCompanionKind.PsyFly){TickPsyFly(unit,deltaTime);TickCompanionContact(unit,1f/15f);}
            else if(unit.State.Kind==IsaacCompanionKind.Succubus){TickSuccubus(unit,deltaTime);TickCompanionContact(unit,.25f);}
            else{unit.Position=Vector2.MoveTowards(unit.Position,DefaultCompanionPosition(unit),8*deltaTime);SetCompanionPosition(unit);}
        }
    }
    private void SetCompanionPosition(CompanionUnit unit){if(unit.View!=null)unit.View.transform.position=unit.Position;}
    private void TickPsyFly(CompanionUnit unit,float deltaTime)
    {
        var service=AlphaHostileShots.Instance;var shots=service!=null?service.CaptureShots():Array.Empty<HostileShotSnapshot>();
        Vector2 desired=DefaultCompanionPosition(unit);float nearest=2.5f*2.5f;
        if(unit.State.PursuitRest<=0)
            foreach(var shot in shots)
            {float distance=(shot.Position-(Vector2)transform.position).sqrMagnitude;if(distance>nearest)continue;nearest=distance;desired=shot.Position;}
        Vector2 before=unit.Position;unit.Position=Vector2.MoveTowards(unit.Position,desired,12*deltaTime);SetCompanionPosition(unit);
        float motion=GetComponent<IsaacPassiveRuntime>().LiveProjectileTimeFactor;
        foreach(var shot in shots)
        {
            if(!unit.Alive||!CompanionUsable(unit.State))break;
            float dt=Mathf.Min(deltaTime,shot.RemainingLife);
            Vector2 end=shot.Position+shot.Velocity*dt*motion;
            Vector2 flyEnd=deltaTime>0?Vector2.Lerp(before,unit.Position,dt/deltaTime):unit.Position;
            if(!RelativeCircleContact(shot.Position-before,(end-shot.Position)-(flyEnd-before),.43f,out float fraction))continue;
            Vector2 travel=end-shot.Position;
            if(travel.sqrMagnitude>.0000001f)
            {
                var wall=Physics2D.Linecast(shot.Position,end,1<<8);if(wall.collider!=null&&wall.fraction<fraction)continue;
                var playerHit=Physics2D.CircleCast(shot.Position,.15f,travel.normalized,travel.magnitude,1<<6);
                if(playerHit.collider!=null&&playerHit.fraction<fraction)continue;
            }
            if(!service.TryIntercept(shot.ShotId,shot.Generation))continue;
            unit.State.Interceptions++;
            if(unit.State.PursuitRest<=0&&++unit.State.PursuitBlocks>=5)
            {unit.State.PursuitBlocks=0;unit.State.PursuitRest=3;}
        }
    }
    private static bool RelativeCircleContact(Vector2 from,Vector2 movement,float radius,out float fraction)
    {
        float c=from.sqrMagnitude-radius*radius;fraction=0;if(c<=0)return true;
        float a=movement.sqrMagnitude;if(a<=.00000001f)return false;
        float b=2*Vector2.Dot(from,movement);float discriminant=b*b-4*a*c;if(discriminant<0)return false;
        fraction=(-b-Mathf.Sqrt(discriminant))/(2*a);return fraction>=0&&fraction<=1;
    }
    private void TickSuccubus(CompanionUnit unit,float deltaTime)
    {
        float remaining=2*deltaTime;
        for(int bounce=0;bounce<4&&remaining>0;bounce++)
        {
            var hit=Physics2D.CircleCast(unit.Position,.2f,unit.Direction,remaining,1<<8);
            if(hit.collider==null){unit.Position+=unit.Direction*remaining;break;}
            float advance=Mathf.Max(0,hit.distance-.01f);unit.Position+=unit.Direction*advance;
            remaining-=advance;unit.Direction=Vector2.Reflect(unit.Direction,hit.normal).normalized;
            if(unit.Direction.sqrMagnitude<.01f){unit.Direction=Vector2.right;break;}
        }
        SetCompanionPosition(unit);
    }
    private struct CompanionTarget
    {internal EnemyActor Actor;internal uint Version;internal float Distance;}
    private List<CompanionTarget> CompanionTargets(Vector2 position,float radius)
    {
        Physics2D.SyncTransforms();companionOverlaps.Clear();Physics2D.OverlapCircle(position,radius,companionFilter,companionOverlaps);
        var result=new List<CompanionTarget>();var seen=new HashSet<(int,uint)>();
        foreach(var collider in companionOverlaps)
        {
            if(collider==null)continue;var enemy=collider.GetComponentInParent<EnemyActor>();
            if(enemy==null||enemy.IsDead||!enemy.isActiveAndEnabled||!seen.Add((enemy.GetInstanceID(),enemy.SpawnVersion)))continue;
            result.Add(new CompanionTarget{Actor=enemy,Version=enemy.SpawnVersion,Distance=((Vector2)enemy.transform.position-position).sqrMagnitude});
        }
        result.Sort((a,b)=>a.Distance.CompareTo(b.Distance));return result;
    }
    private bool EnsureCompanionContact(CompanionUnit unit)
    {
        if(unit.Attack!=null&&unit.Attack.IsAlive&&unit.Authority!=null&&unit.Authority.IsAlive)return true;
        unit.Attack?.End(unit.Position);unit.Attack=null;unit.Authority=null;
        companionEffects??=new CombatEffectStateStore();companionExecution??=new AttackExecutionRuntime(transform,enemyLayers,companionEffects);
        var recipe=new AttackRecipe{shape=counterShape,trajectory=counterTrajectory,lifetime=12,knockbackMultiplier=0,
            maxChildAttacks=64,maxChainDepth=4,effects=CompanionKillEffects()};
        var shot=new AttackSnapshot(Vector2.right,unit.State.Kind==IsaacCompanionKind.Succubus?2.5f:1,Mathf.Max(1,stats.AttackRange),12);
        // Continuous contact/aura is a new autonomous action in the SAME common engine used by HostHat.
        // Replica/spider descendants never use this admission path; they retain their real killing/owner root.
        var root=companionExecution.CreateAttack(recipe,shot);var authority=companionExecution.RetainPermit(root);
        if(authority==null||!authority.TryCreateExternal(recipe,shot,out var attack)){unit.State.LastSuppression="AutonomousAdmission";return false;}
        unit.Authority=authority;unit.Attack=attack;
        attack.BindCancel(()=>{if(ReferenceEquals(unit.Attack,attack)){unit.Attack=null;unit.Authority=null;}});
        attack.Emit(unit.Position);return attack.IsAlive;
    }
    private void TickCompanionContact(CompanionUnit unit,float interval)
    {
        if(unit.State.Clock<unit.NextDamage)return;
        if(!EnsureCompanionContact(unit))return;
        int ticks=0;
        while(unit.State.Clock>=unit.NextDamage&&ticks++<16)
        {
            unit.NextDamage+=interval;
            var targets=CompanionTargets(unit.Position,UnitRadius(unit));
            foreach(var target in targets)
            {
                if(!unit.Alive||!CompanionUsable(unit.State)||unit.Attack==null||!unit.Attack.IsAlive)break;
                if(target.Actor==null||target.Actor.SpawnVersion!=target.Version||target.Actor.IsDead||!target.Actor.isActiveAndEnabled)continue;
                var collider=target.Actor.GetComponent<Collider2D>();
                if(collider==null||Vector2.Distance(collider.ClosestPoint(unit.Position),unit.Position)>UnitRadius(unit)+.001f)continue;
                unit.Attack.SetMotion(new AttackBodySample(unit.Age,0,unit.Position,unit.Position));
                unit.Attack.HitWithDamage(target.Actor,UnitDamage(unit),DamageCriticalPolicy.Never);
            }
        }
        if(ticks>=16&&unit.NextDamage<=unit.State.Clock)unit.NextDamage=unit.State.Clock+interval;
    }
    internal void CompanionKilled(int targetId,uint targetVersion,Vector2 position,AttackExecutionPermit authority)
    {
        if(companionDisposed||ended||targetId==0||!companionKills.Add((targetId,targetVersion)))return;
        IsaacCompanionState source=null;
        foreach(var state in companionStates)if(state.Kind==IsaacCompanionKind.Infestation2&&CompanionUsable(state)){source=state;break;}
        if(source==null)return;
        if(ActiveSpiders>=16){source.RejectedSpawns++;source.LastSuppression="SpiderCapacity16";return;}
        if(authority==null||!authority.IsAlive){source.RejectedSpawns++;source.LastSuppression="CancelledOrExpiredKillAuthority";return;}
        float damage=3*(combat!=null?combat.CapturePassiveAttackDamage():stats.AttackPower)*CompanionDamageScale(IsaacCompanionKind.Infestation2);
        var recipe=new AttackRecipe{shape=counterShape,trajectory=counterTrajectory,lifetime=10,knockbackMultiplier=0,
            distanceDamagePerUnit=0,ageDamageSeconds=0,effects=CompanionKillEffects()};
        var shot=new AttackSnapshot(Vector2.right,damage,6,10);
        if(!authority.TryCreateExternal(recipe,shot,out var attack))
        {source.RejectedSpawns++;source.LastSuppression="KillingRootBudgetDepthCapacity";return;}
        var unit=new CompanionUnit{State=source,Slot=-1,Id=++nextCompanionUnit,Position=position,Lifetime=10,Damage=damage,
            Authority=authority,Attack=attack};
        source.Units.Add(unit);companionUnits.Add(unit); // Stable claim before external view mutation.
        try
        {
            unit.View=AcquireCompanionView();ConfigureCompanion(unit);
            attack.BindCancel(()=>RetireCompanion(unit,false));attack.Emit(position);source.SpawnedSpiders++;
        }
        catch(Exception error){source.Error="Uncertain spider creation: "+error;attack.End(position);Debug.LogException(error,this);}
    }
    private readonly List<RaycastHit2D> companionCastHits=new();
    private void TickSpider(CompanionUnit unit,float deltaTime)
    {
        if(unit.Target==null||unit.Target.SpawnVersion!=unit.TargetVersion||unit.Target.IsDead||!unit.Target.isActiveAndEnabled)
        {
            var nearby=CompanionTargets(unit.Position,6);
            if(nearby.Count==0)return;unit.Target=nearby[0].Actor;unit.TargetVersion=nearby[0].Version;
        }
        Vector2 before=unit.Position,to=Vector2.MoveTowards(before,unit.Target.transform.position,5*deltaTime),travel=to-before;
        Physics2D.SyncTransforms();companionCastHits.Clear();
        Physics2D.CircleCast(before,.2f,travel.sqrMagnitude>.000001f?travel.normalized:Vector2.right,companionFilter,companionCastHits,travel.magnitude);
        companionCastHits.Sort((a,b)=>a.distance.CompareTo(b.distance));
        EnemyActor victim=null;uint version=0;
        foreach(var hit in companionCastHits)
        {
            if(hit.collider==null)continue;var enemy=hit.collider.GetComponentInParent<EnemyActor>();
            if(enemy==null||enemy.IsDead||!enemy.isActiveAndEnabled)continue;
            victim=enemy;version=enemy.SpawnVersion;to=before+(travel.sqrMagnitude>.000001f?travel.normalized:Vector2.zero)*hit.distance;break;
        }
        unit.Position=to;SetCompanionPosition(unit);
        if(victim==null)
        {
            var collider=unit.Target.GetComponent<Collider2D>();
            if(collider==null||unit.Target.SpawnVersion!=unit.TargetVersion||Vector2.Distance(collider.ClosestPoint(to),to)>.2f)return;
            victim=unit.Target;version=unit.TargetVersion;
        }
        var attack=unit.Attack;float damage=unit.Damage;Vector2 contact=unit.Position;
        // Free the one-attack entity/visual slot BEFORE damage can kill, pool and spawn its successor.
        RetireCompanion(unit,false);
        if(CompanionUsable(unit.State)&&attack!=null&&attack.IsAlive&&victim!=null&&victim.SpawnVersion==version&&!victim.IsDead&&victim.isActiveAndEnabled)
        {attack.SetMotion(new AttackBodySample(unit.Age,Vector2.Distance(before,contact),contact,before));attack.HitWithDamage(victim,damage,DamageCriticalPolicy.Never);}
        attack?.End(contact);
    }
    private void OnCompanionMode(PlayerMode mode)
    {
        companionExecution?.Cancel();
        foreach(var unit in companionUnits.ToArray())if(unit.State.Kind==IsaacCompanionKind.Infestation2)RetireCompanion(unit);
    }
    private void CompanionEnd()
    {foreach(var state in companionStates.ToArray())UnbindCompanion(state);companionExecution?.Cancel();}
    private void CompanionDisable()
    {
        if(combat!=null)combat.EmissionBundleReady-=OnCompanionBundle;
        var mode=GetComponent<PlayerModeController>();if(mode!=null)mode.ModeChanged-=OnCompanionMode;
        foreach(var state in companionStates.ToArray())UnbindCompanion(state);
        companionExecution?.Dispose();companionExecution=null;companionEffects?.Dispose();companionEffects=null;
    }
    private void CompanionDestroy()
    {
        companionDisposed=true;
        foreach(var state in companionStates.ToArray())state.SetOwnership(ItemOwnershipChange.Removed);
        companionExecution?.Dispose();companionEffects?.Dispose();
        foreach(var view in companionViews)if(view!=null)Destroy(view);
        companionViews.Clear();pooledCompanionViews.Clear();companionLeases.Clear();companionKills.Clear();
    }
}
