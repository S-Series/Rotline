using UnityEngine;

// Select authored geometry before the scene's navigation, corruption and spawning consumers start.
[DefaultExecutionOrder(-600), DisallowMultipleComponent]
public sealed class ExpeditionScene : MonoBehaviour
{
    public const string SceneName = "OvalExpedition";
    public const string CorruptionSceneName = "CorruptionExpedition";

    [SerializeField] private ExpeditionMap map;
    [SerializeField] private Transform player;
    [SerializeField] private NavigationService navigation;
    [SerializeField] private CorruptionField corruption;
    [SerializeField] private SpawnDirector spawner;

    public ExpeditionMap Map => map;
    public CorruptionField Corruption => corruption;
    public bool IsReady { get; private set; }
    public string InitializationError { get; private set; }
    private static int? lastDirectSeed;

    private void Awake()
    {
        string error = "Missing saved expedition scene references.";
        if (map != null && player != null && navigation != null && corruption != null && spawner != null &&
            map.TryInitialize(AlphaSession.Active ? AlphaSession.Seed : NewDirectSeed(), out error))
        {
            player.position = new Vector3(map.StartPosition.x, map.StartPosition.y, player.position.z);
            if (navigation.TryBindExpeditionMap(map) && corruption.TryBindExpeditionMap(map))
            {
                spawner.BindExpeditionTerrain(map);
                IsReady = true;
                return;
            }
            error = "Expedition navigation and corruption must share the authored ground.";
        }

        InitializationError = error;
        if (spawner != null) spawner.SuspendSpawning = true;
        if (corruption != null) corruption.enabled = false;
        Debug.LogError(error, this);
    }

    // Direct scene Play uses scene lifetime for its run, without opening a profile session.
    private static int NewDirectSeed()
    {
        int seed;
        do { seed = RunSeedCode.Generate(); } while (seed == lastDirectSeed);
        lastDirectSeed = seed;
        return seed;
    }
}
