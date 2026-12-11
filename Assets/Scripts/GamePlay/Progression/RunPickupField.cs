using System.Collections.Generic;
using UnityEngine;

// A bounded, reusable set of visible experience drops; no collider or Update per gem.
// Kills drop nothing. Rewards such as a destroyed corruption core place gems here.
public sealed class RunPickupField : MonoBehaviour
{
    private sealed class Drop
    {
        public Transform view;
        public float amount;
        public bool attracted;
    }
    private readonly List<Drop> active = new();
    private readonly Stack<Drop> pool = new();
    [SerializeField] private Sprite sprite;
    [SerializeField] private Color experienceColor = Color.cyan;
    [SerializeField] private float dropSize = 0.22f;
    private SurvivalRunController run;
    public int ActiveCount => active.Count;
    public void Initialize(SurvivalRunController owner)
    {
        run = owner;
    }
    public void Spawn(Vector2 position, float amount)
    {
        if (run == null) return;
        if (active.Count >= 512)
        {
            // Preserve XP instead of deleting uncollected rewards when the field is full.
            active[0].amount += amount;
            return;
        }
        Drop drop;
        if (pool.Count > 0) drop = pool.Pop();
        else
        {
            var obj = new GameObject("Run drop"); obj.transform.SetParent(transform);
            var renderer = obj.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite; renderer.color = experienceColor; renderer.sortingOrder = 20;
            renderer.sortingLayerName = "Play Field";
            obj.transform.localScale = Vector3.one * dropSize;
            drop = new Drop { view = obj.transform };
        }
        drop.amount = amount; drop.attracted = false;
        drop.view.position = position;
        drop.view.gameObject.SetActive(true); active.Add(drop);
    }
    private void Update()
    {
        if (run == null || !run.IsRunning) return;
        Vector2 target = run.Player.transform.position;
        float range = 0.65f + run.Player.Stats.PickupRange;
        for (int i = active.Count - 1; i >= 0 && run.IsRunning; i--)
        {
            var drop = active[i];
            float distance = Vector2.Distance(target, drop.view.position);
            if (distance <= range) drop.attracted = true;
            if (drop.attracted) drop.view.position = Vector2.MoveTowards(drop.view.position, target, 12f * Time.deltaTime);
            if (Vector2.Distance(target, drop.view.position) > 0.3f) continue;
            active.RemoveAt(i); drop.view.gameObject.SetActive(false); pool.Push(drop);
            run.CollectExperience(drop.amount);
        }
    }
}
