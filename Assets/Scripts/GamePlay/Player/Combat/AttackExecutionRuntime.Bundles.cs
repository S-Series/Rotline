using System;
using System.Collections.Generic;
using UnityEngine;

public sealed partial class AttackExecutionRuntime
{
    private static void ReserveCoreCredits(Chain chain,AttackRecipe recipe)
    {
        var families=new List<CoreFamily>();var a=recipe.advanced;
        bool fruit=a?.Has(IsaacAdvancedKind.FruitCake)==true;
        if(a?.Has(IsaacAdvancedKind.Parasite)==true||fruit)families.Add(CoreFamily.Parasite);
        if(a?.Has(IsaacAdvancedKind.Haemolacria)==true)families.Add(CoreFamily.Haemolacria);
        if(a?.Has(IsaacAdvancedKind.CricketsBody)==true)families.Add(CoreFamily.CricketsBody);
        if(a?.Has(IsaacAdvancedKind.JacobsLadder)==true||fruit)families.Add(CoreFamily.Ladder);
        if(a?.Has(IsaacAdvancedKind.Godhead)==true)families.Add(CoreFamily.Aura);
        if(a?.Has(IsaacAdvancedKind.Ipecac)==true||fruit)families.Add(CoreFamily.Poison);
        if(fruit)families.Add(CoreFamily.Burn);
        if(families.Count==0)return;
        int reserved=chain.Remaining/2;chain.Remaining-=reserved;
        for(int i=0;i<families.Count;i++)chain.CoreCredits[families[i]]=reserved/families.Count+(i<reserved%families.Count?1:0);
    }
    private sealed class DeferredWork { public double Due; public AttackExecutionPermit Permit; public Action<AttackExecutionPermit> Work; }
    private readonly List<DeferredWork> work=new();
    private readonly List<AttackBranchRunner> branches=new();
    private readonly Dictionary<(EnemyActor,uint,bool),AttackBranchRunner> statuses=new();
    public event Action<AttackObservation> Observed;
    internal void Observe(AttackObservation observation)=>Observed?.Invoke(observation);
    internal void AimBranches(Vector2 direction){foreach(var branch in branches.ToArray())branch.SetAim(direction);}
    internal void EndHeldBranches(){foreach(var branch in branches.ToArray())if(branch.Kind==AttackBranchKind.KnifeHeld){branch.Dispose();branches.Remove(branch);}}
    internal void ApplyStatus(AttackExecutionPermit permit,AttackRecipe parent,AttackSnapshot source,EnemyActor target,uint version,bool burn,bool originalCore=false)
    {
        var key=(target,version,burn);
        if(statuses.TryGetValue(key,out var old)&&old.IsAlive){old.RefreshStatus(clock);return;}
        if(target==null||target.SpawnVersion!=version||target.IsDead)return;
        var recipe=parent.Copy();recipe.bodyLayers.Clear();recipe.distanceDamagePerUnit=0;recipe.ageDamageSeconds=0;recipe.knockbackMultiplier=0;
        recipe.advancedBody=new AdvancedBodySpec{kind=AttackBranchKind.Status,noProcs=true,target=target,targetVersion=version,burn=burn,poison=!burn};
        recipe.lifetime=3;
        var shot=new AttackSnapshot(source.Direction,source.Damage*(burn?.375f:.25f),source.Range,3);
        if(!ReserveExternal(permit,recipe,shot,CombatEventOrigin.Status,false,out var handle,
            originalCore?(burn?CoreFamily.Burn:CoreFamily.Poison):(CoreFamily?)null))return;
        var childPermit=new AttackExecutionPermit(this,handle.ContextForEngine,generation,permit.Expires);
        var runner=new AttackBranchRunner(this,handle,childPermit,recipe,shot,owner,layers,target.transform.position,null,clock);
        statuses[key]=runner;branches.Add(runner);
        Observe(new AttackObservation(burn?AttackObservationKind.BurnApplied:AttackObservationKind.PoisonApplied,AttackBranchKind.Status,handle.RootAttackId,handle.AttackId,target.transform.position,shot.Damage));
    }
    public int DeferredWorkCount=>work.Count;
    public IReadOnlyList<AttackBodySample> GetBranchSamples(){var result=new List<AttackBodySample>();foreach(var branch in branches)if(branch.IsAlive)result.Add(branch.MotionSample);return result.AsReadOnly();}
    public AttackExecutionPermit RetainPermit(AttackContext context)=>
        Alive(context)&&clock<=((Chain)context.ChainState).Expires?new AttackExecutionPermit(this,context,generation,((Chain)context.ChainState).Expires):null;
    internal long RootId(AttackContext context)=>((Chain)context.ChainState).Root;
    internal bool PermitAlive(AttackExecutionPermit permit)=>!disposed&&permit!=null&&permit.Execution==this&&
        permit.Context.Execution==this&&permit.Context.Generation==generation&&permit.Generation==generation&&
        clock<=permit.Expires&&permit.Expires==((Chain)permit.Context.ChainState).Expires&&owner!=null&&owner.gameObject.activeInHierarchy;
    internal int RemainingChildBudget(AttackExecutionPermit permit)
    {var chain=(Chain)permit.Context.ChainState;int remaining=chain.Remaining;foreach(var count in chain.CoreCredits.Values)remaining+=count;return remaining;}
    private bool Reserve(AttackExecutionPermit permit,bool primary,out string reason,CoreFamily? coreFamily=null)
    {
        reason=null;
        if(!PermitAlive(permit)){reason="CancelledOrExpired";return false;}
        var chain=(Chain)permit.Context.ChainState;
        int core=0;if(coreFamily.HasValue)chain.CoreCredits.TryGetValue(coreFamily.Value,out core);
        if(!primary&&permit.Context.Depth>=chain.MaxDepth){reason="DepthLimit";return false;}
        if(!primary&&chain.Remaining<=0&&core<=0)
        {reason=RemainingChildBudget(permit)>0?"CoreBudgetReserved":"ChildBudget";return false;}
        if(pending.Count+ActiveBodyCount+work.Count>=Capacity){reason="Capacity";return false;}
        if(!primary){if(core>0)chain.CoreCredits[coreFamily.Value]=core-1;else chain.Remaining--;}
        return true;
    }
    internal bool ReserveExternal(AttackExecutionPermit permit,AttackRecipe recipe,AttackSnapshot shot,
        CombatEventOrigin origin,bool primary,out ExternalAttack handle,CoreFamily? coreFamily=null)
    {
        handle=null;
        if(recipe==null||!Finite(shot.Damage)||shot.Damage<=0||!Finite(shot.Range)||shot.Range<=0)return false;
        recipe.Validate();
        if(!Reserve(permit,primary,out var reason,coreFamily)){SuppressedBodyCount++;LastSuppressionReason=reason;return false;}
        var context=CreateContext(recipe,shot,(Chain)permit.Context.ChainState,permit.Context.Depth+(primary?0:1),permit.Context.Contributions);
        context.OriginKind=origin;
        context.PermitBound=true;
        handle=new ExternalAttack(this,context);external.Add(handle);return true;
    }
    internal bool ScheduleWork(AttackExecutionPermit permit,float delay,Action<AttackExecutionPermit> callback,out AttackEmissionResult result)
    {
        if(!Finite(delay)||delay<0||callback==null){result=new AttackEmissionResult(1,0,"InvalidWork");return false;}
        if(permit==null||clock+delay>permit.Expires){result=new AttackEmissionResult(1,0,"ExpiredWork");return false;}
        if(!Reserve(permit,false,out var reason)){result=new AttackEmissionResult(1,0,reason);return false;}
        var context=CreateContext(permit.Context.Recipe,permit.Context.Shot,(Chain)permit.Context.ChainState,
            permit.Context.Depth+1,permit.Context.Contributions);context.OriginKind=CombatEventOrigin.Proc;context.PermitBound=true;
        work.Add(new DeferredWork{Due=clock+delay,Permit=new AttackExecutionPermit(this,context,generation,permit.Expires),Work=callback});
        result=new AttackEmissionResult(1,1);return true;
    }
    internal bool EmitPackets(AttackExecutionPermit permit,IReadOnlyList<AttackEmissionPacket> packets,Vector2 origin,
        float rotationDegrees,float damageScale,CombatEventOrigin kind,bool primary,out AttackEmissionResult result,
        List<AttackEmissionPacket> accepted=null,CoreFamily? coreFamily=null)
    {
        if(packets==null||!Finite(origin.x)||!Finite(origin.y)||!Finite(rotationDegrees)||!Finite(damageScale)||damageScale<=0)
        {result=new AttackEmissionResult(packets?.Count??0,0,"InvalidBundle");return false;}
        int admitted=0;string rejected=null;
        foreach(var packet in packets)
        {
            var recipe=packet.Recipe;var old=packet.Shot;
            Vector2 direction=Quaternion.Euler(0,0,rotationDegrees)*old.Direction;
            Vector2 offset=Quaternion.Euler(0,0,rotationDegrees)*packet.LocalOrigin;
            Vector2? aim=old.HasAimPosition?origin+(Vector2)(Quaternion.Euler(0,0,rotationDegrees)*(old.AimPosition-OriginOf(permit))):(Vector2?)null;
            var shot=new AttackSnapshot(direction,old.Damage*damageScale,old.Range,old.Duration,old.Charge,old.ProjectileSpeedMultiplier,aim);
            if(!ReserveExternal(permit,recipe,shot,kind,primary,out var handle,coreFamily))
            {rejected=LastSuppressionReason;ObserveRejected(permit,recipe,origin+offset,rejected);continue;}
            var context=handle.ContextForEngine;
            var childPermit=new AttackExecutionPermit(this,context,generation,permit.Expires);
            var runner=new AttackBranchRunner(this,handle,childPermit,recipe,shot,owner,layers,origin+offset,packet.MeleeDefinition,clock+packet.Delay,primary);
            if(!runner.IsPrepared){rejected=LastSuppressionReason;ObserveRejected(permit,recipe,origin+offset,rejected);runner.Dispose();continue;}
            branches.Add(runner);admitted++;accepted?.Add(packet);
        }
        result=new AttackEmissionResult(packets.Count,admitted,rejected);return admitted==packets.Count;
    }
    private Vector2 OriginOf(AttackExecutionPermit permit)=>permit.Context.AcceptedOrigin;
    private void ObserveRejected(AttackExecutionPermit permit,AttackRecipe recipe,Vector2 position,string reason)=>
        Observe(new AttackObservation(AttackObservationKind.Rejected,recipe.advancedBody?.kind??AttackBranchKind.Standard,
            permit?.RootAttackId??0,0,position,1,reason));
    internal double ExecutionClock=>clock;
    internal void AddBranch(AttackBranchRunner branch)=>branches.Add(branch);
    private void TickBranches()
    {
        var snapshot=branches.ToArray();int epoch=generation;
        foreach(var branch in snapshot)
        {if(epoch!=generation)return;if(!branch.Tick(clock)){branches.Remove(branch);branch.Dispose();
            var keys=new List<(EnemyActor,uint,bool)>();foreach(var pair in statuses)if(ReferenceEquals(pair.Value,branch))keys.Add(pair.Key);foreach(var key in keys)statuses.Remove(key);}}
        for(int i=work.Count-1;i>=0;i--)
        {
            if(!PermitAlive(work[i].Permit)){work.RemoveAt(i);continue;}
            if(work[i].Due>clock)continue;
            var job=work[i];work.RemoveAt(i);job.Work(job.Permit);
            if(epoch!=generation)return;
        }
    }
    private void CancelBranches()
    {
        work.Clear();statuses.Clear();var copy=branches.ToArray();branches.Clear();foreach(var branch in copy)branch.Dispose();
    }
    public AttackEmissionBundle CaptureBasicBundle(AttackContext context,Vector2 origin,WeaponAttackDefinition melee=null,float rangeOverride=0)
    {
        var retained=RetainPermit(context);if(retained==null)return null;
        var packets=new List<AttackEmissionPacket>();
        foreach(var packet in ((Chain)context.ChainState).AcceptedPackets)
            packets.Add(new AttackEmissionPacket(packet.Recipe,packet.Shot,packet.LocalOrigin,packet.Delay,
                packet.Recipe.shape==null?melee:packet.MeleeDefinition));
        return new AttackEmissionBundle(retained,packets,origin,context.Shot,AttackBundlePhase.Automatic);
    }
}

