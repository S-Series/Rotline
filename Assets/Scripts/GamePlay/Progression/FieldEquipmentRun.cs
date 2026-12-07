using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Scene-local flow for testing equipment choices and their combat combinations.
public sealed class FieldEquipmentRun : MonoBehaviour
{
    [Serializable]
    private sealed class EnemySpawn
    {
        public EnemyDefinition enemy;
        public Transform point;
    }

    [Serializable]
    private sealed class Offer
    {
        public ItemDefinition item;
        public Transform location;
        public SpriteRenderer frame, icon;
        [Min(0)] public int corruptionRadius;
        public EnemySpawn[] guards;
        public readonly List<(EnemyActor enemy, uint version)> liveGuards = new();
        public bool guardsSpawned;

        public bool HasLivingGuard()
        {
            foreach (var (enemy, version) in liveGuards)
                if (enemy != null && enemy.isActiveAndEnabled && enemy.SpawnVersion == version && !enemy.IsDead) return true;
            return false;
        }
    }

    [Serializable]
    private sealed class ChoiceRoom
    {
        public Offer[] offers;
        public GameObject exitGate;
        public BoxCollider2D nextRoomEntry;
    }

    [Serializable]
    private sealed class ItemDisplay
    {
        public GameObject root;
        public Image frame, icon;
        public Text title, rarity, description, status;

        public void Show(ItemDefinition item, Sprite rarityFrame)
        {
            frame.sprite = rarityFrame;
            icon.sprite = item.Icon;
            icon.enabled = item.Icon != null;
            title.text = item.DisplayName;
            rarity.text = RarityLabel(item.Rarity);
            root.SetActive(true);
            if (description != null) description.text = item.Description;
        }
    }

    private enum Phase { Choosing, Travelling, Fighting, Won, Lost }

    [Header("Field")]
    [SerializeField] private PlayerItemInventory inventory;
    [SerializeField] private PlayerHealth health;
    [SerializeField] private PlayerCombatController combat;
    [SerializeField] private PlayerActionController actions;
    [SerializeField] private CorruptionField corruption;
    [SerializeField] private SpawnDirector spawner;
    [SerializeField] private AlphaHostileShots hostileShots;
    [SerializeField] private ChoiceRoom[] rooms;
    [SerializeField] private EnemySpawn[] finalEncounter;
    [SerializeField, Min(0.1f)] private float pickupDistance = 1.4f;
    [SerializeField, Min(0.1f)] private float guardActivationDistance = 4f;

    [Header("Equipment displays")]
    [SerializeField] private Sprite commonFrame, rareFrame, legendaryFrame;
    [SerializeField] private ItemDisplay[] optionCards;
    [SerializeField] private ItemDisplay[] loadoutSlots;
    [SerializeField] private Text stageTitle, objective, stats;
    [SerializeField] private GameObject overlay;
    [SerializeField] private Text overlayTitle, overlayDetail;
    [SerializeField] private Button resumeButton;

    private InputReader input;
    private PlayerStats playerStats;
    private Phase phase;
    private int roomIndex;
    private bool paused;
    private float runningTimeScale;
    private string pickupError;
    private ChoiceRoom Room => rooms[roomIndex];
    private bool Finished => phase == Phase.Won || phase == Phase.Lost;

    private void Awake() => spawner.SuspendSpawning = true;

    private void OnEnable()
    {
        actions.InteractRequested += Interact;
        health.Died += OnDeath;
    }

    private void Start()
    {
        input = AppRoot.Instance.Input;
        playerStats = inventory.GetComponent<PlayerStats>();
        runningTimeScale = Time.timeScale;
        foreach (var room in rooms)
            foreach (var offer in room.offers)
            {
                offer.frame.sprite = Frame(offer.item.Rarity);
                offer.icon.sprite = offer.item.Icon;
                offer.location.gameObject.SetActive(false);
            }
        foreach (var slot in loadoutSlots) slot.root.SetActive(false);
        overlay.SetActive(false);
        OpenChoices();
    }

    private void Update()
    {
        if (input.PausePressed && !Finished) TogglePause();
        if (!paused && !Finished)
        {
            Vector2 position = inventory.transform.position;
            if (phase == Phase.Choosing) UpdateOffers(position);
            else if (phase == Phase.Travelling && Room.nextRoomEntry.OverlapPoint(position)) EnterNextRoom();
            else if (phase == Phase.Fighting)
            {
                objective.text = $"전투 모드에서 조합을 시험하세요 · 남은 적 {spawner.ActiveCount}마리";
                if (spawner.ActiveCount == 0) Finish(true);
            }
        }
        stats.text = $"체력 {health.Current:0.#}/{health.Maximum:0.#}  ·  공속 {playerStats.AttackSpeed:0.##}";
    }

    private void OpenChoices()
    {
        phase = Phase.Choosing;
        pickupError = null;
        stageTitle.text = $"장비 선택  {roomIndex + 1} / {rooms.Length}";
        for (int i = 0; i < Room.offers.Length; i++)
        {
            var offer = Room.offers[i];
            offer.location.gameObject.SetActive(true);
            optionCards[i].Show(offer.item, Frame(offer.item.Rarity));
        }
        UpdateOffers(inventory.transform.position);
    }

    private void UpdateOffers(Vector2 position)
    {
        bool canPick = false;
        for (int i = 0; i < Room.offers.Length; i++)
        {
            var offer = Room.offers[i];
            float distance = Vector2.Distance(position, offer.location.position);
            if (!offer.guardsSpawned && offer.guards.Length > 0 && distance <= guardActivationDistance)
            {
                offer.guardsSpawned = true;
                foreach (var guard in offer.guards)
                {
                    var enemy = Spawn(guard);
                    if (enemy != null) offer.liveGuards.Add((enemy, enemy.SpawnVersion));
                }
            }
            bool guarded = offer.guards.Length > 0 && (!offer.guardsSpawned || offer.HasLivingGuard());
            bool corrupted = IsCorrupted(offer);
            string hint;
            if (guarded) hint = "경비 있음 · Q 전투";
            else if (corrupted) hint = "오염됨 · E로 전환 후 장비 주변 조준";
            else if (distance > pickupDistance) hint = "정화 완료 · 가까이 이동";
            else { hint = "정화 완료 · F 줍기"; canPick = true; }
            optionCards[i].status.text = hint;
        }
        objective.text = pickupError ?? (canPick ? "F 키로 장비를 직접 주우세요" : "장비 효과를 비교하고 한 곳을 정화하세요");
    }

    private bool IsCorrupted(Offer offer) => corruption.HasCorruption(offer.location.position, offer.corruptionRadius);

    private void Interact()
    {
        if (paused || phase != Phase.Choosing) return;
        foreach (var offer in Room.offers)
        {
            if (Vector2.Distance(inventory.transform.position, offer.location.position) > pickupDistance) continue;
            if (IsCorrupted(offer) || (offer.guards.Length > 0 && (!offer.guardsSpawned || offer.HasLivingGuard()))) return;
            if (!inventory.AddItem(offer.item))
            {
                pickupError = "획득 실패 · " + inventory.Error;
                return;
            }
            loadoutSlots[roomIndex].Show(offer.item, Frame(offer.item.Rarity));
            foreach (var choice in Room.offers) choice.location.gameObject.SetActive(false);
            foreach (var card in optionCards) card.root.SetActive(false);
            spawner.ClearEnemies();
            hostileShots.Clear();
            Room.exitGate.SetActive(false);
            phase = Phase.Travelling;
            objective.text = roomIndex + 1 < rooms.Length
                ? "오른쪽 문을 지나 다음 장비를 고르세요 →"
                : "두 장비를 획득했습니다 · 오른쪽에서 마지막 전투 →";
            return;
        }
    }

    private void EnterNextRoom()
    {
        if (roomIndex + 1 < rooms.Length)
        {
            roomIndex++;
            OpenChoices();
            return;
        }
        phase = Phase.Fighting;
        stageTitle.text = "마지막 전투";
        health.Heal(health.Maximum);
        foreach (var spawn in finalEncounter) Spawn(spawn);
    }

    private EnemyActor Spawn(EnemySpawn spawn)
    {
        var enemy = spawner.SpawnSpecific(spawn.enemy, spawn.point.position);
        if (enemy == null) return null;
        enemy.GetComponent<AlphaEnemyPresentation>()?.Apply(spawn.enemy);
        if (spawn.enemy.rangedStyle > 0) enemy.GetComponent<AlphaEnemyOffense>()?.Initialize(enemy, health);
        return enemy;
    }

    private Sprite Frame(ItemRarity rarity) => rarity switch
    {
        ItemRarity.Legendary => legendaryFrame,
        ItemRarity.Rare => rareFrame,
        _ => commonFrame
    };

    private static string RarityLabel(ItemRarity rarity) => rarity switch
    {
        ItemRarity.Legendary => "전설",
        ItemRarity.Rare => "희귀",
        _ => "일반"
    };

    public void TogglePause()
    {
        if (Finished) return;
        paused = !paused;
        SetPlayEnabled(!paused);
        overlayTitle.text = "일시정지";
        overlayDetail.text = "현재 장비 조합을 유지한 채 이어서 플레이할 수 있습니다.";
        resumeButton.gameObject.SetActive(true);
        overlay.SetActive(paused);
    }

    private void OnDeath() => Finish(false);

    private void Finish(bool won)
    {
        if (Finished) return;
        phase = won ? Phase.Won : Phase.Lost;
        SetPlayEnabled(false);
        overlayTitle.text = won ? "필드 클리어" : "전투 종료";
        overlayDetail.text = won ? "고른 장비 조합으로 마지막 전투를 마쳤습니다." : "다시 시작해 다른 장비 경로를 시험해 보세요.";
        resumeButton.gameObject.SetActive(false);
        overlay.SetActive(true);
    }

    private void SetPlayEnabled(bool enabled)
    {
        if (!enabled)
        {
            actions.CancelPrimary();
            combat.CancelCombat();
        }
        Time.timeScale = enabled ? runningTimeScale : 0f;
        input.SetGameplayEnabled(enabled);
    }

    public void Restart()
    {
        SetPlayEnabled(true);
        var scene = gameObject.scene;
#if UNITY_EDITOR
        UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(scene.path, new LoadSceneParameters(LoadSceneMode.Single));
#else
        SceneManager.LoadScene(scene.buildIndex);
#endif
    }

    private void OnDisable()
    {
        actions.InteractRequested -= Interact;
        health.Died -= OnDeath;
        if (input != null && (paused || Finished)) SetPlayEnabled(true);
    }
}
