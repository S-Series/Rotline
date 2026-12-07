using System;
using UnityEngine;

[DefaultExecutionOrder(200), DisallowMultipleComponent]
public sealed class ExpeditionMaze : ExpeditionNestMechanic
{
    [SerializeField] private ExpeditionMazeSettings settings;
    private IDisposable incomingDamage;
    private float progress;
    private bool accumulating;
    protected override ExpeditionNestId NestId => ExpeditionNestId.Maze;
    public int Stacks { get; private set; }
    public int MaximumStacks => settings != null ? settings.maximumStacks : 0;
    public float IncomingDamageMultiplier => Stacks == 0 || settings == null ? 1 : 1 + Stacks * settings.incomingDamagePerStack;
    public bool IsAccumulating => accumulating && ActivePlay;

    protected override bool TryBind(out string error)
    {
        error = "Assign valid maze tuning and the run's initialized PlayerHealth.";
        if (settings == null || !settings.IsValid || Survival.Health == null) return false;
        // Amplify after baseline reduction but before caps such as Wafer.
        incomingDamage = Survival.Health.RegisterDefense("expedition:maze", PlayerDefenseStage.DamageLimit, Amplify, -100);
        error = null;
        return true;
    }

    private PlayerDefenseDecision Amplify(PlayerDamageAttempt attempt)
    {
        if (!ActivePlay || Stacks == 0) return PlayerDefenseDecision.Allow(attempt.Damage);
        double scaled = (double)attempt.Damage * IncomingDamageMultiplier;
        return PlayerDefenseDecision.Allow((float)Math.Min(float.MaxValue, scaled));
    }

    protected override void Tick(float seconds)
    {
        bool within = Run.IsCoreAlive(NestId) && Inside(Survival.Player.transform.position);
        if (within != accumulating)
        {
            accumulating = within;
            progress = 0;
        }
        int available = within ? MaximumStacks - Stacks : Stacks;
        if (available == 0) { progress = 0; return; }

        float interval = within ? settings.secondsPerStack : settings.secondsPerDecay;
        progress = Mathf.Min(interval * available, progress + seconds);
        int count = Mathf.Min(available, Mathf.FloorToInt(progress / interval));
        progress -= count * interval;
        Stacks += within ? count : -count;
    }

    protected override void CoreBroken() { accumulating = false; progress = 0; }

    protected override void Release()
    {
        incomingDamage?.Dispose();
        incomingDamage = null;
        Stacks = 0;
        CoreBroken();
    }
}
