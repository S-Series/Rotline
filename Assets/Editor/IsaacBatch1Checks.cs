using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

// Integration checks use the copied authored scene and real acquisition, collision and enemy damage.
[InitializeOnLoad]
public static class IsaacBatch1Checks
{
    const string Key = "Rotline.IsaacBatch1Checks", Folder = "Assets/IsaacBatch1Candidates";
    static readonly List<Object> fixtures = new();
    static SurvivalRunController run;
    static PlayerItemInventory inventory;
    static PlayerCombatController combat;
    static SpawnDirector spawner;
    static EnemyDefinition enemyDefinition;
    static ItemDefinition[] items;
    static WeaponAttackDefinition projectileWeapon;
    static bool started, errors;
    static int assertions;
    static double next;
    static IEnumerator cases;
    static readonly List<IsaacPairObservation> pairObservations = new();
    static IsaacBatch1Checks()
    {
        if (!SessionState.GetBool(Key, false)) return;
        BatchCheckGuard.RestoreProfile();
        next = EditorApplication.timeSinceStartup + 2;
        Application.logMessageReceived += OnLog; EditorApplication.update += Tick;
    }
    public static void RunBatch() => BatchCheckGuard.Run(Key, 180, () =>
    {
        AuthorCandidateAssets();
        BatchCheckGuard.Gameplay(); EditorApplication.isPlaying = true;
    });
    public static void AuthorCandidateAssets()
    {
        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets", "IsaacBatch1Candidates");
        SaveIfMissing<ProjectileShapeDefinition>("WaveShape.asset");
        SaveIfMissing<ScytheShapeDefinition>("ScytheShape.asset");
        SaveIfMissing<LinearTrajectoryDefinition>("Linear.asset");
        if (AssetDatabase.LoadAssetAtPath<HomingTrajectoryDefinition>(Folder + "/Homing.asset") == null)
        {
            var homing = ScriptableObject.CreateInstance<HomingTrajectoryDefinition>();
            Set(homing, "searchRadius", 6f); Set(homing, "turnDegreesPerSecond", 180f);
            AssetDatabase.CreateAsset(homing, Folder + "/Homing.asset");
        }
        if (AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "/Wave.prefab") == null)
        {
            var material = new Material(Shader.Find("Sprites/Default"));
            AssetDatabase.CreateAsset(material, Folder + "/Wave.mat");
            var wave = new GameObject("Isaac compatible wave");
            try
            {
                var line = wave.AddComponent<LineRenderer>();
                line.useWorldSpace = false; line.sharedMaterial = material;
                line.positionCount = 2; line.SetPosition(0, Vector3.zero); line.SetPosition(1, Vector3.right * .001f);
                line.startWidth = line.endWidth = .4f; line.numCapVertices = 12;
                line.sortingOrder = 20; line.startColor = line.endColor = Color.cyan;
                PrefabUtility.SaveAsPrefabAsset(wave, Folder + "/Wave.prefab");
            }
            finally { Object.DestroyImmediate(wave); }
        }
        AssetDatabase.SaveAssets();
    }
    static void SaveIfMissing<T>(string name) where T : ScriptableObject
    {
        if (AssetDatabase.LoadAssetAtPath<T>(Folder + "/" + name) == null)
            AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<T>(), Folder + "/" + name);
    }
    static void OnLog(string message, string trace, LogType type)
    { if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) errors = true; }
    static void Tick()
    {
        if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup < next) return;
        try
        {
            if (!started) { Prepare(); cases = Cases(); started = true; }
            if (!cases.MoveNext()) { Need(!errors, "No unrelated game errors."); Finish(0); }
        }
        catch (Exception error) { Debug.LogException(error); Finish(1); }
    }
    static void Prepare()
    {
        run = Object.FindFirstObjectByType<SurvivalRunController>();
        inventory = run.Player.GetComponent<PlayerItemInventory>(); combat = run.Player.GetComponent<PlayerCombatController>();
        spawner = Object.FindFirstObjectByType<SpawnDirector>(); spawner.SuspendSpawning = true; spawner.ClearEnemies();
        run.Player.GetComponent<PlayerMovement>().enabled = false;
        run.Player.GetComponent<Rigidbody2D>().linearVelocity = Vector2.zero;
        run.Player.GetComponent<AlphaCorruptionHazard>().enabled = false;
        run.Player.GetComponent<PlayerModeController>().SetMode(PlayerMode.Purification);
        foreach (var source in new List<ItemAcquisition>(inventory.Items)) Need(inventory.RemoveSource(source.SourceId), "Clear starting source.");
        var stats = run.Player.Stats;
        stats.AddModifier(StatKey.AttackPower, ModifierType.BaseFlat, 10f - stats.AttackPower);
        stats.AddModifier(StatKey.AttackSpeed, ModifierType.BaseFlat, 10f - stats.AttackSpeed);
        stats.AddModifier(StatKey.CriticalChance, ModifierType.BaseFlat, -stats.CriticalChance);
        stats.AddModifier(StatKey.KnockbackPower, ModifierType.BaseFlat, -stats.KnockbackPower);
        stats.AddModifier(StatKey.HealthRegen, ModifierType.BaseFlat, -stats.HealthRegen);
        enemyDefinition = Object.Instantiate(Asset<EnemyDefinition>("Assets/Data/Enemies/Def/EnemySlime.asset")); fixtures.Add(enemyDefinition);
        JsonUtility.FromJsonOverwrite("{\"maxHealth\":10000,\"contactDamage\":0,\"moveSpeed\":0,\"meleeAttackRange\":0}", enemyDefinition);
        projectileWeapon = New<WeaponAttackDefinition>();
        Set(projectileWeapon, "baseRange", 8f);
        Set(projectileWeapon, "recipe", new AttackRecipe {
            shape = Asset<ProjectileShapeDefinition>(Folder + "/WaveShape.asset"),
            trajectory = Asset<LinearTrajectoryDefinition>(Folder + "/Linear.asset"),
            visualPrefab = Asset<GameObject>(Folder + "/Wave.prefab"),
            lifetime = 1f, speed = 8f, radius = .2f, unlimitedTargets = false
        });
        items = new ItemDefinition[10];
        for (int i = 0; i < items.Length; i++) items[i] = Item((IsaacBatch1Kind)i);
        Clear();
        Debug.Log("[IsaacBatch1] Controlled isolated integration; no normal-play/balance claim.");
    }
    static IEnumerator Cases()
    {
        foreach (var kind in new[] { 0, 1, 3, 4, 5, 6, 8, 9 })
        {
            Clear();
            var probe = AddProbe(); var item = items[kind];
            float beforeMaximum = run.Health.Maximum;
            Need(inventory.TryAcquire(item, null, out var acquired), "Acquire " + item.Id);
            var recipe = Recipe;
            var state = probe.Created[0];
            var target = Target(new Vector2(2, 0), 10000);
            Ready(); Need(Runtime.RequestAttack(Vector2.right), "Accept actual attack " + item.Id);
            Near(Runtime.NextAttackTime-Time.time,1f/(run.Player.Stats.AttackSpeed*recipe.attackSpeedMultiplier),"Rate changes actual recovery.");
            Runtime.Tick(.65f);
            Need(state.Attacks == 1 && state.Hits.Count > 0, "Actual attack and damage " + item.Id);
            int expectedBodies = kind == 0 ? 2 : kind == 1 ? 4 : 1;
            Need(state.Emits == expectedBodies, "Exact emitted count " + item.Id);
            foreach (var hit in state.Hits)
            {
                float expected = (10f + recipe.flatDamageBonus) * recipe.damageMultiplier + recipe.postDamageBonus;
                expected += recipe.distanceDamagePerUnit * hit.BodySample.TravelDistance;
                if (recipe.ageDamageSeconds > 0)
                    expected *= recipe.initialAgeDamageMultiplier * Mathf.Clamp01(1 - hit.BodySample.Age / recipe.ageDamageSeconds);
                Near(hit.Result.ResolvedDamage, expected, "Resolved actual damage " + item.Id);
            }
            Need(target.CurrentHealth < 10000, "Target health changed " + item.Id);
            Need(inventory.RemoveSource(acquired.SourceId), "Remove " + item.Id);
            Near(run.Health.Maximum, beforeMaximum, "Maximum restored " + item.Id);
            Debug.Log("[IsaacBatch1] PASS single " + item.Id);
            yield return null;
        }
        // Same movement target is missed without homing and hit with either homing item.
        foreach (int index in new[] { 2, 7 })
        {
            Clear(); var plain = Target(new Vector2(2, 1.2f), 10000);
            Ready(); Runtime.RequestAttack(Vector2.right); Runtime.Tick(.7f);
            Near(plain.CurrentHealth, 10000, "Linear misses off-axis target.");
            Clear(); var probe = AddProbe();
            Need(inventory.TryAcquire(items[index], null, out var source), "Acquire homing source.");
            Target(new Vector2(2, 1.2f), 10000); Ready(); Runtime.RequestAttack(Vector2.right); Runtime.Tick(.7f);
            Need(probe.Created[0].Hits.Count > 0, "Homing actually hits off-axis target.");
            if (index == 7) Near(probe.Created[0].Hits[0].Result.ResolvedDamage, 24f, "Sacred Heart is 10*2.3+1.");
            Need(inventory.RemoveSource(source.SourceId), "Remove homing.");
            Debug.Log("[IsaacBatch1] PASS single " + items[index].Id);
            yield return null;
        }
        StackRules(); yield return null;
        CombinationOrders(); yield return null;
        PairProfiles(); yield return null;
        PhysicalOverkill(); yield return null;
        Grants(); yield return null;
        OwnershipContext(); yield return null;
        PoolQuerySnapshots(); yield return null;
        DamageResultAndPooling(); yield return null;
        SiblingBranches(); yield return null;
        foreach (var unused in SwordCompatibility()) yield return unused;
        Clear(); var cancelProbe = AddProbe(); var cancelSource = Acquire(items[2]);
        var cancelTarget = Target(new Vector2(4,0),100);
        Ready(); Runtime.RequestAttack(Vector2.right); Runtime.Tick(.05f);
        Need(inventory.RemoveSource(cancelSource.SourceId), "Remove in-flight homing configuration.");
        float cancelDeadline=Time.time+.7f;while(Time.time<cancelDeadline)yield return null;
        Near(cancelTarget.CurrentHealth,100,"Removed source leaves no late damage.");
        Need(cancelProbe.Created[0].Hits.Count==0,"Canceled body emits no stale Hit.");
        Clear(); var pauseProbe=AddProbe();Acquire(items[5]);Target(new Vector2(4,0),10000);
        Ready();Runtime.RequestAttack(Vector2.right);Runtime.Tick(.05f);
        var view=Array.Find(Object.FindObjectsByType<LineRenderer>(FindObjectsSortMode.None),x=>x.name=="AttackBody");
        Need(view!=null,"Live authored wave view exists.");Vector3 pausedPosition=view.transform.position;
        Time.timeScale=0;double pauseUntil=EditorApplication.timeSinceStartup+.2;while(EditorApplication.timeSinceStartup<pauseUntil)yield return null;
        Need(view.transform.position==pausedPosition&&pauseProbe.Created[0].Hits.Count==0,"Pause freezes motion and age damage.");Time.timeScale=1;
        // No mouse edge is sent: normal controller update must activate automatically.
        Clear(); var autoProbe = AddProbe(); inventory.AddItem(items[0]);
        Ready(); run.Player.GetComponent<PlayerModeController>().SetMode(PlayerMode.Combat);
        float deadline = Time.time + .3f; while (Time.time < deadline) yield return null;
        run.Player.GetComponent<PlayerModeController>().SetMode(PlayerMode.Purification);
        Need(autoProbe.Created[0].Attacks > 0, "Automatic combat without primary button input.");
        Clear();
        LedgerReentry();
    }
    static void StackRules()
    {
        Clear(); var a = Acquire(items[0]); var b = Acquire(items[0]); var c = Acquire(items[0]);
        Need(Recipe.projectileCount == 4, "20/20 stacks add 1 each."); Near(Recipe.damageMultiplier, .8f, "20/20 reduction only once.");
        var runtime = Runtime; int count = inventory.ItemCount;
        Need(!inventory.CanAcquire(items[0]) && !inventory.AddItem(items[0]), "Fourth stack rejected.");
        Need(inventory.ItemCount == count && ReferenceEquals(Runtime, runtime), "Rejected stack has no runtime/inventory side effects.");
        Need(inventory.RemoveSource(b.SourceId), "Remove middle stack.");
        Need(Recipe.projectileCount == 3, "Partial removal recomputes count.");
        inventory.RemoveSource(a.SourceId); inventory.RemoveSource(c.SourceId);
        Near(Recipe.damageMultiplier, 1, "Last removal restores damage.");
        var m1 = Acquire(items[1]); var m2 = Acquire(items[1]);
        Need(Recipe.projectileCount == 7, "Two Mutant Spiders seven bodies.");
        Near(Recipe.attackSpeedMultiplier, .42f * .42f, "Rate multipliers multiply.");
        inventory.RemoveSource(m1.SourceId); Near(Recipe.attackSpeedMultiplier, .42f, "Partial slow removal.");
        var priorRuntime = Runtime; float priorRate = Recipe.attackSpeedMultiplier;
        for (int i = 0; i < 3; i++) Need(inventory.CanAcquire(items[3]), "Different-axis item remains eligible.");
        Need(ReferenceEquals(priorRuntime, Runtime) && Recipe.attackSpeedMultiplier == priorRate, "Queries do not rebuild or alter rate.");
        Debug.Log("[IsaacBatch1] PASS stack and source removal.");
    }
    static void CombinationOrders()
    {
        float expectedDamage = (10 + 1.5f + .5f + 4f + .3f + .5f) * 1.5f * .8f * 2f * 2.3f + 1f;
        for (int reverse = 0; reverse < 2; reverse++)
        {
            Clear(); var probe = AddProbe(); var owned = new List<ItemAcquisition>();
            for (int i = 0; i < 10; i++) owned.Add(Acquire(items[reverse == 0 ? i : 9-i]));
            var recipe = Recipe;
            Near((10 + recipe.flatDamageBonus) * recipe.damageMultiplier + recipe.postDamageBonus, expectedDamage, "All ten canonical damage order.");
            Near(recipe.attackSpeedMultiplier, .42f * .42f * .9f * .8f, "All ten rate.");
            Need(recipe.projectileCount == 5 && recipe.unlimitedTargets && !recipe.overkillCarry, "Multishot plus ordinary piercing disables overkill subtraction.");
            Target(new Vector2(4, 0), 10000); Ready(); Runtime.RequestAttack(Vector2.right); Runtime.Tick(.7f);
            Need(probe.Created[0].Attacks == 1 && probe.Created[0].Emits == 5 && probe.Created[0].Hits.Count > 0, "All ten actual emission/hit.");
            var combinedHit=probe.Created[0].Hits[0];
            Near(combinedHit.Result.ResolvedDamage,(expectedDamage+.5f*combinedHit.BodySample.TravelDistance)*3f*Mathf.Clamp01(1-combinedHit.BodySample.Age/.8f),"All ten actual impact numeric stages.");
            var sacred = owned.Find(x => x.Definition == items[7]);
            Need(inventory.RemoveSource(sacred.SourceId), "Remove Sacred from combination.");
            Near(Recipe.postDamageBonus, 0, "Remove post-multiplier Sacred +1.");
            Near(Recipe.damageMultiplier, 1.5f * .8f * 2f, "Other groups survive Sacred removal.");
        }
        // Shared group survives one source removal and is independent of acquisition order.
        Clear(); var mushroom = Acquire(items[8]); var head = Acquire(items[9]);
        Near(Recipe.damageMultiplier, 1.5f, "Mushroom/Head group once.");
        inventory.RemoveSource(mushroom.SourceId); Near(Recipe.damageMultiplier, 1.5f, "Head retains group.");
        inventory.RemoveSource(head.SourceId); Near(Recipe.damageMultiplier, 1f, "Last group source removed.");
        Debug.Log("[IsaacBatch1] PASS forward/reverse all-ten composition.");
    }
    static void Grants()
    {
        foreach (int index in new[] { 7, 8 })
        {
            Clear(); Wound(10); int receipts = inventory.GrantReceipts.Count; float originalMaximum = run.Health.Maximum;
            bool committed = false;
            Action observer = () => { if (run.Health.Current == run.Health.Maximum) committed = inventory.Count(items[index]) == 1 && !run.Player.Stats.HasOpenTransaction; };
            run.Health.Changed += observer;
            var source = Acquire(items[index]);
            run.Health.Changed -= observer;
            Near(run.Health.Current, run.Health.Maximum, "Committed grant heals.");
            Need(committed && inventory.GrantReceipts.Count == receipts + 1, "Grant after ownership/stat commit once.");
            Wound(10); float wounded = run.Health.Current;
            inventory.enabled = false; float expected = run.Health.Current;
            inventory.enabled = true;
            Near(run.Health.Current, expected, "Re-enable does not repay heal.");
            Near(expected, Mathf.Min(wounded, originalMaximum), "Disable clamps only; does not heal.");
            Need(inventory.GrantReceipts.Count == receipts + 1, "Same SourceId one receipt.");
            inventory.RemoveSource(source.SourceId); Acquire(items[index]);
            Near(run.Health.Current, run.Health.Maximum, "New SourceId reacquisition pays new heal.");
        }
        Clear(); Wound(10); float before = run.Health.Current, maximum = run.Health.Maximum; int count = inventory.ItemCount;
        var bad = Item(IsaacBatch1Kind.MagicMushroom);
        Set(bad, "combatEffects", new CombatEffectDefinition[] { New<IsaacBatch1ThrowEffect>() });
        Need(!inventory.AddItem(bad), "Factory failure rejects acquisition.");
        Near(run.Health.Current, before, "Rejected acquisition never heals."); Near(run.Health.Maximum, maximum, "Rejected acquisition restores max.");
        Need(inventory.ItemCount == count, "Rejected acquisition no ownership.");
        var ledger = new ItemGrantLedger(); var throwing = New<IsaacBatch1ThrowGrant>();
        var receipt = ledger.Deliver("committed-source", throwing, run.Player.transform);
        ledger.Deliver("committed-source", throwing, run.Player.transform);
        var alias = New<IsaacBatch1ThrowGrant>(); ledger.Deliver("committed-source", alias, run.Player.transform);
        Need(throwing.Calls == 1 && receipt.Status == ItemGrantStatus.Uncertain, "Mutation then notification exception never blindly retries.");
        Need(alias.Calls==0,"Stable grant kind prevents repayment through another definition instance.");
        Debug.Log("[IsaacBatch1] PASS committed grants / no repayment.");
    }
    static void PairProfiles()
    {
        int pairs=0;
        for(int a=0;a<10;a++)for(int b=a+1;b<10;b++)
        {
            float[] flat={0,0,0,1.5f,0,.5f,4,0,.3f,.5f};
            float damage=10+flat[a]+flat[b],factor=1,rate=1;
            bool Has(int i)=>a==i||b==i;
            if(Has(8)||Has(9))factor*=1.5f;
            if(Has(0))factor*=.8f;if(Has(6))factor*=2;if(Has(7))factor*=2.3f;
            if(Has(1))rate*=.42f;if(Has(3))rate*=.9f;if(Has(6))rate*=.42f;if(Has(7))rate*=.8f;
            damage=damage*factor+(Has(7)?1:0);
            for(int reverse=0;reverse<2;reverse++)
            {
                Clear();var probe=AddProbe();Acquire(items[reverse==0?a:b]);Acquire(items[reverse==0?b:a]);
                Near((10+Recipe.flatDamageBonus)*Recipe.damageMultiplier+Recipe.postDamageBonus,damage,"Pair canonical damage.");
                Near(Recipe.attackSpeedMultiplier,rate,"Pair canonical rate.");
                Need(Recipe.projectileCount==1+(Has(0)?1:0)+(Has(1)?3:0),"Pair additive emission.");
                Target(new Vector2(3,0),10000);Ready();Runtime.RequestAttack(Vector2.right);Runtime.Tick(.6f);
                Need(probe.Created[0].Attacks==1&&probe.Created[0].Hits.Count>0,"Pair actual attack and damage.");
                var hit=probe.Created[0].Hits[0];float impact=damage;
                if(Has(4))impact+=.5f*hit.BodySample.TravelDistance;
                if(Has(5))impact*=3f*Mathf.Clamp01(1-hit.BodySample.Age/.8f);
                Near(hit.Result.ResolvedDamage,impact,"Pair actual numeric impact.");
                pairObservations.Add(new IsaacPairObservation{A=items[a].Id,B=items[b].Id,Reverse=reverse!=0,
                    SnapshotDamage=damage,ExpectedFirstHit=impact,ActualFirstHit=hit.Result.ResolvedDamage,
                    EmittedBodies=probe.Created[0].Emits,HitPackets=probe.Created[0].Hits.Count,RootId=probe.Created[0].Root});
            }
            pairs++;
        }
        Need(pairs==45,"All first-batch unordered pairs covered in both acquisition orders.");
        Debug.Log("[IsaacBatch1] PASS 45 pairs / 90 acquisition orders with actual damage.");
    }
    static void PhysicalOverkill()
    {
        Clear();var probe=AddProbe();Acquire(items[6]);
        Target(new Vector2(2,0),5);var second=Target(new Vector2(4,0),100);var third=Target(new Vector2(6,0),100);
        Ready();Runtime.RequestAttack(Vector2.right);Runtime.Tick(.8f);
        Near(second.CurrentHealth,77,"Actual projectile carries 28-5=23.");Near(third.CurrentHealth,100,"Nonlethal residual stops nonpiercing body.");
        Need(probe.Created[0].Hits.Count==2,"Exactly two overkill hits.");
        Clear();AddProbe();Acquire(items[6]);Acquire(items[3]);
        Target(new Vector2(2,0),5);second=Target(new Vector2(4,0),100);
        Ready();Runtime.RequestAttack(Vector2.right);Runtime.Tick(.8f);
        Near(second.CurrentHealth,69,"Ordinary piercing keeps full (10+4+1.5)*2=31.");
        Debug.Log("[IsaacBatch1] PASS physical overkill and ordinary piercing.");
    }
    static void OwnershipContext()
    {
        Clear();var grant=New<IsaacBatch1OwnedGrant>();var item=New<ItemDefinition>();
        Set(item,"id","owned-grant-fixture");Set(item,"maximumStacks",2);
        Set(item,"acquisitionGrants",new ItemAcquisitionGrantDefinition[]{grant});
        var catalog=New<ItemCatalog>();Set(catalog,"entries",new[]{new ItemCatalogEntry{item=item,originalEnglishName="fixture",sourceUrl="https://example.com/fixture",originalEffect="fixture",adaptation="fixture",verificationFamily="grant"}});
        catalog.Validate();Need(catalog.Entries.Count==1,"Grant-only content validates.");
        var a=Acquire(item);var b=Acquire(item);
        var ra=FindReceipt(a.SourceId);var rb=FindReceipt(b.SourceId);
        var sa=(IsaacBatch1OwnedGrant.State)ra.OwnerState;var sb=(IsaacBatch1OwnedGrant.State)rb.OwnerState;
        Need(!ReferenceEquals(sa,sb)&&grant.Calls==2,"Per-source state, one init each.");
        Need(ra.Context.Acquisition==a&&ra.Context.Inventory==inventory&&ra.Context.Run==run&&ra.Context.RunId==inventory.OwnershipRunId,"Immutable acquisition/run context populated.");
        Set(run.Health,"immuneUntil",0f);var blocked=run.Health.TakeDamage(new PlayerDamageContext(1));
        Need(blocked.Status==PlayerDamageStatus.Blocked&&blocked.DefenseSourceId==a.SourceId,"First source token blocks.");
        grant.FailDeactivation=true;
        inventory.enabled=false;Need(!ra.OwnershipActive&&!rb.OwnershipActive,"Disable deactivates exact source identities.");
        Need(inventory.CleanupPending&&inventory.GrantCleanupPending,"Failed token cleanup remains explicitly pending.");
        grant.FailDeactivation=false;Need(inventory.RetryPendingCleanup(),"Retry exact token cleanup succeeds.");
        Need(!inventory.CleanupPending,"Retry clears pending state.");
        Set(run.Health,"immuneUntil",0f);Need(run.Health.TakeDamage(1),"Disabled ownership leaves no defense token.");
        inventory.enabled=true;Need(grant.Calls==2&&sa.Activations==2&&sb.Activations==2,"Re-enable restores hooks without repaying grant.");
        inventory.RemoveSource(a.SourceId);Set(run.Health,"immuneUntil",0f);blocked=run.Health.TakeDamage(new PlayerDamageContext(1));
        Need(blocked.Status==PlayerDamageStatus.Blocked&&blocked.DefenseSourceId==b.SourceId,"Removing A retains B token.");
        inventory.RemoveSource(b.SourceId);Set(run.Health,"immuneUntil",0f);Need(run.Health.TakeDamage(1),"Final source removal detaches defense.");
        Need(sa.Removals==1&&sb.Removals==1&&ra.OwnershipRemoved&&rb.OwnershipRemoved,"Exact ownership removal once.");
        Need(!inventory.GrantCleanupPending,"No ownership cleanup pending.");
        Debug.Log("[IsaacBatch1] PASS SourceId/run context and exact ownership lifecycle.");
    }
    static ItemGrantReceipt FindReceipt(string sourceId)
    {foreach(var receipt in inventory.GrantReceipts)if(receipt.SourceId==sourceId)return receipt;throw new Exception("No receipt");}
    static void LedgerReentry()
    {
        var failures=new List<string>();
        void Check(bool value,string message){assertions++;if(!value){failures.Add(message);Debug.Log("[LedgerReentry] REPRO "+message);}}
        for(int mode=0;mode<4;mode++)
        {
            Clear();var grant=New<IsaacLedgerReentryGrant>();grant.Mode=mode;
            var item=New<ItemDefinition>();Set(item,"id","ledger-reentry-"+mode);Set(item,"acquisitionGrants",new ItemAcquisitionGrantDefinition[]{grant});
            var source=Acquire(item);var receipt=FindReceipt(source.SourceId);var state=(IsaacLedgerReentryGrant.State)receipt.OwnerState;
            try
            {
                if(mode==0)
                    Check(inventory.Count(item)==0&&receipt.OwnershipRemoved&&state.Removals==1&&state.Token==null,"grant self-removal must deliver Removed after initialization");
                if(mode==1)
                {
                    inventory.RemoveSource(source.SourceId);
                    Check(inventory.GrantCleanupPending&&receipt.PendingOwnershipChange==ItemOwnershipChange.Deactivated,"failed Deactivated survives later Removed notification");
                    grant.FailCleanup=false;inventory.RetryGrantCleanup();
                    Check(!inventory.GrantCleanupPending&&receipt.OwnershipRemoved&&state.Token==null&&state.Removals==1,"retry completes cleanup before terminal removal");
                }
                if(mode==2)
                {
                    inventory.RetryGrantCleanup();
                    Check(inventory.Count(item)==0&&receipt.OwnershipRemoved&&!receipt.OwnershipActive&&state.Activations==1&&state.Token==null&&!inventory.GrantCleanupPending,"removed source cannot replay stale failed Activated");
                }
                if(mode==3)
                {
                    var retained=(List<Func<bool>>)Field(run.Player.Stats,"retainedCleanup");int before=retained.Count;
                    typeof(PlayerItemInventory).GetMethod("OnDestroy",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(inventory,null);
                    Check(inventory.GrantCleanupPending&&retained.Count>before,"final Removed failure retains a surviving cleanup owner");
                    grant.FailRemove=false;Set(run.Player.Stats,"cleanupRetryAt",0f);
                    typeof(PlayerStats).GetMethod("Update",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(run.Player.Stats,null);
                    Check(!inventory.GrantCleanupPending&&receipt.OwnershipRemoved&&retained.Count==before&&state.Removals==1,"surviving stats owner completes final Removed retry");
                }
            }
            finally{state.Token?.Dispose();state.Token=null;grant.FailCleanup=false;inventory.RetryGrantCleanup();}
        }
        Need(failures.Count==0,"Ledger reentry failures: "+string.Join("; ",failures));
        Debug.Log("[IsaacBatch1] PASS grant self-removal / ordered cleanup / stale activation cancellation.");
    }
    static void DamageResultAndPooling()
    {
        Clear();
        var probe = New<IsaacBatch1Probe>(); var stateStore = new CombatEffectStateStore();
        using var execution = new AttackExecutionRuntime(run.Player.transform, ~0, stateStore);
        var recipe = new AttackRecipe { overkillCarry = true, effects = new List<CombatEffectDefinition> { probe } };
        var context = execution.CreateAttack(recipe, new AttackSnapshot(Vector2.right, 12, 8, 1));
        execution.Activate(context, run.Player.transform.position);
        var first = Target(new Vector2(2, 0), 5); var second = Target(new Vector2(4, 0), 100);
        Vector2 saved = first.transform.position; uint version = first.SpawnVersion;
        first.Died += (_, position) => { var reused = spawner.SpawnSpecific(enemyDefinition, saved + Vector2.up * 20); reused.GetComponent<AlphaEnemyOffense>().enabled = false; };
        var result = execution.Hit(context, first);
        Near(result.ResolvedDamage, 12, "Resolved damage uncapped."); Near(result.HealthBefore, 5, "Health before retained.");
        var hit = probe.Created[0].Hits[0];
        Need(hit.TargetVersion == version && hit.Position == saved, "Postpool event retains position/version.");
        int crit = run.Player.Stats.AddModifier(StatKey.CriticalChance, ModifierType.BaseFlat, 1);
        try { execution.Hit(context, second); Near(second.CurrentHealth, 93, "Resolved carry seven; no second critical."); }
        finally { run.Player.Stats.RemoveModifier(StatKey.CriticalChance, crit); }
        // Ordinary piercing preserves full damage on each target.
        var ordinary = new AttackRecipe { unlimitedTargets = true, shape = Asset<ProjectileShapeDefinition>(Folder + "/WaveShape.asset") };
        var poly = New<IsaacItemAttackModifier>(); Bind(poly, IsaacBatch1Kind.Polyphemus);
        var resolved = AttackRecipeResolver.Resolve(ordinary, new Dictionary<AttackRecipeModifier,int> { [poly] = 1 });
        Need(resolved.unlimitedTargets && !resolved.overkillCarry, "Ordinary piercing wins over carry subtraction.");
        stateStore.Dispose();
        Debug.Log("[IsaacBatch1] PASS immutable overkill / target pool reuse.");
    }
    static void PoolQuerySnapshots()
    {
        for(int mode=0;mode<2;mode++)
        {
            Clear();var target=Target(new Vector2(2,0),1);
            var extra=target.gameObject.AddComponent<CircleCollider2D>();extra.radius=.5f;extra.isTrigger=true;
            EnemyActor reused=null;Vector2 oldPosition=target.transform.position;
            Action<EnemyActor,Vector2> recycle=(_,p)=>{reused=spawner.SpawnSpecific(enemyDefinition,oldPosition+Vector2.up*20);reused.GetComponent<AlphaEnemyOffense>().enabled=false;};
            target.Died+=recycle;Physics2D.SyncTransforms();
            using var effects=new CombatEffectStateStore();using var execution=new AttackExecutionRuntime(run.Player.transform,~0,effects);
            var recipe=new AttackRecipe{shape=New<BeamShapeDefinition>(),lifetime=.1f};
            var root=execution.CreateAttack(recipe,new AttackSnapshot(Vector2.right,12,8,.1f));
            if(mode==0){execution.Emit(root,run.Player.transform.position);execution.Tick(.05f);}
            else
            {
                var box=new GameObject("Pool snapshot sword fixture");
                try
                {
                    box.transform.position=run.Player.transform.position;var collider=box.AddComponent<CircleCollider2D>();collider.radius=3;collider.isTrigger=true;
                    var hitbox=box.AddComponent<AttackHitbox>();hitbox.Initialize(collider,~0);
                    hitbox.Begin(new DamageContext(run.Player.transform,12,Vector2.right),null,enemy=>execution.Hit(root,enemy));hitbox.Scan();
                }finally{Object.DestroyImmediate(box);}
            }
            try{Need(reused!=null,"Fixture reused pooled enemy inside damage callback.");Near(reused.CurrentHealth,10000,"Stale multi-collider query cannot damage the reused enemy at a distant position.");}
            finally{target.Died-=recycle;Object.DestroyImmediate(extra);}
        }
        Debug.Log("[IsaacBatch1] PASS shaped/sword query generation snapshots.");
    }
    static void SiblingBranches()
    {
        Clear(); var probe = New<IsaacBatch1Probe>(); using var effects = new CombatEffectStateStore();
        using var execution = new AttackExecutionRuntime(run.Player.transform, ~0, effects);
        var recipe = new AttackRecipe { shape = New<BeamShapeDefinition>(), lifetime = .2f, maxChildAttacks = 1,
            effects = new List<CombatEffectDefinition> { probe } };
        for (int i = 0; i < 2; i++) recipe.bodyLayers.Add(new AttackBodyLayer {
            shape = Asset<ProjectileShapeDefinition>(Folder + "/WaveShape.asset"),
            trajectory = Asset<LinearTrajectoryDefinition>(Folder + "/Linear.asset"),
            visualPrefab = Asset<GameObject>(Folder + "/Wave.prefab")
        });
        recipe.Validate();
        var root = execution.CreateAttack(recipe, new AttackSnapshot(Vector2.right, 10, 8, .2f));
        var target = Target(new Vector2(2,0),100);
        execution.Activate(root, run.Player.transform.position); execution.Emit(root, run.Player.transform.position);
        execution.EmitLayers(root, run.Player.transform.position);
        var state = probe.Created[0];
        Need(state.Attacks == 1 && state.Emits == 2, "One accepted root, beam plus projectile branch.");
        Need(state.Roots.TrueForAll(x => x == state.Root), "Sibling body roots identical.");
        Need(execution.SuppressedBodyCount == 1 && !string.IsNullOrEmpty(execution.LastSuppressionReason), "Budget omission observable.");
        execution.Tick(.3f);
        Need(state.Hits.Count==2,"Both beam and projectile branch actually hit.");
        Near(target.CurrentHealth,80,"Both sibling shapes contribute damage under one root.");
        execution.Cancel(); execution.Tick(2);
        Need(execution.ActiveBodyCount == 0 && execution.PendingCount == 0, "Cancel all sibling branches.");
        Debug.Log("[IsaacBatch1] PASS same-root branch coexistence / bounded omission.");
    }
    static IEnumerable<object> SwordCompatibility()
    {
        foreach (int index in new[] { 0,1,2,3,4,5,6,7,8,9 })
        {
            Clear(); combat.EquipWeapon(Asset<WeaponAttackDefinition>("Assets/Data/Attack_Sword_Default..asset"));
            var probe = AddProbe(); var source = Acquire(items[index]);
            var saved = Asset<WeaponAttackDefinition>("Assets/Data/Attack_Sword_Default..asset");
            Need(Runtime is ComposedWeaponAttackRuntime, "Authored sword retained for " + items[index].Id);
            Ready(); Need(Runtime.RequestAttack(Vector2.right), "Sword accepts " + items[index].Id);
            float duration = 1f / (run.Player.Stats.AttackSpeed * Recipe.attackSpeedMultiplier);
            Runtime.Tick(duration * .3f);
            var state = probe.Created[0];
            Need(state.Attacks == 1 && state.Emits > 0, "Sword actual attack " + items[index].Id);
            bool wave = index == 2 || index == 3 || index == 6 || index == 7;
            int bladeCount = index == 0 ? 2 : index == 1 ? 4 : 1;
            Need(state.Emits == bladeCount * (wave ? 2 : 1), "Sword plus exactly one wave fan " + items[index].Id);
            Need(state.Roots.TrueForAll(x => x == state.Root), "Sword and wave share root.");
            float recovery = Runtime.NextAttackTime;
            inventory.RemoveSource(source.SourceId);
            Need(Runtime.NextAttackTime >= recovery, "Removal preserves recovery.");
            Need(Runtime is ComposedWeaponAttackRuntime, "Removal restores the authored sword runtime.");
            yield return null;
        }
        Clear();combat.EquipWeapon(Asset<WeaponAttackDefinition>("Assets/Data/Attack_Sword_Default..asset"));
        var combined=AddProbe();foreach(var item in items)Acquire(item);
        Target(new Vector2(4,0),10000);Ready();Runtime.RequestAttack(Vector2.right);
        Runtime.Tick(1f/(run.Player.Stats.AttackSpeed*Recipe.attackSpeedMultiplier)*.3f);Runtime.Tick(.5f);
        Need(combined.Created[0].Attacks==1&&combined.Created[0].Emits==10&&combined.Created[0].Hits.Count>0,"All ten coexist on authored sword: five blades plus five waves, actual damage.");
        Need(combined.Created[0].Roots.TrueForAll(x=>x==combined.Created[0].Root),"All-ten sword branches share root.");
        Debug.Log("[IsaacBatch1] PASS all ten retained-sword adapters.");
    }
    static ItemDefinition Item(IsaacBatch1Kind kind)
    {
        string[] ids = { "20-20","mutant-spider","spoon-bender","deaths-touch","lump-of-coal","proptosis","polyphemus","sacred-heart","magic-mushroom","crickets-head" };
        var item = New<ItemDefinition>(); Set(item, "id", "isaac-" + ids[(int)kind]); Set(item,"displayName", item.Id);
        int max = kind == IsaacBatch1Kind.DoubleShot ? 3 : kind == IsaacBatch1Kind.MutantSpider ? 2 : 1;
        Set(item,"maximumStacks",max);
        var modifier = New<IsaacItemAttackModifier>(); Bind(modifier,kind); Set(modifier,"maximumStacks",max);
        Set(item,"attackModifiers",new AttackRecipeModifier[]{ modifier });
        if (kind == IsaacBatch1Kind.SacredHeart || kind == IsaacBatch1Kind.MagicMushroom)
        {
            var stats = new List<ItemStatModifier> { new() { stat=StatKey.MaxHealth,type=ModifierType.BaseFlat,amount=12 } };
            if (kind == IsaacBatch1Kind.MagicMushroom)
            {
                stats.Add(new ItemStatModifier {stat=StatKey.MoveSpeed,type=ModifierType.BaseFlat,amount=.3f});
                stats.Add(new ItemStatModifier {stat=StatKey.AttackRange,type=ModifierType.BaseFlat,amount=2.5f});
            }
            Set(item,"modifiers",stats.ToArray()); Set(item,"acquisitionGrants",new ItemAcquisitionGrantDefinition[]{New<FullHealAcquisitionGrant>()});
        }
        return item;
    }
    static void Bind(IsaacItemAttackModifier modifier, IsaacBatch1Kind kind)
    {
        Set(modifier,"id","isaac-contribution-" + kind); Set(modifier,"kind",kind);
        Set(modifier,"waveShape",Asset<ProjectileShapeDefinition>(Folder+"/WaveShape.asset"));
        Set(modifier,"scytheShape",Asset<ScytheShapeDefinition>(Folder+"/ScytheShape.asset"));
        Set(modifier,"linearTrajectory",Asset<LinearTrajectoryDefinition>(Folder+"/Linear.asset"));
        Set(modifier,"homingTrajectory",Asset<HomingTrajectoryDefinition>(Folder+"/Homing.asset"));
        Set(modifier,"wavePrefab",Asset<GameObject>(Folder+"/Wave.prefab"));
    }
    static IsaacBatch1Probe AddProbe()
    {
        var probe = New<IsaacBatch1Probe>(); var item = New<ItemDefinition>();
        Set(item,"id","batch1-probe"); Set(item,"combatEffects",new CombatEffectDefinition[]{probe});
        Need(inventory.AddItem(item),"Acquire probe source."); return probe;
    }
    static ItemAcquisition Acquire(ItemDefinition item)
    { Need(inventory.TryAcquire(item,null,out var source), "Acquire " + item.Id + ": " + inventory.Error); return source; }
    static EnemyActor Target(Vector2 offset, float health)
    {
        var target = spawner.SpawnSpecific(enemyDefinition, (Vector2)run.Player.transform.position + offset);
        Set(target,"currentHealth",health); target.GetComponent<AlphaEnemyOffense>().enabled=false;
        Physics2D.SyncTransforms(); return target;
    }
    static void Clear()
    {
        spawner.ClearEnemies(); Runtime?.CancelAttack();
        foreach(var source in new List<ItemAcquisition>(inventory.Items)) Need(inventory.RemoveSource(source.SourceId),"Clear source.");
        combat.EquipWeapon(projectileWeapon);
    }
    static void Wound(float damage) { Set(run.Health,"immuneUntil",0f); Need(run.Health.TakeDamage(damage),"Wound before grant."); }
    static void Ready() { Runtime.CancelAttack(); Set(Runtime,"nextAttackTime",0f); Set(combat,"nextAttackTime",0f); }
    static WeaponAttackRuntime Runtime => (WeaponAttackRuntime)Field(combat,"weaponRuntime");
    static AttackRecipe Recipe => (AttackRecipe)Field(combat,"currentRecipe");
    static T New<T>() where T:ScriptableObject { var value=ScriptableObject.CreateInstance<T>(); fixtures.Add(value);return value; }
    static T Asset<T>(string path) where T:Object { var value=AssetDatabase.LoadAssetAtPath<T>(path); if(value==null)throw new Exception("Missing "+path);return value; }
    static FieldInfo Find(object value,string name) { for(var t=value.GetType();t!=null;t=t.BaseType){var f=t.GetField(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);if(f!=null)return f;}throw new MissingFieldException(name); }
    static object Field(object value,string name)=>Find(value,name).GetValue(value);
    static void Set(object value,string name,object field)=>Find(value,name).SetValue(value,field);
    static void Need(bool value,string message){ assertions++;if(!value)throw new InvalidOperationException(message); }
    static void Near(float actual,float expected,string message)=>Need(Mathf.Abs(actual-expected)<.005f,message+" ("+actual+"/"+expected+")");
    static void Finish(int code)
    {
        EditorApplication.update-=Tick;Application.logMessageReceived-=OnLog;
        Runtime?.CancelAttack();spawner?.ClearEnemies();
        foreach(var fixture in fixtures) if(fixture!=null)Object.DestroyImmediate(fixture);
        System.IO.Directory.CreateDirectory("Logs");
        System.IO.File.WriteAllText("Logs/IsaacBatch1-observations.json",JsonUtility.ToJson(new IsaacPairObservations{ExitCode=code,Assertions=assertions,Rows=pairObservations.ToArray()},true));
        Debug.Log("[IsaacBatch1] "+assertions+" assertions; exit "+code+".");
        BatchCheckGuard.Finish(Key,code);
    }
}
[Serializable] public sealed class IsaacPairObservations{public int ExitCode,Assertions;public IsaacPairObservation[] Rows;}
[Serializable] public sealed class IsaacPairObservation{public string A,B;public bool Reverse;public float SnapshotDamage,ExpectedFirstHit,ActualFirstHit;public int EmittedBodies,HitPackets;public long RootId;}
public sealed class IsaacBatch1Probe : CombatEffectDefinition
{
    public readonly List<State> Created = new();
    public override CombatEffectRuntime CreateRuntime(){var state=new State();Created.Add(state);return state;}
    public sealed class State : CombatEffectRuntime
    {
        public int Attacks,Emits;public long Root;
        public readonly List<long> Roots=new();public readonly List<CombatEvent> Hits=new();
        public override void OnAttack(CombatEvent evt){Attacks++;Root=evt.RootAttackId;}
        public override void OnEmit(CombatEvent evt){Emits++;Roots.Add(evt.RootAttackId);}
        public override void OnHit(CombatEvent evt)=>Hits.Add(evt);
    }
}
public sealed class IsaacBatch1ThrowEffect : CombatEffectDefinition
{public override CombatEffectRuntime CreateRuntime()=>throw new InvalidOperationException("Expected precommit failure.");}
public sealed class IsaacBatch1ThrowGrant : ItemAcquisitionGrantDefinition
{
    public override string GrantKind => "batch1-test-grant";
    public int Calls;
    public override void ApplyCommitted(in ItemAcquisitionContext context,ItemGrantReceipt receipt){Calls++;context.Owner.GetComponent<PlayerHealth>().Heal(10000);throw new InvalidOperationException("Postmutation notification fixture.");}
}
public sealed class IsaacBatch1OwnedGrant : ItemAcquisitionGrantDefinition
{
    public override string GrantKind=>"owned-defense-fixture";
    public int Calls;
    public bool FailDeactivation;
    public sealed class State{public IDisposable Token;public int Activations,Removals;}
    public override void ApplyCommitted(in ItemAcquisitionContext context,ItemGrantReceipt receipt){Calls++;receipt.OwnerState=new State();}
    public override void OnOwnershipChanged(in ItemAcquisitionContext context,ItemGrantReceipt receipt,ItemOwnershipChange change)
    {
        var state=(State)receipt.OwnerState;
        if(change==ItemOwnershipChange.Deactivated&&FailDeactivation)throw new InvalidOperationException("Expected cleanup retry fixture.");
        if(change==ItemOwnershipChange.Activated&&state.Token==null)
        {state.Activations++;state.Token=context.Owner.GetComponent<PlayerHealth>().RegisterDefense(context.SourceId,PlayerDefenseStage.ChanceBlock,attempt=>PlayerDefenseDecision.Block());}
        else if(change!=ItemOwnershipChange.Activated){state.Token?.Dispose();state.Token=null;if(change==ItemOwnershipChange.Removed)state.Removals++;}
    }
}
public sealed class IsaacLedgerReentryGrant : ItemAcquisitionGrantDefinition
{
    public int Mode;public bool FailCleanup=true;
    public bool FailRemove=true;
    public override string GrantKind=>"ledger-reentry";
    public sealed class State{public IDisposable Token;public int Activations,Removals;}
    public override void ApplyCommitted(in ItemAcquisitionContext context,ItemGrantReceipt receipt)
    {
        var state=new State();receipt.OwnerState=state;
        if(Mode==0)
        {
            state.Token=context.Owner.GetComponent<PlayerHealth>().RegisterDefense(context.SourceId,PlayerDefenseStage.ChanceBlock,attempt=>PlayerDefenseDecision.Block());
            context.Inventory.RemoveSource(context.SourceId);
        }
    }
    public override void OnOwnershipChanged(in ItemAcquisitionContext context,ItemGrantReceipt receipt,ItemOwnershipChange change)
    {
        var state=(State)receipt.OwnerState;
        if(change==ItemOwnershipChange.Activated)
        {
            state.Activations++;state.Token??=context.Owner.GetComponent<PlayerHealth>().RegisterDefense(context.SourceId,PlayerDefenseStage.ChanceBlock,attempt=>PlayerDefenseDecision.Block());
            if(Mode==2&&state.Activations==1){context.Inventory.RemoveSource(context.SourceId);throw new InvalidOperationException("Activation removed source then failed.");}
        }
        else if(change==ItemOwnershipChange.Deactivated)
        {
            if(Mode==1&&FailCleanup)throw new InvalidOperationException("Cleanup remains failed.");
            state.Token?.Dispose();state.Token=null;
        }
        else{if(Mode==3&&FailRemove)throw new InvalidOperationException("Final removal failed.");state.Removals++;if(Mode==0){state.Token?.Dispose();state.Token=null;}}
    }
}

