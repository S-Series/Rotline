using System;
using System.Collections.Generic;
using UnityEngine;

// Cardinal A*: every emitted step is a legal one-cell edge. Work is resumable between pops.
internal sealed class ExpeditionCellSearch
{
    private static readonly Vector3Int[] Steps = { Vector3Int.left, Vector3Int.right, Vector3Int.down, Vector3Int.up };
    private readonly Dictionary<Vector3Int, Visit> visits = new();
    private readonly List<OpenCell> open = new();
    private readonly Func<Vector3Int, Vector3Int, bool> canTraverse;
    private Vector3Int goal;

    private readonly struct Visit
    {
        internal readonly int Cost;
        internal readonly Vector3Int Previous;
        internal Visit(int cost, Vector3Int previous) { Cost = cost; Previous = previous; }
    }

    private readonly struct OpenCell
    {
        internal readonly Vector3Int Cell;
        internal readonly int Cost;
        internal readonly int Score;
        internal OpenCell(Vector3Int cell, int cost, int score) { Cell = cell; Cost = cost; Score = score; }
    }

    internal bool Complete { get; private set; }
    internal bool Found { get; private set; }
    internal int Discovered => visits.Count;

    internal ExpeditionCellSearch(Func<Vector3Int, Vector3Int, bool> canTraverse) => this.canTraverse = canTraverse;

    internal void Begin(Vector3Int origin, Vector3Int target)
    {
        visits.Clear();
        open.Clear();
        goal = target;
        Found = false;
        Complete = false;
        visits.Add(origin, new Visit(0, origin));
        Push(new OpenCell(origin, 0, Distance(origin, target)));
    }

    internal int Advance(int budget)
    {
        int work = 0;
        while (!Complete && open.Count > 0 && work < budget)
        {
            var current = Pop();
            work++;
            if (visits[current.Cell].Cost != current.Cost) continue;
            if (current.Cell == goal)
            {
                Found = true;
                Complete = true;
                break;
            }
            int cost = current.Cost + 1;
            foreach (var step in Steps)
            {
                Vector3Int next = current.Cell + step;
                if ((visits.TryGetValue(next, out var previous) && cost >= previous.Cost) || !canTraverse(current.Cell, next)) continue;
                visits[next] = new Visit(cost, current.Cell);
                Push(new OpenCell(next, cost, cost + Distance(next, goal)));
            }
        }
        Complete |= open.Count == 0;
        return work;
    }

    internal Vector3Int Previous(Vector3Int cell) => visits[cell].Previous;

    private static int Distance(Vector3Int a, Vector3Int b) => Math.Abs(a.x - b.x) + Math.Abs(a.y - b.y);

    private static bool Earlier(OpenCell a, OpenCell b)
    {
        if (a.Score != b.Score) return a.Score < b.Score;
        // Prefer progressing toward the goal on equal f-cost, then use a stable coordinate tie-break.
        if (a.Cost != b.Cost) return a.Cost > b.Cost;
        return a.Cell.x != b.Cell.x ? a.Cell.x < b.Cell.x : a.Cell.y < b.Cell.y;
    }

    private void Push(OpenCell value)
    {
        int index = open.Count;
        open.Add(value);
        while (index > 0)
        {
            int parent = (index - 1) / 2;
            if (!Earlier(value, open[parent])) break;
            open[index] = open[parent];
            index = parent;
        }
        open[index] = value;
    }

    private OpenCell Pop()
    {
        OpenCell result = open[0];
        int last = open.Count - 1;
        OpenCell value = open[last];
        open.RemoveAt(last);
        if (last == 0) return result;

        int index = 0;
        while (index * 2 + 1 < last)
        {
            int child = index * 2 + 1;
            if (child + 1 < last && Earlier(open[child + 1], open[child])) child++;
            if (!Earlier(open[child], value)) break;
            open[index] = open[child];
            index = child;
        }
        open[index] = value;
        return result;
    }
}
