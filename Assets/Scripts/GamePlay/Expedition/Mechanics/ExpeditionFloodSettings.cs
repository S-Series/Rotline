using UnityEngine;

[CreateAssetMenu(menuName = "Game/Expedition/Flood mechanic")]
public sealed class ExpeditionFloodSettings : ScriptableObject
{
    [SerializeField, Min(.1f)] internal float quietSeconds = 4;
    [SerializeField, Range(0, 10)] internal float initialStaggerSeconds = .8f;
    [SerializeField, Min(.1f)] internal float warningSeconds = 1.2f;
    [SerializeField, Min(.1f)] internal float floodSeconds = 2.5f;
    [SerializeField, Min(.1f)] internal float pulseSeconds = .6f;
    [SerializeField, Min(.1f)] internal float purifiedProtectionSeconds = 6;
    [SerializeField] internal Color warningColor = new(1, .75f, .22f, 1);
    [SerializeField] internal Color floodColor = new(.28f, .75f, 1, 1);
    [SerializeField] internal Color protectedTileColor = new(.45f, 1, .57f, .38f);

    internal bool IsValid => Valid(quietSeconds) && Valid(warningSeconds) && Valid(floodSeconds) && Valid(pulseSeconds) &&
        Valid(purifiedProtectionSeconds) && initialStaggerSeconds >= 0 && initialStaggerSeconds <= 10;

    private static bool Valid(float value) => value >= .1f && value <= 300;
}
