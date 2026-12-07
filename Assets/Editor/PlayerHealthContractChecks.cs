using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// In-memory hooks only: no item effects/assets or saved scene changes.
[InitializeOnLoad]
public static class PlayerHealthContractChecks
{
    private const string Key = "Rotline.PlayerHealthContractChecks";
    private static int phase, checks;
    private static double next;
    private static bool errors;
    private static PlayerHealth health;
    private static PlayerStats stats;
    private static SurvivalRunController run;
    private static readonly List<IDisposable> handles = new();
    static PlayerHealthContractChecks()
    {
        if (!SessionState.GetBool(Key, false)) return;
        BatchCheckGuard.RestoreProfile(); next = EditorApplication.timeSinceStartup + 3;
        Application.logMessageReceived += OnLog; EditorApplication.update += Tick;
    }
    public static void RunBatch() => BatchCheckGuard.Run(Key, 65, () =>
    { BatchCheckGuard.Gameplay(); BatchCheckGuard.Menu(); EditorApplication.isPlaying = true; });
    private static void OnLog(string message, string trace, LogType type)
    { if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) errors = true; }
    private static void Tick()
    {
        if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup < next) return;
        try
        {
            if (phase++ == 0)
            { AlphaSession.Begin(0, false, 1028); SceneManager.LoadScene("Gameplay"); next = EditorApplication.timeSinceStartup + 2; return; }
            run = Object.FindFirstObjectByType<SurvivalRunController>(); health = run.Health; stats = run.Player.Stats;
            Need(run.IsRunning && health.Current > 0, "Real run must initialize.");
            var spawner = Object.FindFirstObjectByType<SpawnDirector>(); spawner.SuspendSpawning = true; spawner.ClearEnemies();
            run.Player.GetComponent<PlayerCombatController>().enabled = false;
            run.Player.GetComponent<AlphaCorruptionHazard>().enabled = false;
            AlphaHostileShots.Instance.Clear(); ResetImmunity();
            Compatibility(); DefenseOrdering(); OwnershipAndReentry(); MaximumChanges(); DamageRevivalMaximum(); ContextIdentity(spawner); RevivalAndSettlement();
            Need(!errors, "Health checks retain the runtime error guard.");
            Debug.Log($"[PlayerHealthContractChecks] {checks} assertions passed: legacy damage, event isolation, ordered defenses, exact disposal, fault/reentry, source generations, revival and single settlement.");
            Exit(0);
        }
        catch (Exception exception) { Debug.LogException(exception); Exit(1); }
    }
    private static void Compatibility()
    {
        int changes = 0, damaged = 0, resolved = 0;
        var kinds = new List<PlayerHealthChangeKind>();
        Action changed = () => changes++;
        Action<PlayerDamageResult> hit = r => damaged++;
        Action<PlayerDamageResult> result = r => resolved++;
        Action<PlayerHealthChange> value = c => kinds.Add(c.Kind);
        health.Changed += changed; health.Damaged += hit; health.DamageResolved += result; health.HealthChanged += value;
        float before = health.Current;
        Need(!health.TakeDamage(float.NaN) && !health.TakeDamage(0) && !health.TakeDamage(-1), "Invalid legacy requests reject.");
        Need(health.TakeDamage(2) && health.Current == before - 2, "Float API preserves exact normal loss.");
        Need(!health.TakeDamage(2) && changes == 1 && damaged == 1 && resolved == 1, "Legacy iframe rejects without notifications.");
        health.Heal(1);
        int maximum = stats.AddModifier(StatKey.MaxHealth, ModifierType.BaseFlat, 10);
        Need(changes == 3 && damaged == 1 && resolved == 1 && kinds.SequenceEqual(new[] {
            PlayerHealthChangeKind.Damage, PlayerHealthChangeKind.Healing, PlayerHealthChangeKind.MaximumHealth }), "HP/max/heal are distinct from actual damage.");
        stats.RemoveModifier(StatKey.MaxHealth, maximum);
        health.Heal(float.MaxValue); ResetImmunity();
        Time.timeScale = 0;
        Need(health.TakeDamage(new PlayerDamageContext(2)).Status == PlayerDamageStatus.Paused, "Pause rejects before defenses."); Time.timeScale = 1;
        health.GrantInvulnerability(10);
        Need(health.TakeDamage(new PlayerDamageContext(2)).Status == PlayerDamageStatus.Invulnerable, "Granted immunity remains intact."); ResetImmunity();
        var request = new PlayerDamageContext(2);
        Need(health.TakeDamage(request).Status == PlayerDamageStatus.Applied, "Typed request applies."); ResetImmunity();
        Need(health.TakeDamage(request).Status == PlayerDamageStatus.Duplicate, "Same request cannot apply twice after iframe reset.");
        Need(damaged == 2 && resolved == 2, "Guard rejects never count as actual hits or resolutions.");
        health.Changed -= changed; health.Damaged -= hit; health.DamageResolved -= result; health.HealthChanged -= value;
        health.Heal(float.MaxValue); ResetImmunity();
    }
    private static IDisposable Defense(string id, PlayerDefenseStage stage, Func<PlayerDamageAttempt, PlayerDefenseDecision> callback, int priority = 0)
    { var handle = health.RegisterDefense(id, stage, callback, priority); handles.Add(handle); return handle; }
    private static void DefenseOrdering()
    {
        var order = new List<string>();
        int reduction = stats.AddModifier(StatKey.DamageReduction, ModifierType.BaseFlat, .5f);
        Defense("cap", PlayerDefenseStage.DamageLimit, a => { order.Add("cap"); Need(a.Damage == 10, "Cap runs after baseline reduction."); return PlayerDefenseDecision.Allow(3); });
        Defense("first", PlayerDefenseStage.FirstHitBlock, a => { order.Add("first"); Need(a.Damage == 3, "First-hit defense sees final capped positive damage."); return PlayerDefenseDecision.Allow(a.Damage); });
        Defense("chance-2", PlayerDefenseStage.ChanceBlock, a => { order.Add("chance-2"); return PlayerDefenseDecision.Allow(a.Damage); }, 2);
        Defense("chance-1a", PlayerDefenseStage.ChanceBlock, a => { order.Add("chance-1a"); return PlayerDefenseDecision.Allow(a.Damage); }, 1);
        Defense("chance-1b", PlayerDefenseStage.ChanceBlock, a => { order.Add("chance-1b"); return PlayerDefenseDecision.Allow(a.Damage); }, 1);
        Defense("immune", PlayerDefenseStage.ImmunityOrConversion, a => { order.Add("immune"); return PlayerDefenseDecision.Allow(a.Damage); });
        var result = health.TakeDamage(new PlayerDamageContext(20));
        Need(result.Damage == 3 && order.SequenceEqual(new[] { "immune", "chance-1a", "chance-1b", "chance-2", "cap", "first" }), "Stage, priority and tie order are deterministic.");
        Clear(); stats.RemoveModifier(StatKey.DamageReduction, reduction); ResetImmunity();
        float before = health.Current; int hpEvents = 0, actual = 0, later = 0;
        Action hp = () => hpEvents++; Action<PlayerDamageResult> hit = _ => actual++;
        health.Changed += hp; health.Damaged += hit;
        Defense("conversion", PlayerDefenseStage.ImmunityOrConversion, a => PlayerDefenseDecision.Block());
        Defense("later", PlayerDefenseStage.FirstHitBlock, a => { later++; return PlayerDefenseDecision.Block(); });
        var block = health.TakeDamage(new PlayerDamageContext(100, PlayerDamageKind.ItemSelfDamage, sourceId: "acquisition", tags: PlayerDamageTags.Explosion, explosionId: "blast-1"));
        Need(block.Status == PlayerDamageStatus.Blocked && block.DefenseSourceId == "conversion" && block.Damage == 0 && health.Current == before && hpEvents == 0 && actual == 0 && later == 0,
            "Block preserves HP, stops later consumers and emits no actual-hit event.");
        health.Changed -= hp; health.Damaged -= hit;
        Clear(); health.Heal(float.MaxValue); ResetImmunity();
        int calls = 0;
        Defense("guard", PlayerDefenseStage.ChanceBlock, a => { calls++; return PlayerDefenseDecision.Block(4); });
        Need(health.TakeDamage(new PlayerDamageContext(2)).Status == PlayerDamageStatus.Blocked, "Block may explicitly grant immunity.");
        Need(health.TakeDamage(new PlayerDamageContext(2)).Status == PlayerDamageStatus.Invulnerable && calls == 1, "Iframes never consume another defense.");
        Clear(); ResetImmunity();
        int firstHits = 0;
        reduction = stats.AddModifier(StatKey.DamageReduction, ModifierType.BaseFlat, 1);
        Defense("unused-first", PlayerDefenseStage.FirstHitBlock, a => { firstHits++; return PlayerDefenseDecision.Block(); });
        Need(health.TakeDamage(new PlayerDamageContext(10)).Status == PlayerDamageStatus.Mitigated && firstHits == 0,
            "Full baseline reduction must not consume first-hit protection.");
        stats.RemoveModifier(StatKey.DamageReduction, reduction); Clear();
        Defense("zero-cap", PlayerDefenseStage.DamageLimit, a => PlayerDefenseDecision.Allow(0));
        Defense("unused-first", PlayerDefenseStage.FirstHitBlock, a => { firstHits++; return PlayerDefenseDecision.Block(); });
        Need(health.TakeDamage(new PlayerDamageContext(10)).Status == PlayerDamageStatus.Mitigated && firstHits == 0,
            "Zero final capped damage must not consume first-hit protection."); Clear();
        float protection = 4; int hits = 0, hpChanged = 0;
        Action<PlayerDamageResult> onHit = r => hits++;
        Action onHp = () => hpChanged++;
        health.Damaged += onHit; health.Changed += onHp;
        Defense("protection", PlayerDefenseStage.ProtectionHealth, a => {
            float absorbed = Mathf.Min(protection, a.Damage); protection -= absorbed;
            return PlayerDefenseDecision.Absorb(a.Damage - absorbed, absorbed);
        });
        var split = health.TakeDamage(new PlayerDamageContext(6));
        Need(split.Status == PlayerDamageStatus.Applied && split.AbsorbedDamage == 4 && split.HealthDamage == 2 && split.Damage == 6 && hits == 1 && hpChanged == 1,
            "Protection and ordinary HP split into one Applied result and one actual-damage event.");
        ResetImmunity(); protection = 4;
        var shielded = health.TakeDamage(new PlayerDamageContext(2));
        Need(shielded.Status == PlayerDamageStatus.Applied && shielded.AbsorbedDamage == 2 && shielded.HealthDamage == 0 && hits == 2 && hpChanged == 1,
            "Protection-only damage counts once without a false ordinary HP change.");
        health.Damaged -= onHit; health.Changed -= onHp; Clear(); health.Heal(float.MaxValue); ResetImmunity();
    }
    private static void OwnershipAndReentry()
    {
        int a = 0, b = 0;
        var first = Defense("same", PlayerDefenseStage.FirstHitBlock, x => { a++; return PlayerDefenseDecision.Allow(x.Damage); });
        Defense("same", PlayerDefenseStage.FirstHitBlock, x => { b++; return PlayerDefenseDecision.Block(); });
        first.Dispose(); first.Dispose();
        health.TakeDamage(new PlayerDamageContext(1));
        Need(a == 0 && b == 1, "Idempotent disposal removes only its exact handle, even with equal SourceIds."); Clear();
        IDisposable removed = null, self = null; int skipped = 0, added = 0;
        self = Defense("mutator", PlayerDefenseStage.ImmunityOrConversion, x => {
            self.Dispose(); removed.Dispose();
            Defense("new", PlayerDefenseStage.ChanceBlock, y => { added++; return PlayerDefenseDecision.Block(); });
            return PlayerDefenseDecision.Block();
        });
        removed = Defense("removed", PlayerDefenseStage.ChanceBlock, x => { skipped++; return PlayerDefenseDecision.Block(); });
        Need(health.TakeDamage(new PlayerDamageContext(1)).DefenseSourceId == "mutator", "Self-disposal does not discard its returned decision.");
        Need(added == 0 && skipped == 0, "New hooks do not enter current snapshot.");
        Need(health.TakeDamage(new PlayerDamageContext(1)).DefenseSourceId == "new" && added == 1 && skipped == 0, "Removed hook stays absent on following hits."); Clear();
        int removeLater = 0;
        Defense("remove-later", PlayerDefenseStage.ImmunityOrConversion, x => { removed.Dispose(); return PlayerDefenseDecision.Allow(x.Damage); });
        removed = Defense("gone", PlayerDefenseStage.ChanceBlock, x => { removeLater++; return PlayerDefenseDecision.Block(); });
        health.TakeDamage(new PlayerDamageContext(1));
        Need(removeLater == 0, "Removal of a later snapshotted hook is immediate."); Clear(); ResetImmunity();
        int faults = 0; var failed = new List<string>();
        Action<PlayerHealthHookFault> fault = f => { faults++; failed.Add(f.SourceId); };
        health.HookFaulted += fault;
        Defense("throw", PlayerDefenseStage.ImmunityOrConversion, x => throw new InvalidOperationException("injected hook fault"));
        Defense("invalid", PlayerDefenseStage.ChanceBlock, x => PlayerDefenseDecision.Allow(float.NaN));
        Defense("safe", PlayerDefenseStage.FirstHitBlock, x => {
            Need(health.TakeDamage(new PlayerDamageContext(float.MaxValue)).Status == PlayerDamageStatus.Reentrant, "Hook recursion rejects atomically.");
            float hp = health.Current; health.Heal(10); health.GrantInvulnerability(100);
            Need(health.Current == hp, "Decision callbacks cannot directly heal provisional HP.");
            return PlayerDefenseDecision.Block();
        });
        Need(health.TakeDamage(new PlayerDamageContext(1)).Status == PlayerDamageStatus.Blocked && faults == 2 && failed.SequenceEqual(new[] { "throw", "invalid" }), "Faults are attributed and failed decisions do not suppress later defenses.");
        health.HookFaulted -= fault; Clear();
        Need(health.TakeDamage(1), "Failed/reentrant callbacks do not wedge the next transaction or grant hidden immunity."); ResetImmunity();
        int actual = 0;
        Defense("self-only", PlayerDefenseStage.ImmunityOrConversion, x => x.Context.Kind == PlayerDamageKind.ItemSelfDamage &&
            (x.Context.Tags & PlayerDamageTags.Explosion) != 0 ? PlayerDefenseDecision.Block() : PlayerDefenseDecision.Allow(x.Damage));
        Action<PlayerDamageResult> react = r => { actual++; Need(health.TakeDamage(new PlayerDamageContext(1)).Status == PlayerDamageStatus.Reentrant, "Post-damage observer recursion rejects."); };
        health.Damaged += react;
        Need(health.TakeDamage(new PlayerDamageContext(2, PlayerDamageKind.ItemSelfDamage, tags: PlayerDamageTags.Explosion)).Status == PlayerDamageStatus.Blocked, "Self explosion filter works.");
        Need(health.TakeDamage(new PlayerDamageContext(2, PlayerDamageKind.EnemyProjectile)).Status == PlayerDamageStatus.Applied && actual == 1, "Enemy projectile remains distinguishable from self explosion.");
        health.Damaged -= react; Clear(); ResetImmunity();
        health.Heal(float.MaxValue); health.TakeDamage(3); ResetImmunity();
        Defense("convert", PlayerDefenseStage.ImmunityOrConversion, x => PlayerDefenseDecision.Block());
        Action<PlayerDamageResult> convert = r => { if (r.Status == PlayerDamageStatus.Blocked) health.Heal(1); };
        health.DamageResolved += convert; float before = health.Current;
        health.TakeDamage(new PlayerDamageContext(2));
        Need(health.Current == before + 1, "Conversion can heal in resolved observer without an actual-damage signal.");
        health.DamageResolved -= convert; Clear(); health.Heal(float.MaxValue); ResetImmunity();
    }
    private static void MaximumChanges()
    {
        int actual = 0, deaths = 0, calls = 0, shrink = -1;
        Action<PlayerDamageResult> hit = r => actual++;
        Action died = () => deaths++;
        health.Damaged += hit; health.Died += died;
        var token = health.RegisterLethal("max-fixture", a => {
            calls++; Need(a.Cause == PlayerLethalCause.MaximumHealthChange && a.Damage.Context.RequestId == 0,
                "Maximum-HP lethality has a separate cause, not a synthetic hit.");
            stats.RemoveModifier(StatKey.MaxHealth, shrink);
            return PlayerLethalDecision.Revive(12);
        }); handles.Add(token);
        // AddModifier emits synchronously before returning its handle. The hook removes by captured collection ID:
        // use a prepared stats transaction so the handle exists before notifications commit.
        using (var change = stats.BeginChange())
        {
            shrink = stats.AddModifier(StatKey.MaxHealth, ModifierType.BaseFlat, -stats.MaxHealth);
            change.Commit();
        }
        Need(calls == 1 && actual == 0 && deaths == 0 && health.Current == 12 && run.IsRunning,
            "Maximum-HP lethal mediation publishes no actual damage or premature death.");
        token.Dispose(); health.Damaged -= hit; health.Died -= died;
        health.Heal(float.MaxValue); ResetImmunity();
    }
    private static void DamageRevivalMaximum()
    {
        foreach (bool observerChangesMaximum in new[] { false, true })
        {
            int resetHandle = -1, observerHandle = -1, deaths = 0;
            var events = new List<string>();
            var token = health.RegisterLethal("reset-maximum-fixture", attempt => {
                resetHandle = stats.AddModifier(StatKey.MaxHealth, ModifierType.BaseFlat, 12 - stats.MaxHealth);
                return PlayerLethalDecision.Revive(12);
            });
            Action<PlayerRevival> revived = value => {
                events.Add("revived");
                Need(health.Current == 12 && health.Maximum == 12 && run.IsRunning,
                    "Damage-caused revival commits its changed maximum before notification.");
                if (observerChangesMaximum)
                    observerHandle = stats.AddModifier(StatKey.MaxHealth, ModifierType.BaseFlat, -6);
            };
            Action<PlayerHealthChange> changed = value => events.Add("health:" + value.Kind);
            Action legacyChanged = () => events.Add("changed");
            Action<PlayerDamageResult> damaged = value => events.Add("damaged");
            Action<PlayerDamageResult> resolved = value => events.Add("resolved");
            Action died = () => deaths++;
            health.Revived += revived; health.HealthChanged += changed; health.Changed += legacyChanged;
            health.Damaged += damaged; health.DamageResolved += resolved; health.Died += died;
            var result = health.TakeDamage(new PlayerDamageContext(float.MaxValue));
            var expected = new List<string> { "revived", "health:Revival", "changed", "damaged", "resolved" };
            if (observerChangesMaximum) expected.AddRange(new[] { "health:MaximumHealth", "changed" });
            Need(result.Revived && result.HealthAfter == 12 && events.SequenceEqual(expected),
                "Consume only pre-commit maximum changes; preserve later observer changes. Observed: " + string.Join(",", events));
            Need(health.Current == (observerChangesMaximum ? 6 : 12) && health.Maximum == health.Current &&
                deaths == 0 && run.IsRunning && AlphaSession.Profile.Data.runs == 0,
                "Observer maximum change is reconciled without premature death or settlement.");
            health.Revived -= revived; health.HealthChanged -= changed; health.Changed -= legacyChanged;
            health.Damaged -= damaged; health.DamageResolved -= resolved; health.Died -= died; token.Dispose();
            using (var change = stats.BeginChange())
            {
                stats.RemoveModifier(StatKey.MaxHealth, resetHandle);
                if (observerHandle >= 0) stats.RemoveModifier(StatKey.MaxHealth, observerHandle);
                change.Commit();
            }
            health.Heal(float.MaxValue); ResetImmunity();
        }
    }
    private static void ContextIdentity(SpawnDirector spawner)
    {
        var enemy = spawner.SpawnSpecific(AlphaSession.Catalog.enemies[0], (Vector2)run.Player.transform.position + Vector2.right * 8);
        var context = new PlayerDamageContext(1, PlayerDamageKind.EnemyProjectile, enemy);
        Need(context.Source == enemy && context.SourceInstanceId == enemy.GetInstanceID() && context.SourceSpawnVersion == enemy.SpawnVersion, "Request captures enemy generation and instance at launch.");
        var seen = new List<PlayerDamageContext>();
        Action<PlayerDamageResult> record = r => seen.Add(r.Context);
        health.Damaged += record;
        typeof(EnemyActor).GetMethod("TryContact", BindingFlags.NonPublic | BindingFlags.Instance)
            .Invoke(enemy, new object[] { run.Player.GetComponent<Collider2D>() });
        Need(seen.Count == 1 && seen[0].Kind == PlayerDamageKind.EnemyContact && seen[0].Source == enemy,
            "Existing contact path supplies its classified source."); ResetImmunity();
        AlphaHostileShots.Instance.Fire(run.Player.transform.position, Vector2.right, 0, 1, enemy);
        uint previous = enemy.SpawnVersion;
        enemy.TakeDamage(float.MaxValue);
        spawner.SpawnSpecific(AlphaSession.Catalog.enemies[0], (Vector2)run.Player.transform.position + Vector2.right * 8);
        Need(context.Source == null, "Recycled/despawned enemy is not exposed as the original request source.");
        Need(context.SourceSpawnVersion == previous && context.Kind == PlayerDamageKind.EnemyProjectile, "Historical source identity survives pool reuse.");
        typeof(AlphaHostileShots).GetMethod("Update", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(AlphaHostileShots.Instance, null);
        Need(seen.Count == 2 && seen[1].Kind == PlayerDamageKind.EnemyProjectile && seen[1].Source == null &&
            seen[1].SourceSpawnVersion == previous && seen[1].RequestId != seen[0].RequestId,
            "Actual projectile update retains launch identity after enemy reuse.");
        health.Damaged -= record; health.Heal(float.MaxValue); ResetImmunity();
        spawner.ClearEnemies();
        Need(AlphaSession.Profile.Data.runs == 0, "Fixture kill has not settled a run.");
    }
    private static void RevivalAndSettlement()
    {
        int deaths = 0, lives = 0, notices = 0; var order = new List<string>();
        Action death = () => { deaths++; Need(!health.TakeDamage(1), "Death listener recursion cannot emit another death."); };
        Action changed = () => {
            order.Add("changed");
            if (lives == 1 && !health.IsDead) Need(health.Current > 0 && run.IsRunning, "Changed never exposes provisional death before a revival.");
        };
        Action<PlayerHealthChange> value = x => order.Add("health:" + x.Kind);
        Action<PlayerDamageResult> hit = r => order.Add("damaged");
        Action<PlayerDamageResult> result = r => order.Add("resolved");
        Action<PlayerRevival> revived = r => {
            notices++; order.Add("revived"); Need(r.SourceId == "life-token" && r.Health == 12 && health.Current == 12 && run.IsRunning, "Revival notification sees committed live HP and source.");
            Need(health.TakeDamage(new PlayerDamageContext(float.MaxValue)).Status == PlayerDamageStatus.Reentrant, "Revival observer is inside the atomic transaction.");
        };
        health.Died += death; health.Changed += changed; health.HealthChanged += value;
        health.Damaged += hit; health.DamageResolved += result; health.Revived += revived;
        int lethalFaults = 0, unusedLives = 0;
        Action<PlayerHealthHookFault> fault = f => lethalFaults++;
        health.HookFaulted += fault;
        handles.Add(health.RegisterLethal("broken-life", x => throw new InvalidOperationException("injected lethal fault"), -10));
        handles.Add(health.RegisterLethal("invalid-life", x => PlayerLethalDecision.Revive(float.NaN), -5));
        IDisposable life = null;
        life = health.RegisterLethal("life-token", x => {
            lives++; Need(x.Cause == PlayerLethalCause.Damage && health.Current > 0, "Lethal mediation occurs before committing zero HP.");
            Need(health.TakeDamage(new PlayerDamageContext(float.MaxValue)).Status == PlayerDamageStatus.Reentrant, "Lethal-hook recursion consumes no second life.");
            life.Dispose(); return PlayerLethalDecision.Revive(12, 4);
        }); handles.Add(life);
        handles.Add(health.RegisterLethal("unused-life", x => { unusedLives++; return PlayerLethalDecision.Continue; }, 1));
        var lethal = health.TakeDamage(new PlayerDamageContext(float.MaxValue, PlayerDamageKind.ItemSelfDamage, sourceId: "fixture", tags: PlayerDamageTags.Explosion, explosionId: "blast-lethal"));
        Need(lethal.Revived && lethal.WasLethal && !lethal.Died && lethal.HealthAfterDamage == 0 && lethal.HealthAfter == 12 && lives == 1 && notices == 1 && deaths == 0,
            "One lethal request consumes exactly one owned life and returns its committed result.");
        Need(order.SequenceEqual(new[] { "revived", "health:Revival", "changed", "damaged", "resolved" }), "Revived hit publishes one final health change, actual damage and resolution; no Died. Observed: " + string.Join(",", order));
        Need(run.IsRunning && Time.timeScale == 1 && AlphaSession.Profile.Data.runs == 0 && AlphaSession.Profile.Data.settledRuns.Count == 0, "Revival never first emits loss or settlement.");
        Need(lethalFaults == 2 && unusedLives == 0, "Faulted/invalid lethal hooks continue to the first successful ordered revival and stop there.");
        Need(health.TakeDamage(new PlayerDamageContext(float.MaxValue)).Status == PlayerDamageStatus.Invulnerable && lives == 1, "Second same-frame lethal is ignored by committed revival immunity.");
        order.Clear(); ResetImmunity();
        health.TakeDamage(float.MaxValue);
        Need(deaths == 1 && lives == 1 && run.State == SurvivalRunState.Lost && Time.timeScale == 0, "After one-shot removal, final death/loss occur once.");
        Need(order.SequenceEqual(new[] { "health:Damage", "changed", "damaged", "resolved" }), "Final hit has ordinary health/damage/resolution signals.");
        Need(AlphaSession.Profile.Data.runs == 1 && AlphaSession.Profile.Data.settledRuns.Count == 1, "Only final death settles the profile.");
        health.Heal(100); health.TakeDamage(float.MaxValue); run.Finish(false);
        Need(health.IsDead && deaths == 1 && AlphaSession.Profile.Data.runs == 1, "Post-death healing/hits/finish do not resurrect or settle twice.");
        var saved = new AlphaProfileStore(BatchCheckGuard.ProfilePath).Data;
        Need(saved.runs == 1 && saved.settledRuns.Count == 1, "Single settlement persists to isolated profile.");
        Need(lethalFaults == 4 && unusedLives == 1, "Faults on final lethal request do not suppress exactly one final death.");
        health.HookFaulted -= fault;
        health.Died -= death; health.Changed -= changed; health.HealthChanged -= value;
        health.Damaged -= hit; health.DamageResolved -= result; health.Revived -= revived;
    }
    private static void Clear() { foreach (var h in handles) h.Dispose(); handles.Clear(); }
    private static void ResetImmunity() => typeof(PlayerHealth).GetField("immuneUntil", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(health, -1f);
    private static void Need(bool condition, string message) { checks++; if (!condition) throw new InvalidOperationException(message); }
    private static void Exit(int code)
    { Clear(); EditorApplication.update -= Tick; Application.logMessageReceived -= OnLog; BatchCheckGuard.Finish(Key, code); }
}
