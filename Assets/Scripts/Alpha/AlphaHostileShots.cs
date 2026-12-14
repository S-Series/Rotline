using System.Collections.Generic;
using UnityEngine;

public sealed partial class AlphaHostileShots : MonoBehaviour
{
    private sealed class Shot { public long id; public uint generation; public Transform view; public Vector2 velocity; public PlayerDamageContext damage; public float life; }
    // A lobbed shell (mortar) has no body in flight: only a landing spot that hurts whoever still stands in it when it lands.
    // It no longer needs the enemy that fired it. EnemyAttackTelegraphs draws the spot and the landing.
    public struct Shell
    {
        public Vector2 Center; public float Radius, Flight, Left; public PlayerDamageContext Damage;
        public readonly float Progress => 1f - Left / Flight;
    }
    private readonly List<Shell> shells = new();
    public IReadOnlyList<Shell> Shells => shells;
    public static event System.Action<Vector2, float> ShellLanded; // center, radius
    public static AlphaHostileShots Instance { get; private set; }
    private readonly List<Shot> active = new();
    public int ActiveCount => active.Count;
    private readonly Stack<Shot> pooled = new();
    private int clearVersion;
    [SerializeField] private Sprite sprite;
    [SerializeField] private Color shotColor = new Color(1, 0.25f, 0.15f);
    [SerializeField] private float shotSize = 0.25f;
    private PlayerHealth player;
    private Collider2D playerCollider;
    private void Awake()
    {
        Instance = this;
    }
    private void Start() { player = FindFirstObjectByType<PlayerHealth>(); playerCollider = player.GetComponent<Collider2D>(); }
    public void Fire(Vector2 position, Vector2 direction, float speed, float damage, EnemyActor source = null)
    {
        if (active.Count >= 256) return;
        Shot shot;
        if (pooled.Count > 0) shot = pooled.Pop();
        else
        {
            var obj = new GameObject("Hostile shot", typeof(SpriteRenderer)); obj.transform.SetParent(transform);
            var renderer = obj.GetComponent<SpriteRenderer>(); renderer.sprite = sprite; renderer.color = shotColor; renderer.sortingLayerName = "Play Field"; renderer.sortingOrder = 40;
            obj.transform.localScale = Vector3.one * shotSize;
            shot = new Shot { id = ++nextShotId, view = obj.transform };
        }
        shot.generation++;
        shot.view.position = position; shot.velocity = direction.normalized * speed;
        shot.damage = new PlayerDamageContext(damage, PlayerDamageKind.EnemyProjectile, source); shot.life = 6f;
        shot.view.gameObject.SetActive(true); active.Add(shot);
    }
    public void Lob(Vector2 target, float radius, float flightSeconds, float damage, EnemyActor source = null)
    {
        if (shells.Count >= 64) return;
        float flight = Mathf.Max(.05f, flightSeconds);
        shells.Add(new Shell { Center = target, Radius = radius, Flight = flight, Left = flight,
            Damage = new PlayerDamageContext(damage, PlayerDamageKind.EnemyProjectile, source) });
    }
    private void TickShells(float deltaTime)
    {
        int version = clearVersion;
        for (int i = shells.Count - 1; i >= 0; i--)
        {
            var shell = shells[i];
            shell.Left -= deltaTime;
            if (shell.Left > 0f) { shells[i] = shell; continue; }
            shells.RemoveAt(i);
            ShellLanded?.Invoke(shell.Center, shell.Radius);
            if (((Vector2)player.transform.position - shell.Center).sqrMagnitude <= shell.Radius * shell.Radius) player.TakeDamage(shell.Damage);
            if (version != clearVersion) return; // the hit ended the run and cleared the list
        }
    }
    private void Update()
    {
        if (player == null || Time.deltaTime <= 0f) return;
        TickShells(Time.deltaTime * (player.GetComponent<IsaacPassiveRuntime>()?.LiveProjectileTimeFactor ?? 1f));
        int version = clearVersion;
        for (int i = active.Count - 1; i >= 0; i--)
        {
            var shot = active[i]; Vector2 from = shot.view.position;
            Vector2 to = from + shot.velocity * Time.deltaTime * (player.GetComponent<IsaacPassiveRuntime>()?.LiveProjectileTimeFactor ?? 1f);
            Vector2 delta = to - from;
            bool wall = Physics2D.Linecast(from, to, 1 << 8).collider != null;
            float t = delta.sqrMagnitude > 0 ? Mathf.Clamp01(Vector2.Dot((Vector2)player.transform.position - from, delta) / delta.sqrMagnitude) : 0;
            bool hit = Vector2.Distance(playerCollider.ClosestPoint(from + delta * t), from + delta * t) <= 0.15f;
            shot.view.position = to; shot.life -= Time.deltaTime;
            if (!hit && !wall && shot.life > 0f) continue;
            var damage = shot.damage;
            shot.view.gameObject.SetActive(false); pooled.Push(shot); active.RemoveAt(i);
            // Damage listeners can end the run, clear the list and reuse this pooled shot.
            // Retire it first, then stop this update if the remaining list was cleared.
            if (hit && !wall) player.TakeDamage(damage);
            if (version != clearVersion) return;
        }
    }
    public void Clear() { clearVersion++; foreach (var shot in active) { shot.view.gameObject.SetActive(false); pooled.Push(shot); } active.Clear(); shells.Clear(); }
    private void OnDestroy() { if (Instance == this) Instance = null; }
}
