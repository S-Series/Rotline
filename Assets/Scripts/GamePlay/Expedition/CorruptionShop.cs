using System;
using System.Collections.Generic;
using UnityEngine;

// The fixed-location shop of the corruption expedition. Time keeps running while it is open.
// The keeper restocks on a hidden timer, each slot rolls an item quality, destroyed cores raise the odds of better goods,
// and deposited coins unlock permanent shop upgrades. See Docs/CorruptionExpedition.md.
[RequireComponent(typeof(ExpeditionRun), typeof(SurvivalRunController), typeof(AlphaRunController))]
[DisallowMultipleComponent]
public sealed class CorruptionShop : MonoBehaviour
{
    public sealed class Offer
    {
        public RunReward Reward; // null sells healing
        public int Quality;
        public int Price;
        public bool Sold;
        public string Title => Reward == null ? "응급 치료" : Reward.title;
    }

    [SerializeField] private CorruptionShopView view;
    [Header("Display")]
    [SerializeField, Range(1, 5)] private int baseSlots = 4;

    [SerializeField, Min(0)] private int healPrice = 8;
    [SerializeField, Min(0)] private float healAmount = 30f;
    [Header("Quality (index = ItemDefinition.Quality)")]
    [SerializeField] private float[] qualityOdds = { 70, 20, 5, 3, 1.5f, 0.5f }; // relative weights of one slot's roll
    [SerializeField] private int[] qualityPrices = { 8, 12, 18, 26, 36, 50 };
    [SerializeField, Range(0, ItemDefinition.MaximumQuality)] private int attackRewardQuality = 2; // attack-only rewards carry no item
    [Tooltip("Each destroyed core multiplies the odds of quality 1 and above by this much more.")]
    [SerializeField, Min(0)] private float oddsBoostPerCore = 0.1f;
    [SerializeField, Min(0)] private float maximumCoreBoost = 1.5f;
    [Header("Refresh")]
    [SerializeField, Min(1)] private float keeperRefreshMinimum = 180f;
    [SerializeField, Min(1)] private float keeperRefreshMaximum = 360f;
    [SerializeField, Min(0)] private int refreshCost = 100;
    [Header("Investment (cumulative deposits, kept across runs)")]
    [SerializeField, Min(1)] private int investStep = 10;
    [SerializeField, Min(0)] private int qualityUnlock = 30; // stocks lockedQuality and above
    [SerializeField, Range(1, ItemDefinition.MaximumQuality)] private int lockedQuality = 4;
    [SerializeField, Min(0)] private int startCoinsUnlock = 80;
    [SerializeField, Min(0)] private int startCoins = 10;
    [SerializeField, Min(0)] private int extraSlotUnlock = 150;
    [SerializeField, Min(0)] private int betterOddsUnlock = 250;
    [SerializeField, Min(0)] private float betterOddsBoost = 0.5f;
    [SerializeField, Min(0)] private int freeRefreshUnlock = 400;

    private readonly List<Offer> offers = new();
    private readonly List<RunReward> candidates = new();
    private ExpeditionRun run;
    private SurvivalRunController survival;
    private AlphaRunController wallet;
    private CorruptionExpedition corruption;
    private ExpeditionRandom random;
    private bool bound, playerRefreshUsed, freeRefreshUsed;
    private float keeperTimer;

    public IReadOnlyList<Offer> Offers => offers;
    public bool IsOpen { get; private set; }
    public int Coins => wallet.Coins;
    public int Invested => AlphaSession.Profile.Data.invested;
    public int InvestStep => investStep;
    public int Slots => Mathf.Min(5, baseSlots + (Invested >= extraSlotUnlock ? 1 : 0));
    public bool CanRefresh => bound && !playerRefreshUsed && Coins >= RefreshPrice;
    public int RefreshPrice => Invested >= freeRefreshUnlock && !freeRefreshUsed ? 0 : refreshCost;
    private float Boost => Mathf.Min(maximumCoreBoost, oddsBoostPerCore * Cores) + (Invested >= betterOddsUnlock ? betterOddsBoost : 0);
    private int Cores => corruption != null ? corruption.CoresDestroyed : 0;
    public event Action Changed;

    // Next unlock threshold and what it gives; null once everything is unlocked.
    public (int threshold, string label)? NextUnlock
    {
        get
        {
            (int threshold, string label)? next = null;
            void Consider(int threshold, string label)
            {
                if (Invested < threshold && (next == null || threshold < next.Value.threshold)) next = (threshold, label);
            }
            Consider(qualityUnlock, $"{lockedQuality}퀄리티 이상 물품 입고");
            Consider(startCoinsUnlock, $"시작 동전 +{startCoins}");
            Consider(extraSlotUnlock, "진열 칸 +1");
            Consider(betterOddsUnlock, "높은 퀄리티 확률 상승");
            Consider(freeRefreshUnlock, "판마다 첫 새로고침 무료");
            return next;
        }
    }

    private void Awake()
    {
        run = GetComponent<ExpeditionRun>();
        survival = GetComponent<SurvivalRunController>();
        wallet = GetComponent<AlphaRunController>();
        corruption = GetComponent<CorruptionExpedition>();
        run.ActiveTick += Tick;
    }

    private void Start() { if (view != null) view.Bind(this); }

    private void Bind()
    {
        bound = true;
        random = new ExpeditionRandom(ExpeditionSeed.Derive(run.Map.Seed, run.Map.LayoutVersion, "corruption", "shop", "stock"));
        survival.StateChanged += OnRunState;
        if (Invested >= startCoinsUnlock) wallet.GrantKillCoins(startCoins);
        Restock();
    }

    private void Tick(float deltaTime)
    {
        if (!bound) Bind();
        keeperTimer -= deltaTime;
        if (keeperTimer <= 0) Restock();
        if (IsOpen && !run.NearShop) Close();
    }

    private float Next01() => random.NextIndex(10001) / 10000f;

    // The keeper's own refresh: new goods, and the player may pay for one more refresh.
    private void Restock()
    {
        playerRefreshUsed = false;
        Roll();
    }

    private void Roll()
    {
        keeperTimer = Mathf.Lerp(keeperRefreshMinimum, Mathf.Max(keeperRefreshMinimum, keeperRefreshMaximum), Next01());
        var inventory = survival.Player.GetComponent<PlayerItemInventory>();
        var combat = survival.Player.GetComponent<PlayerCombatController>();
        candidates.Clear();
        void Add(RunReward reward)
        {
            if (reward == null || (reward.item == null && reward.attack == null) || candidates.Exists(other => other.item == reward.item && other.attack == reward.attack)) return;
            if (reward.requiresModularAttack && (combat == null || !combat.HasModularAttack)) return;
            if (inventory.CanAcquire(reward.item, reward.attack)) candidates.Add(reward);
        }
        foreach (var reward in survival.Definition.EnumerateLevelRewards()) Add(reward);
        foreach (var reward in survival.Definition.EnumerateTreasureRewards()) Add(reward);

        offers.Clear();
        offers.Add(new Offer { Price = healPrice });
        int slots = Slots;
        while (offers.Count < slots && candidates.Count > 0)
        {
            // Sold out at the rolled quality: step down, then up through the stocked ones.
            int quality = RollQuality(), index = -1;
            for (int q = quality; q >= 0 && index < 0; q--) index = Pick(q);
            for (int q = quality + 1; q < qualityOdds.Length && index < 0; q++) if (Weight(q) > 0) index = Pick(q);
            if (index < 0) break;
            var reward = candidates[index];
            candidates.RemoveAt(index);
            offers.Add(new Offer { Reward = reward, Quality = Quality(reward), Price = Price(Quality(reward)) });
        }
        Changed?.Invoke();
    }

    // Chance that one display slot rolls this quality: the authored odds, with quality 1 and above
    // boosted by destroyed cores and investment, and locked qualities left out.
    public float Chance(int quality)
    {
        float total = 0;
        for (int q = 0; q < qualityOdds.Length; q++) total += Weight(q);
        return total > 0 ? Weight(quality) / total : 0;
    }

    private float Weight(int quality)
    {
        if (quality < 0 || quality >= qualityOdds.Length || (quality >= lockedQuality && Invested < qualityUnlock)) return 0;
        return qualityOdds[quality] * (quality > 0 ? 1 + Boost : 1);
    }

    private int RollQuality()
    {
        float roll = Next01();
        for (int q = qualityOdds.Length - 1; q > 0; q--)
            if ((roll -= Chance(q)) < 0) return q;
        return 0;
    }

    private int Pick(int quality)
    {
        int count = 0;
        foreach (var reward in candidates) if (Quality(reward) == quality) count++;
        if (count == 0) return -1;
        int chosen = random.NextIndex(count);
        for (int i = 0; i < candidates.Count; i++)
            if (Quality(candidates[i]) == quality && chosen-- == 0) return i;
        return -1;
    }

    private int Quality(RunReward reward) => reward.item != null ? reward.item.Quality : attackRewardQuality;

    private int Price(int quality)
    {
        int price = qualityPrices[Mathf.Min(quality, qualityPrices.Length - 1)];
        return survival.Player.GetComponent<IsaacPassiveRuntime>()?.Price(price) ?? price;
    }

    public bool CanBuy(int index)
    {
        if (!bound || index < 0 || index >= offers.Count || offers[index].Sold || Coins < offers[index].Price) return false;
        var offer = offers[index];
        return offer.Reward == null ? survival.Health.Current < survival.Health.Maximum
            : survival.Player.GetComponent<PlayerItemInventory>().CanAcquire(offer.Reward.item, offer.Reward.attack);
    }

    public bool Buy(int index)
    {
        if (!run.IsActivePlay || !CanBuy(index)) return false;
        var offer = offers[index];
        if (offer.Reward == null) survival.Health.Heal(healAmount);
        else
        {
            if (!survival.Player.GetComponent<PlayerItemInventory>().TryAcquire(offer.Reward.item, offer.Reward.attack, out _)) return false;
            survival.RecordAcquisition(offer.Reward.title);
            if (AlphaSession.Active && offer.Reward.item != null) AlphaSession.Profile.Discover(offer.Reward.item.Id);
            if (AlphaSession.Active && offer.Reward.attack != null) AlphaSession.Profile.Discover(offer.Reward.attack.Id);
        }
        wallet.TrySpendCoins(offer.Price);
        offer.Sold = true; // stays empty until the next restock
        Changed?.Invoke();
        return true;
    }

    // One paid refresh per keeper restock. It also restarts the keeper's hidden timer.
    public bool Refresh()
    {
        if (!run.IsActivePlay || !CanRefresh) return false;
        int price = RefreshPrice;
        if (price == 0) freeRefreshUsed = true;
        wallet.TrySpendCoins(price);
        playerRefreshUsed = true;
        Roll();
        return true;
    }

    // Deposits stay in the profile across runs and cannot be withdrawn.
    public bool Invest()
    {
        int amount = Mathf.Min(investStep, Coins);
        if (!run.IsActivePlay || !bound || amount <= 0 || !AlphaSession.Profile.Invest(amount)) return false;
        wallet.TrySpendCoins(amount);
        Changed?.Invoke();
        return true;
    }

    public void Toggle() { if (IsOpen) Close(); else Open(); }

    public void Open()
    {
        if (IsOpen || !run.IsActivePlay || !run.NearShop) return;
        if (!bound) Bind();
        IsOpen = true;
        if (view != null) view.Show();
        Changed?.Invoke();
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        if (view != null) view.Hide();
    }

    // The panel is not a pause menu: any other run state closes it.
    private void OnRunState() { if (survival.State != SurvivalRunState.Running) Close(); }

    private void OnDestroy()
    {
        if (run != null) run.ActiveTick -= Tick;
        if (bound && survival != null) survival.StateChanged -= OnRunState;
    }
}
