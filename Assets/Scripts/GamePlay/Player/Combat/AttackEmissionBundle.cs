using System;
using System.Collections.Generic;
using UnityEngine;

public enum CombatEventOrigin { Primary, Replica, Proc, Status }
public enum AttackBundlePhase { Automatic, Held, Release, Secondary }
public readonly struct AttackReplicaRequest
{
    public readonly Vector2 Origin;
    public readonly float RotationDegrees,DamageScale;
    public AttackReplicaRequest(Vector2 origin,float rotationDegrees,float damageScale)
    {Origin=origin;RotationDegrees=rotationDegrees;DamageScale=damageScale;}
}
public readonly struct AttackEmissionResult
{
    public readonly int Requested,Admitted;
    public int Suppressed=>Requested-Admitted;
    public readonly string Reason;
    public AttackEmissionResult(int requested,int admitted,string reason=null){Requested=requested;Admitted=admitted;Reason=reason;}
}
public sealed class AttackEmissionPacket
{
    private readonly AttackRecipe recipe;
    public AttackRecipe Recipe=>recipe.Copy();
    public readonly AttackSnapshot Shot;
    public readonly Vector2 LocalOrigin;
    public readonly float Delay;
    public readonly WeaponAttackDefinition MeleeDefinition;
    public AttackEmissionPacket(AttackRecipe recipe,AttackSnapshot shot,Vector2 localOrigin=default,float delay=0,
        WeaponAttackDefinition meleeDefinition=null)
    {this.recipe=recipe.Copy();this.recipe.projectileCount=1;this.recipe.bodyLayers.Clear();Shot=shot;LocalOrigin=localOrigin;Delay=delay;MeleeDefinition=meleeDefinition;}
}
public sealed class AttackEmissionBundle
{
    private readonly AttackExecutionPermit permit;
    private readonly AttackEmissionPacket[] packets;
    public long RootAttackId=>permit.RootAttackId;
    public AttackExecutionPermit Authority=>permit;
    public int PacketCount=>packets.Length;
    public IReadOnlyList<AttackEmissionPacket> Packets=>Array.AsReadOnly(packets);
    public readonly AttackBundlePhase Phase;
    public readonly Vector2 Origin;
    public readonly AttackSnapshot PrimaryShot;
    internal AttackEmissionBundle(AttackExecutionPermit permit,IReadOnlyList<AttackEmissionPacket> packets,
        Vector2 origin,AttackSnapshot shot,AttackBundlePhase phase)
    {this.permit=permit;this.packets=new AttackEmissionPacket[packets.Count];for(int i=0;i<packets.Count;i++)this.packets[i]=packets[i];Origin=origin;PrimaryShot=shot;Phase=phase;}
    public bool TryReplicate(Vector2 newOrigin,float rotationDegrees,float damageScale,out AttackEmissionResult result)=>
        permit.Execution.EmitPackets(permit,packets,newOrigin,rotationDegrees,damageScale,CombatEventOrigin.Replica,false,out result);
    // Submit all familiar contributions together. Round-robin admission prevents first-listener starvation.
    public bool TryReplicateGroup(IReadOnlyList<AttackReplicaRequest> requests,out AttackEmissionResult[] results)=>
        permit.Execution.EmitReplicaGroup(permit,packets,requests,out results);
}
public sealed class AttackExecutionPermit
{
    internal readonly AttackExecutionRuntime Execution;
    internal readonly AttackExecutionRuntime.AttackContext Context;
    internal readonly int Generation;
    internal readonly double Expires;
    public bool IsAlive=>Execution.PermitAlive(this);
    public long RootAttackId=>Execution.RootId(Context);
    public int ChainDepth=>Context.Depth;
    public double ExpiresAt=>Expires;
    public int RemainingChildBudget=>Execution.RemainingChildBudget(this);
    internal AttackExecutionPermit(AttackExecutionRuntime execution,AttackExecutionRuntime.AttackContext context,int generation,double expires)
    {Execution=execution;Context=context;Generation=generation;Expires=expires;}
    public bool TrySchedule(float delay,Action<AttackExecutionPermit> work,out AttackEmissionResult result)=>
        Execution.ScheduleWork(this,delay,work,out result);
    public bool TryCreateExternal(AttackRecipe bodyRecipe,AttackSnapshot shot,out AttackExecutionRuntime.ExternalAttack handle)=>
        Execution.ReserveExternal(this,bodyRecipe,shot,CombatEventOrigin.Proc,false,out handle);
}

