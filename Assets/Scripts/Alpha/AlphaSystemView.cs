using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// The canvas, pages, rows and buttons are saved in Gameplay.unity.
public sealed class AlphaSystemView : MonoBehaviour
{
    [SerializeField] private Canvas canvas;
    [SerializeField] private GameObject shopPage;
    [SerializeField] private GameObject settingsPage;
    [SerializeField] private GameObject inventoryPage;
    [SerializeField] private Text heading;
    [SerializeField] private Text coins;
    [SerializeField] private Button[] shopOffers;
    [SerializeField] private Button volumeButton;
    [SerializeField] private Text volumeLabel;
    [SerializeField] private Text errorLabel;
    [SerializeField] private Text statsLabel;
    [SerializeField] private Text[] itemRows;
    [SerializeField] private Text[] attackRows;
    [SerializeField] private Button backButton;
    [Header("Authored inventory browser")]
    [SerializeField] private Button inventoryPrevious;
    [SerializeField] private Button inventoryNext;
    [SerializeField] private Text inventoryPageLabel;
    [SerializeField] private Text inventoryDetails;
    [SerializeField] private ScrollRect inventoryDetailsScroll;
    [SerializeField] private Button[] inventoryRowButtons;

    private AlphaRunController controller;
    private PlayerItemInventory observedInventory;
    private string currentPage;
    private int inventoryPageIndex;
    private int inventoryPageCount;
    private string selectedDefinitionKey;
    private readonly List<ItemAcquisition> inventoryEntries = new();

    public void Initialize(AlphaRunController owner)
    {
        UnsubscribeInventory();
        currentPage = null;
        controller = owner;
        canvas.worldCamera = Camera.main;
        for (int i = 0; i < shopOffers.Length; i++)
        {
            int offer = i;
            shopOffers[i].onClick.AddListener(() => controller.Buy(offer));
        }
        volumeButton.onClick.AddListener(CycleVolume);
        backButton.onClick.AddListener(controller.ClosePage);
        gameObject.SetActive(false);
    }

    public void Show(string page)
    {
        if (page == "inventory" && currentPage != page)
        {
            inventoryPageIndex = 0;
            selectedDefinitionKey = null;
        }
        currentPage = page;
        gameObject.SetActive(true);
        shopPage.SetActive(page == "shop");
        settingsPage.SetActive(page == "settings");
        inventoryPage.SetActive(page == "inventory");
        heading.text = page == "shop" ? "피난처의 거래" : page == "settings" ? "설정과 조작" : "이번 원정의 장비";
        SubscribeInventory();
        Refresh(page);
    }

    public void Refresh(string page)
    {
        if (errorLabel != null)
        {
            errorLabel.text = AlphaSession.Profile.Error ?? "";
            errorLabel.gameObject.SetActive(!string.IsNullOrEmpty(errorLabel.text));
        }
        if (page == "shop")
        {
            coins.text = $"동전 {controller.Coins} · 각 물품은 한 번씩 구입할 수 있습니다.";
            for (int i = 0; i < shopOffers.Length; i++)
            {
                shopOffers[i].interactable = controller.CanBuy(i);
                var label = shopOffers[i].GetComponentInChildren<Text>(true);
                if (label != null)
                {
                    string text = label.text; int split = text.LastIndexOf('\n');
                    if (split >= 0) label.text = text.Substring(0, split) + "\n동전 " + controller.OfferPrice(i);
                }
            }
        }
        else if (page == "settings") volumeLabel.text = $"음량 {AlphaSession.Profile.Data.volume:P0}";
        else if (page == "inventory")
        {
            var run = controller.GetComponent<SurvivalRunController>();
            var player = run.Player;
            var stats = player.Stats;
            statsLabel.text = $"공격력 {stats.AttackPower:0.#}  ·  공격속도 {stats.AttackSpeed:0.##}  ·  행운 {stats.Luck:0}\n경험치 배율 {stats.ExperienceGainRate:0.##}  ·  탄속 배율 {stats.ProjectileSpeedMultiplier:0.##}";
            RefreshOwnedItems(player.GetComponent<PlayerItemInventory>());
        }
    }

    private void RefreshOwnedItems(PlayerItemInventory inventory)
    {
        // Both saved columns are one owned-item list. A mixed stat/attack acquisition
        // is one definition, rather than a duplicate row for each contribution kind.
        var rows = new List<Text>();
        AddRows(rows, itemRows);
        AddRows(rows, attackRows);
        inventoryEntries.Clear();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in inventory.Items)
            if (keys.Add(item.DefinitionKey)) inventoryEntries.Add(item);
        bool browser = inventoryPrevious != null && inventoryNext != null && inventoryPageLabel != null &&
            inventoryDetails != null && inventoryDetailsScroll != null && inventoryRowButtons != null && inventoryRowButtons.Length == rows.Count;
        inventoryPageCount = rows.Count > 0 ? (inventoryEntries.Count + rows.Count - 1) / rows.Count : 0;
        inventoryPageIndex = browser ? Mathf.Clamp(inventoryPageIndex, 0, Mathf.Max(0, inventoryPageCount - 1)) : 0;
        int start = inventoryPageIndex * rows.Count;
        ItemAcquisition selected = null;
        for (int i = start; i < Mathf.Min(start + rows.Count, inventoryEntries.Count); i++)
            if (inventoryEntries[i].DefinitionKey == selectedDefinitionKey) selected = inventoryEntries[i];
        if (selected == null && start < inventoryEntries.Count && rows.Count > 0) selected = inventoryEntries[start];
        selectedDefinitionKey = selected?.DefinitionKey;
        for (int i = 0; i < rows.Count; i++)
        {
            int index = start + i;
            bool available = index < inventoryEntries.Count;
            rows[i].gameObject.SetActive(available);
            if (available)
            {
                var item = inventoryEntries[index];
                rows[i].text = (browser && item.DefinitionKey == selectedDefinitionKey ? "▶ " : "") +
                    $"{ItemName(item)} ×{inventory.CountDefinition(item.DefinitionKey)}" + (browser ? "" : "   " + item.Description);
            }
            else rows[i].text = "";
            if (browser && inventoryRowButtons[i] != null) inventoryRowButtons[i].interactable = available;
        }
        heading.text = inventoryEntries.Count == 0 ? "이번 원정의 장비 · 보유 없음"
            : !browser && inventoryEntries.Count > rows.Count ? $"이번 원정의 장비 · {rows.Count}/{inventoryEntries.Count}종 표시"
            : "이번 원정의 장비";
        if (!browser) return; // Legacy scenes remain readable until the explicit additive authoring step.
        inventoryPageLabel.text = inventoryPageCount == 0 ? "0/0" : $"{inventoryPageIndex + 1}/{inventoryPageCount}";
        inventoryPrevious.interactable = inventoryPageIndex > 0;
        inventoryNext.interactable = inventoryPageIndex + 1 < inventoryPageCount;
        string detail = selected == null ? "보유한 아이템이 없습니다."
            : $"{ItemName(selected)} ×{inventory.CountDefinition(selected.DefinitionKey)}\n" +
                (string.IsNullOrWhiteSpace(ItemDescription(selected)) ? "설명이 등록되지 않았습니다." : ItemDescription(selected));
        if (inventoryDetails.text != detail)
        {
            inventoryDetails.text = detail;
            inventoryDetailsScroll.StopMovement();
            inventoryDetailsScroll.verticalNormalizedPosition = 1f;
        }
    }

    // Legacy attack pickups keep their authored title/description on the run reward.
    // Bind those saved values instead of losing the text when browsing old acquisitions.
    private RunReward LegacyReward(ItemAcquisition item)
    {
        if (item.Definition != null || item.LegacyAttack == null || controller == null) return null;
        var run = controller.GetComponent<SurvivalRunController>();
        if (run == null || run.Definition == null || run.Definition.treasures == null) return null;
        foreach (var reward in run.Definition.treasures)
            if (reward != null && reward.attack == item.LegacyAttack) return reward;
        return null;
    }
    private string ItemName(ItemAcquisition item)
    {
        string title = LegacyReward(item)?.title;
        if (!string.IsNullOrWhiteSpace(title)) return title;
        return string.IsNullOrWhiteSpace(item.DisplayName) ? item.DefinitionKey : item.DisplayName;
    }
    private string ItemDescription(ItemAcquisition item) =>
        string.IsNullOrWhiteSpace(item.Description) ? LegacyReward(item)?.description : item.Description;

    public void PreviousInventoryPage() => ChangeInventoryPage(-1);
    public void NextInventoryPage() => ChangeInventoryPage(1);
    private void ChangeInventoryPage(int direction)
    {
        if (!isActiveAndEnabled || currentPage != "inventory") return;
        int nextPage = Mathf.Clamp(inventoryPageIndex + direction, 0, Mathf.Max(0, inventoryPageCount - 1));
        if (nextPage == inventoryPageIndex) return;
        inventoryPageIndex = nextPage;
        selectedDefinitionKey = null;
        Refresh("inventory");
    }
    public void SelectInventoryRow(int row)
    {
        if (!isActiveAndEnabled || currentPage != "inventory" || row < 0 || inventoryRowButtons == null || row >= inventoryRowButtons.Length) return;
        int index = inventoryPageIndex * inventoryRowButtons.Length + row;
        if (index >= inventoryEntries.Count) return;
        selectedDefinitionKey = inventoryEntries[index].DefinitionKey;
        Refresh("inventory");
    }

    private static void AddRows(List<Text> rows, Text[] column)
    {
        if (column == null) return;
        foreach (var row in column) if (row != null && !rows.Contains(row)) rows.Add(row);
    }

    private void SubscribeInventory()
    {
        var run = controller != null ? controller.GetComponent<SurvivalRunController>() : null;
        var next = isActiveAndEnabled && (currentPage == "inventory" || currentPage == "shop") && run != null && run.Player != null
            ? run.Player.GetComponent<PlayerItemInventory>() : null;
        if (ReferenceEquals(observedInventory, next)) return;
        UnsubscribeInventory();
        observedInventory = next;
        if (observedInventory != null) observedInventory.Changed += OnInventoryChanged;
    }

    private void UnsubscribeInventory()
    {
        if (!ReferenceEquals(observedInventory, null)) observedInventory.Changed -= OnInventoryChanged;
        observedInventory = null;
    }

    private void OnInventoryChanged()
    {
        if (isActiveAndEnabled && (currentPage == "inventory" || currentPage == "shop")) Refresh(currentPage);
    }
    private void OnEnable()
    {
        SubscribeInventory();
        if (observedInventory != null) Refresh(currentPage);
    }
    private void OnDisable() => UnsubscribeInventory();
    private void OnDestroy() => UnsubscribeInventory();

    public void Hide()
    {
        currentPage = null;
        UnsubscribeInventory();
        gameObject.SetActive(false);
    }

    private void CycleVolume()
    {
        var profile = AlphaSession.Profile;
        float previous = profile.Data.volume;
        profile.Data.volume = previous >= 0.99f ? 0 : Mathf.Min(1f, previous + 0.2f);
        if (!profile.Save()) profile.Data.volume = previous;
        AlphaSession.ApplySettings();
        Refresh("settings");
    }
}
