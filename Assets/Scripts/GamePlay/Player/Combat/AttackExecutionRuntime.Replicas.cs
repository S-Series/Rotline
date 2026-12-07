using System;
using System.Collections.Generic;
using UnityEngine;

public sealed partial class AttackExecutionRuntime
{
    internal bool EmitReplicaGroup(AttackExecutionPermit permit,IReadOnlyList<AttackEmissionPacket> packets,
        IReadOnlyList<AttackReplicaRequest> requests,out AttackEmissionResult[] results)
    {
        if(requests==null||requests.Count==0||requests.Count>32)
        {results=Array.Empty<AttackEmissionResult>();return false;}
        var admitted=new int[requests.Count];var reasons=new string[requests.Count];
        var groups=new List<List<AttackEmissionPacket>>();
        var keys=new List<(AttackBranchKind,AttackShapeDefinition,WeaponAttackDefinition)>();
        foreach(var packet in packets)
        {
            var recipe=packet.Recipe;var key=(recipe.advancedBody?.kind??AttackBranchKind.Standard,recipe.shape,packet.MeleeDefinition);
            int index=keys.IndexOf(key);if(index<0){index=keys.Count;keys.Add(key);groups.Add(new List<AttackEmissionPacket>());}groups[index].Add(packet);
        }
        // Visit each body family before returning to another pellet of the same fan.
        for(int wave=0;;wave++)
        {
            bool any=false;
            foreach(var group in groups)
            {
                if(wave>=group.Count)continue;any=true;
                for(int i=0;i<requests.Count;i++)
                {
                    var request=requests[i];
                    EmitPackets(permit,new[]{group[wave]},request.Origin,request.RotationDegrees,request.DamageScale,
                        CombatEventOrigin.Replica,false,out var outcome);
                    admitted[i]+=outcome.Admitted;if(outcome.Reason!=null)reasons[i]=outcome.Reason;
                }
            }
            if(!any)break;
        }
        results=new AttackEmissionResult[requests.Count];bool complete=true;
        for(int i=0;i<results.Length;i++){results[i]=new AttackEmissionResult(packets.Count,admitted[i],reasons[i]);complete&=admitted[i]==packets.Count;}
        return complete;
    }
}
