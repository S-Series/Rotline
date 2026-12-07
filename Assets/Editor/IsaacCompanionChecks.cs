using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

[InitializeOnLoad] public static class IsaacCompanionChecks
{
    const string Key="Rotline.IsaacCompanionChecks";
    static SurvivalRunController run;static SpawnDirector spawner;static PlayerItemInventory inventory;
    static PlayerCombatController combat;static IsaacPassiveRuntime passive;static EnemyDefinition enemy;
    static IsaacCompanionProbe probe;static IsaacCompanionKillEffectDefinition relay;
    static readonly List<Object> fixtures=new();static readonly List<CompanionEmissionObservation> copies=new();
    static readonly List<AttackObservation> observations=new();static bool errors;static int phase,checks;static double next;
    static IsaacCompanionChecks(){if(!SessionState.GetBool(Key,false))return;BatchCheckGuard.RestoreProfile();next=EditorApplication.timeSinceStartup+2;Application.logMessageReceived+=Log;EditorApplication.update+=Tick;}
    public static void RunBatch()=>BatchCheckGuard.Run(Key,140,()=>{BatchCheckGuard.Gameplay();BatchCheckGuard.Menu();EditorApplication.isPlaying=true;});
    static void Log(string message,string trace,LogType kind){if(kind==LogType.Error||kind==LogType.Exception||kind==LogType.Assert)errors=true;}
    static void Tick()
    {
        if(!EditorApplication.isPlaying||EditorApplication.timeSinceStartup<next)return;
        try
        {
            if(phase++==0){AlphaSession.Begin(0,false,7717);SceneManager.LoadScene("Gameplay");next=EditorApplication.timeSinceStartup+2;return;}
            Prepare();Ownership();Psy();Succubus();Replicas();AdvancedReplicas();GroupFairness();Spiders();ReentrantEdges();Lifecycle();
            Need(!errors,"No runtime errors or exceptions.");Finish(0);
        }
        catch(Exception error){Debug.LogException(error);Finish(1);}
    }
    static void Prepare()
    {
        run=Object.FindFirstObjectByType<SurvivalRunController>();spawner=Object.FindFirstObjectByType<SpawnDirector>();
        inventory=run.Player.GetComponent<PlayerItemInventory>();combat=run.Player.GetComponent<PlayerCombatController>();passive=run.Player.GetComponent<IsaacPassiveRuntime>();
        Need(passive!=null&&passive.CompanionValidationError==null&&run.IsRunning,"Authored service and template available before Play.");
        spawner.SuspendSpawning=true;spawner.ClearEnemies();Mode(PlayerMode.Purification);
        run.Player.GetComponent<PlayerMovement>().enabled=false;run.Player.GetComponent<Rigidbody2D>().linearVelocity=Vector2.zero;
        run.Player.GetComponent<AlphaCorruptionHazard>().enabled=false;AlphaHostileShots.Instance.enabled=false;
        foreach(var source in inventory.Items.ToArray())Need(inventory.RemoveSource(source.SourceId),"Remove starting fixture source.");
        var stats=run.Player.Stats;
        foreach(var pair in new[]{(StatKey.AttackPower,10f),(StatKey.AttackSpeed,10f),(StatKey.CriticalChance,0f),(StatKey.KnockbackPower,0f),(StatKey.HealthRegen,0f)})
            stats.AddModifier(pair.Item1,ModifierType.BaseFlat,pair.Item2-stats.GetValue(pair.Item1));
        enemy=Object.Instantiate(Asset<EnemyDefinition>("Assets/Data/Enemies/Def/EnemySlime.asset"));fixtures.Add(enemy);
        JsonUtility.FromJsonOverwrite("{\"maxHealth\":100000,\"contactDamage\":0,\"moveSpeed\":0,\"meleeAttackRange\":0}",enemy);
        relay=New<IsaacCompanionKillEffectDefinition>();passive.CompanionEmitted+=x=>copies.Add(x);
        Clean();
    }
    static void Ownership()
    {
        foreach(IsaacCompanionKind kind in Enum.GetValues(typeof(IsaacCompanionKind)))
        {
            var source=Acquire(kind);var state=passive.FindCompanionState(source.SourceId);
            var receipt=inventory.GrantReceipts.Last(x=>x.SourceId==source.SourceId);
            Need(receipt.OwnerState==state&&receipt.OwnershipActive&&receipt.Status==ItemGrantStatus.Delivered,kind+" uses common source receipt.");
            int expected=kind==IsaacCompanionKind.TwistedPair?2:kind==IsaacCompanionKind.PsyFly||kind==IsaacCompanionKind.Incubus||kind==IsaacCompanionKind.Succubus?1:0;
            Need(passive.CaptureCompanions().Count==expected,kind+" exact permanent count.");
            var before=passive.CaptureCompanions().ToArray();int allocated=passive.CompanionViewsAllocated;
            Reenable();Need(passive.FindCompanionState(source.SourceId)==state&&passive.CaptureCompanions().Count==expected,kind+" reenable retains receipt, exact count.");
            Need(passive.CompanionViewsAllocated==allocated,kind+" reuses existing views.");
            foreach(var view in before)Need(passive.CaptureCompanions().Any(x=>x.ViewInstanceId==view.ViewInstanceId&&x.LeaseGeneration>view.LeaseGeneration),kind+" reused view has new lease.");
            Remove(source);Need(passive.CaptureCompanions().Count==0&&!passive.HasCompanion(kind)&&state.Removed,kind+" exact terminal removal.");
            state.SetOwnership(ItemOwnershipChange.Activated);Need(!state.Active&&passive.CaptureCompanions().Count==0,"Terminal source cannot resurrect.");
        }
        Clean();Debug.Log("[Companion7] PASS receipt ownership, reenable, pool leases all7.");
    }
    static void Psy()
    {
        var source=Acquire(IsaacCompanionKind.PsyFly);var state=passive.FindCompanionState(source.SourceId);var shots=AlphaHostileShots.Instance;
        var p=Unit(IsaacCompanionKind.PsyFly).Position;shots.Fire(p,Vector2.right,0,1);var old=shots.CaptureShots().Single();
        Need(shots.TryIntercept(old.ShotId,old.Generation),"Exact hostile launch intercepts.");shots.Fire(p,Vector2.right,0,1);var reused=shots.CaptureShots().Single();
        Need(old.ShotId==reused.ShotId&&old.Generation!=reused.Generation&&!shots.TryIntercept(old.ShotId,old.Generation)&&shots.ActiveCount==1,"Stale snapshot cannot delete reused hostile shot.");
        passive.Tick(.001f);Need(shots.ActiveCount==0&&state.Interceptions==1,"Psy actual interception retires hostile damage.");
        for(int i=1;i<5;i++){shots.Fire(Unit(IsaacCompanionKind.PsyFly).Position,Vector2.right,0,1);passive.Tick(.001f);}
        Need(state.Interceptions==5&&state.PursuitRestSeconds>2.99f&&state.PursuitCycleBlocks==0,"Five blocks begin3second pursuit rest.");
        shots.Fire(Unit(IsaacCompanionKind.PsyFly).Position,Vector2.right,0,1);passive.Tick(.01f);
        Need(state.Interceptions==6&&state.PursuitRestSeconds<3&&state.PursuitCycleBlocks==0,"Rest keeps physical interception without refreshing rest/cycle.");
        float rest=state.PursuitRestSeconds;Reenable();Need(state.PursuitRestSeconds==rest&&state.Interceptions==6,"Source reenable preserves used pursuit state.");
        var unit=RawUnit(IsaacCompanionKind.PsyFly);p=Unit(IsaacCompanionKind.PsyFly).Position;
        shots.Fire(p+Vector2.right*1.5f,Vector2.up,0,1);passive.Tick(.02f);Near(Vector2.Distance(p,Unit(IsaacCompanionKind.PsyFly).Position),0,"Rest does not pursue distant shot.");shots.Clear();
        passive.Tick(rest+.001f);p=Unit(IsaacCompanionKind.PsyFly).Position;shots.Fire(p+Vector2.right*1.5f,Vector2.up,0,1);passive.Tick(.02f);
        Need(Vector2.Distance(p,Unit(IsaacCompanionKind.PsyFly).Position)>.1f,"Pursuit resumes after3seconds.");shots.Clear();
        Put(unit,DefaultPsy);var target=Target(DefaultPsy);float hp=target.CurrentHealth;Set(unit,"NextDamage",(double)Get(state,"Clock"));
        passive.Tick(.0001f);Near(hp-target.CurrentHealth,1,"Psy real fixed contact1.");hp=target.CurrentHealth;Step(.9998f);
        Near(hp-target.CurrentHealth,14,"Psy exact15Hz contact over firstsecond.");
        var b=Acquire(IsaacCompanionKind.Bffs);var h=Acquire(IsaacCompanionKind.HiveMind);hp=target.CurrentHealth;passive.Tick(1f/15f);
        Near(hp-target.CurrentHealth,2,"BFFS plusHive share one2x Psy multiplier.");Near(Unit(IsaacCompanionKind.PsyFly).VisualScale,1.25f,"Psy visual grows once.");
        Remove(b);hp=target.CurrentHealth;passive.Tick(1f/15f);Near(hp-target.CurrentHealth,2,"Hive keeps Psy2x after BFFS removed.");
        Remove(h);Near(Unit(IsaacCompanionKind.PsyFly).Damage,1,"Psy removal restores base without compoundscale.");
        p=Unit(IsaacCompanionKind.PsyFly).Position;Remove(source);shots.Fire(p,Vector2.right,0,1);passive.Tick(.1f);Need(shots.ActiveCount==1,"Removed Psy no interception.");
        Clean();Debug.Log("[Companion7] PASS PsyFly intercept, rest, contact15Hz, shared boosts.");
    }
    static Vector2 DefaultPsy=>(Vector2)run.Player.transform.position+new Vector2(-.6f,.6f);
    static void Succubus()
    {
        var source=Acquire(IsaacCompanionKind.Succubus);var unit=RawUnit(IsaacCompanionKind.Succubus);var p=Unit(IsaacCompanionKind.Succubus).Position;
        Near(passive.CompanionOwnerDamageMultiplier,1.5f,"Owner inside actual aura receives1.5.");
        passive.Tick(.1f);Near(Vector2.Distance(p,Unit(IsaacCompanionKind.Succubus).Position),.2f,"Succubus moves2units/sec.");
        p=(Vector2)run.Player.transform.position+new Vector2(0,3);Put(unit,p);Near(passive.CompanionOwnerDamageMultiplier,1,"Owner outside aura restores1.");
        var wall=new GameObject("fixture wall",typeof(BoxCollider2D));fixtures.Add(wall);wall.layer=8;wall.transform.position=p+Vector2.right*.6f;wall.GetComponent<BoxCollider2D>().size=new Vector2(.1f,2);
        Set(unit,"Direction",Vector2.right);Physics2D.SyncTransforms();passive.Tick(.3f);Need(((Vector2)Get(unit,"Direction")).x<0,"Real wall reflection reverses Succubus.");Object.DestroyImmediate(wall);
        Put(unit,p);Set(unit,"Direction",Vector2.zero);Set(unit,"NextDamage",(double)Get(passive.FindCompanionState(source.SourceId),"Clock"));
        var target=Target(p);float hp=target.CurrentHealth;passive.Tick(.0001f);Near(hp-target.CurrentHealth,2.5f,"Succubus fixed aura2.5.");hp=target.CurrentHealth;Step(.9998f);Near(hp-target.CurrentHealth,7.5f,"Aura exact4Hz.");
        var b=Acquire(IsaacCompanionKind.Bffs);Near(Unit(IsaacCompanionKind.Succubus).ContactRadius,2,"BFFS increases aura radius to2.");Near(Unit(IsaacCompanionKind.Succubus).Damage,2.5f,"BFFS leaves fixed aura damage2.5.");
        p=(Vector2)run.Player.transform.position+Vector2.right*1.75f;Put(unit,p);Near(passive.CompanionOwnerDamageMultiplier,1.5f,"Expanded aura actually covers owner1.75away.");
        Remove(b);Near(passive.CompanionOwnerDamageMultiplier,1,"Removing BFFS shrinks actual aura.");Put(unit,(Vector2)run.Player.transform.position+Vector2.right);
        Remove(source);Near(passive.OutgoingDamageMultiplier,1,"Source removal immediately restores owner outgoing.");Clean();Debug.Log("[Companion7] PASS Succubus movement/bounce,4Hz aura, owner range, BFFS exception.");
    }
    static void Replicas()
    {
        var inc=Acquire(IsaacCompanionKind.Incubus);AddProbe();Target((Vector2)run.Player.transform.position+new Vector2(1,-.35f));Shoot();Advance(.4f);
        Need(probe.Attacks.Count==1&&copies.Count==1&&copies[0].Result.Admitted==1,"Incubus one copy, one OnAttack.");
        Need(probe.Hits.Any(x=>x.OriginKind==CombatEventOrigin.Replica&&Mathf.Abs(x.Result.ResolvedDamage-7.5f)<.01f),"Actual Incubus hit .75D.");
        Clean();Acquire(IsaacCompanionKind.TwistedPair);AddProbe();Target((Vector2)run.Player.transform.position+new Vector2(1,.65f));Shoot();Advance(.4f);
        Need(copies.Count==2&&copies.All(x=>x.Result.Admitted==1)&&probe.Attacks.Count==1,"TwistedPair two copies and one OnAttack.");
        Need(probe.Hits.Any(x=>x.OriginKind==CombatEventOrigin.Replica&&Mathf.Abs(x.Result.ResolvedDamage-3.75f)<.01f),"Actual twin hit .375D.");
        Clean();Acquire(IsaacCompanionKind.Incubus);Acquire(IsaacCompanionKind.TwistedPair);Acquire(Batch1(IsaacBatch1Kind.MutantSpider));AddProbe();Shoot();
        Need(copies.Count==3&&copies.All(x=>x.Result.Requested==4&&x.Result.Admitted==4),"Captured fan4 copied exactly4 per familiar, no second fan.");
        Advance(.001f);
        Need(probe.Attacks.Count==1&&probe.Emits.Count==16&&probe.Emits.Count(x=>x.OriginKind==CombatEventOrigin.Replica)==12,"Main4 plus familiar12 equals16 real emits: attacks="+probe.Attacks.Count+" emits="+probe.Emits.Count);
        Need(probe.Emits.Select(x=>x.RootAttackId).Distinct().Count()==1,"All16 share root authority.");
        var b=Acquire(IsaacCompanionKind.Bffs);copies.Clear();probe.Clear();Shoot();Near(copies.Single(x=>x.Kind==IsaacCompanionKind.Incubus).DamageScale,1.5f,"BFFS doubles Incubus exactly.");
        Need(copies.Where(x=>x.Kind==IsaacCompanionKind.TwistedPair).All(x=>Mathf.Abs(x.DamageScale-.75f)<.001f),"BFFS doubles twin exactly.");
        Clean();Debug.Log("[Companion7] PASS actual projectile replica damage, fan4=16, shared root and BFFS.");
    }
    static void AdvancedReplicas()
    {
        foreach(var kind in new[]{IsaacAdvancedKind.Brimstone,IsaacAdvancedKind.TechX,IsaacAdvancedKind.MomsKnife,IsaacAdvancedKind.Technology2})
        {
            Clean();Acquire(IsaacCompanionKind.Incubus);Acquire(IsaacCompanionKind.TwistedPair);Acquire(Advanced(kind));AddProbe();
            Target((Vector2)run.Player.transform.position+new Vector2(1,.65f),100000,.4f);if(kind==IsaacAdvancedKind.Technology2)Mode(PlayerMode.Combat);Shoot();Advance(.7f);
            Need(copies.Count>=3&&copies.Count%3==0,kind+" every emitted phase has all3 origins.");
            Need(copies.GroupBy(x=>x.Phase).All(g=>g.Any(x=>x.Kind==IsaacCompanionKind.Incubus)&&g.Count(x=>x.Kind==IsaacCompanionKind.TwistedPair)>=2),kind+" no origin omitted.");
            Need(copies.All(x=>x.Result.Admitted>0)&&probe.Attacks.Count==1,kind+" replicas retain phases without OnAttack recursion.");
            Need(probe.Hits.Any(x=>x.OriginKind==CombatEventOrigin.Replica),kind+" actual replica body damage.");
            if(kind==IsaacAdvancedKind.Technology2)Need(copies.Any(x=>x.Phase==AttackBundlePhase.Secondary),"Actual Technology2 secondary phases are replicated.");
            if(kind==IsaacAdvancedKind.MomsKnife)Need(copies.Any(x=>x.Phase==AttackBundlePhase.Held)&&copies.Any(x=>x.Phase==AttackBundlePhase.Release)&&copies.Select(x=>x.RootAttackId).Distinct().Count()==1,"Knife held and release each copied once under same root.");
        }
        Clean();Debug.Log("[Companion7] PASS beam/ring/knife/secondary phase replication.");
    }
    static void GroupFairness()
    {
        Clean();Acquire(IsaacCompanionKind.Incubus);Acquire(IsaacCompanionKind.TwistedPair);
        foreach(IsaacAdvancedKind kind in Enum.GetValues(typeof(IsaacAdvancedKind)))Acquire(Advanced(kind));
        foreach(IsaacBatch1Kind kind in Enum.GetValues(typeof(IsaacBatch1Kind)))Acquire(Batch1(kind));
        AddProbe();Target((Vector2)run.Player.transform.position+Vector2.right*8);run.Health.Heal(float.MaxValue);
        var engine=((AdvancedWeaponAttackRuntime)Runtime).Execution;engine.Observed+=x=>observations.Add(x);
        AttackEmissionBundle captured=null;Action<AttackEmissionBundle> capture=x=>captured=x;combat.EmissionBundleReady+=capture;
        Shoot();combat.EmissionBundleReady-=capture;Need(captured!=null,"Large compound automatic charge actually emits bundle.");
        var initial=copies.Where(x=>x.RootAttackId==captured.RootAttackId&&x.Phase==captured.Phase).ToArray();
        Need(captured.PacketCount==121&&initial.Length==3,"Actual consumer receives121packet bundle with Incubus and both twins.");
        Need(initial.Select(x=>x.Result.Admitted).SequenceEqual(new[]{9,8,8}),"One Group call yields9/8/8 admissions instead of starvation: "+string.Join("/",initial.Select(x=>x.Result.Admitted)));
        Need(initial.All(x=>x.Result.Suppressed>0&&!string.IsNullOrEmpty(x.Result.Reason)),"Partial admission records omittedwork without retry.");
        Advance(1.7f);
        int bombs=probe.Emits.Count(x=>x.OriginKind==CombatEventOrigin.Primary&&x.BodyKind==AttackBranchKind.Bomb);
        int explosions=observations.Count(x=>x.Kind==AttackObservationKind.Explosion&&x.BodyKind==AttackBranchKind.Bomb);
        Need(bombs==5&&explosions==5&&probe.Hits.Any(x=>x.BodyKind==AttackBranchKind.Explosion),"Consumer clones preserve5/5 original bomb explosions and actual damage.");
        Need(engine.ActiveBodyCount<=256&&probe.Attacks.Count==1,"Large bundle bounded and no extra OnAttack.");
        Debug.Log("[Companion7] PASS actual consumer121packets, group9/8/8, primary5/5bombs.");Clean();
    }
    static void Spiders()
    {
        Clean();var realSource=Acquire(IsaacCompanionKind.Infestation2);AddProbe();
        Target((Vector2)run.Player.transform.position+Vector2.right,1);Shoot();Advance(.2f);
        Need(probe.Kills.Count==1&&passive.ActiveSpiders==1,"Real player weapon picks up item-local relay and creates spider from actual primary kill.");
        var ownerSpider=(AttackExecutionRuntime.ExternalAttack)Get(RawUnit(IsaacCompanionKind.Infestation2),"Attack");
        Need(ownerSpider.RootAttackId==probe.Kills[0].RootAttackId,"Primary kill and real spider share player root.");
        Mode(PlayerMode.Combat);Mode(PlayerMode.Purification);
        Need(!ownerSpider.IsAlive&&passive.ActiveSpiders==0,"Actual owner mode cancellation retires player-root spider.");
        Clean();var source=Acquire(IsaacCompanionKind.Infestation2);var state=passive.FindCompanionState(source.SourceId);
        using(var store=new CombatEffectStateStore())using(var execution=new AttackExecutionRuntime(run.Player.transform,1<<7,store))
        {
            var recipe=Recipe();recipe.effects=new List<CombatEffectDefinition>{relay};recipe.maxChildAttacks=64;recipe.maxChainDepth=4;
            var shot=new AttackSnapshot(Vector2.right,10,8,1);var root=execution.CreateAttack(recipe,shot);var permit=execution.RetainPermit(root);
            var target=Target((Vector2)run.Player.transform.position+new Vector2(0,4),1);
            var parent=execution.CreateExternal(root,shot,false);parent.Emit(target.transform.position);var killedVersion=target.SpawnVersion;int id=target.GetInstanceID();
            Need(parent.HitWithDamage(target,10,DamageCriticalPolicy.Never).Killed,"Real common engine kill.");
            Need(passive.ActiveSpiders==1&&state.SpawnedSpiders==1,"Actual kill relay spawns exactly one spider.");Near(Unit(IsaacCompanionKind.Infestation2).Damage,30,"Spider captures3D.");
            Call(passive,"CompanionKilled",id,killedVersion,(Vector2)target.transform.position,permit);Need(passive.ActiveSpiders==1,"Repeated exact kill version cannot spawn twice.");
            var first=Unit(IsaacCompanionKind.Infestation2);var attack=(AttackExecutionRuntime.ExternalAttack)Get(RawUnit(IsaacCompanionKind.Infestation2),"Attack");
            var authority=(AttackExecutionPermit)Get(RawUnit(IsaacCompanionKind.Infestation2),"Authority");
            Need(attack.RootAttackId==permit.RootAttackId&&authority.ExpiresAt==permit.ExpiresAt&&permit.RemainingChildBudget==63,"Spider shares kill root, fixedexpiry and one child credit.");
            var b=Acquire(IsaacCompanionKind.Bffs);Near(Unit(IsaacCompanionKind.Infestation2).Damage,30,"BFFS excludes spiders.");Remove(b);
            var victim=Target(first.Position+Vector2.right*.3f,1);DamageContext packet=default;victim.Damaged+=(_,context,_)=>packet=context;
            passive.Tick(.1f);Need(packet.Amount==30&&packet.RootAttackId==permit.RootAttackId&&packet.ChainDepth==1&&packet.CriticalPolicy==DamageCriticalPolicy.Never,"Spider actual onehit30, same root, nextdepth and no crit.");
            Need(state.SpawnedSpiders==2&&passive.ActiveSpiders==1,"Spider kill creates one descendant, retires original before cap/pool reuse.");
            var successor=Unit(IsaacCompanionKind.Infestation2);Need(successor.ViewInstanceId==first.ViewInstanceId&&successor.LeaseGeneration>first.LeaseGeneration,"Sameframe successor reuses view with new lease safely.");
            Need(((AttackExecutionRuntime.ExternalAttack)Get(RawUnit(IsaacCompanionKind.Infestation2),"Attack")).RootAttackId==permit.RootAttackId&&permit.RemainingChildBudget==62,"Successor consumes same monotonically decreasing budget.");
            for(int depth=2;depth<=4;depth++)
            {
                var at=Unit(IsaacCompanionKind.Infestation2).Position;var nextTarget=Target(at+Vector2.right*.3f,1);DamageContext got=default;nextTarget.Damaged+=(_,context,_)=>got=context;
                passive.Tick(.1f);Need(got.ChainDepth==depth&&got.RootAttackId==permit.RootAttackId,"Spider descendant actualdepth "+depth);
            }
            Need(passive.ActiveSpiders==0&&state.SpawnedSpiders==4&&state.RejectedSpawns==1,"Depth4 terminates real kill chain with no fresh root fallback.");
            var h=Acquire(IsaacCompanionKind.HiveMind);target=Target((Vector2)run.Player.transform.position+new Vector2(0,4),1);parent.HitWithDamage(target,10,DamageCriticalPolicy.Never);
            Near(Unit(IsaacCompanionKind.Infestation2).Damage,60,"Hive new spider6D snapshot.");Remove(h);Near(Unit(IsaacCompanionKind.Infestation2).Damage,60,"Captured spider damage does not change retroactively.");
            execution.Tick(12.001f);passive.Tick(.001f);Need(passive.ActiveSpiders==0&&!permit.IsAlive,"Original root12second expiry retires descendants.");
            Call(passive,"CompanionKilled",id+1000,killedVersion,first.Position,permit);Need(passive.ActiveSpiders==0&&state.LastSuppression=="CancelledOrExpiredKillAuthority","Expired authority rejected without damage/spawn.");
            parent.End(first.Position);
        }
        Clean();source=Acquire(IsaacCompanionKind.Infestation2);state=passive.FindCompanionState(source.SourceId);
        using(var store=new CombatEffectStateStore())using(var execution=new AttackExecutionRuntime(run.Player.transform,1<<7,store))
        {
            var recipe=Recipe();recipe.effects=new List<CombatEffectDefinition>{relay};var shot=new AttackSnapshot(Vector2.right,10,8,1);
            var root=execution.CreateAttack(recipe,shot);var parent=execution.CreateExternal(root,shot,false);var permit=execution.RetainPermit(root);
            var distant=(Vector2)run.Player.transform.position+Vector2.up*7;
            for(int i=0;i<17;i++){var target=Target(distant,1);Need(parent.HitWithDamage(target,10,DamageCriticalPolicy.Never).Killed,"Capacity fixture realkill "+i);}
            Need(passive.ActiveSpiders==16&&state.SpawnedSpiders==16&&state.RejectedSpawns==1&&state.LastSuppression=="SpiderCapacity16","Actual17 kills bounded to16 live spiders.");
            Time.timeScale=0;passive.Tick(20);Need(passive.ActiveSpiders==16,"Pause freezes spider lifetime.");Time.timeScale=1;
            passive.Tick(9.999f);Need(passive.ActiveSpiders==16,"Spiders survive just before10seconds.");passive.Tick(.002f);Need(passive.ActiveSpiders==0,"All16 expire at10seconds.");
            var target2=Target(distant,1);parent.HitWithDamage(target2,10,DamageCriticalPolicy.Never);Need(passive.ActiveSpiders==1,"Released capacity accepts next realkill.");
            Reenable();Need(passive.ActiveSpiders==0&&state.SpawnedSpiders==17,"Reenable retires old spiders without repaying pastkills.");
            target2=Target(distant,1);parent.HitWithDamage(target2,10,DamageCriticalPolicy.Never);Need(passive.ActiveSpiders==1,"Future actualkill still accepted after reenable.");
            Remove(source);Need(passive.ActiveSpiders==0&&state.Removed,"Source removal cancels every live owned spider.");
        }
        Clean();Debug.Log("[Companion7] PASS Infestation realkill dedup,3D/6D,depth/budget/expiry,cap16/life10 and pool reuse.");
    }
    static void ReentrantEdges()
    {
        Clean();var source=Acquire(IsaacCompanionKind.Infestation2);var state=passive.FindCompanionState(source.SourceId);
        var victim=Target((Vector2)run.Player.transform.position+Vector2.right,1);
        victim.Damaged+=(_,_,_)=>Remove(source);
        Shoot();Advance(.3f);Need(state.Removed&&state.SpawnedSpiders==0&&passive.ActiveSpiders==0,"Removal inside real damage callback prevents later kill relay repayment.");
        Clean();var inc=Acquire(IsaacCompanionKind.Incubus);Acquire(IsaacCompanionKind.TwistedPair);AddProbe();
        victim=Target((Vector2)run.Player.transform.position+new Vector2(1,.65f));float hp=victim.CurrentHealth;
        Action<CompanionEmissionObservation> removeOnObserve=x=>{if(x.SourceId==inc.SourceId)Remove(inc);};
        passive.CompanionEmitted+=removeOnObserve;Shoot();passive.CompanionEmitted-=removeOnObserve;Advance(.3f);
        Need(victim.CurrentHealth==hp&&passive.CaptureCompanions().Count==2,"Reentrant emitter removal cancels all already-reserved same-root replicas without new admission.");
        Clean();source=Acquire(IsaacCompanionKind.Infestation2);
        using(var store=new CombatEffectStateStore())using(var execution=new AttackExecutionRuntime(run.Player.transform,1<<7,store))
        {
            var recipe=Recipe();recipe.effects=new List<CombatEffectDefinition>{relay};var shot=new AttackSnapshot(Vector2.right,10,8,1);
            var root=execution.CreateAttack(recipe,shot);var parent=execution.CreateExternal(root,shot,false);
            var p=(Vector2)run.Player.transform.position+Vector2.up*4;victim=Target(p,1);parent.HitWithDamage(victim,10,DamageCriticalPolicy.Never);
            var unit=RawUnit(IsaacCompanionKind.Infestation2);var target=Target(p+Vector2.right,100000);uint version=target.SpawnVersion;
            Set(unit,"Target",target);Set(unit,"TargetVersion",version);
            target.Initialize(enemy,run.Player.transform,Object.FindFirstObjectByType<NavigationService>());target.GetComponent<AlphaEnemyOffense>().enabled=false;target.transform.position=p+Vector2.right*12;Physics2D.SyncTransforms();hp=target.CurrentHealth;
            Need(target.SpawnVersion!=version,"Actual enemy reinitialize advances pool version.");passive.Tick(.5f);
            Need(target.CurrentHealth==hp&&passive.ActiveSpiders==1,"Stale spider target version cannot damage recycled enemy outside reacquisition radius.");
            execution.Cancel();Need(passive.ActiveSpiders==0,"Parent cancellation callback retires the exact surviving spider lease.");
        }
        Clean();Debug.Log("[Companion7] PASS callback removal and recycled-target version guards.");
    }
    static void Lifecycle()
    {
        Clean();var psy=Acquire(IsaacCompanionKind.PsyFly);Acquire(IsaacCompanionKind.Succubus);var inc=Acquire(IsaacCompanionKind.Incubus);Acquire(IsaacCompanionKind.TwistedPair);Acquire(IsaacCompanionKind.Infestation2);Acquire(IsaacCompanionKind.Bffs);Acquire(IsaacCompanionKind.HiveMind);AddProbe();
        Need(Enum.GetValues(typeof(IsaacCompanionKind)).Cast<IsaacCompanionKind>().All(passive.HasCompanion),"All7 actual sources coexist.");
        Near(Unit(IsaacCompanionKind.PsyFly).Damage,2,"All7 Psy shares BFFS/Hive factor2.");Near(Unit(IsaacCompanionKind.Succubus).Damage,2.5f,"All7 Succubus fixed damage exception.");
        Shoot();var snapshots=passive.CaptureCompanions().ToArray();var before=Unit(IsaacCompanionKind.Succubus).Position;
        run.TogglePause();Need(!run.IsRunning&&Time.timeScale==0,"Actual run pause.");passive.Tick(5);Runtime.Tick(5);Near(Vector2.Distance(before,Unit(IsaacCompanionKind.Succubus).Position),0,"Pause freezes familiar movement.");run.TogglePause();Need(run.IsRunning,"Run resumes.");
        Mode(PlayerMode.Combat);Shoot();var old=copies.Last().RootAttackId;Mode(PlayerMode.Purification);
        Need(passive.CaptureCompanions().Count==5,"Mode change preserves permanent familiar entities.");
        int hitCount=probe.Hits.Count;Advance(3);Need(probe.Hits.Count==hitCount,"Mode cancel prevents old replica latehits.");
        var state=passive.FindCompanionState(psy.SourceId);double clock=(double)Get(state,"Clock");passive.enabled=false;Need(passive.CaptureCompanions().Count==0,"Service disable retires all live views.");passive.Tick(5);passive.enabled=true;
        Need(passive.CaptureCompanions().Count==5&&(double)Get(state,"Clock")==clock,"Service reenable exactcounts and frozen state.");
        AttackExecutionPermit accepted=null;Action<AttackEmissionBundle> capture=x=>accepted=x.Authority;combat.EmissionBundleReady+=capture;
        Shoot();combat.EmissionBundleReady-=capture;Need(accepted!=null&&accepted.IsAlive,"Reenabled service accepts new owned replicas.");
        Remove(inc);Need(!accepted.IsAlive&&passive.CaptureCompanions().Count==4,"Emitter removal after service reenable cancels its newly accepted root exactly once.");
        var target=Target(Unit(IsaacCompanionKind.PsyFly).Position);run.Finish(false);float hp=target.CurrentHealth;
        Need(passive.CaptureCompanions().Count==0&&passive.OutgoingDamageMultiplier==1,"Run end retires permanent/spawned entities and aura.");passive.Tick(100);Advance(100);Need(target.CurrentHealth==hp,"Run end has no late familiar damage.");
        Debug.Log("[Companion7] PASS pause/mode/service/end cancellation.");
    }
    static ItemDefinition Definition(IsaacCompanionKind kind)
    {
        var grant=New<IsaacCompanionGrantDefinition>();Set(grant,"kind",kind);if(kind==IsaacCompanionKind.Infestation2)Set(grant,"onKillEffect",relay);
        var item=New<ItemDefinition>();Set(item,"id","fixture-companion-"+kind);Set(item,"displayName",kind.ToString());Set(item,"maximumStacks",1);
        Set(item,"acquisitionGrants",new ItemAcquisitionGrantDefinition[]{grant});if(kind==IsaacCompanionKind.Infestation2)Set(item,"combatEffects",new CombatEffectDefinition[]{relay});return item;
    }
    static ItemAcquisition Acquire(IsaacCompanionKind kind)=>Acquire(Definition(kind));
    static ItemAcquisition Acquire(ItemDefinition item){Need(inventory.TryAcquire(item,null,out var source),"Actual acquisition "+item.Id+": "+inventory.Error);return source;}
    static void Remove(ItemAcquisition source)=>Need(inventory.RemoveSource(source.SourceId),"Remove exact source: "+inventory.Error);
    static void Reenable(){inventory.enabled=false;Need(!inventory.CleanupPending&&!inventory.GrantCleanupPending,"Ownership cleanup complete.");inventory.enabled=true;}
    static ItemDefinition Batch1(IsaacBatch1Kind kind)=>(ItemDefinition)typeof(IsaacBatch1Checks).GetMethod("Item",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{kind});
    static ItemDefinition Advanced(IsaacAdvancedKind kind)
    {
        var mod=New<IsaacAdvancedAttackModifier>();Set(mod,"id","fixture-advanced-mod-"+kind);Set(mod,"kind",kind);Set(mod,"patternSeed",12345);
        Set(mod,"projectile",Asset<ProjectileShapeDefinition>("Assets/IsaacBatch1Candidates/WaveShape.asset"));Set(mod,"linear",Asset<LinearTrajectoryDefinition>("Assets/IsaacBatch1Candidates/Linear.asset"));
        Set(mod,"homing",Asset<HomingTrajectoryDefinition>("Assets/IsaacBatch1Candidates/Homing.asset"));Set(mod,"beam",Asset<BeamShapeDefinition>("Assets/Data/CombatExamples/Shape_Beam.asset"));Set(mod,"ring",Asset<RingShapeDefinition>("Assets/Data/CombatExamples/Shape_Ring.asset"));
        Set(mod,"visualPrefab",Asset<GameObject>("Assets/IsaacBatch1Candidates/Wave.prefab"));var item=New<ItemDefinition>();Set(item,"id","fixture-advanced-"+kind);Set(item,"maximumStacks",1);Set(item,"attackModifiers",new AttackRecipeModifier[]{mod});return item;
    }
    static AttackRecipe Recipe()=>new(){shape=Asset<ProjectileShapeDefinition>("Assets/IsaacBatch1Candidates/WaveShape.asset"),trajectory=Asset<LinearTrajectoryDefinition>("Assets/IsaacBatch1Candidates/Linear.asset"),
        visualPrefab=Asset<GameObject>("Assets/IsaacBatch1Candidates/Wave.prefab"),speed=8,lifetime=1,radius=.2f,maxChildAttacks=64,maxChainDepth=4,knockbackMultiplier=0,worldBounds=new Rect(-20,-15,40,30)};
    static void Clean()
    {
        Mode(PlayerMode.Purification);Runtime?.CancelAttack();spawner.ClearEnemies();AlphaHostileShots.Instance.Clear();
        foreach(var source in inventory.Items.ToArray())Remove(source);
        var weapon=New<WeaponAttackDefinition>();Set(weapon,"baseRange",8f);Set(weapon,"recipe",Recipe());combat.EquipWeapon(weapon);
        copies.Clear();observations.Clear();probe=null;Need(passive.CaptureCompanions().Count==0,"Cleanup exact no live familiar.");
    }
    static void AddProbe(){probe=New<IsaacCompanionProbe>();var item=New<ItemDefinition>();Set(item,"id","fixture-companion-probe");Set(item,"combatEffects",new CombatEffectDefinition[]{probe});Acquire(item);}
    static EnemyActor Target(Vector2 position,float health=100000,float radius=.15f)
    {var actor=spawner.SpawnSpecific(enemy,position);Set(actor,"currentHealth",health);actor.GetComponent<AlphaEnemyOffense>().enabled=false;var box=actor.GetComponent<BoxCollider2D>();if(box!=null)box.size=Vector2.one*(radius*2);var circle=actor.GetComponent<CircleCollider2D>();if(circle!=null)circle.radius=radius;Physics2D.SyncTransforms();return actor;}
    static void Shoot()
    {
        Runtime.CancelAttack();Set(Runtime,"nextAttackTime",0f);Set(combat,"nextAttackTime",0f);Runtime.SetAimPoint((Vector2)run.Player.transform.position+Vector2.right*8);
        if(Runtime.RequiresChargeInput){Runtime.PrimaryStarted(Vector2.right);var recipe=(AttackRecipe)Get(combat,"currentRecipe");float full=Mathf.Clamp(AdvancedAttackBuilder.ChargeFactor(recipe)/(run.Player.Stats.AttackSpeed*recipe.attackSpeedMultiplier),.05f,3);Advance(full+.00001f);Runtime.PrimaryReleased(Vector2.right);}
        else{var recipe=(AttackRecipe)Get(combat,"currentRecipe");if(recipe.advanced?.Has(IsaacAdvancedKind.CSection)==true)Advance(Mathf.Min(3,3/(run.Player.Stats.AttackSpeed*recipe.attackSpeedMultiplier))+.001f);Runtime.PrimaryHeld(Vector2.right);}
    }
    static void Advance(float seconds){int n=Mathf.Max(1,Mathf.CeilToInt(seconds/.01f));for(int i=0;i<n;i++)Runtime.Tick(seconds/n);}
    static void Step(float seconds){int n=Mathf.Max(1,Mathf.CeilToInt(seconds/.01f));for(int i=0;i<n;i++)passive.Tick(seconds/n);}
    static WeaponAttackRuntime Runtime=>(WeaponAttackRuntime)Get(combat,"weaponRuntime");
    static void Mode(PlayerMode mode)=>run.Player.GetComponent<PlayerModeController>().SetMode(mode);
    static CompanionUnitSnapshot Unit(IsaacCompanionKind kind)=>passive.CaptureCompanions().First(x=>x.Kind==kind);
    static object RawUnit(IsaacCompanionKind kind)=>((IEnumerable)Get(passive,"companionUnits")).Cast<object>().First(x=>((IsaacCompanionState)Get(x,"State")).Kind==kind);
    static void Put(object unit,Vector2 position){Set(unit,"Position",position);((GameObject)Get(unit,"View")).transform.position=position;Physics2D.SyncTransforms();}
    static T Asset<T>(string path)where T:Object{var asset=AssetDatabase.LoadAssetAtPath<T>(path);if(asset==null)throw new Exception("Missing fixture asset "+path);return asset;}
    static T New<T>()where T:ScriptableObject{var value=ScriptableObject.CreateInstance<T>();fixtures.Add(value);return value;}
    static FieldInfo Field(Type type,string name){for(;type!=null;type=type.BaseType){var field=type.GetField(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);if(field!=null)return field;}throw new Exception("Missing field "+name);}
    static object Get(object value,string name)=>Field(value.GetType(),name).GetValue(value);
    static void Set(object value,string name,object data)=>Field(value.GetType(),name).SetValue(value,data);
    static object Call(object value,string name,params object[] args)=>value.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(value,args);
    static void Need(bool condition,string message){checks++;if(!condition)throw new InvalidOperationException(message);}
    static void Near(float actual,float expected,string message)=>Need(Mathf.Abs(actual-expected)<.011f,message+" actual="+actual+" expected="+expected);
    static void Finish(int code)
    {
        EditorApplication.update-=Tick;Application.logMessageReceived-=Log;
        System.IO.File.WriteAllText("Logs/IsaacCompanion-results.json",JsonUtility.ToJson(new IsaacCompanionResult{ExitCode=code,Assertions=checks},true));
        Debug.Log("[Companion7] "+checks+" assertions; exit "+code);BatchCheckGuard.Finish(Key,code);
    }
}
[Serializable]public sealed class IsaacCompanionResult{public int ExitCode,Assertions;}
public sealed class IsaacCompanionProbe:CombatEffectDefinition
{
    public readonly List<CombatEvent> Attacks=new(),Emits=new(),Hits=new(),Kills=new();
    public override CombatEffectRuntime CreateRuntime()=>new State(this);
    public void Clear(){Attacks.Clear();Emits.Clear();Hits.Clear();Kills.Clear();}
    sealed class State:CombatEffectRuntime
    {
        readonly IsaacCompanionProbe sink;public State(IsaacCompanionProbe sink){this.sink=sink;}
        public override void OnAttack(CombatEvent e)=>sink.Attacks.Add(e);public override void OnEmit(CombatEvent e)=>sink.Emits.Add(e);
        public override void OnHit(CombatEvent e)=>sink.Hits.Add(e);public override void OnKill(CombatEvent e)=>sink.Kills.Add(e);
    }
}


