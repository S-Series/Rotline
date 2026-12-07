using UnityEngine;

[CreateAssetMenu(menuName = "Game/Expedition/Maze mechanic")]
public sealed class ExpeditionMazeSettings : ScriptableObject
{
    [SerializeField, Range(1, 12)] internal int maximumStacks = 4;
    [SerializeField, Min(.1f)] internal float secondsPerStack = 2;
    [SerializeField, Min(.1f)] internal float secondsPerDecay = 1.5f;
    [SerializeField, Range(.01f, 1)] internal float incomingDamagePerStack = .2f;

    internal bool IsValid => maximumStacks >= 1 && maximumStacks <= 12 && secondsPerStack >= .1f && secondsPerStack <= 300 &&
        secondsPerDecay >= .1f && secondsPerDecay <= 300 && incomingDamagePerStack >= .01f && incomingDamagePerStack <= 1;
}
