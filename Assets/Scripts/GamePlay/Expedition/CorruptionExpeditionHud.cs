using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// Saved HUD of the corruption expedition: objective line, corruption gauge, return cast bar
// and one arrow around the player for every live core that is off screen, plus one for the sanctuary.
public sealed class CorruptionExpeditionHud : MonoBehaviour
{
    [SerializeField] private CorruptionExpedition expedition;
    [SerializeField] private SurvivalRunController run;
    [SerializeField] private PlayerCorruptionStatus status;
    [SerializeField] private GameObject panel;
    [SerializeField] private Text objective;
    [Header("Corruption gauge")]
    [SerializeField] private Image gaugeFill;
    [SerializeField] private Text gaugeLabel;
    [SerializeField] private Color gaugeColor = new(0.55f, 0.9f, 0.8f);
    [SerializeField] private Color overloadedColor = new(1f, 0.35f, 0.35f);
    [Header("Return cast")]
    [SerializeField] private GameObject castBar;
    [SerializeField] private Image castFill;
    [Header("Core arrows")]
    [SerializeField, Tooltip("Saved inactive template; one copy per live core.")] private Transform arrowTemplate;
    [SerializeField, Min(0.5f)] private float arrowRadius = 2.5f;
    [SerializeField, Min(1)] private float arrowFadeDistance = 60f;
    [SerializeField, Tooltip("The arrow home, shown while the sanctuary is off screen. Clear alpha = no arrow.")]
    private Color homeArrowColor = new(0.45f, 1f, 0.55f);

    private readonly List<Transform> arrows = new();
    private Camera view;

    private void LateUpdate()
    {
        bool running = run != null && run.IsRunning;
        if (panel != null) panel.SetActive(running);
        if (!running || expedition == null) { HideArrows(0); return; }

        var alpha = run.GetComponent<AlphaRunController>();
        if (objective != null) objective.text = expedition.ObjectiveText + (alpha != null ? $" · 동전 {alpha.Coins}" : "");
        if (status != null)
        {
            if (gaugeFill != null) { gaugeFill.fillAmount = status.DisplayRatio; gaugeFill.color = status.Overloaded ? overloadedColor : gaugeColor; }
            if (gaugeLabel != null)
                gaugeLabel.text = $"오염도 {Mathf.Min(status.Corruption, status.Threshold):0}/{status.Threshold:0}" +
                    (status.Overloaded ? " · 과오염" : status.PurifiedBuffActive ? " · 정화지 강화" : "");
        }
        if (castBar != null) castBar.SetActive(expedition.Casting);
        if (castFill != null) castFill.fillAmount = expedition.CastProgress;
        UpdateArrows();
    }

    private void UpdateArrows()
    {
        if (arrowTemplate == null) return;
        if (view == null) view = Camera.main;
        Vector2 player = run.Player.transform.position;
        int used = 0;
        Color coreColor = arrowTemplate.TryGetComponent<LineRenderer>(out var template) ? template.startColor : Color.white;
        foreach (var core in expedition.Cores) if (core.Alive) Point(core.transform.position, coreColor);
        if (expedition.Sanctuary != null && homeArrowColor.a > 0) Point(expedition.Sanctuary.transform.position, homeArrowColor);
        HideArrows(used);

        void Point(Vector3 target, Color color)
        {
            Vector2 offset = (Vector2)target - player;
            if (OnScreen(target) || offset.sqrMagnitude < 0.01f) return;
            if (used == arrows.Count)
            {
                var copy = Instantiate(arrowTemplate, arrowTemplate.parent);
                copy.name = $"{arrowTemplate.name} {used + 1}";
                arrows.Add(copy);
            }
            var arrow = arrows[used++];
            Vector2 direction = offset.normalized;
            arrow.position = new Vector3(player.x + direction.x * arrowRadius, player.y + direction.y * arrowRadius, arrowTemplate.position.z);
            arrow.rotation = Quaternion.Euler(0, 0, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg);
            // Nearer targets read stronger.
            color.a *= Mathf.Lerp(1f, 0.35f, Mathf.Clamp01(offset.magnitude / arrowFadeDistance));
            if (arrow.TryGetComponent<LineRenderer>(out var line)) line.startColor = line.endColor = color;
            arrow.gameObject.SetActive(true);
        }
    }

    private bool OnScreen(Vector3 world)
    {
        if (view == null) return false;
        Vector3 point = view.WorldToViewportPoint(world);
        return point.x >= 0 && point.x <= 1 && point.y >= 0 && point.y <= 1;
    }

    private void HideArrows(int from) { for (int i = from; i < arrows.Count; i++) arrows[i].gameObject.SetActive(false); }
}
