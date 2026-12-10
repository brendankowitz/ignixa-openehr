// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>Tests whether every member can be assigned to one matching alternative within its occurrence bounds.</summary>
internal static class OccurrenceAssignment
{
    public static bool IsFeasible(
        IReadOnlyList<List<int>> matches, IReadOnlyList<TemplateNode> alternatives, Action<long> spendWork)
    {
        var count = matches.Count;
        spendWork(2L * alternatives.Count);
        var lower = new int[alternatives.Count];
        var upper = new int[alternatives.Count];
        var totalLower = 0;
        for (var i = 0; i < alternatives.Count; i++)
        {
            spendWork(1);
            var bounds = alternatives[i].Occurrences;
            var min = (long)(bounds.Lower ?? 0) + (bounds.Lower is not null && !bounds.LowerIncluded ? 1 : 0);
            var max = (long)(bounds.Upper ?? count) - (bounds.Upper is not null && !bounds.UpperIncluded ? 1 : 0);
            min = Math.Max(0, min);
            if (min > max || min > count - totalLower)
            {
                return false;
            }

            lower[i] = (int)min;
            upper[i] = (int)Math.Min(count, max);
            totalLower += lower[i];
        }

        spendWork(count);
        if (matches.All(m => m.Count == 1))
        {
            spendWork(2L * alternatives.Count + count);
            var counts = new int[alternatives.Count];
            foreach (var member in matches)
            {
                counts[member[0]]++;
            }

            return counts.Where((n, i) => n < lower[i] || n > upper[i]).Any() is false;
        }

        // Unit supply per member. The shared overflow edge has room for only the surplus over the
        // sum of the minima, so a full flow necessarily saturates every alternative's minimum edge.
        spendWork((long)count + alternatives.Count + 3);
        var source = count + alternatives.Count;
        var overflow = source + 1;
        var sink = overflow + 1;
        var edges = new List<Edge>[sink + 1];
        for (var i = 0; i < edges.Length; i++)
        {
            edges[i] = [];
        }

        for (var i = 0; i < count; i++)
        {
            AddEdge(source, i, 1);
            foreach (var alternative in matches[i])
            {
                AddEdge(i, count + alternative, 1);
            }
        }

        for (var i = 0; i < alternatives.Count; i++)
        {
            AddEdge(count + i, sink, lower[i]);
            AddEdge(count + i, overflow, upper[i] - lower[i]);
        }

        AddEdge(overflow, sink, count - totalLower);
        return HasFullFlow(edges, source, sink, count, spendWork);

        void AddEdge(int from, int to, int capacity)
        {
            if (capacity == 0)
            {
                return;
            }

            spendWork(2);
            edges[from].Add(new Edge(to, edges[to].Count, capacity));
            edges[to].Add(new Edge(from, edges[from].Count - 1, 0));
        }
    }

    private static bool HasFullFlow(List<Edge>[] edges, int source, int sink, int count, Action<long> spendWork)
    {
        spendWork(2L * edges.Length);
        var previous = new (int Node, Edge? Edge)[edges.Length];
        var queue = new Queue<int>(edges.Length);
        for (var flow = 0; flow < count; flow++)
        {
            spendWork(edges.Length);
            Array.Clear(previous);
            queue.Clear();
            queue.Enqueue(source);
            while (previous[sink].Edge is null && queue.TryDequeue(out var node))
            {
                spendWork(1);
                foreach (var edge in edges[node])
                {
                    spendWork(1);
                    if (edge.Capacity > 0 && edge.To != source && previous[edge.To].Edge is null)
                    {
                        previous[edge.To] = (node, edge);
                        queue.Enqueue(edge.To);
                    }
                }
            }

            if (previous[sink].Edge is null)
            {
                return false;
            }

            for (var node = sink; node != source; node = previous[node].Node)
            {
                spendWork(1);
                var edge = previous[node].Edge!;
                edge.Capacity--;
                edges[node][edge.Reverse].Capacity++;
            }
        }

        return true;
    }

    private sealed class Edge(int to, int reverse, int capacity)
    {
        public int To { get; } = to;

        public int Reverse { get; } = reverse;

        public int Capacity { get; set; } = capacity;
    }
}
