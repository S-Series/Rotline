using System.Collections.Generic;
using UnityEngine;

// Draws where the player's attacks really hit: the arc a melee hitbox sweeps and the path a projectile covers.
// It listens to AttackAreaTrace, which reports the exact poses the hit tests use, and fills them into one mesh.
// The mesh renderer, its material and its sorting are saved in the scene; only the mesh changes at runtime.
[DisallowMultipleComponent]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public sealed class AttackAreaView : MonoBehaviour
{
    [Header("Melee swing")]
    [SerializeField] private bool showSwings = true;
    [SerializeField] private Color swingColor = new(1f, .85f, .4f, .5f);
    [SerializeField, Min(.02f), Tooltip("How long each part of the arc stays after the blade passed it.")] private float swingSeconds = .22f;
    [SerializeField, Range(1f, 30f), Tooltip("Smaller is a rounder arc.")] private float swingStepDegrees = 5f;

    [Header("Projectile trail")]
    [SerializeField] private bool showTrails = true;
    [SerializeField] private Color trailColor = new(.5f, 1f, 1f, .55f);
    [SerializeField, Min(.02f)] private float trailSeconds = .35f;
    [SerializeField, Min(.02f), Tooltip("Distance between trail points.")] private float trailSpacing = .12f;
    [SerializeField, Min(0f), Tooltip("Thin projectiles are drawn at least this wide.")] private float minimumTrailWidth = .12f;
    [SerializeField, Min(.1f), Tooltip("A longer step than this is a teleport and starts a new trail.")] private float maximumJump = 2f;
    [SerializeField, Range(8, 256)] private int maximumPoints = 96;

    private struct Column { public Vector2 A, B; public float Angle, Radius, Time; }

    private sealed class Trace
    {
        public bool Swing, Closed;
        public readonly List<Column> Columns = new();
        // Swing only: the pivot, the reach and the middle of the blade, in degrees that do not wrap.
        public Vector2 Center;
        public float Inner, Outer, Middle;
    }

    // A hitbox collider seen from its pivot: the angles and distances it covers.
    private struct Wedge { public float From, To, Inner, Outer; }

    private readonly Dictionary<object, Trace> live = new();
    private readonly List<Trace> traces = new();
    private readonly Dictionary<Collider2D, Wedge> wedges = new();
    private readonly List<Vector3> vertices = new();
    private readonly List<Color32> colors = new();
    private readonly List<int> triangles = new();
    private readonly List<Vector2> outline = new();
    private Mesh mesh;

    public int ActiveTraces => traces.Count;
    public int VertexCount => vertices.Count;
    public int TrailPoints { get; private set; }
    // The last swing drawn: how wide its arc is and how far it reaches.
    public float LastSwingDegrees { get; private set; }
    public float LastSwingReach { get; private set; }

    private void OnEnable()
    {
        mesh = new Mesh { name = "Attack Area", hideFlags = HideFlags.DontSave };
        mesh.MarkDynamic();
        GetComponent<MeshFilter>().sharedMesh = mesh;
        AttackAreaTrace.Swing += OnSwing;
        AttackAreaTrace.Body += OnBody;
        AttackAreaTrace.Ended += OnEnded;
    }

    private void OnDisable()
    {
        AttackAreaTrace.Swing -= OnSwing;
        AttackAreaTrace.Body -= OnBody;
        AttackAreaTrace.Ended -= OnEnded;
        live.Clear();
        traces.Clear();
        wedges.Clear();
        if (mesh != null) Destroy(mesh);
    }

    private Trace Open(object source, bool swing)
    {
        if (live.TryGetValue(source, out var trace)) return trace;
        trace = new Trace { Swing = swing };
        live.Add(source, trace);
        traces.Add(trace);
        return trace;
    }

    private void OnEnded(object source)
    {
        if (!live.Remove(source, out var trace)) return;
        trace.Closed = true;
    }

    private void OnSwing(Collider2D collider)
    {
        if (!showSwings || collider == null) return;
        if (!wedges.TryGetValue(collider, out var wedge)) wedges[collider] = wedge = Measure(collider);
        var pose = collider.transform;
        float scale = Mathf.Abs(pose.lossyScale.x), half = (wedge.To - wedge.From) * .5f;
        float middle = pose.eulerAngles.z + (wedge.From + wedge.To) * .5f, now = Time.time;
        var trace = Open(collider, true);
        trace.Center = pose.position;
        trace.Inner = wedge.Inner * scale;
        trace.Outer = wedge.Outer * scale;
        var columns = trace.Columns;
        if (columns.Count == 0)
        {
            trace.Middle = middle;
            columns.Add(new Column { Angle = middle - half, Time = now });
        }
        else trace.Middle += Mathf.DeltaAngle(trace.Middle, middle);

        // Grow the arc at both ends up to where the blade is now; a full turn is the most there is to draw.
        float from = trace.Middle - half, to = trace.Middle + half;
        while (columns[0].Angle > from && columns[columns.Count - 1].Angle - columns[0].Angle < 360f)
            columns.Insert(0, new Column { Angle = Mathf.Max(from, columns[0].Angle - swingStepDegrees), Time = now });
        while (columns[columns.Count - 1].Angle < to && columns[columns.Count - 1].Angle - columns[0].Angle < 360f)
            columns.Add(new Column { Angle = Mathf.Min(to, columns[columns.Count - 1].Angle + swingStepDegrees), Time = now });
        LastSwingDegrees = columns[columns.Count - 1].Angle - columns[0].Angle;
        LastSwingReach = trace.Outer;
    }

    private void OnBody(object source, Vector2 a, Vector2 b, float radius)
    {
        if (!showTrails || source == null) return;
        var trace = Open(source, false);
        var columns = trace.Columns;
        var head = new Column { A = a, B = b, Radius = radius, Time = Time.time };
        if (columns.Count > 0 && Moved(columns[columns.Count - 1], head) > maximumJump)
        {
            OnEnded(source);
            trace = Open(source, false);
            columns = trace.Columns;
        }
        // The last point follows the body until it is far enough from the one before it.
        if (columns.Count >= 2 && Moved(columns[columns.Count - 2], head) < trailSpacing) columns[columns.Count - 1] = head;
        else columns.Add(head);
        if (columns.Count > maximumPoints) columns.RemoveAt(0);
    }

    private static float Moved(Column from, Column to) => Mathf.Max((to.A - from.A).magnitude, (to.B - from.B).magnitude);

    private void LateUpdate() => Refresh();

    // Drops what has faded and rebuilds the mesh from what is left.
    public void Refresh()
    {
        float now = Time.time;
        vertices.Clear();
        colors.Clear();
        triangles.Clear();
        TrailPoints = 0;
        for (int i = traces.Count - 1; i >= 0; i--)
        {
            var trace = traces[i];
            float seconds = trace.Swing ? swingSeconds : trailSeconds;
            var columns = trace.Columns;
            // A swing fades from both ends; a trail only from its tail, so its head stays on the body.
            while (columns.Count > 0 && now - columns[0].Time >= seconds) columns.RemoveAt(0);
            while (trace.Swing && columns.Count > 0 && now - columns[columns.Count - 1].Time >= seconds) columns.RemoveAt(columns.Count - 1);
            if (columns.Count == 0)
            {
                traces.RemoveAt(i);
                if (!trace.Closed) foreach (var pair in live) if (pair.Value == trace) { live.Remove(pair.Key); break; }
                continue;
            }
            if (!trace.Swing) TrailPoints += columns.Count;
            Fill(trace, trace.Swing ? swingColor : trailColor, seconds, now);
        }
        mesh.Clear();
        if (vertices.Count == 0) return;
        mesh.SetVertices(vertices);
        mesh.SetColors(colors);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
    }

    // One strip: two vertices per column, a quad between neighbours, each column fading by its own age.
    private void Fill(Trace trace, Color color, float seconds, float now)
    {
        var columns = trace.Columns;
        if (columns.Count < 2) return;
        int first = vertices.Count;
        for (int i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            Vector2 left, right;
            if (trace.Swing)
            {
                float radians = column.Angle * Mathf.Deg2Rad;
                var direction = new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
                left = trace.Center + direction * trace.Inner;
                right = trace.Center + direction * trace.Outer;
            }
            else if ((column.B - column.A).sqrMagnitude < .0001f)
            {
                // A round body: as wide as its hit circle, across its direction of travel.
                Vector2 travel = columns[Mathf.Min(i + 1, columns.Count - 1)].A - columns[Mathf.Max(i - 1, 0)].A;
                Vector2 across = travel.sqrMagnitude > 1e-8f ? new Vector2(-travel.y, travel.x).normalized : Vector2.up;
                across *= Mathf.Max(column.Radius, minimumTrailWidth * .5f);
                left = column.A + across;
                right = column.A - across;
            }
            else
            {
                Vector2 along = (column.B - column.A).normalized * column.Radius;
                left = column.A - along;
                right = column.B + along;
            }
            var faded = color;
            faded.a *= Mathf.Clamp01(1f - (now - column.Time) / seconds);
            vertices.Add(transform.InverseTransformPoint(left));
            vertices.Add(transform.InverseTransformPoint(right));
            colors.Add(faded);
            colors.Add(faded);
            if (i == 0) continue;
            int v = first + i * 2;
            triangles.Add(v - 2); triangles.Add(v - 1); triangles.Add(v);
            triangles.Add(v); triangles.Add(v - 1); triangles.Add(v + 1);
        }
    }

    // Reads the collider's outline once, in its own space, as seen from its pivot.
    private Wedge Measure(Collider2D collider)
    {
        outline.Clear();
        switch (collider)
        {
            case PolygonCollider2D polygon:
                foreach (var point in polygon.GetPath(0)) outline.Add(point + polygon.offset);
                break;
            case BoxCollider2D box:
                AddBox(box.offset, box.size);
                break;
            case CapsuleCollider2D capsule:
                AddBox(capsule.offset, capsule.size);
                break;
            case CircleCollider2D circle:
                for (int i = 0; i < 16; i++)
                    outline.Add(circle.offset + new Vector2(Mathf.Cos(i * Mathf.PI / 8), Mathf.Sin(i * Mathf.PI / 8)) * circle.radius);
                break;
        }
        // An unknown collider is drawn as a narrow blade of length one.
        if (outline.Count < 3) return new Wedge { From = -10f, To = 10f, Inner = 0f, Outer = 1f };

        float outer = 0f, inner = float.MaxValue;
        bool inside = false;
        Vector2 sum = Vector2.zero;
        for (int i = 0, j = outline.Count - 1; i < outline.Count; j = i++)
        {
            Vector2 a = outline[j], b = outline[i], edge = b - a;
            outer = Mathf.Max(outer, b.magnitude);
            sum += b;
            float t = edge.sqrMagnitude > 0f ? Mathf.Clamp01(Vector2.Dot(-a, edge) / edge.sqrMagnitude) : 0f;
            inner = Mathf.Min(inner, (a + edge * t).magnitude);
            if ((a.y > 0f) != (b.y > 0f) && a.x + (b.x - a.x) * (-a.y / (b.y - a.y)) > 0f) inside = !inside;
        }
        bool touches = inner < outer * .02f;
        // The pivot is inside the shape, so the shape covers every direction around it.
        if (inside && !touches) return new Wedge { From = -180f, To = 180f, Inner = 0f, Outer = outer };

        float facing = Mathf.Atan2(sum.y, sum.x) * Mathf.Rad2Deg, from = 0f, to = 0f;
        foreach (var point in outline)
        {
            if (point.magnitude < outer * .02f) continue;
            float angle = Mathf.DeltaAngle(facing, Mathf.Atan2(point.y, point.x) * Mathf.Rad2Deg);
            from = Mathf.Min(from, angle);
            to = Mathf.Max(to, angle);
        }
        return new Wedge { From = facing + from, To = facing + to, Inner = touches ? 0f : inner, Outer = outer };
    }

    private void AddBox(Vector2 center, Vector2 size)
    {
        outline.Add(center + new Vector2(-size.x, -size.y) * .5f);
        outline.Add(center + new Vector2(size.x, -size.y) * .5f);
        outline.Add(center + new Vector2(size.x, size.y) * .5f);
        outline.Add(center + new Vector2(-size.x, size.y) * .5f);
    }
}
