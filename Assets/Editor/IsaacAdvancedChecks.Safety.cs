using System;
using System.Collections.Generic;
using UnityEngine;

public static partial class IsaacAdvancedChecks
{
    static void Safety()
    {
        Setup(IsaacAdvancedKind.Technology);var victim=Target(new Vector2(2,0),1);Vector2 deathPosition=victim.transform.position;
        Shoot();Advance(.03f);
        Need(State.Kills.Count==1&&State.KillPermits[0]!=null,"Actual kill exposes retained authority during dispatch.");
        var first=State.KillPermits[0];long root=first.RootAttackId;double expiry=first.ExpiresAt;
        Need(State.Kills[0].RetainAuthority()==null,"Saved event cannot acquire authority outside dispatch.");
        uint capturedVersion=State.Kills[0].TargetVersion;
        victim.Initialize(enemyDefinition,run.Player.transform,UnityEngine.Object.FindFirstObjectByType<NavigationService>());
        victim.transform.position=deathPosition+Vector2.up*3;Physics2D.SyncTransforms();
        Need(State.Kills[0].Position==deathPosition&&capturedVersion!=victim.SpawnVersion,"Kill position/version survives pooled target reuse.");
        Advance(.3f);Need(first.IsAlive,"Kill authority survives parent recovery.");
        bool delayed=false;Need(first.TrySchedule(.02f,p=>{
            delayed=true;Need(p.RootAttackId==root&&p.ChainDepth==1,"Delayed child retains root and increments depth.");
            KillWithPermit(p);
        },out _),"Schedule safe retained kill work.");Advance(.03f);
        Need(delayed&&State.Kills.Count==2,"Retained callback produces actual descendant kill.");
        var next=State.KillPermits[1];Need(next.RootAttackId==root&&next.ChainDepth==2&&next.ExpiresAt==expiry,"Descendant kill retains original fixed expiry and chain.");
        KillWithPermit(next);next=State.KillPermits[2];KillWithPermit(next);next=State.KillPermits[3];
        Need(next.ChainDepth==4&&!next.TryCreateExternal(Recipe,new AttackSnapshot(Vector2.right,1,8,.1f),out _),"Descendant kill cannot reset recursion depth.");
        Need(State.Attacks.Count==1&&State.Kills.TrueForAll(x=>x.RootAttackId==root),"Kill chain emits no fresh OnAttack/root.");
        Advance(12.1f);Need(!first.IsAlive&&!next.IsAlive,"Every retained generation expires at original root deadline.");
        Need(!first.TrySchedule(0,p=>{},out _),"Expired work rejected.");

        Setup(IsaacAdvancedKind.Technology);((AttackRecipe)Field(Runtime,"recipe")).maxChildAttacks=2;
        AttackEmissionBundle bundle=null;Runtime.EmissionBundleReady+=b=>bundle=b;Shoot();
        int jobs=0;Need(bundle.Authority.TrySchedule(.01f,p=>jobs++,out _)&&bundle.Authority.TrySchedule(.01f,p=>jobs++,out _),"Two jobs reserve shared budget.");
        Need(!bundle.Authority.TrySchedule(.01f,p=>jobs++,out var rejected)&&rejected.Reason=="ChildBudget","Scheduling exposes shared exhausted budget.");
        Need(!bundle.TryReplicate(Vector2.zero,0,1,out rejected)&&rejected.Admitted==0,"Replica cannot bypass work budget.");
        Advance(.02f);Need(jobs==2,"Only admitted jobs run.");

        Setup(IsaacAdvancedKind.MonstrosLung);Acquire(Item(IsaacAdvancedKind.Brimstone));
        var multi=New<AttackRecipeModifier>();JsonUtility.FromJsonOverwrite("{\"id\":\"capacity-32\",\"extraProjectiles\":31}",multi);
        var source=New<ItemDefinition>();Set(source,"id","capacity-32");Set(source,"attackModifiers",new[]{multi});Acquire(source);
        Runtime.EmissionBundleReady+=b=>bundle=b;Shoot();
        Need(Runtime.ActiveBodyCount==256&&bundle.PacketCount==256&&Runtime.Execution.SuppressedBodyCount==32,"Bundle records256 admitted primary bodies, excludes32 suppressed requests.");
        Need(!bundle.TryReplicate(Vector2.zero,0,1,out rejected)&&rejected.Admitted==0&&rejected.Reason=="Capacity","Replica reports capacity rejection without damage fallback.");

        // A replica beam uses the familiar origin, and packet capture records admitted bodies only.
        Setup(IsaacAdvancedKind.Technology);Runtime.EmissionBundleReady+=b=>bundle=b;Shoot();
        var cloneTarget=Target(new Vector2(-3,2));Need(bundle.TryReplicate(new Vector2(-3,0),90,.5f,out _),"Reserve full beam bundle clone.");Advance(.02f);
        Need(State.Hits.Exists(x=>x.Target==cloneTarget&&x.OriginKind==CombatEventOrigin.Replica&&Mathf.Approximately(x.Result.ResolvedDamage,5)),"Beam clone uses translated/rotated origin and scaled damage.");
        Need(State.Attacks.Count==1,"Beam replica never repeats accepted action.");

        Setup(IsaacAdvancedKind.Ipecac);victim=Target(new Vector2(.8f,0));Shoot();Advance(.4f);
        Need(observations.Exists(x=>x.Kind==AttackObservationKind.PoisonApplied),"Actual poison exists before pool reinitialization.");
        victim.Initialize(enemyDefinition,run.Player.transform,UnityEngine.Object.FindFirstObjectByType<NavigationService>());
        float hp=victim.CurrentHealth;Advance(3.2f);Near(victim.CurrentHealth,hp,"Poison rejects recycled target version.");
        Debug.Log("[IsaacAdvanced] PASS retained kill authority / fixed expiry / shared budget / replica beam / pooled status.");
    }
    static void KillWithPermit(AttackExecutionPermit permit)
    {
        var target=Target(new Vector2(4,2),1);var recipe=Recipe.Copy();recipe.advancedBody=new AdvancedBodySpec{kind=AttackBranchKind.Electric,noProcs=true};
        Need(permit.TryCreateExternal(recipe,new AttackSnapshot(Vector2.right,1,8,.1f),out var hit),"Reserve inherited external body.");
        hit.Emit(target.transform.position);Need(hit.HitWithDamage(target,1,DamageCriticalPolicy.Never).Killed,"Inherited external body kills actual target.");hit.End(target.transform.position);
    }
    static ItemAcquisition Passive(IsaacPassiveKind kind)
    {
        var grant=New<IsaacPassiveGrantDefinition>();Set(grant,"kind",kind);
        var item=New<ItemDefinition>();Set(item,"id","advanced-passive-"+kind);Set(item,"maximumStacks",1);Set(item,"acquisitionGrants",new ItemAcquisitionGrantDefinition[]{grant});return Acquire(item);
    }
    static void PassiveCombinations()
    {
        foreach(var attack in new[]{IsaacAdvancedKind.Ipecac,IsaacAdvancedKind.DrFetus,IsaacAdvancedKind.EpicFetus})
        foreach(var defense in new[]{"None","Pyromaniac","HostHat","HolyMantle","Wafer","PyroAndHat"})
        {
            Setup(attack,12345,new Rect(-1,-1,2,2));Target(new Vector2(.8f,0));run.Health.Heal(float.MaxValue);Set(run.Health,"immuneUntil",0f);
            if(defense=="PyroAndHat"){Passive(IsaacPassiveKind.HostHat);Passive(IsaacPassiveKind.Pyromaniac);}
            else if(defense!="None")Passive((IsaacPassiveKind)Enum.Parse(typeof(IsaacPassiveKind),defense));
            if(defense=="Pyromaniac"||defense=="PyroAndHat") {run.Health.TakeDamage(new PlayerDamageContext(20));Set(run.Health,"immuneUntil",0f);}
            float hp=run.Health.Current;var results=new List<PlayerDamageResult>();Action<PlayerDamageResult> capture=x=>{if(x.Context.Kind==PlayerDamageKind.ItemSelfDamage)results.Add(x);};run.Health.DamageResolved+=capture;
            Runtime.SetAimPoint((Vector2)run.Player.transform.position+new Vector2(.8f,0));Shoot(1,false);Advance(attack==IsaacAdvancedKind.EpicFetus?1.6f:1.1f);run.Health.DamageResolved-=capture;
            Need(results.Count==1&&results[0].Context.ExplosionId!=null,"One explosion ID / self-damage request "+attack+"+"+defense);
            float expected=defense=="Pyromaniac"||defense=="PyroAndHat"?-6:defense=="None"?(attack==IsaacAdvancedKind.EpicFetus?12:6):defense=="Wafer"?6:0;
            Near(hp-run.Health.Current,expected,"Actual explosion defense result "+attack+"+"+defense);
            Need(Hits(AttackBranchKind.Explosion).Count>0,"Defense preserves outgoing explosion "+attack+"+"+defense);
            if(defense=="Pyromaniac"||defense=="PyroAndHat")
            {
                float converted=run.Health.Current;var request=results[0].Context;
                run.Health.TakeDamage(new PlayerDamageContext(request.Amount,request.Kind,request.Source,request.SourceId,request.Tags,request.ExplosionId));
                Near(run.Health.Current,converted,"Same ExplosionId conversion cannot heal twice.");
            }
        }
        Setup(IsaacAdvancedKind.Technology);run.Health.Heal(float.MaxValue);var passive=run.Player.GetComponent<IsaacPassiveRuntime>();Set(passive,"encounterDamaged",false);
        Passive(IsaacPassiveKind.CrownOfLight);Target(new Vector2(2,0));Shoot();Advance(.02f);
        Near(Hits(AttackBranchKind.Technology)[0].Result.ResolvedDamage,20,"Crown multiplies new beam outgoing snapshot.");Near(State.Emits[0].Attack.ProjectileSpeedMultiplier,.7f,"Crown slows advanced projectile snapshot.");
        Setup(IsaacAdvancedKind.Technology);Shoot();Advance(.1f);float normal=Runtime.Execution.GetBranchSamples()[0].Position.x;
        Setup(IsaacAdvancedKind.Technology);Passive(IsaacPassiveKind.StopWatch);Shoot();Advance(.1f);float slow=Runtime.Execution.GetBranchSamples()[0].Position.x;Near(slow,normal*.8f,"StopWatch changes actual new moving body distance.");
        Setup(IsaacAdvancedKind.Brimstone);Passive(IsaacPassiveKind.GnawedLeaf);Ready();Runtime.PrimaryStarted(Vector2.right);Advance(1.2f);passive.Tick(1.2f);
        Need(combat.IsUserCharging&&!passive.IsStatue,"Leaf does not interrupt actual long user charge.");Runtime.PrimaryReleased(Vector2.right);Advance(.1f);Need(State.Attacks.Count==1,"Long charge releases once with Leaf.");
        passive.Tick(1.01f);Need(passive.IsStatue&&Runtime.ActiveBodyCount==0,"Leaf statue cancels live branches.");
        Setup(IsaacAdvancedKind.DrFetus);var cat=Passive(IsaacPassiveKind.DeadCat);Need(run.Health.Maximum==12,"DeadCat capacity disadvantage retained with bombs.");
        Shoot();Advance(.02f);Set(run.Health,"immuneUntil",0f);run.Health.TakeDamage(new PlayerDamageContext(100));
        Need(run.Health.Current==12&&passive.FindState(cat.SourceId).RemainingLives==8&&Runtime.ActiveBodyCount==0,"DeadCat revival cancels pending advanced explosion.");
        int explosions=observations.FindAll(x=>x.Kind==AttackObservationKind.Explosion).Count;Advance(2);Need(observations.FindAll(x=>x.Kind==AttackObservationKind.Explosion).Count==explosions,"Revival cancellation never detonates pending bomb.");
        Debug.Log("[IsaacAdvanced] PASS eighteen actual explosive/defense pairs and Crown/StopWatch/Leaf/DeadCat combinations.");
    }
}
