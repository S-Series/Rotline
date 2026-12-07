using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(PlayerCharacter))]
[RequireComponent(typeof(PlayerActionController))]
[RequireComponent(typeof(PlayerModeController))]
public sealed class PlayerCombatController : MonoBehaviour
{
    [Header("Weapon")]
    [SerializeField]
    private WeaponAttackDefinition equippedWeapon;

    [SerializeField]
    private LayerMask enemyLayers = ~0;

    [Header("References")]
    [SerializeField]
    private Camera gameplayCamera;

    [Header("Attack Effects")]
    [SerializeField]
    private List<AttackEffectDefinition> startingEffects = new();

    [SerializeField]
    private AttackEffectDefinition debugRelic;

    private readonly List<AttackEffectDefinition> equippedEffects = new();
    [SerializeField] private List<AttackRecipeModifier> startingAttackItems = new();
    private readonly Dictionary<AttackRecipeModifier, int> attackItems = new();
    private readonly List<CombatEffectDefinition> itemCombatEffects = new();
    private readonly Dictionary<CombatEffectDefinition, int> itemEffectStacks = new();
    internal IReadOnlyList<AttackRecipeModifier> StartingAttackItems => startingAttackItems;
    internal IReadOnlyList<AttackEffectDefinition> StartingEffects => startingEffects;
    // Counts describe contributions, not automatic amplification of unique effect runtimes.
    public IReadOnlyDictionary<CombatEffectDefinition, int> ItemEffectStacks => new System.Collections.ObjectModel.ReadOnlyDictionary<CombatEffectDefinition, int>(itemEffectStacks);
    private AttackEffectDefinition[] effectSnapshot = System.Array.Empty<AttackEffectDefinition>();
    private AttackEffectDefinition[] currentAttackEffects = System.Array.Empty<AttackEffectDefinition>();
    private float nextAttackTime;
    private readonly List<AttackProjectile> effectProjectiles = new();

    private PlayerCharacter character;
    private PlayerActionController actionController;
    private PlayerModeController modeController;
    private InputReader inputReader;
    private SurvivalRunController run;

    private WeaponAttackRuntime weaponRuntime;
    private AttackRecipe currentRecipe;
    private CombatEffectStateStore effectStates;

    private bool started;
    public bool HasModularAttack => equippedWeapon != null && ResolveItemRecipe(equippedWeapon, attackItems, itemCombatEffects).shape != null;
    public bool IsCharging => weaponRuntime != null && weaponRuntime.IsCharging;
    public event System.Action<AttackEmissionBundle> EmissionBundleReady;
    private void OnEmissionBundle(AttackEmissionBundle bundle) => EmissionBundleReady?.Invoke(bundle);
    public bool IsUserCharging => IsCharging && weaponRuntime.RequiresChargeInput;
    public float PreviewRange
    {
        get
        {
            if (character == null || character.Stats == null) return 0f;
            float range = character.Stats.AttackRange;
            if (equippedWeapon == null) return range;
            var recipe = currentRecipe;
            if (recipe == null) return range;
            if (recipe.shape == null && equippedWeapon != null)
                return range * recipe.radius / Mathf.Max(.01f, equippedWeapon.BaseRecipe.radius);
            if (recipe.shape != null && recipe.trajectory is LinearTrajectoryDefinition)
                return Mathf.Max(range, recipe.speed * character.Stats.ProjectileSpeedMultiplier * recipe.lifetime + recipe.radius);
            return range;
        }
    }
    public event System.Action<AttackSnapshot> AttackFeedback;
    public float CapturePassiveAttackDamage()
    {
        var recipe = equippedWeapon != null ? ResolveItemRecipe(equippedWeapon, attackItems, itemCombatEffects) : null;
        return (character.Stats.AttackPower + (recipe?.flatDamageBonus ?? 0)) * (recipe?.damageMultiplier ?? 1) *
            (GetComponent<IsaacPassiveRuntime>()?.OutgoingDamageMultiplier ?? 1) + (recipe?.postDamageBonus ?? 0);
    }
    public int CountAttackItem(AttackRecipeModifier item) => item != null && attackItems.TryGetValue(item, out int count) ? count : 0;


    private void Awake()
    {
        if (AlphaSession.Active) equippedWeapon = AlphaSession.Catalog.weapons[Mathf.Clamp(AlphaSession.CharacterIndex, 0, AlphaSession.Catalog.weapons.Length - 1)];
        character = GetComponent<PlayerCharacter>();

        actionController =
            GetComponent<PlayerActionController>();

        modeController =
            GetComponent<PlayerModeController>();

        // PlayerItemInventory.Start imports the saved starting lists after every Awake has initialized stats.
    }


    private void OnEnable()
    {
        actionController.PrimaryStarted += OnPrimaryStarted;
        actionController.PrimaryHeld += OnPrimaryHeld;
        actionController.PrimaryReleased += OnPrimaryReleased;
        actionController.PrimaryCanceled += OnPrimaryCanceled;

        modeController.ModeChanged += OnModeChanged;

        // Start는 최초 1회만 실행된다.
        // 재활성화했을 때도 무기를 다시 장착한다.
        if (started)
        {
            CreateRuntime();
        }
    }


    private void Start()
    {
        inputReader = AppRoot.Instance.Input;
        run = FindFirstObjectByType<SurvivalRunController>();

        if (gameplayCamera == null)
        {
            gameplayCamera = Camera.main;
        }

        started = true;

        CreateRuntime();
    }


    private void Update()
    {
        if (Time.deltaTime <= 0f || (run != null && !run.IsRunning)) return;
        weaponRuntime?.Tick(Time.deltaTime);
        if (modeController.IsMode(PlayerMode.Combat) && weaponRuntime != null && !weaponRuntime.RequiresChargeInput)
            OnPrimary(PlayerMode.Combat, 3);
        effectProjectiles.RemoveAll(projectile => projectile == null);
    }


    private void FixedUpdate()
    {
        weaponRuntime?.FixedTick();
    }


    private void OnPrimaryStarted(PlayerMode mode) => OnPrimary(mode, 0);
    private void OnPrimaryHeld(PlayerMode mode) => OnPrimary(mode, 1);
    private void OnPrimaryReleased(PlayerMode mode) => OnPrimary(mode, 2);

    private void OnPrimary(PlayerMode mode, int phase)
    {
        if (!isActiveAndEnabled || Time.deltaTime <= 0f || (run != null && !run.IsRunning))
            return;

        if (mode != PlayerMode.Combat)
            return;

        // 입력 이벤트의 mode와 현재 모드가 일치하는지
        // 한 번 더 확인한다.
        if (!modeController.IsMode(PlayerMode.Combat))
            return;

        if (inputReader == null ||
            gameplayCamera == null)
        {
            return;
        }

        CreateRuntime();

        if (weaponRuntime == null)
            return;
        // Mouse edges are reserved for charge actions. Normal attacks run automatically.
        if ((phase == 3) == weaponRuntime.RequiresChargeInput) return;

        Vector2 origin = transform.position;

        Vector2 cursor = inputReader.AimPosition;

        float cameraDepth = Mathf.Abs(
            gameplayCamera.transform.position.z -
            transform.position.z
        );

        Vector2 worldCursor =
            gameplayCamera.ScreenToWorldPoint(
                new Vector3(
                    cursor.x,
                    cursor.y,
                    cameraDepth
                )
            );

        Vector2 direction = worldCursor - origin;
        weaponRuntime.SetAimPoint(worldCursor);

        var passive = GetComponent<IsaacPassiveRuntime>();
        if (passive != null && passive.SuppressMainActions)
        {
            if (phase == 0 && weaponRuntime.CanBeginChargeInput && direction.sqrMagnitude > .0001f)
                passive.NotifyValidChargeStart();
            else return;
        }

        if (!weaponRuntime.IsAttacking && !weaponRuntime.IsCharging)
            currentAttackEffects = effectSnapshot;
        if (phase == 3)
        {
            weaponRuntime.PrimaryStarted(direction);
            weaponRuntime.PrimaryHeld(direction);
        }
        else if (phase == 0) weaponRuntime.PrimaryStarted(direction);
        else if (phase == 1) weaponRuntime.PrimaryHeld(direction);
        else weaponRuntime.PrimaryReleased(direction);
    }


    private void OnPrimaryCanceled(PlayerMode mode)
    {
        if (mode != PlayerMode.Combat)
            return;

        CancelCombat();
    }


    private void OnModeChanged(PlayerMode mode)
    {
        // 좌클릭을 이미 놓았어도 공격 후딜레이가
        // 남아 있을 수 있으므로 모드 자체를 확인한다.
        if (mode != PlayerMode.Combat)
        {
            CancelCombat();
        }
    }

    // Death, stun, run end and other interruptions can share this cleanup path.
    public void CancelCombat()
    {
        weaponRuntime?.CancelAttack();
        ClearEffectProjectiles();
    }


    private void CreateRuntime()
    {
        if (!isActiveAndEnabled)
            return;

        if (weaponRuntime != null ||
            equippedWeapon == null ||
            character.Stats == null)
        {
            return;
        }

        effectStates ??= new CombatEffectStateStore();
        currentRecipe = ResolveItemRecipe(equippedWeapon, attackItems, itemCombatEffects);
        using var sources = effectStates.PrepareSources(transform, Contributions(currentRecipe, itemEffectStacks));
        weaponRuntime = equippedWeapon.CreateRuntime(
            character.Stats,
            transform,
            enemyLayers,
            currentRecipe,
            effectStates
        );

        if (weaponRuntime != null)
        {
            weaponRuntime.NextAttackTime = nextAttackTime;
            weaponRuntime.EmissionBundleReady += OnEmissionBundle;
            weaponRuntime.AttackActiveStarted +=
                OnAttackActiveStarted;
            sources.Commit();
        }
    }


    // 유물 획득
    public bool EquipEffect(AttackEffectDefinition effect)
    {
        var inventory = GetComponent<PlayerItemInventory>();
        return inventory != null && inventory.AddEffect(effect);
    }


    // 유물 제거
    public bool UnequipEffect(AttackEffectDefinition effect)
    {
        var inventory = GetComponent<PlayerItemInventory>();
        return inventory != null && inventory.RemoveEffect(effect);
    }

    public bool EquipAttackItem(AttackRecipeModifier item)
    {
        var inventory = GetComponent<PlayerItemInventory>();
        return inventory != null && inventory.AddAttackItem(item);
    }

    public bool UnequipAttackItem(AttackRecipeModifier item)
    {
        var inventory = GetComponent<PlayerItemInventory>();
        return inventory != null && inventory.RemoveAttackItem(item);
    }

    public void EquipWeapon(WeaponAttackDefinition weapon)
    {
        if (equippedWeapon == weapon) return;
        var inventory = GetComponent<PlayerItemInventory>();
        using var change = character.Stats.BeginChange();
        using var prepared = new PreparedItemLoadout(this, inventory != null && inventory.isActiveAndEnabled ? inventory.Items : System.Array.Empty<ItemAcquisition>(), weapon);
        prepared.Commit();
        change.Commit();
    }

    internal PreparedItemLoadout PrepareItemLoadout(IReadOnlyList<ItemAcquisition> sources) => new(this, sources, equippedWeapon);

    // Structural compatibility only: never prepares a runtime, activates effects or changes ownership/stats.
    public bool SupportsAttackRecipe(IReadOnlyDictionary<AttackRecipeModifier, int> contributions)
    {
        if (equippedWeapon == null) return contributions == null || contributions.Count == 0;
        try
        {
            if (contributions != null) foreach (var pair in contributions)
                if (pair.Key == null || pair.Value <= 0 || pair.Value > pair.Key.MaximumStacks) return false;
            var resolved = equippedWeapon.ResolveRecipe(contributions);
            if (resolved.shape != null) return true;
            return equippedWeapon.Motion != null && equippedWeapon.HitboxPrefab != null &&
                equippedWeapon.HitboxPrefab.GetComponent<AttackHitbox>() != null &&
                equippedWeapon.HitboxPrefab.GetComponent<Collider2D>() != null;
        }
        catch (System.Exception) { return false; }
    }

    private static AttackRecipe ResolveItemRecipe(WeaponAttackDefinition weapon, IReadOnlyDictionary<AttackRecipeModifier, int> attacks, IReadOnlyList<CombatEffectDefinition> effects)
    {
        if (weapon == null) return null;
        var recipe = weapon.ResolveRecipe(attacks);
        foreach (var effect in effects) if (effect != null && !recipe.effects.Contains(effect)) recipe.effects.Add(effect);
        return recipe;
    }
    private static Dictionary<CombatEffectDefinition, int> Contributions(AttackRecipe recipe, IReadOnlyDictionary<CombatEffectDefinition, int> counts)
    {
        var result = new Dictionary<CombatEffectDefinition, int>();
        foreach (var pair in counts) result.Add(pair.Key, pair.Value);
        if (recipe != null) foreach (var effect in recipe.effects)
            if (effect != null && !result.ContainsKey(effect)) result.Add(effect, 1);
        return result;
    }

    // Prepared under the same stat transaction as the owning acquisition. No observers run yet.
    internal sealed class PreparedItemLoadout : System.IDisposable
    {
        private PlayerCombatController owner;
        private readonly WeaponAttackDefinition weapon;
        private readonly Dictionary<AttackRecipeModifier, int> attacks = new();
        private readonly Dictionary<CombatEffectDefinition, int> stacks = new();
        private readonly List<CombatEffectDefinition> effects = new();
        private readonly List<AttackEffectDefinition> legacyEffects = new();
        private readonly AttackRecipe recipe;
        private readonly bool rebuild;
        private WeaponAttackRuntime candidate;
        private readonly CombatEffectStateStore.PreparedSources sourceUpdate;
        internal PreparedItemLoadout(PlayerCombatController owner, IReadOnlyList<ItemAcquisition> sources, WeaponAttackDefinition weapon)
        {
            this.owner = owner; this.weapon = weapon;
            if (!owner.character.Stats.HasOpenTransaction) throw new System.InvalidOperationException("Loadout preparation needs a stat transaction.");
            var ids = new Dictionary<string, AttackRecipeModifier>(System.StringComparer.Ordinal);
            var orderedSources = new List<ItemAcquisition>(sources);
            orderedSources.Sort((a, b) => System.StringComparer.Ordinal.Compare(a.DefinitionKey, b.DefinitionKey));
            foreach (var source in orderedSources)
            {
                foreach (var attack in source.AttackModifiers)
                {
                    if (attack == null || string.IsNullOrWhiteSpace(attack.Id)) throw new System.ArgumentException("Attack items need non-empty IDs.");
                    if (ids.TryGetValue(attack.Id, out var other) && other != attack) throw new System.ArgumentException("Attack IDs must identify one definition.");
                    ids[attack.Id] = attack;
                    attacks.TryGetValue(attack, out int count);
                    if (++count > attack.MaximumStacks) throw new System.InvalidOperationException("Attack stack limit reached: " + attack.Id);
                    attacks[attack] = count;
                    var seen = new HashSet<CombatEffectDefinition>();
                    foreach (var effect in attack.Effects) if (effect != null && seen.Add(effect)) AddStack(effect);
                }
                var direct = new HashSet<CombatEffectDefinition>();
                foreach (var effect in source.CombatEffects)
                    if (effect != null && direct.Add(effect)) { AddStack(effect); if (!effects.Contains(effect)) effects.Add(effect); }
                foreach (var effect in source.AttackEffects) if (effect != null && !legacyEffects.Contains(effect)) legacyEffects.Add(effect);
            }
            recipe = ResolveItemRecipe(weapon, attacks, effects);
            rebuild = weapon != owner.equippedWeapon || !SameCounts(attacks, owner.attackItems) ||
                !SameList(effects, owner.itemCombatEffects) || !SameList(legacyEffects, owner.equippedEffects);
            if (rebuild) owner.weaponRuntime?.StageModifierRemoval();
            if (rebuild && owner.started && owner.isActiveAndEnabled && weapon != null)
            {
                owner.effectStates ??= new CombatEffectStateStore();
                candidate = weapon.CreateRuntime(owner.character.Stats, owner.transform, owner.enemyLayers, recipe, owner.effectStates);
                if (candidate == null) throw new System.InvalidOperationException("Weapon returned no runtime.");
                candidate.NextAttackTime = Mathf.Max(owner.nextAttackTime, owner.weaponRuntime?.NextAttackTime ?? 0f);
            }
            try
            {
                owner.effectStates ??= new CombatEffectStateStore();
                sourceUpdate = owner.effectStates.PrepareSources(owner.transform, owner.isActiveAndEnabled
                    ? Contributions(recipe, stacks) : new Dictionary<CombatEffectDefinition, int>());
            }
            catch { candidate?.Dispose(); candidate = null; throw; }
        }
        private void AddStack(CombatEffectDefinition effect) { stacks.TryGetValue(effect, out int count); stacks[effect] = count + 1; }
        private static bool SameCounts(Dictionary<AttackRecipeModifier, int> a, Dictionary<AttackRecipeModifier, int> b)
        { if (a.Count != b.Count) return false; foreach (var entry in a) if (!b.TryGetValue(entry.Key, out int value) || value != entry.Value) return false; return true; }
        private static bool SameList<T>(List<T> a, List<T> b)
        { if (a.Count != b.Count) return false; for (int i = 0; i < a.Count; i++) if (!System.Collections.Generic.EqualityComparer<T>.Default.Equals(a[i], b[i])) return false; return true; }
        internal void Commit()
        {
            if (owner == null) throw new System.ObjectDisposedException(nameof(PreparedItemLoadout));
            if (rebuild) owner.StopRuntime();
            owner.equippedWeapon = weapon;
            owner.attackItems.Clear(); foreach (var entry in attacks) owner.attackItems.Add(entry.Key, entry.Value);
            owner.itemCombatEffects.Clear(); owner.itemCombatEffects.AddRange(effects);
            owner.itemEffectStacks.Clear(); foreach (var entry in stacks) owner.itemEffectStacks.Add(entry.Key, entry.Value);
            owner.equippedEffects.Clear(); owner.equippedEffects.AddRange(legacyEffects);
            owner.effectSnapshot = legacyEffects.ToArray();
            owner.currentRecipe = recipe;
            if (rebuild)
            {
                owner.weaponRuntime = candidate;
                if (candidate != null) { candidate.AttackActiveStarted += owner.OnAttackActiveStarted;candidate.EmissionBundleReady += owner.OnEmissionBundle; }
                candidate = null;
            }
            sourceUpdate.Commit();
            owner = null;
        }
        public void Dispose() { candidate?.Dispose(); sourceUpdate?.Dispose(); candidate = null; owner = null; }
    }


    // 공격이 실제 활성화된 순간 발동한다.
    private void OnAttackActiveStarted(AttackSnapshot attack)
    {
        if (!isActiveAndEnabled)
            return;

        if (character.Stats == null)
            return;

        WeaponAttackRuntime sourceRuntime = weaponRuntime;
        AttackFeedback?.Invoke(attack);
        if (!isActiveAndEnabled || weaponRuntime != sourceRuntime || sourceRuntime == null || !sourceRuntime.IsAttacking) return;

        var context = new AttackEffectContext(
            attack,
            transform,
            enemyLayers,
            attack.ProjectileSpeedMultiplier,
            projectile =>
            {
                if (!isActiveAndEnabled || weaponRuntime != sourceRuntime) projectile.Finish();
                else effectProjectiles.Add(projectile);
            },
            sourceRuntime.CreateProjectileAttack
        );

        // 효과 실행 도중 장착 목록이 바뀌어도
        // 이번 공격의 효과 목록은 유지한다.
        AttackEffectDefinition[] effects =
            currentAttackEffects;

        foreach (AttackEffectDefinition effect in effects)
        {
            // 앞선 효과가 전투를 종료하거나
            // 컴포넌트를 비활성화했을 수 있다.
            if (!isActiveAndEnabled ||
                weaponRuntime != sourceRuntime ||
                !sourceRuntime.IsAttacking)
            {
                break;
            }

            if (effect != null)
            {
                effect.OnAttack(in context);
            }
        }
    }


    [ContextMenu("Debug/Pick Up Relic (Play Mode)")]
    private void DebugPickupRelic()
    {
        if (!Application.isPlaying)
            return;

        bool success = EquipEffect(debugRelic);

        Debug.Log(
            $"[Relic] Equipped={success}, " +
            $"Relic={debugRelic?.name}",
            this
        );
    }


    [ContextMenu("Debug/Remove Relic (Play Mode)")]
    private void DebugRemoveRelic()
    {
        if (!Application.isPlaying)
            return;

        bool success = UnequipEffect(debugRelic);

        Debug.Log(
            $"[Relic] Removed={success}, " +
            $"Relic={debugRelic?.name}",
            this
        );
    }


    private void OnDisable()
    {
        actionController.PrimaryStarted -= OnPrimaryStarted;
        actionController.PrimaryHeld -= OnPrimaryHeld;
        actionController.PrimaryReleased -= OnPrimaryReleased;
        actionController.PrimaryCanceled -= OnPrimaryCanceled;

        modeController.ModeChanged -= OnModeChanged;

        StopRuntime();
        effectStates?.Dispose();
        effectStates = null;
    }


    private void OnDestroy()
    {
        StopRuntime();
        effectStates?.Dispose();
        effectStates = null;
    }


    private void StopRuntime()
    {
        ClearEffectProjectiles();
        if (weaponRuntime == null)
            return;

        // 이벤트를 먼저 해제해 Dispose 도중
        // 이 컨트롤러로 콜백이 들어오지 않게 한다.
        WeaponAttackRuntime runtime = weaponRuntime;
        nextAttackTime = Mathf.Max(nextAttackTime, runtime.NextAttackTime);

        weaponRuntime = null;

        runtime.AttackActiveStarted -=
            OnAttackActiveStarted;

        // 진행 중인 공격을 먼저 취소하고
        // 무기 자체를 정리한다.
        runtime.Dispose();
    }

    private void ClearEffectProjectiles()
    {
        foreach (var projectile in effectProjectiles)
            if (projectile != null) projectile.Finish();
        effectProjectiles.Clear();
    }
}
