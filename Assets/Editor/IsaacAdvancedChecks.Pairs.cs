using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public static partial class IsaacAdvancedChecks
{
    static readonly List<IsaacAdvancedPairRecord> pairs=new();
    static IEnumerable PairMatrix()
    {
        var kinds=(IsaacAdvancedKind[])Enum.GetValues(typeof(IsaacAdvancedKind));
        for(int a=0;a<kinds.Length;a++)for(int b=a+1;b<kinds.Length;b++)
        {
            string expected=null;
            foreach(bool reverse in new[]{false,true})
            {
                Setup(reverse?kinds[b]:kinds[a]);Acquire(Item(reverse?kinds[a]:kinds[b]));
                var row=PairShot(kinds[a].ToString(),kinds[b].ToString(),reverse,kinds[a],kinds[b]);
                if(expected==null)expected=row.PrimaryDigest;else Need(expected==row.PrimaryDigest,"Both acquisition orders preserve the same primary emission packets "+row.A+"+"+row.B);
                pairs.Add(row);yield return null;
            }
        }
        Debug.Log("[IsaacAdvanced] PASS210 advanced pairs,420 actual attacks in both acquisition orders.");
        foreach(IsaacAdvancedKind advanced in kinds)foreach(IsaacBatch1Kind first in Enum.GetValues(typeof(IsaacBatch1Kind)))
        {
            string expected=null;
            foreach(bool reverse in new[]{false,true})
            {
                if(!reverse){Setup(advanced);Acquire(FirstItem(first));}
                else{Clear();weapon=Weapon();combat.EquipWeapon(weapon);Acquire(FirstItem(first));Acquire(Item(advanced));probe=AddProbe();observations.Clear();}
                var row=PairShot(advanced.ToString(),first.ToString(),reverse,advanced);
                if(expected==null)expected=row.PrimaryDigest;else Need(expected==row.PrimaryDigest,"First10 cross-pair order preserves emission packets "+row.A+"+"+row.B);
                pairs.Add(row);yield return null;
            }
        }
        Setup(IsaacAdvancedKind.Brimstone);foreach(IsaacAdvancedKind kind in kinds)if(kind!=IsaacAdvancedKind.Brimstone)Acquire(Item(kind));
        foreach(IsaacBatch1Kind kind in Enum.GetValues(typeof(IsaacBatch1Kind)))Acquire(FirstItem(kind));
        run.Health.Heal(float.MaxValue);Target(new Vector2(1,0),100000,1);Shoot();Advance(2.1f);
        Need(State.Attacks.Count==1&&State.Hits.Count>0&&Runtime.ActiveBodyCount<=256,"All31 attack items coexist under one action and bounded actual bodies.");
        foreach(var kind in new[]{AttackBranchKind.Brimstone,AttackBranchKind.TechX,AttackBranchKind.Pellet,AttackBranchKind.KnifeThrown,AttackBranchKind.Bomb,AttackBranchKind.Airstrike})
            Need(Emits(kind)>0,"All31 retains primary form "+kind);
        System.IO.File.WriteAllText("Logs/IsaacAdvanced-pairs.json",JsonUtility.ToJson(new IsaacAdvancedPairRecords{Rows=pairs.ToArray()},true));
        Debug.Log("[IsaacAdvanced] PASS210 first10 cross-pairs,420 actual attacks in both orders; all31 simultaneous.");
    }
    static IsaacAdvancedPairRecord PairShot(string a,string b,bool reverse,params IsaacAdvancedKind[] advanced)
    {
        run.Health.Heal(float.MaxValue);Set(run.Health,"immuneUntil",0f);
        Target(new Vector2(.8f,0),100000,.4f);Target(new Vector2(2,0),100000,.4f);Target(new Vector2(3.5f,.5f),100000,.5f);
        Runtime.SetAimPoint((Vector2)run.Player.transform.position+new Vector2(.8f,0));Shoot(1,false);Advance(2.1f);
        Need(State.Attacks.Count==1&&State.Hits.Count>0,"Pair admits one actual damaging action "+a+"+"+b);
        foreach(var kind in advanced)
        {
            var form=Form(kind);if(form.HasValue)Need(Emits(form.Value)>0,"Pair preserves actual primary body "+kind+" with "+a+"+"+b);
        }
        long root=State.Attacks[0].RootAttackId;Need(State.Hits.TrueForAll(x=>x.RootAttackId==root),"Pair shares root across all actual damage "+a+"+"+b);
        Need(Runtime.ActiveBodyCount<=256&&Runtime.Execution.PendingCount+Runtime.PendingWorkCount<=256,"Pair respects bounded work "+a+"+"+b);
        var sums=new SortedDictionary<AttackBranchKind,(int count,float damage)>();
        foreach(var emit in State.Emits)if(emit.OriginKind==CombatEventOrigin.Primary)
        {sums.TryGetValue(emit.BodyKind,out var old);sums[emit.BodyKind]=(old.count+1,old.damage+emit.Attack.Damage);}
        var digest=new List<string>();foreach(var value in sums)digest.Add(value.Key+":"+value.Value.count+":"+value.Value.damage.ToString("F3",System.Globalization.CultureInfo.InvariantCulture));
        return new IsaacAdvancedPairRecord{A=a,B=b,Reverse=reverse,PrimaryDigest=string.Join(";",digest),Emits=State.Emits.Count,Hits=State.Hits.Count,FirstDamage=State.Hits[0].Result.ResolvedDamage,Root=root};
    }
    static AttackBranchKind? Form(IsaacAdvancedKind kind)=>kind switch {
        IsaacAdvancedKind.Brimstone=>AttackBranchKind.Brimstone,IsaacAdvancedKind.TechX=>AttackBranchKind.TechX,
        IsaacAdvancedKind.MomsKnife=>AttackBranchKind.KnifeThrown,IsaacAdvancedKind.Technology=>AttackBranchKind.Technology,
        IsaacAdvancedKind.Technology2=>AttackBranchKind.Technology2,IsaacAdvancedKind.MonstrosLung=>AttackBranchKind.Pellet,
        IsaacAdvancedKind.CSection=>AttackBranchKind.Fetus,IsaacAdvancedKind.Ipecac=>AttackBranchKind.Ipecac,
        IsaacAdvancedKind.Haemolacria=>AttackBranchKind.Haemolacria,IsaacAdvancedKind.DrFetus=>AttackBranchKind.Bomb,
        IsaacAdvancedKind.EpicFetus=>AttackBranchKind.Airstrike,_=>null};
    static ItemDefinition FirstItem(IsaacBatch1Kind kind)
    {
        var mod=New<IsaacItemAttackModifier>();Set(mod,"id","isaac-contribution-"+kind);Set(mod,"kind",kind);
        Set(mod,"waveShape",Asset<ProjectileShapeDefinition>("Assets/IsaacBatch1Candidates/WaveShape.asset"));Set(mod,"scytheShape",Asset<ScytheShapeDefinition>("Assets/IsaacBatch1Candidates/ScytheShape.asset"));
        Set(mod,"linearTrajectory",Asset<LinearTrajectoryDefinition>("Assets/IsaacBatch1Candidates/Linear.asset"));Set(mod,"homingTrajectory",Asset<HomingTrajectoryDefinition>("Assets/IsaacBatch1Candidates/Homing.asset"));Set(mod,"wavePrefab",Asset<GameObject>("Assets/IsaacBatch1Candidates/Wave.prefab"));
        var item=New<ItemDefinition>();Set(item,"id","isaac-first-"+kind);Set(item,"maximumStacks",1);Set(item,"attackModifiers",new AttackRecipeModifier[]{mod});return item;
    }
}
[Serializable]public sealed class IsaacAdvancedPairRecords{public IsaacAdvancedPairRecord[] Rows;}
[Serializable]public sealed class IsaacAdvancedPairRecord{public string A,B,PrimaryDigest;public bool Reverse;public int Emits,Hits;public float FirstDamage;public long Root;}
