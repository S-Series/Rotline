using UnityEngine;

// Place each saved mechanic beneath the Survival Run object. It reads the chosen pattern after run binding.
[DefaultExecutionOrder(200)]
public abstract class ExpeditionNestMechanic : MonoBehaviour
{
    private bool started;
    private bool bound;
    protected SurvivalRunController Survival { get; private set; }
    protected ExpeditionRun Run { get; private set; }
    protected ExpeditionNestPlacement Nest { get; private set; }
    protected ExpeditionPatternSockets Sockets { get; private set; }
    protected CorruptionField Corruption { get; private set; }
    protected bool ActivePlay => bound && isActiveAndEnabled && Run != null && Run.IsActivePlay;
    protected abstract ExpeditionNestId NestId { get; }
    public bool IsBound => bound;

    protected virtual void Start()
    {
        started = true;
        Bind();
    }

    protected virtual void OnEnable() { if (started) Bind(); }
    protected virtual void OnDisable() => Unbind();

    private void Bind()
    {
        if (bound) return;
        Survival = GetComponentInParent<SurvivalRunController>();
        Run = Survival != null ? Survival.Expedition : null;
        if (Run == null || !Run.IsReady || !Run.Map.TryGetNest(NestId, out var nest) ||
            Survival.State is SurvivalRunState.Won or SurvivalRunState.Lost) return;
        Nest = nest;
        Sockets = nest.PatternRoot.GetComponentInChildren<ExpeditionPatternSockets>(true);
        Corruption = Survival.GetComponent<ExpeditionScene>()?.Corruption;
        if (!TryBind(out string error))
        {
            Release();
            Debug.LogError($"{NestId}: {error}", this);
            return;
        }
        bound = true;
        Run.ActiveTick += OnTick;
        Run.CoreBroken += OnCoreBroken;
        Survival.StateChanged += OnRunState;
    }

    private void Unbind()
    {
        if (!bound) return;
        bound = false;
        if (Run != null)
        {
            Run.ActiveTick -= OnTick;
            Run.CoreBroken -= OnCoreBroken;
        }
        if (Survival != null) Survival.StateChanged -= OnRunState;
        Release();
    }

    private void OnRunState()
    {
        if (Survival.State is SurvivalRunState.Won or SurvivalRunState.Lost) Unbind();
    }

    private void OnTick(float seconds)
    {
        if (ActivePlay && float.IsFinite(seconds) && seconds > 0) Tick(seconds);
    }

    private void OnCoreBroken(ExpeditionNestId id)
    {
        if (bound && id == NestId) CoreBroken();
    }

    protected bool Inside(Vector2 position) => Run.Map.TryLocateNest(position, out var id) && id == NestId;

    protected ExpeditionRandom RegionRandom(string stream) => new(ExpeditionSeed.Derive(
        Run.Map.Seed, Run.Map.LayoutVersion, "nest-mechanic", NestId.ToString(), stream));

    protected abstract bool TryBind(out string error);
    protected abstract void Tick(float seconds);
    protected abstract void Release();
    protected virtual void CoreBroken() { }
}
