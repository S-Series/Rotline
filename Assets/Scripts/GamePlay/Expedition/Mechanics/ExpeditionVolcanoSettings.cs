using UnityEngine;

[CreateAssetMenu(menuName = "Game/Expedition/Volcano mechanic")]
public sealed class ExpeditionVolcanoSettings : ScriptableObject
{
    [SerializeField, Min(.1f)] internal float quietSeconds = 3;
    [SerializeField, Min(.1f)] internal float warningSeconds = 1.2f;
    [SerializeField, Min(.05f)] internal float fallingSeconds = .35f;
    [SerializeField, Min(.05f)] internal float impactSeconds = .25f;
    [SerializeField, Range(.5f, 3)] internal float radius = 1.35f;
    [SerializeField, Min(.5f)] internal float fallingHeight = 3.5f;
    [SerializeField, Min(.1f)] internal float damage = 8;
    [SerializeField, Min(0)] internal float entranceClearance = 1.1f;
    [SerializeField, Range(.2f, 3)] internal float intermediateQuietMultiplier = 1.2f;
    [SerializeField, Range(.2f, 3)] internal float coreQuietMultiplier = .55f;

    internal bool IsValid => InRange(quietSeconds, .1f, 300) && InRange(warningSeconds, .1f, 30) &&
        InRange(fallingSeconds, .05f, 30) && InRange(impactSeconds, .05f, 30) && InRange(radius, .5f, 3) &&
        InRange(fallingHeight, .5f, 20) && InRange(damage, .1f, 1000) && InRange(entranceClearance, 0, 20);

    internal bool HasValidRoomIntervals => InRange(intermediateQuietMultiplier, .2f, 3) &&
        InRange(coreQuietMultiplier, .2f, 3) && coreQuietMultiplier < intermediateQuietMultiplier;

    private static bool InRange(float value, float min, float max) => value >= min && value <= max;
}
