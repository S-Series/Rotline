using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

public static partial class IsaacAdvancedChecks
{
    static IEnumerator BoundaryCases(){BoundaryChecks();yield return null;}
    static void BoundaryChecks()
    {
        var checks=new List<bool>();Setup(IsaacAdvancedKind.Technology);var target=Target(new Vector2(4,2));var recipe=Recipe.Copy();
        using(var effectsA=new CombatEffectStateStore())using(var effectsB=new CombatEffectStateStore())
        using(var a=new AttackExecutionRuntime(run.Player.transform,1<<7,effectsA))using(var b=new AttackExecutionRuntime(run.Player.transform,1<<7,effectsB))
        {
            var shot=new AttackSnapshot(Vector2.right,10,8,.1f);var context=a.CreateAttack(recipe,shot);var original=a.RetainPermit(context);a.Tick(12.1f);
            var imported=b.RetainPermit(context);float hp=target.CurrentHealth;bool reserved=imported!=null&&imported.TryCreateExternal(recipe,shot,out var ignored);
            if(imported!=null&&imported.TryCreateExternal(recipe,shot,out var hit)){hit.HitWithDamage(target,10,DamageCriticalPolicy.Never);hit.End(target.transform.position);}
            a.Cancel();bool acceptedAfterCancel=b.RetainPermit(context)!=null;
            Debug.Log("[IsaacAdvancedBoundary] Foreign expired/cancelled root: imported="+(imported!=null)+" reserved="+reserved+" damage="+(hp-target.CurrentHealth)+" afterCancel="+acceptedAfterCancel);
            checks.Add(!original.IsAlive&&imported==null&&!reserved&&target.CurrentHealth==hp&&!acceptedAfterCancel);
        }
        Setup(IsaacAdvancedKind.Brimstone);foreach(IsaacAdvancedKind kind in Enum.GetValues(typeof(IsaacAdvancedKind)))if(kind!=IsaacAdvancedKind.Brimstone)Acquire(Item(kind));
        foreach(IsaacBatch1Kind kind in Enum.GetValues(typeof(IsaacBatch1Kind)))
            Acquire((ItemDefinition)typeof(IsaacBatch1Checks).GetMethod("Item",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{kind}));
        run.Health.Heal(float.MaxValue);Target(new Vector2(8,0));AttackEmissionBundle bundle=null;Runtime.EmissionBundleReady+=x=>bundle=x;Shoot();
        var results=new AttackEmissionResult[3];var group=typeof(AttackEmissionBundle).GetMethod("TryReplicateGroup");
        if(group==null)
        {bundle.TryReplicate(run.Player.transform.position,0,.75f,out results[0]);bundle.TryReplicate(run.Player.transform.position,0,.375f,out results[1]);bundle.TryReplicate(run.Player.transform.position,0,.375f,out results[2]);}
        else
        {
            var requestType=group.GetParameters()[0].ParameterType.GetGenericArguments()[0];var requests=Array.CreateInstance(requestType,3);
            for(int i=0;i<3;i++)requests.SetValue(Activator.CreateInstance(requestType,new object[]{(Vector2)run.Player.transform.position,0f,i==0?.75f:.375f}),i);
            var args=new object[]{requests,null};group.Invoke(bundle,args);results=(AttackEmissionResult[])args[1];
        }
        Advance(1.7f);int bombs=State.Emits.FindAll(x=>x.OriginKind==CombatEventOrigin.Primary&&x.BodyKind==AttackBranchKind.Bomb).Count;
        int explosions=observations.FindAll(x=>x.Kind==AttackObservationKind.Explosion&&x.BodyKind==AttackBranchKind.Bomb).Count;
        Debug.Log("[IsaacAdvancedBoundary]121packet fixture: actualPackets="+bundle.PacketCount+" copies="+results[0].Admitted+"/"+results[1].Admitted+"/"+results[2].Admitted+" primaryBombs="+bombs+" bombExplosions="+explosions+" explosionHits="+Hits(AttackBranchKind.Explosion).Count+" active="+Runtime.ActiveBodyCount+" suppressed="+Runtime.Execution.SuppressedBodyCount);
        checks.Add(results[0].Admitted>0&&results[1].Admitted>0&&results[2].Admitted>0&&Mathf.Abs(results[0].Admitted-results[2].Admitted)<=1&&bombs>0&&explosions>=bombs&&Hits(AttackBranchKind.Explosion).Count>0&&Runtime.ActiveBodyCount<=256&&results[2].Suppressed>0&&results[2].Reason!=null);
        Setup(IsaacAdvancedKind.Parasite);Target(new Vector2(7.2f,0));Shoot();Advance(1.45f);
        var parent=State.Hits.Find(x=>x.ChainDepth==0);var children=State.Emits.FindAll(x=>x.ChainDepth==1);
        float expectedRange=Mathf.Max(0,parent.Attack.Range-parent.BodySample.TravelDistance)*.5f;
        float expectedLife=Mathf.Max(0,Recipe.lifetime-parent.BodySample.Age)*.5f;
        Debug.Log("[IsaacAdvancedBoundary] Parasite: travel="+parent.BodySample.TravelDistance+" expectedRange="+expectedRange+" actualRange="+(children.Count>0?children[0].Attack.Range:-1)+" expectedLife="+expectedLife+" actualLife="+(children.Count>0?children[0].Attack.Duration:-1));
        checks.Add(children.Count>=2&&Mathf.Abs(children[0].Attack.Range-expectedRange)<.01&&Mathf.Abs(children[0].Attack.Duration-expectedLife)<.01);
        Need(checks.TrueForAll(x=>x),"Independent boundary reproductions must all pass: "+string.Join(",",checks));
        Debug.Log("[IsaacAdvancedBoundary] PASS all3 independent counterexamples repaired.");
    }
}
