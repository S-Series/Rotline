using System.Collections.Generic;
using UnityEngine;

// Warns before enemy attacks so they can be read and dodged.
// Melee: an enemy in reach stops and winds up; a circle shows the area that will be hit and fills until the hit lands.
// Aimed shots: a line shows the aim, then freezes and turns bright shortly before the shot leaves along it.
// Dashes (charger) draw the same line over the distance the dash covers.
// Self-destructs (bomber) use the melee circle for the blast radius: it fills during the fuse and flashes on the blast.
// Lobbed shells (mortar) use the same circle on the landing spot: it fills during the flight and flashes on landing.
// The markers are saved, inactive templates below this object; this pools copies of them.
[DisallowMultipleComponent]
public sealed class EnemyAttackTelegraphs : MonoBehaviour
{
    [SerializeField] private SpawnDirector spawner;

    [Header("Melee wind-up")]
    [SerializeField, Min(.05f), Tooltip("Seconds between the warning and the hit. The enemy stands still meanwhile.")]
    private float meleeWindUpSeconds = .45f;
    [SerializeField, Min(0), Tooltip("Seconds after a hit before the same enemy can wind up again.")]
    private float meleeRestSeconds = .6f;
    [SerializeField, Min(0), Tooltip("Enemies that hurt by touch hit this far past their body.")]
    private float touchPadding = .2f;
    [SerializeField, Tooltip("Outline of the hit area. Its first child is the fill that grows during the wind-up.")]
    private SpriteRenderer meleeTemplate;
    [SerializeField, Tooltip("Flashes over the area when the hit lands.")]
    private SpriteRenderer strikeTemplate;
    [SerializeField, Min(0)] private float strikeFlashSeconds = .12f;

    [Header("Aimed shot")]
    [SerializeField, Min(0), Tooltip("Seconds the aim line shows before a shot.")]
    private float aimWarnSeconds = .7f;
    [SerializeField, Min(0), Tooltip("The aim freezes this long before the shot. Step aside after it turns bright.")]
    private float aimLockSeconds = .25f;
    [SerializeField] private SpriteRenderer aimTemplate;
    [SerializeField] private Color aimLockedColor = new(1f, .95f, .8f, .95f);
    [SerializeField, Min(.5f)] private float aimLength = 7f;
    [SerializeField, Min(.01f)] private float aimWidth = .08f;
    [SerializeField, Min(1)] private float aimLockedWidthScale = 2.5f;

    private struct Watched { public EnemyActor Enemy; public uint Version; public AlphaEnemyOffense Offense; }
    // A self-destructed enemy is gone at once and a shell never had one, so their flashes are kept here instead.
    private struct Blast { public Vector2 Center; public float Radius, Time; }

    private readonly List<Watched> watched = new();
    private readonly List<Blast> blasts = new();
    private readonly List<SpriteRenderer> meleeMarkers = new(), meleeFills = new(), strikeMarkers = new(), aimMarkers = new();
    private Color fillColor, strikeColor, aimColor;

    public int ActiveMeleeWarnings { get; private set; } // wind-ups, fuses and shells in flight
    public int ActiveStrikeFlashes { get; private set; }
    public int ActiveAimLines { get; private set; }

    private void OnEnable()
    {
        var fill = meleeTemplate != null && meleeTemplate.transform.childCount > 0 ? meleeTemplate.transform.GetChild(0).GetComponent<SpriteRenderer>() : null;
        if (spawner == null || fill == null || strikeTemplate == null || aimTemplate == null)
        {
            Debug.LogError($"{name}: attack telegraphs need the spawner and the saved melee (with a fill child), strike and aim templates.", this);
            enabled = false;
            return;
        }
        fillColor = fill.color;
        strikeColor = strikeTemplate.color;
        aimColor = aimTemplate.color;
        spawner.EnemySpawned += Watch;
        AlphaHostileShots.ShellLanded += OnExploded;
    }

    private void OnDisable()
    {
        if (spawner != null) spawner.EnemySpawned -= Watch;
        AlphaHostileShots.ShellLanded -= OnExploded;
        watched.Clear();
        blasts.Clear();
        ActiveMeleeWarnings = ActiveStrikeFlashes = ActiveAimLines = 0;
        HideFrom(meleeMarkers, 0);
        HideFrom(strikeMarkers, 0);
        HideFrom(aimMarkers, 0);
    }

    // A pooled enemy forgets its wind-up when it is reset, so every spawn gets it again.
    private void Watch(EnemyActor enemy)
    {
        enemy.SetMeleeWindUp(meleeWindUpSeconds, meleeRestSeconds, touchPadding);
        var offense = enemy.GetComponent<AlphaEnemyOffense>();
        if (offense != null) offense.AimLockSeconds = aimLockSeconds;
        watched.Add(new Watched { Enemy = enemy, Version = enemy.SpawnVersion, Offense = offense });
        if (enemy.Definition.Explodes) enemy.Exploded += OnExploded; // the actor drops it when it is pooled
    }

    private void OnExploded(Vector2 center, float radius) => blasts.Add(new Blast { Center = center, Radius = radius, Time = Time.time });

    private void LateUpdate()
    {
        int melee = 0, strikes = 0, aims = 0;
        for (int i = watched.Count - 1; i >= 0; i--)
        {
            var enemy = watched[i].Enemy;
            if (enemy == null || enemy.SpawnVersion != watched[i].Version || !enemy.isActiveAndEnabled)
            {
                watched[i] = watched[^1];
                watched.RemoveAt(watched.Count - 1);
                continue;
            }

            if (enemy.WindingUp)
                AreaWarning(melee++, enemy.transform.position, enemy.StrikeRadius, enemy.WindUpProgress);
            else if (!enemy.IsDead && Time.time - enemy.LastStrikeTime < strikeFlashSeconds)
                StrikeFlash(strikes++, enemy.LastStrikePosition, enemy.StrikeRadius, enemy.LastStrikeTime);

            var offense = watched[i].Offense;
            if (offense != null && offense.AimedShotIn < aimWarnSeconds)
                AimLine(aims++, enemy.transform.position, offense.Aim, aimLength, offense.AimLocked, 1f - offense.AimedShotIn / aimWarnSeconds);
            var dash = enemy.Dash;
            if (dash != null && dash.Aiming && !enemy.IsDead)
                AimLine(aims++, enemy.transform.position, dash.Aim, dash.Length, dash.AimLocked, dash.AimProgress);
        }
        for (int i = blasts.Count - 1; i >= 0; i--)
        {
            if (Time.time - blasts[i].Time < strikeFlashSeconds) StrikeFlash(strikes++, blasts[i].Center, blasts[i].Radius, blasts[i].Time);
            else blasts.RemoveAt(i);
        }
        var shots = AlphaHostileShots.Instance;
        if (shots != null)
            foreach (var shell in shots.Shells) AreaWarning(melee++, shell.Center, shell.Radius, shell.Progress);
        HideFrom(meleeMarkers, ActiveMeleeWarnings = melee);
        HideFrom(strikeMarkers, ActiveStrikeFlashes = strikes);
        HideFrom(aimMarkers, ActiveAimLines = aims);
    }

    // The outline of the area that will be hit, with a fill that grows until the hit lands.
    private void AreaWarning(int index, Vector2 center, float radius, float progress)
    {
        if (index == meleeMarkers.Count)
        {
            meleeMarkers.Add(Instantiate(meleeTemplate, meleeTemplate.transform.parent));
            meleeFills.Add(meleeMarkers[index].transform.GetChild(0).GetComponent<SpriteRenderer>());
        }
        var outline = Show(meleeMarkers[index]);
        var fill = meleeFills[index];
        Circle(outline, center, radius);
        fill.transform.localScale = Vector3.one * (progress * Width(outline) / Width(fill));
        fill.color = Fade(fillColor, Mathf.Lerp(.45f, 1f, progress));
    }

    // Fades out over the area a hit landed on.
    private void StrikeFlash(int index, Vector2 center, float radius, float struckAt)
    {
        if (index == strikeMarkers.Count) strikeMarkers.Add(Instantiate(strikeTemplate, strikeTemplate.transform.parent));
        var flash = Show(strikeMarkers[index]);
        Circle(flash, center, radius);
        flash.color = Fade(strikeColor, 1f - (Time.time - struckAt) / strikeFlashSeconds);
    }

    // Fades in while it tracks, then snaps bright when the aim is frozen.
    private void AimLine(int index, Vector2 from, Vector2 aim, float length, bool locked, float progress)
    {
        if (index == aimMarkers.Count) aimMarkers.Add(Instantiate(aimTemplate, aimTemplate.transform.parent));
        var line = Show(aimMarkers[index]);
        var size = line.sprite != null ? line.sprite.bounds.size : Vector3.one;
        Vector2 middle = from + aim * (length * .5f);
        line.transform.SetPositionAndRotation(new Vector3(middle.x, middle.y, aimTemplate.transform.position.z),
            Quaternion.Euler(0, 0, Mathf.Atan2(aim.y, aim.x) * Mathf.Rad2Deg));
        line.transform.localScale = new Vector3(length / size.x, aimWidth * (locked ? aimLockedWidthScale : 1f) / size.y, 1);
        line.color = locked ? aimLockedColor : Fade(aimColor, Mathf.Lerp(.35f, 1f, progress));
    }

    private static SpriteRenderer Show(SpriteRenderer marker)
    {
        if (!marker.gameObject.activeSelf) marker.gameObject.SetActive(true);
        return marker;
    }

    private static void HideFrom(List<SpriteRenderer> markers, int first)
    {
        for (int i = first; i < markers.Count; i++)
            if (markers[i] != null && markers[i].gameObject.activeSelf) markers[i].gameObject.SetActive(false);
    }

    private static float Width(SpriteRenderer renderer) => renderer.sprite != null ? renderer.sprite.bounds.size.x : 1f;

    private static void Circle(SpriteRenderer marker, Vector2 center, float radius)
    {
        marker.transform.position = new Vector3(center.x, center.y, marker.transform.position.z);
        marker.transform.localScale = Vector3.one * (radius * 2f / Width(marker));
    }

    private static Color Fade(Color color, float alpha) { color.a *= Mathf.Clamp01(alpha); return color; }
}
