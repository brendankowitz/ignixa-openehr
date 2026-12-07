// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>
/// Finds the contexts that lie on a cycle of <c>contexts</c> references (Tarjan's strongly connected components,
/// iterative so a long chain of contexts cannot exhaust the stack).
/// </summary>
internal static class ContextCycles
{
    /// <summary>Returns, for every node on a cycle, the id of its cycle (strongly connected component); other nodes are absent.</summary>
    /// <param name="edges">Every node and the nodes it references; every referenced node is a key.</param>
    public static IReadOnlyDictionary<string, int> Find(IReadOnlyDictionary<string, IReadOnlyList<string>> edges)
    {
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        var low = new Dictionary<string, int>(StringComparer.Ordinal);
        var stack = new Stack<string>();
        var onStack = new HashSet<string>(StringComparer.Ordinal);
        var cycleOf = new Dictionary<string, int>(StringComparer.Ordinal);
        var components = 0;
        var visited = 0;

        foreach (var root in edges.Keys)
        {
            if (index.ContainsKey(root))
            {
                continue;
            }

            var work = new Stack<(string Node, int Next)>();
            Visit(root);
            work.Push((root, 0));
            while (work.TryPop(out var frame))
            {
                var (node, next) = frame;
                var targets = edges[node];
                if (next < targets.Count)
                {
                    work.Push((node, next + 1));
                    var target = targets[next];
                    if (!index.ContainsKey(target))
                    {
                        Visit(target);
                        work.Push((target, 0));
                    }
                    else if (onStack.Contains(target))
                    {
                        low[node] = Math.Min(low[node], index[target]);
                    }

                    continue;
                }

                if (work.TryPeek(out var parent))
                {
                    low[parent.Node] = Math.Min(low[parent.Node], low[node]);
                }

                if (low[node] == index[node])
                {
                    var component = new List<string>();
                    string member;
                    do
                    {
                        member = stack.Pop();
                        onStack.Remove(member);
                        component.Add(member);
                    }
                    while (member != node);

                    if (component.Count > 1 || targets.Contains(node))
                    {
                        component.ForEach(m => cycleOf.Add(m, components));
                        components++;
                    }
                }
            }
        }

        return cycleOf;

        void Visit(string node)
        {
            index[node] = low[node] = visited++;
            stack.Push(node);
            onStack.Add(node);
        }
    }
}
