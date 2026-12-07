using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// Binds the saved ItemTest scene to the same inventory used by gameplay.
[DefaultExecutionOrder(-80)]
public sealed class ItemTestPanel : MonoBehaviour
{
    [SerializeField] private SurvivalRunDefinition source;
    [SerializeField] private PlayerItemInventory inventory;
    [SerializeField] private PlayerCombatController combat;
    [SerializeField] private PlayerHealth health;
    [SerializeField] private SpawnDirector spawner;
    [SerializeField] private EnemyDefinition enemy;
    [SerializeField] private Transform spawnPoint;
    [SerializeField] private AlphaHostileShots hostileShots;
    [SerializeField] private InputField search;
    [SerializeField] private Button[] rows;
    [SerializeField] private Text[] rowLabels;
    [SerializeField] private Button previous, next, acquire, remove, clear;
    [SerializeField] private Text pageLabel, filterLabel, selection, description, itemStatus, liveStats, damageStatus;

    private readonly List<RunReward> catalog = new();
    private readonly List<RunReward> matches = new();
    private readonly Dictionary<ItemDefinition, string> englishNames = new();
    private RunReward selected;
    private PlayerStats stats;
    private InputReader input;
    private int page;
    private bool ownedOnly, searchFocused;
    private float nextStatsRefresh;

    private void Start()
    {
        input = AppRoot.Instance.Input;
        stats = inventory.GetComponent<PlayerStats>();
        foreach (var item in source.levelRewards)
            if (item != null) AddEntry(new RunReward { item = item, title = item.DisplayName, description = item.Description });
        foreach (var reward in source.treasures) AddEntry(reward);
        if (source.itemCatalog != null)
            foreach (var entry in source.itemCatalog.Entries)
            {
                if (entry?.item == null) continue;
                englishNames[entry.item] = entry.originalEnglishName;
                AddEntry(entry.Reward());
            }
        catalog.Sort((left, right) => string.Compare(Title(left), Title(right), StringComparison.OrdinalIgnoreCase));
        Filter(search.text);
    }

    private void Update()
    {
        if (searchFocused != search.isFocused)
        {
            searchFocused = search.isFocused;
            if (searchFocused) inventory.GetComponent<PlayerActionController>().CancelPrimary();
            input.SetGameplayEnabled(!searchFocused);
        }

        if (Time.unscaledTime < nextStatsRefresh) return;
        nextStatsRefresh = Time.unscaledTime + 0.15f;
        liveStats.text = $"체력 {health.Current:0.##}/{health.Maximum:0.##}   ·   이동 {stats.MoveSpeed:0.##}   ·   행운 {stats.Luck:0.##}\n" +
            $"공격력 {combat.CapturePassiveAttackDamage():0.##}   ·   공속 {stats.AttackSpeed:0.##}   ·   탄속 ×{stats.ProjectileSpeedMultiplier:0.##}\n" +
            $"경험치 ×{stats.ExperienceGainRate:0.##}   ·   적 {spawner.ActiveCount}";
    }

    private void OnEnable()
    {
        spawner.SuspendSpawning = true;
        inventory.Changed += RefreshMatches;
        health.DamageResolved += ShowDamage;
    }

    private void OnDisable()
    {
        inventory.Changed -= RefreshMatches;
        health.DamageResolved -= ShowDamage;
        if (searchFocused && input != null) input.SetGameplayEnabled(true);
        searchFocused = false;
    }

    private void AddEntry(RunReward reward)
    {
        if (reward == null || (reward.item == null && reward.attack == null)) return;
        if (!catalog.Exists(entry => entry.item == reward.item && entry.attack == reward.attack)) catalog.Add(reward);
    }

    private static string Title(RunReward reward) => string.IsNullOrWhiteSpace(reward.title)
        ? (reward.item != null ? reward.item.name : reward.attack.name)
        : reward.title;

    private static string Id(RunReward reward) => reward.item != null ? reward.item.Id : reward.attack.Id;

    private static bool Owns(RunReward reward, ItemAcquisition acquisition) =>
        acquisition.Definition == reward.item && acquisition.LegacyAttack == reward.attack && acquisition.LegacyEffect == null;

    private int Count(RunReward reward)
    {
        int count = 0;
        foreach (var acquisition in inventory.Items)
            if (Owns(reward, acquisition)) count++;
        return count;
    }

    public void Filter(string _)
    {
        page = 0;
        RefreshMatches();
    }

    public void ToggleOwned()
    {
        ownedOnly = !ownedOnly;
        Filter(search.text);
    }

    private void RefreshMatches()
    {
        string query = search.text.Trim();
        matches.Clear();
        foreach (var reward in catalog)
        {
            if (ownedOnly && Count(reward) == 0) continue;
            if (Contains(Title(reward), query) || Contains(Id(reward), query) ||
                (reward.item != null && englishNames.TryGetValue(reward.item, out string english) && Contains(english, query)))
                matches.Add(reward);
        }

        int pages = Mathf.Max(1, (matches.Count + rows.Length - 1) / rows.Length);
        page = Mathf.Clamp(page, 0, pages - 1);
        int first = page * rows.Length;
        int end = Mathf.Min(first + rows.Length, matches.Count);
        int selectedIndex = matches.IndexOf(selected);
        if (selectedIndex < first || selectedIndex >= end) selected = first < end ? matches[first] : null;
        for (int i = 0; i < rows.Length; i++)
        {
            int index = first + i;
            rows[i].gameObject.SetActive(index < end);
            if (index >= end) continue;
            var reward = matches[index];
            int count = Count(reward);
            rowLabels[i].text = (reward == selected ? "▶  " : "     ") + Title(reward) + (count > 0 ? $"  ×{count}" : "");
        }
        pageLabel.text = $"{page + 1} / {pages}   ·   {matches.Count}개";
        filterLabel.text = ownedOnly ? "보유만 표시 중" : "보유만 보기";
        previous.interactable = page > 0;
        next.interactable = page + 1 < pages;
        acquire.interactable = selected != null;
        remove.interactable = selected != null && Count(selected) > 0;
        clear.interactable = inventory.ItemCount > 0;
        selection.text = selected == null ? "검색 결과가 없습니다" : $"{Title(selected)}   ·   보유 {Count(selected)}개";
        description.text = selected == null ? "" : $"{Id(selected)}\n{selected.description}";
    }

    private static bool Contains(string text, string query) => text != null && text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;

    public void PreviousPage() { page--; RefreshMatches(); }
    public void NextPage() { page++; RefreshMatches(); }

    public void SelectRow(int row)
    {
        int index = page * rows.Length + row;
        if (row < 0 || row >= rows.Length || index >= matches.Count) return;
        selected = matches[index];
        itemStatus.text = "";
        RefreshMatches();
    }

    public void Acquire()
    {
        var reward = selected;
        if (reward == null) return;
        if (!inventory.TryAcquire(reward.item, reward.attack, out var acquisition))
        {
            itemStatus.text = $"획득 실패 · {inventory.Error}";
            return;
        }
        itemStatus.text = $"획득 · {Title(reward)} ×{Count(reward)}";
        foreach (var receipt in inventory.GrantReceipts)
            if (receipt.SourceId == acquisition.SourceId && (receipt.Status != ItemGrantStatus.Delivered || receipt.PendingOwnershipChange.HasValue))
            {
                itemStatus.text = $"획득 후 효과 처리 오류 · {receipt.Definition.GrantKind}";
                break;
            }
    }

    public void Remove()
    {
        var reward = selected;
        if (reward == null) return;
        var owned = inventory.Items;
        for (int i = owned.Count - 1; i >= 0; i--)
        {
            if (!Owns(reward, owned[i])) continue;
            bool removed = inventory.RemoveSource(owned[i].SourceId);
            itemStatus.text = removed
                ? $"제거 · {Title(reward)} ×{Count(reward)}" + CleanupWarning()
                : $"제거 실패 · {inventory.Error}";
            return;
        }
    }

    public void ClearInventory()
    {
        var owned = new List<ItemAcquisition>(inventory.Items);
        for (int i = owned.Count - 1; i >= 0; i--)
            if (!inventory.RemoveSource(owned[i].SourceId))
            {
                itemStatus.text = $"제거 중단 · 남은 아이템 {inventory.ItemCount}개 · {inventory.Error}";
                return;
            }
        itemStatus.text = "보유 아이템을 모두 제거했습니다" + CleanupWarning();
    }

    private string CleanupWarning() => inventory.GrantCleanupPending ? " · 일부 효과의 해제 대기 중" : "";

    public void SpawnEnemy()
    {
        if (spawner.ActiveCount >= 16) return;
        var spawned = spawner.SpawnSpecific(enemy, spawnPoint.position);
        if (spawned != null) spawned.GetComponent<AlphaEnemyPresentation>()?.Apply(enemy);
    }

    public void FireHostileShot()
    {
        Vector2 target = health.transform.position;
        Vector2 position = spawnPoint.position;
        if ((position - target).sqrMagnitude < 1f) position += Vector2.left * 3f;
        hostileShots.Fire(position, target - position, 6f, 10f);
    }

    public void ClearTargets()
    {
        spawner.ClearEnemies();
        hostileShots.Clear();
    }

    public void TestExplosion() => health.TakeDamage(new PlayerDamageContext(10f, PlayerDamageKind.Environment,
        tags: PlayerDamageTags.Explosion));

    public void Heal() => health.Heal(health.Maximum);

    private void ShowDamage(PlayerDamageResult result) => damageStatus.text = result.Revived
        ? $"최근 피격 · 부활 · 체력 {result.HealthAfter:0.##}"
        : $"최근 피격 · {result.Status} · 체력 피해 {result.HealthDamage:0.##} · 흡수 {result.AbsorbedDamage:0.##}";
}
