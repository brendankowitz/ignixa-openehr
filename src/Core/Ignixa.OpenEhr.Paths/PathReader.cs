// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Paths;

/// <summary>
/// Selects the values an <see cref="ArchetypePath"/> names in a typed RM object graph, through the generated
/// <see cref="RmTypeRegistry"/> getters (no reflection).
/// </summary>
/// <remarks>
/// <para>
/// Each attribute step reads the attribute from every current selection in order. A container fans out to its
/// non-null elements (list order, or dictionary value order for hashes, one element per byte for
/// <c>Array&lt;Octet&gt;</c>); a single-valued attribute yields its value when it is not null. The node id
/// predicate compares <c>archetype_node_id</c> and the name predicate compares <c>name/value</c>, both ordinally.
/// A position is one-based, counted among the values of one parent that pass the other predicates.
/// </para>
/// <para>
/// <c>..</c> steps to the linked <see cref="RmSelection.Parent"/>; results keep first-occurrence order and each
/// parent selection appears once. Absolute paths start from the original root, relative paths from the
/// selection passed in.
/// </para>
/// <para>
/// A step that cannot match yields nothing rather than throwing: an unknown attribute, an absent value, a value
/// whose type is not registered (primitives, or subclasses defined outside the RM library), or <c>..</c> above
/// the root. Only invalid arguments throw. The graph is read, never modified, so concurrent calls over a graph
/// that is not being mutated are safe.
/// </para>
/// </remarks>
public static class PathReader
{
    private const string ArchetypeNodeIdAttribute = "archetype_node_id";
    private const string NameAttribute = "name";
    private const string ValueAttribute = "value";

    /// <summary>Selects the values <paramref name="path"/> names, starting from <paramref name="root"/>.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="root"/> or <paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException">The CLR type of <paramref name="root"/> is not a registered RM type.</exception>
    public static IReadOnlyList<RmSelection> Select(object root, ArchetypePath path)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(path);
        if (!RmTypeRegistry.TryGetByClrType(root.GetType(), out var info))
        {
            throw new ArgumentException($"{root.GetType()} is not a registered RM type.", nameof(root));
        }

        return Evaluate(new RmSelection(root, info.RmName, parent: null, ArchetypePath.Root), path);
    }

    /// <summary>
    /// Selects the values <paramref name="path"/> names, starting from <paramref name="context"/> when the path is
    /// relative or from the root <paramref name="context"/> was selected from when it is absolute.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> or <paramref name="path"/> is null.</exception>
    public static IReadOnlyList<RmSelection> Select(RmSelection context, ArchetypePath path)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(path);

        var start = context;
        while (path.IsAbsolute && start.Parent is not null)
        {
            start = start.Parent;
        }

        return Evaluate(start, path);
    }

    private static List<RmSelection> Evaluate(RmSelection start, ArchetypePath path)
    {
        List<RmSelection> current = [start];
        foreach (var segment in path.Segments)
        {
            if (current.Count == 0)
            {
                break;
            }

            current = segment.IsParent ? Parents(current) : Children(current, segment);
        }

        return current;
    }

    private static List<RmSelection> Parents(List<RmSelection> selections)
    {
        var seen = new HashSet<RmSelection>(ReferenceEqualityComparer.Instance);
        var parents = new List<RmSelection>();
        foreach (var selection in selections)
        {
            if (selection.Parent is { } parent && seen.Add(parent))
            {
                parents.Add(parent);
            }
        }

        return parents;
    }

    private static List<RmSelection> Children(List<RmSelection> parents, ArchetypePathSegment segment)
    {
        var children = new List<RmSelection>();
        foreach (var parent in parents)
        {
            if (!RmTypeRegistry.TryGetByClrType(parent.Node.GetType(), out var owner)
                || owner.FindAttribute(segment.Attribute!) is not { } attribute
                || attribute.Get(parent.Node) is not { } value)
            {
                continue;
            }

            if (attribute.IsContainer)
            {
                SelectElements(parent, attribute, value, segment, children);
            }
            else if (Matches(value, segment) && segment.Position is null or { Value: 1 })
            {
                children.Add(Child(parent, attribute, value, EmittedNodeId(value), position: null));
            }
        }

        return children;
    }

    private static void SelectElements(RmSelection parent, RmAttributeInfo attribute, object container, ArchetypePathSegment segment, List<RmSelection> children)
    {
        // Two counters per element: 'matched' implements the path's position (among elements passing the node
        // id and name predicates); 'all' and 'byNodeId' give the occurrence path's position (among siblings
        // carrying the same emitted node id, or among all siblings when none is emitted) so that it round-trips.
        var matched = 0;
        var all = 0;
        Dictionary<string, int>? byNodeId = null;
        foreach (var element in container is IDictionary dictionary ? dictionary.Values : (IEnumerable)container)
        {
            if (element is null)
            {
                continue;
            }

            all++;
            var nodeId = EmittedNodeId(element);
            var ordinal = all;
            if (nodeId is not null)
            {
                byNodeId ??= new Dictionary<string, int>(StringComparer.Ordinal);
                ordinal = byNodeId[nodeId] = byNodeId.GetValueOrDefault(nodeId) + 1;
            }

            if (!Matches(element, segment))
            {
                continue;
            }

            matched++;
            if (segment.Position is null)
            {
                children.Add(Child(parent, attribute, element, nodeId, ordinal));
            }
            else if (segment.Position.Value == matched)
            {
                children.Add(Child(parent, attribute, element, nodeId, ordinal));
                return;
            }
        }
    }

    private static RmSelection Child(RmSelection parent, RmAttributeInfo attribute, object node, string? nodeId, int? position)
    {
        var rmTypeName = RmTypeRegistry.TryGetByClrType(node.GetType(), out var info) ? info.RmName : attribute.RmTypeName;
        var path = parent.Path.Append(attribute.Name, nodeId, position);
        return new RmSelection(node, rmTypeName, parent, path);
    }

    private static bool Matches(object node, ArchetypePathSegment segment) =>
        (segment.NodeId is null || string.Equals(ArchetypeNodeId(node), segment.NodeId.Value, StringComparison.Ordinal))
        && (segment.Name is null || string.Equals(NameValue(node), segment.Name.Value, StringComparison.Ordinal));

    private static string? EmittedNodeId(object node) =>
        ArchetypeNodeId(node) is { } nodeId && ArchetypePathSyntax.IsNodeId(nodeId) ? nodeId : null;

    private static string? ArchetypeNodeId(object node) => Read(node, ArchetypeNodeIdAttribute) as string;

    private static string? NameValue(object node) =>
        Read(node, NameAttribute) is { } name ? Read(name, ValueAttribute) as string : null;

    /// <summary>Reads an attribute by RM name; null when the node's type is not registered or lacks it.</summary>
    private static object? Read(object node, string attributeName) =>
        RmTypeRegistry.TryGetByClrType(node.GetType(), out var info) && info.FindAttribute(attributeName) is { } attribute
            ? attribute.Get(node)
            : null;
}
