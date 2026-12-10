using System;
using UnityEngine;

// Attack code reports every pose it tests for hits here, so a view can draw the real hit area.
// Nothing happens unless a view in the scene listens (AttackAreaView).
public static class AttackAreaTrace
{
    // A melee hitbox collider at one sampled pose of its swing.
    public static event Action<Collider2D> Swing;
    // A moving attack body: its source, the two ends of its hit line (equal for a round body) and its hit radius.
    public static event Action<object, Vector2, Vector2, float> Body;
    public static event Action<object> Ended;

    public static void ReportSwing(Collider2D collider) => Swing?.Invoke(collider);
    public static void ReportBody(object source, Vector2 a, Vector2 b, float radius) => Body?.Invoke(source, a, b, radius);
    public static void ReportEnded(object source) => Ended?.Invoke(source);
}
