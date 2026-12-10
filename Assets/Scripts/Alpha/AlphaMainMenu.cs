using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// All visual objects and button events are serialized in MainMenu.unity.
public sealed class AlphaMainMenu : MonoBehaviour
{
    [Header("Pages")]
    [SerializeField] private GameObject mainPage;
    [SerializeField] private GameObject selectPage;
    [SerializeField] private GameObject upgradesPage;
    [SerializeField] private GameObject collectionPage;
    [SerializeField] private GameObject settingsPage;
    [Header("Profile")]
    [SerializeField] private Text profileLabel;
    [SerializeField] private Text errorLabel;
    [Header("Character selection")]
    [SerializeField] private Text[] characterLabels;
    [SerializeField] private string[] characterDescriptions;
    [SerializeField] private Text modeLabel;
    [Header("Oval expedition seed")]
    [SerializeField] private GameObject expeditionSeedControls;
    [SerializeField] private InputField expeditionSeedInput;
    [SerializeField] private Text expeditionSeedError;
    [Header("Upgrades")]
    [SerializeField] private Button[] upgradeButtons;
    [SerializeField] private Text[] upgradeLabels;
    [SerializeField] private string[] upgradeTitles;
    [Header("Collection")]
    [SerializeField] private Text[] itemRows;
    [SerializeField] private Text[] attackRows;
    [Header("Settings")]
    [SerializeField] private Text volumeLabel;
    [SerializeField] private Text fullscreenLabel;
    private int selected;
    private enum Mode { Survival, LegacyExpedition, OvalExpedition, CorruptionExpedition }
    private bool Seeded => mode is Mode.OvalExpedition or Mode.CorruptionExpedition;
    private Mode mode;
    private float retryAt;

    private void Start()
    {
        AlphaSession.End(); AlphaSession.ApplySettings();
        AlphaSession.Profile.RetryPendingSettlements();
        retryAt = Time.unscaledTime + 2f;
        if (AppRoot.Instance != null) AppRoot.Instance.Input.SetGameplayEnabled(false);
        if (expeditionSeedInput != null) expeditionSeedInput.onValueChanged.AddListener(OnSeedInputChanged);
        Show("main");
    }
    private void Update()
    {
        if (AlphaSession.Profile.PendingSettlementCount == 0 || Time.unscaledTime < retryAt) return;
        retryAt = Time.unscaledTime + 2f;
        AlphaSession.Profile.RetryPendingSettlements();
        Refresh();
    }
    public void Show(string next)
    {
        mainPage.SetActive(next == "main"); selectPage.SetActive(next == "select");
        upgradesPage.SetActive(next == "upgrades"); collectionPage.SetActive(next == "collection");
        settingsPage.SetActive(next == "settings");
        SetSeedError(null);
        Refresh();
    }
    private void Refresh()
    {
        var profile = AlphaSession.Profile;
        profileLabel.text = $"정수 {profile.Data.shards}    원정 {profile.Data.runs}회    승리 {profile.Data.wins}회";
        errorLabel.text = profile.Error ?? "";
        if (profile.PendingSettlementCount > 0)
            errorLabel.text = $"보상 저장 실패 · 저장 대기 중인 결과 {profile.PendingSettlementCount}건\n메뉴에서 자동 재시도합니다. 저장 경로를 확인해 주세요.\n종료하면 대기 중인 보상이 사라집니다.";
        errorLabel.gameObject.SetActive(!string.IsNullOrEmpty(errorLabel.text));
        var catalog = AlphaSession.Catalog;
        for (int i = 0; i < characterLabels.Length; i++)
        {
            bool available = i < catalog.characters.Length;
            characterLabels[i].transform.parent.gameObject.SetActive(available);
            if (available) characterLabels[i].text = (selected == i ? "✓ " : "") + catalog.characters[i].DisplayName + "\n" + characterDescriptions[i];
        }
        modeLabel.text = mode switch
        {
            Mode.LegacyExpedition => "모드: 무작위 방 탐험  /  5개 구역 + 최종 보스",
            Mode.OvalExpedition => "모드: 타원 전장 답사  /  둥지 4곳",
            Mode.CorruptionExpedition => "모드: 오염 원정  /  오염핵 · 죽을 때까지 정화",
            _ => "모드: Gameplay 필드  /  10분 생존"
        };
        if (expeditionSeedControls != null) expeditionSeedControls.SetActive(Seeded);
        for (int i = 0; i < upgradeButtons.Length; i++)
        {
            int level = profile.UpgradeLevel(i);
            upgradeLabels[i].text = upgradeTitles[i] + $"\n{level}/5 단계\n" + (level == 5 ? "최대 강화" : $"정수 {profile.UpgradeCost(i)}");
            upgradeButtons[i].interactable = level < 5 && profile.Data.shards >= profile.UpgradeCost(i);
        }
        for (int i = 0; i < itemRows.Length; i++)
        {
            bool available = i < catalog.run.levelRewards.Length;
            itemRows[i].gameObject.SetActive(available);
            if (!available) continue;
            var item = catalog.run.levelRewards[i];
            itemRows[i].text = profile.Data.discoveries.Contains(item.Id) ? item.DisplayName + "   ·   " + item.Description : "미발견 능력치 아이템";
        }
        for (int i = 0; i < attackRows.Length; i++)
        {
            bool available = i < catalog.run.treasures.Length;
            attackRows[i].gameObject.SetActive(available);
            if (!available) continue;
            var reward = catalog.run.treasures[i];
            attackRows[i].text = reward.attack != null && profile.Data.discoveries.Contains(reward.attack.Id) ? reward.title + "   ·   " + reward.description : "미발견 공격 변형";
        }
        volumeLabel.text = $"전체 음량 {profile.Data.volume:P0}  / 클릭하여 변경";
        fullscreenLabel.text = profile.Data.fullscreen ? "화면: 전체 화면" : "화면: 창 모드";
    }
    public void SelectCharacter(int index) { selected = index; AlphaAudio.Play(600); Refresh(); }
    public void ToggleMode()
    {
        mode = mode switch
        {
            Mode.Survival => Mode.LegacyExpedition,
            Mode.LegacyExpedition => Mode.OvalExpedition,
            Mode.OvalExpedition => Mode.CorruptionExpedition,
            _ => Mode.Survival
        };
        SetSeedError(null);
        AlphaAudio.Play(600);
        Refresh();
    }
    public void BuyUpgrade(int index) { AlphaSession.Profile.BuyUpgrade(index); AlphaAudio.Play(600); Refresh(); }
    public void CycleVolume()
    {
        var profile = AlphaSession.Profile;
        float previous = profile.Data.volume;
        profile.Data.volume = profile.Data.volume >= 0.99f ? 0 : Mathf.Min(1, profile.Data.volume + 0.2f);
        if (!profile.Save()) profile.Data.volume = previous;
        AlphaSession.ApplySettings(); Refresh();
    }
    public void ToggleFullscreen()
    {
        var profile = AlphaSession.Profile; profile.Data.fullscreen = !profile.Data.fullscreen;
        if (!profile.Save()) profile.Data.fullscreen = !profile.Data.fullscreen;
        AlphaSession.ApplySettings(); Refresh();
    }
    public void Quit() => Application.Quit();
    public void Launch()
    {
        if (!Seeded)
        {
            AlphaSession.Begin(selected, mode == Mode.LegacyExpedition);
            SceneManager.LoadScene("Gameplay");
            return;
        }

        string code = expeditionSeedInput != null ? expeditionSeedInput.text : null;
        if (string.IsNullOrEmpty(code)) AlphaSession.BeginWithRandomSeedCode(selected, false);
        else if (!AlphaSession.TryBeginWithSeedCode(selected, false, code))
        {
            SetSeedError("영문 A–Z와 숫자 0–9로 시드를 6자리 입력하세요.");
            return;
        }

        if (expeditionSeedInput != null) expeditionSeedInput.SetTextWithoutNotify(AlphaSession.SeedCode);
        SetSeedError(null);
        SceneManager.LoadScene(mode == Mode.CorruptionExpedition ? ExpeditionScene.CorruptionSceneName : ExpeditionScene.SceneName);
    }

    private void OnSeedInputChanged(string _) => SetSeedError(null);

    private void SetSeedError(string message)
    {
        if (expeditionSeedError == null) return;
        expeditionSeedError.text = message ?? "";
        expeditionSeedError.gameObject.SetActive(!string.IsNullOrEmpty(message));
    }

    private void OnDestroy()
    {
        if (expeditionSeedInput != null) expeditionSeedInput.onValueChanged.RemoveListener(OnSeedInputChanged);
    }
}
