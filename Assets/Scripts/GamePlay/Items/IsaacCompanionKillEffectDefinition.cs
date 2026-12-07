using System;
using UnityEngine;

// OnKill extracts immutable values and the common authority immediately. No dispatch-only callback is retained.
[CreateAssetMenu(menuName = "Game/Items/Isaac/Companion Kill Relay")]
public sealed class IsaacCompanionKillEffectDefinition : CombatEffectDefinition
{
    public override CombatEffectRuntime CreateRuntime() => new Relay();
    private sealed class Relay : CombatEffectRuntime
    {
        public override void OnKill(CombatEvent evt)
        {
            if (!evt.Result.Killed || evt.Owner == null) return;
            var authority = evt.RetainAuthority();
            int targetId = ReferenceEquals(evt.Target, null) ? 0 : evt.Target.GetInstanceID();
            evt.Owner.GetComponent<IsaacPassiveRuntime>()?.CompanionKilled(targetId, evt.TargetVersion, evt.Position, authority);
        }
    }
}


