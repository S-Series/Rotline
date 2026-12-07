using System.Collections.Generic;
using UnityEngine;

// Original simple geometry; no Isaac art. The same moving polyline drives hits and its saved LineRenderer.
[CreateAssetMenu(menuName = "Game/Combat/Shapes/Scythe")]
public sealed class ScytheShapeDefinition : AttackShapeDefinition
{
    public override void BuildPoints(List<Vector2> points, float range, float radius)
    {
        points.Clear();
        for (int i = 0; i <= 12; i++)
        {
            float angle = (-100f + 200f * i / 12f) * Mathf.Deg2Rad;
            points.Add(new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius);
        }
    }
}

