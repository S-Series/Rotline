using UnityEngine;

// What the ground does to the player in the corruption expedition:
// corruption fills a gauge that turns dangerous at the threshold, purified land strengthens.
// Replaces AlphaCorruptionHazard in scenes that use it.
[RequireComponent(typeof(PlayerCharacter), typeof(PlayerHealth))]
public sealed class PlayerCorruptionStatus : MonoBehaviour
{
    [SerializeField] private CorruptionField field;
    [SerializeField] private SurvivalRunController run;
    [Header("Corruption gauge")]
    [SerializeField, Min(1)] private float maximum = 150f;
    [SerializeField, Min(1)] private float threshold = 100f; // also the displayed maximum
    [SerializeField, Min(0)] private float changePerTick = 2f;
    [SerializeField, Min(0.02f)] private float tickSeconds = 0.2f;
    [SerializeField, Min(0)] private float decayDelay = 1f;
    [SerializeField, Range(0, 100)] private float slowPercent = 25f;
    [Header("At or above the threshold")]
    [SerializeField, Range(0, 100)] private float heavySlowPercent = 50f;
    [SerializeField, Range(0, 1)] private float healingMultiplier = 0.5f;
    [SerializeField] private bool blockLifeSteal = true;
    [SerializeField, Min(0.1f)] private float drainSeconds = 2f;
    [SerializeField, Range(0, 100)] private float drainMaxHealthPercent = 1f;
    [SerializeField, Min(0)] private float drainFloor = 1f;
    [Header("Purified land")]
    [SerializeField, Min(0)] private float purifiedAttackPercent = 15f;
    [SerializeField, Min(0)] private float purifiedMovePercent = 10f;
    [SerializeField, Min(0)] private float purifiedLingerSeconds = 1f;

    private PlayerCharacter player;
    private PlayerHealth health;
    private int slowHandle = -1, attackHandle = -1, moveHandle = -1;
    private float appliedSlow, tick, clean, drain, purifiedLeft;
    private bool wasHeavy;

    public float Corruption { get; private set; }
    public float Threshold => threshold;
    public float DisplayRatio => Mathf.Clamp01(Corruption / threshold);
    public bool Overloaded => Corruption >= threshold;
    public bool OnCorruption { get; private set; }
    public bool PurifiedBuffActive => attackHandle >= 0 || moveHandle >= 0;

    private void Awake() { player = GetComponent<PlayerCharacter>(); health = GetComponent<PlayerHealth>(); }

    private void Update()
    {
        if (field == null || (run != null && !run.IsRunning)) return;
        Advance(Time.deltaTime);
    }

    // Separate from Update so checks can step it.
    public void Advance(float deltaTime)
    {
        if (deltaTime <= 0 || field == null || health.IsDead) return;
        OnCorruption = field.IsCorrupted(transform.position);
        clean = OnCorruption ? 0 : clean + deltaTime;
        tick += deltaTime;
        while (tick >= tickSeconds)
        {
            tick -= tickSeconds;
            if (OnCorruption) Corruption = Mathf.Min(maximum, Corruption + changePerTick);
            else if (clean >= decayDelay) Corruption = Mathf.Max(0, Corruption - changePerTick);
        }

        bool heavy = Overloaded;
        float resistance = player.AbilityRuntime is BerserkAbilityRuntime berserk ? berserk.ActiveSlowResistanceBonus : 0f;
        float slow = heavy ? heavySlowPercent : OnCorruption ? slowPercent : 0f;
        SetSlow(-slow * (1f - Mathf.Clamp01(resistance)));
        health.HealingMultiplier = heavy ? healingMultiplier : 1f;
        health.LifeStealBlocked = heavy && blockLifeSteal;
        // The drain clock starts on the frame after the threshold is crossed.
        drain = heavy && wasHeavy ? drain + deltaTime : 0;
        wasHeavy = heavy;
        while (heavy && drain >= drainSeconds)
        {
            drain -= drainSeconds;
            health.Drain(health.Maximum * drainMaxHealthPercent * .01f, drainFloor);
        }

        purifiedLeft = field.IsPurified(transform.position) ? purifiedLingerSeconds + deltaTime : purifiedLeft;
        purifiedLeft -= deltaTime;
        SetPurified(purifiedLeft > 0);
    }

    private void SetSlow(float slow)
    {
        if (Mathf.Approximately(slow, appliedSlow)) return;
        if (slowHandle >= 0) player.Stats.RemoveModifier(StatKey.MoveSpeed, slowHandle);
        slowHandle = -1; appliedSlow = slow;
        if (slow != 0f) slowHandle = player.Stats.AddModifier(StatKey.MoveSpeed, ModifierType.FinalPercent, slow);
    }

    private void SetPurified(bool active)
    {
        if (active == PurifiedBuffActive) return;
        if (active)
        {
            if (purifiedAttackPercent > 0) attackHandle = player.Stats.AddModifier(StatKey.AttackPower, ModifierType.FinalPercent, purifiedAttackPercent);
            if (purifiedMovePercent > 0) moveHandle = player.Stats.AddModifier(StatKey.MoveSpeed, ModifierType.FinalPercent, purifiedMovePercent);
            return;
        }
        if (attackHandle >= 0) player.Stats.RemoveModifier(StatKey.AttackPower, attackHandle);
        if (moveHandle >= 0) player.Stats.RemoveModifier(StatKey.MoveSpeed, moveHandle);
        attackHandle = moveHandle = -1;
    }

    private void OnDisable()
    {
        if (player == null || player.Stats == null) return;
        SetSlow(0); SetPurified(false);
        health.HealingMultiplier = 1f; health.LifeStealBlocked = false;
    }
}
