using UnityEngine;

[DefaultExecutionOrder(200), DisallowMultipleComponent]
public sealed class ExpeditionVolcanoReward : ExpeditionNestMechanic
{
    [SerializeField] private Transform marker;
    [SerializeField, Min(.1f)] private float experienceAmount = 3;
    [SerializeField, Min(.1f)] private float interactRadius = 1.25f;

    private VolcanoRuntimeTerrain terrain;
    private Vector2 rewardPosition;
    private int rewardRoomId;
    private bool claimed;

    protected override ExpeditionNestId NestId => ExpeditionNestId.Volcano;
    public bool IsAvailable => IsBound && terrain != null && !claimed;

    protected override bool TryBind(out string error)
    {
        error = null;
        SetMarkerVisible(false);
        if (!Nest.PatternRoot.TryGetComponent<VolcanoRuntimeTerrain>(out var source) ||
            !source.TryGetZone(Nest.Core, out var core) || !source.TryGetRoom(core.RoomId, out _)) return true;

        if (marker == null || marker == transform || !marker.IsChildOf(transform) || Survival.Experience == null ||
            !float.IsFinite(experienceAmount) || experienceAmount <= 0 || !float.IsFinite(interactRadius) || interactRadius <= 0 ||
            !Run.Map.TryGetSlot(ExpeditionSlotId.VolcanoDetour, out var slot) ||
            !source.TryGetZone(slot.Position, out var zone) || !source.TryGetRoom(zone.RoomId, out var room) ||
            room.Role != VolcanoNestRoomRole.Reward)
        {
            error = "Assign a saved child reward marker and a valid VolcanoDetour slot in the generated reward chamber.";
            return false;
        }

        terrain = source;
        rewardPosition = slot.Position;
        rewardRoomId = zone.RoomId;
        marker.position = new Vector3(rewardPosition.x, rewardPosition.y, marker.position.z);
        SetMarkerVisible(!claimed);
        Run.FieldInteractRequested += OnFieldInteract;
        return true;
    }

    private void OnFieldInteract()
    {
        if (!ActivePlay || !IsAvailable) return;
        Vector2 player = Survival.Player.transform.position;
        if ((player - rewardPosition).sqrMagnitude > interactRadius * interactRadius ||
            !terrain.TryGetZone(player, out var zone) || zone.RoomId != rewardRoomId ||
            Physics2D.Linecast(player, rewardPosition, 1 << 8).collider != null) return;

        // Experience can synchronously open the existing level-up menu.
        claimed = true;
        SetMarkerVisible(false);
        Survival.Experience.AddExperience(experienceAmount);
    }

    private void SetMarkerVisible(bool visible)
    {
        if (marker != null && marker != transform && marker.IsChildOf(transform)) marker.gameObject.SetActive(visible);
    }

    protected override void Tick(float seconds) { }

    protected override void Release()
    {
        if (terrain != null) Run.FieldInteractRequested -= OnFieldInteract;
        terrain = null;
        SetMarkerVisible(false);
    }
}
