using UnityEngine;
using UnityEngine.UI;

// The shop panel is saved in the scene. This only fills in values and forwards clicks.
public sealed class CorruptionShopView : MonoBehaviour
{
    [SerializeField] private Text coins;
    [SerializeField] private Button[] offerButtons; // 5 saved; unused ones are hidden
    [SerializeField] private Text[] offerLabels;
    [SerializeField] private Button refreshButton;
    [SerializeField] private Text refreshLabel;
    [SerializeField] private Button investButton;
    [SerializeField] private Text investLabel;
    [SerializeField] private Image investFill;
    [SerializeField] private Button closeButton;

    private CorruptionShop shop;

    public void Bind(CorruptionShop owner)
    {
        shop = owner;
        for (int i = 0; i < offerButtons.Length; i++)
        {
            int index = i;
            offerButtons[i].onClick.AddListener(() => shop.Buy(index));
        }
        refreshButton.onClick.AddListener(() => shop.Refresh());
        investButton.onClick.AddListener(() => shop.Invest());
        closeButton.onClick.AddListener(shop.Close);
        shop.Changed += Refresh;
        gameObject.SetActive(false);
    }

    public void Show() { gameObject.SetActive(true); Refresh(); }
    public void Hide() => gameObject.SetActive(false);

    private void Update() { if (shop != null) Refresh(); } // coins change while the panel is open

    private void Refresh()
    {
        if (shop == null || !gameObject.activeSelf) return;
        coins.text = $"동전 {shop.Coins}";
        for (int i = 0; i < offerButtons.Length; i++)
        {
            bool shown = i < shop.Slots;
            offerButtons[i].gameObject.SetActive(shown);
            if (!shown) continue;
            var offer = i < shop.Offers.Count ? shop.Offers[i] : null;
            offerButtons[i].interactable = offer != null && shop.CanBuy(i);
            offerLabels[i].text = offer == null ? "품절" : offer.Sold ? $"{offer.Title}\n판매 완료"
                : $"{GradeLabel(offer)}{offer.Title}\n{(offer.Reward != null ? offer.Reward.description + "\n" : "")}동전 {offer.Price}";
        }
        refreshButton.interactable = shop.CanRefresh;
        refreshLabel.text = shop.RefreshPrice == 0 ? "새로고침 (무료)" : $"새로고침 · 동전 {shop.RefreshPrice}";
        investButton.interactable = shop.Coins > 0;
        var next = shop.NextUnlock;
        investLabel.text = next == null ? $"투자 누적 {shop.Invested} · 모든 해금 완료"
            : $"투자 +{shop.InvestStep} · 누적 {shop.Invested}/{next.Value.threshold}\n다음 해금: {next.Value.label}";
        if (investFill != null) investFill.fillAmount = next == null ? 1 : Mathf.Clamp01((float)shop.Invested / next.Value.threshold);
    }

    private static string GradeLabel(CorruptionShop.Offer offer) => offer.Reward == null ? "" :
        offer.Rarity == ItemRarity.Legendary ? "[전설] " : offer.Rarity == ItemRarity.Rare ? "[희귀] " : "";

    private void OnDestroy() { if (shop != null) shop.Changed -= Refresh; }
}
