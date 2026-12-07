using System;
using System.Collections.Generic;
using UnityEngine;

[DefaultExecutionOrder(200), DisallowMultipleComponent]
public sealed class ExpeditionColony : ExpeditionNestMechanic
{
    [SerializeField] private ExpeditionColonySettings settings;
    private readonly ExpeditionColonyOrgan[] organs = new ExpeditionColonyOrgan[3];
    private readonly List<Collider2D> overlaps = new();
    private readonly HashSet<EnemyActor> eligible = new();
    private readonly Dictionary<EnemyActor, MovementSupport> movement = new();
    private readonly List<EnemyActor> removals = new();
    private SpawnDirector spawner;
    private ContactFilter2D enemies;
    private float healTimer, movementTimer, shotTimer;

    private readonly struct MovementSupport
    {
        internal readonly uint Version;
        internal readonly IDisposable Handle;
        internal MovementSupport(uint version, IDisposable handle) { Version = version; Handle = handle; }
    }

    protected override ExpeditionNestId NestId => ExpeditionNestId.Colony;
    public int HealingPulses { get; private set; }
    public int MovementRecipients => movement.Count;
    public int SupportShots { get; private set; }
    public ExpeditionColonyOrgan GetOrgan(ExpeditionColonyRole role) => (int)role >= 0 && (int)role < organs.Length ? organs[(int)role] : null;

    protected override bool TryBind(out string error)
    {
        error = "Assign colony settings and one saved organ beneath each of the three selected pattern sockets.";
        spawner = FindFirstObjectByType<SpawnDirector>();
        if (settings == null || !settings.IsValid || Sockets == null || spawner == null) return false;
        if (!Run.IsCoreAlive(NestId)) { error = null; return true; }
        var candidates = new[] { Sockets.ColonyHealing, Sockets.ColonyMovement, Sockets.ColonyRanged };
        var selected = new ExpeditionColonyOrgan[candidates.Length];
        for (int i = 0; i < candidates.Length; i++)
        {
            if (candidates[i] == null || !Inside(candidates[i].position) || !Run.Map.IsReachable(candidates[i].position)) return false;
            var saved = candidates[i].GetComponentsInChildren<ExpeditionColonyOrgan>(true);
            if (saved.Length != 1 || !saved[0].CanBind || Array.IndexOf(selected, saved[0]) >= 0) return false;
            selected[i] = saved[0];
        }

        var random = RegionRandom("organs");
        for (int i = 0; i < organs.Length; i++)
        {
            int pick = i + random.NextIndex(selected.Length - i);
            (selected[i], selected[pick]) = (selected[pick], selected[i]);
            organs[i] = selected[i];
            organs[i].Bind(this, (ExpeditionColonyRole)i, settings.organHealth);
        }
        enemies = new ContactFilter2D { useTriggers = true };
        enemies.SetLayerMask(1 << 7);
        healTimer = settings.healSeconds;
        movementTimer = 0;
        shotTimer = settings.shotSeconds;
        HealingPulses = SupportShots = 0;
        error = null;
        return true;
    }

    protected override void Tick(float seconds)
    {
        if (!Run.IsCoreAlive(NestId)) return;
        if ((movementTimer -= seconds) <= 0)
        {
            movementTimer = settings.movementCheckSeconds;
            RefreshMovement();
        }
        if ((healTimer -= seconds) <= 0)
        {
            healTimer = settings.healSeconds;
            HealNearby();
        }
        if ((shotTimer -= seconds) <= 0)
        {
            shotTimer = settings.shotSeconds;
            FireSupport();
        }
    }

    private bool CanSupport(ExpeditionColonyOrgan organ, EnemyActor actor, uint version)
    {
        if (!IsBound || spawner == null || organ == null || !organ.IsLive || actor == null || actor.IsDead || !actor.isActiveAndEnabled ||
            actor.SpawnVersion != version || !spawner.TryGetSpawnNest(actor, version, out var nest) || nest != NestId) return false;
        Vector2 position = actor.transform.position;
        return Inside(position) && (position - (Vector2)organ.transform.position).sqrMagnitude <= settings.supportRadius * settings.supportRadius;
    }

    private void Gather(ExpeditionColonyOrgan organ)
    {
        eligible.Clear();
        overlaps.Clear();
        if (organ == null || !organ.IsLive) return;
        Physics2D.OverlapCircle(organ.transform.position, settings.supportRadius, enemies, overlaps);
        foreach (var collider in overlaps)
        {
            var actor = collider.GetComponentInParent<EnemyActor>();
            if (actor != null && CanSupport(organ, actor, actor.SpawnVersion)) eligible.Add(actor);
        }
    }

    private void RefreshMovement()
    {
        var organ = GetOrgan(ExpeditionColonyRole.Movement);
        Gather(organ);
        removals.Clear();
        foreach (var entry in movement)
            if (!eligible.Contains(entry.Key) || !CanSupport(organ, entry.Key, entry.Value.Version)) removals.Add(entry.Key);
        foreach (var actor in removals)
        {
            movement[actor].Handle.Dispose();
            movement.Remove(actor);
        }
        foreach (var actor in eligible)
        {
            if (movement.ContainsKey(actor)) continue;
            uint version = actor.SpawnVersion;
            var handle = actor.RegisterExpeditionMovement(version, settings.movementMultiplier, () => CanSupport(organ, actor, version));
            if (handle != null) movement.Add(actor, new MovementSupport(version, handle));
        }
    }

    private void HealNearby()
    {
        var organ = GetOrgan(ExpeditionColonyRole.Healing);
        Gather(organ);
        bool healed = false;
        foreach (var actor in eligible)
        {
            uint version = actor.SpawnVersion;
            if (CanSupport(organ, actor, version)) healed |= actor.HealFromExpedition(settings.healAmount, version);
        }
        if (healed) HealingPulses++;
    }

    private void FireSupport()
    {
        var organ = GetOrgan(ExpeditionColonyRole.Ranged);
        if (organ == null || !organ.IsLive || AlphaHostileShots.Instance == null) return;
        Vector2 target = Survival.Player.transform.position;
        Vector2 origin = organ.transform.position;
        Vector2 aim = target - origin;
        if (!Inside(target) || aim.sqrMagnitude < .01f || aim.sqrMagnitude > settings.shotRange * settings.shotRange ||
            Physics2D.Linecast(origin, target, 1 << 8).collider != null) return;
        Gather(organ);
        if (eligible.Count == 0) return;
        var shots = AlphaHostileShots.Instance;
        int before = shots.ActiveCount;
        shots.Fire(origin, aim.normalized, settings.shotSpeed, settings.shotDamage, organ.Actor);
        if (shots.ActiveCount > before) SupportShots++;
    }

    internal void OrganDeactivated(ExpeditionColonyOrgan organ)
    {
        if (GetOrgan(organ.Role) != organ) return;
        if (organ.Role == ExpeditionColonyRole.Movement) ClearMovement();
        if (organ.Role == ExpeditionColonyRole.Ranged) CancelShots(organ);
    }

    private static void CancelShots(ExpeditionColonyOrgan organ)
    {
        var shots = AlphaHostileShots.Instance;
        if (shots == null || organ == null || organ.Actor == null) return;
        int source = organ.Actor.GetInstanceID();
        foreach (var shot in shots.CaptureShots())
            if (shot.Damage.SourceInstanceId == source && shot.Damage.SourceSpawnVersion == organ.Version)
                shots.TryIntercept(shot.ShotId, shot.Generation);
    }

    private void ClearMovement()
    {
        foreach (var entry in movement.Values) entry.Handle.Dispose();
        movement.Clear();
    }

    protected override void CoreBroken()
    {
        ClearMovement();
        CancelShots(GetOrgan(ExpeditionColonyRole.Ranged));
        for (int i = 0; i < organs.Length; i++)
        {
            if (organs[i] != null) organs[i].Detach(this);
            organs[i] = null;
        }
        overlaps.Clear();
        eligible.Clear();
        removals.Clear();
    }

    protected override void Release() => CoreBroken();
}
