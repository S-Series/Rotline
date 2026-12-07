using UnityEngine;

[CreateAssetMenu(menuName = "Game/Expedition/Colony mechanic")]
public sealed class ExpeditionColonySettings : ScriptableObject
{
    [SerializeField, Min(1)] internal float organHealth = 32;
    [SerializeField, Min(.5f)] internal float supportRadius = 5;
    [SerializeField, Min(.05f)] internal float movementCheckSeconds = .2f;
    [SerializeField, Range(1, 3)] internal float movementMultiplier = 1.35f;
    [SerializeField, Min(.1f)] internal float healSeconds = 2;
    [SerializeField, Min(.1f)] internal float healAmount = 4;
    [SerializeField, Min(.1f)] internal float shotSeconds = 2.2f;
    [SerializeField, Min(1)] internal float shotRange = 8;
    [SerializeField, Min(1)] internal float shotSpeed = 6;
    [SerializeField, Min(.1f)] internal float shotDamage = 5;

    internal bool IsValid => Positive(organHealth) && Positive(supportRadius) && Positive(movementCheckSeconds) &&
        movementMultiplier >= 1 && movementMultiplier <= 3 && Positive(healSeconds) && Positive(healAmount) &&
        Positive(shotSeconds) && Positive(shotRange) && Positive(shotSpeed) && Positive(shotDamage);

    private static bool Positive(float value) => value >= .05f && value <= 1000;
}
