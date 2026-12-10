using System.Collections.Generic;
using UnityEngine;

// Shows every hit on an enemy: the body flashes, a spark pops along the hit direction and the damage floats up.
// The spark and number are saved, inactive templates in the scene; this pools copies of them.
[DisallowMultipleComponent]
public sealed class HitFeedbackView : MonoBehaviour
{
    [SerializeField] private SpawnDirector spawner;
    [SerializeField, Tooltip("Optional: corruption cores are hit targets too.")] private CorruptionExpedition expedition;
    [SerializeField] private SpriteRenderer sparkTemplate;
    [SerializeField] private TextMesh numberTemplate;

    [Header("Flash")]
    [SerializeField] private Color flashColor = Color.white;
    [SerializeField, Min(0)] private float flashSeconds = .08f;
    [SerializeField, Min(1)] private float flashScale = 1.15f;

    [Header("Spark")]
    [SerializeField] private Color hitColor = new(1f, .95f, .6f, 1f);
    [SerializeField] private Color criticalColor = new(1f, .55f, .15f, 1f);
    [SerializeField] private Color killColor = Color.white;
    [SerializeField, Min(.01f)] private float sparkSeconds = .14f;
    [SerializeField, Min(.1f)] private float sparkSize = .9f;
    [SerializeField, Min(1)] private float killSparkScale = 2.2f;

    [Header("Number")]
    [SerializeField] private bool showNumbers = true;
    [SerializeField, Min(.05f)] private float numberSeconds = .55f;
    [SerializeField, Min(0)] private float numberRise = 1.1f;
    [SerializeField, Min(1)] private float criticalNumberScale = 1.5f;
    [SerializeField, Range(8, 256)] private int maximumNumbers = 64;

    private sealed class Flash
    {
        public EnemyActor Enemy;
        public uint Version;
        public SpriteRenderer[] Renderers;
        public Color[] Colors;
        public Vector3 Scale;
        public float Until;
    }

    private struct Spark { public SpriteRenderer Renderer; public float Start, Seconds, Size; public Color Color; }
    private struct Number { public TextMesh Text; public float Start; public Vector3 Origin; public Color Color; public float Scale; }

    private readonly Dictionary<EnemyActor, Flash> flashes = new();
    private readonly List<Flash> flashList = new();
    private readonly HashSet<EnemyActor> cores = new();
    private readonly List<Spark> sparks = new();
    private readonly List<Number> numbers = new();
    private readonly Stack<SpriteRenderer> freeSparks = new();
    private readonly Stack<TextMesh> freeNumbers = new();
    private Vector3 numberBaseScale;

    public int ActiveSparks => sparks.Count;
    public int ActiveNumbers => numbers.Count;
    public string LastNumber { get; private set; }

    private void OnEnable()
    {
        if (sparkTemplate == null || numberTemplate == null || spawner == null)
        {
            Debug.LogError($"{name}: hit feedback needs the spawner and its saved spark and number templates.", this);
            enabled = false;
            return;
        }
        numberBaseScale = numberTemplate.transform.localScale;
        spawner.EnemySpawned += Watch;
        if (expedition != null) expedition.CoreSpawned += WatchCore;
    }

    private void OnDisable()
    {
        if (spawner != null) spawner.EnemySpawned -= Watch;
        if (expedition != null) expedition.CoreSpawned -= WatchCore;
        foreach (var flash in flashList) Restore(flash);
        flashList.Clear();
        flashes.Clear();
    }

    // A pooled enemy drops its listeners when it is reset, so every spawn subscribes again.
    private void Watch(EnemyActor enemy) => enemy.Damaged += OnDamaged;

    // A core keeps its listeners for its whole life in the pool.
    private void WatchCore(CorruptionCore core)
    {
        if (core.Actor != null && cores.Add(core.Actor)) core.Actor.Damaged += OnDamaged;
    }

    private void OnDamaged(EnemyActor enemy, DamageContext context, DamageResult result)
    {
        if (!isActiveAndEnabled || result.AppliedDamage <= 0) return;
        Vector3 position = enemy.transform.position;
        Color color = result.Killed ? killColor : result.WasCritical ? criticalColor : hitColor;
        AddSpark(position, context.Direction, color, result.Killed ? killSparkScale : result.WasCritical ? 1.4f : 1f);
        if (showNumbers) AddNumber(position, result.AppliedDamage, result.WasCritical);
        if (result.Killed) { if (flashes.TryGetValue(enemy, out var running)) End(running); }
        else StartFlash(enemy);
    }

    private void StartFlash(EnemyActor enemy)
    {
        if (flashSeconds <= 0) return;
        if (flashes.TryGetValue(enemy, out var flash))
        {
            flash.Until = Time.time + flashSeconds;
            return;
        }
        flash = new Flash
        {
            Enemy = enemy, Version = enemy.SpawnVersion, Renderers = enemy.GetComponentsInChildren<SpriteRenderer>(),
            Scale = enemy.transform.localScale, Until = Time.time + flashSeconds
        };
        flash.Colors = new Color[flash.Renderers.Length];
        for (int i = 0; i < flash.Renderers.Length; i++)
        {
            flash.Colors[i] = flash.Renderers[i].color;
            flash.Renderers[i].color = new Color(flashColor.r, flashColor.g, flashColor.b, flash.Colors[i].a);
        }
        enemy.transform.localScale = flash.Scale * flashScale;
        flashes[enemy] = flash;
        flashList.Add(flash);
    }

    private void End(Flash flash)
    {
        Restore(flash);
        flashes.Remove(flash.Enemy);
        flashList.Remove(flash);
    }

    private static void Restore(Flash flash)
    {
        // A reused enemy already got its own look back from its spawn.
        if (flash.Enemy == null || flash.Enemy.SpawnVersion != flash.Version) return;
        for (int i = 0; i < flash.Renderers.Length; i++)
            if (flash.Renderers[i] != null) flash.Renderers[i].color = flash.Colors[i];
        flash.Enemy.transform.localScale = flash.Scale;
    }

    private void AddSpark(Vector3 position, Vector2 direction, Color color, float scale)
    {
        var renderer = freeSparks.Count > 0 ? freeSparks.Pop() : Instantiate(sparkTemplate, sparkTemplate.transform.parent);
        // A diamond when the hit has no direction, a streak along it otherwise.
        float angle = direction.sqrMagnitude > .0001f ? Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg : 45f;
        renderer.transform.SetPositionAndRotation(new Vector3(position.x, position.y, sparkTemplate.transform.position.z), Quaternion.Euler(0, 0, angle));
        renderer.gameObject.SetActive(true);
        sparks.Add(new Spark { Renderer = renderer, Start = Time.time, Seconds = sparkSeconds * Mathf.Sqrt(scale), Size = sparkSize * scale, Color = color });
    }

    private void AddNumber(Vector3 position, float damage, bool critical)
    {
        if (numbers.Count >= maximumNumbers) Release(0);
        var text = freeNumbers.Count > 0 ? freeNumbers.Pop() : Instantiate(numberTemplate, numberTemplate.transform.parent);
        LastNumber = text.text = Mathf.Max(1, Mathf.RoundToInt(damage)) + (critical ? "!" : "");
        // Spread repeated hits a little so they stay readable.
        var origin = new Vector3(position.x + Random.Range(-.35f, .35f), position.y + .6f, numberTemplate.transform.position.z);
        text.transform.position = origin;
        text.gameObject.SetActive(true);
        numbers.Add(new Number { Text = text, Start = Time.time, Origin = origin, Color = critical ? criticalColor : hitColor, Scale = critical ? criticalNumberScale : 1f });
    }

    private void Release(int index)
    {
        numbers[index].Text.gameObject.SetActive(false);
        freeNumbers.Push(numbers[index].Text);
        numbers.RemoveAt(index);
    }

    private void LateUpdate()
    {
        float now = Time.time;
        for (int i = flashList.Count - 1; i >= 0; i--)
            if (now >= flashList[i].Until || flashList[i].Enemy == null || flashList[i].Enemy.SpawnVersion != flashList[i].Version) End(flashList[i]);

        for (int i = sparks.Count - 1; i >= 0; i--)
        {
            var spark = sparks[i];
            float t = (now - spark.Start) / spark.Seconds;
            if (t >= 1)
            {
                spark.Renderer.gameObject.SetActive(false);
                freeSparks.Push(spark.Renderer);
                sparks.RemoveAt(i);
                continue;
            }
            // A streak along the hit that stretches, thins and fades.
            float eased = 1 - (1 - t) * (1 - t);
            spark.Renderer.transform.localScale = new Vector3(Mathf.Lerp(.7f, 1.7f, eased) * spark.Size, Mathf.Lerp(.35f, .05f, eased) * spark.Size, 1);
            var color = spark.Color;
            color.a *= 1 - t * t;
            spark.Renderer.color = color;
        }

        for (int i = numbers.Count - 1; i >= 0; i--)
        {
            var number = numbers[i];
            float t = (now - number.Start) / numberSeconds;
            if (t >= 1) { Release(i); continue; }
            // Pop in, rise quickly, then hang and fade.
            float pop = t < .15f ? Mathf.Lerp(1.5f, 1f, t / .15f) : 1f;
            number.Text.transform.position = number.Origin + Vector3.up * (numberRise * (1 - (1 - t) * (1 - t)));
            number.Text.transform.localScale = numberBaseScale * (number.Scale * pop);
            var color = number.Color;
            color.a *= t < .6f ? 1f : 1 - (t - .6f) / .4f;
            number.Text.color = color;
        }
    }
}
