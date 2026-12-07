// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.CompilerServices;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// Evaluates relative archetype paths step by step over <see cref="PathReader"/>, keeping only bound occurrences
/// (<see cref="OccurrenceBindings"/>). A step naming an attribute an ELEMENT lacks but its value has
/// (<c>items[at0005]/defining_code/code_string</c>) reads the ELEMENT's value, as FHIR Connect conditions spell value
/// attributes under the element (openFHIR core HelpersCreator.java:640-680 at 554a83b5).
/// </summary>
/// <remarks>Owned by one conversion; caches the single-step paths of each path it evaluates. Not thread-safe.</remarks>
internal sealed class OpenEhrSelector
{
    private static readonly ArchetypePath ValueStep = ArchetypePath.Parse("value").Path!;

    /// <summary>The unresolved "attribute" <see cref="Select"/> reports for a path whose <c>..</c> step has no known parent where the data ends.</summary>
    public const string UnvalidatedStep = "..";

    /// <summary>Says what is wrong with a path, from the unresolved attribute <see cref="Select"/> reported, for an issue message.</summary>
    public static string Describe(string unresolved) => unresolved == UnvalidatedStep
        ? "has a '..' step whose parent RM type is not known where the data ends, so the rest of it cannot be validated"
        : $"names the RM attribute '{unresolved}', which no RM type it can reach there has";

    private readonly ConditionalWeakTable<ArchetypePath, ArchetypePath[]> _steps = new();

    /// <summary>
    /// Selects what <paramref name="relative"/> names below <paramref name="from"/> (<paramref name="from"/> itself when
    /// null). <paramref name="unresolvedAttribute"/> names the attribute of the first step none of the nodes reached has,
    /// which makes an empty result a mapping error rather than absent data.
    /// </summary>
    public IReadOnlyList<RmSelection> Select(RmSelection from, ArchetypePath? relative, OccurrenceBindings bindings, out string? unresolvedAttribute)
    {
        unresolvedAttribute = null;
        if (relative is null)
        {
            return [from];
        }

        List<RmSelection> current = [from];
        var steps = _steps.GetValue(relative, Split);
        for (var index = 0; index < steps.Length; index++)
        {
            var segment = relative.Segments[index];
            var next = new List<RmSelection>();
            var seenParents = segment.IsParent ? new HashSet<string>(StringComparer.Ordinal) : null;
            foreach (var selection in current)
            {
                foreach (var child in Step(selection, steps[index], segment))
                {
                    // A parent was already selected on the way down. Only descent chooses a container item.
                    if (seenParents is not null ? seenParents.Add(child.Path.Text) : bindings.Allows(child, segment.NodeId?.Value))
                    {
                        next.Add(child);
                    }
                }
            }

            if (next.Count == 0)
            {
                unresolvedAttribute = segment.Attribute is { } attribute && !current.Exists(selection => HasAttribute(selection.Node, attribute)) ? attribute
                    : UnknownAttribute(current, relative.Segments, index);
                return [];
            }

            current = next;
        }

        return current;
    }

    private static IReadOnlyList<RmSelection> Step(RmSelection selection, ArchetypePath step, ArchetypePathSegment segment)
    {
        var children = PathReader.Select(selection, step);
        if (children.Count > 0 || segment.Attribute is not { } attribute || selection.Node is not Element { Value: { } value } element
            || OwnsAttribute(element, attribute) || !OwnsAttribute(value, attribute))
        {
            return children;
        }

        return PathReader.Select(PathReader.Select(selection, ValueStep)[0], step);
    }

    /// <summary>Whether the node's RM type has the attribute; an ELEMENT also answers for its value's attributes.</summary>
    private static bool HasAttribute(object node, string attribute) =>
        OwnsAttribute(node, attribute) || (node is Element { Value: { } value } && OwnsAttribute(value, attribute));

    private static bool OwnsAttribute(object node, string attribute) =>
        RmTypeRegistry.TryGetByClrType(node.GetType(), out var info) && info.FindAttribute(attribute) is not null;

    /// <summary>
    /// Where the data ends (no occurrence at step <paramref name="from"/>), checks the rest of the path against the RM
    /// statically: the first attribute name that no RM type the path can reach there has (the types of
    /// <paramref name="current"/>, then every type conforming to each attribute's declared type; an ELEMENT also through
    /// any data value, as <see cref="Step"/> reads). A <c>..</c> step returns to the types of the level above: one the
    /// static walk went through, or the RM parents of the last occurrences found. When no parent is known (above the
    /// root) the rest cannot be validated and <see cref="UnvalidatedStep"/> is returned. Null when every name exists on
    /// some reachable type. At-codes cannot be checked without the template, so only names are.
    /// </summary>
    private static string? UnknownAttribute(IReadOnlyList<RmSelection> current, IReadOnlyList<ArchetypePathSegment> segments, int from)
    {
        var positions = current.Select(TypePosition.At).ToList();
        for (var index = from; index < segments.Count; index++)
        {
            if (segments[index].Attribute is not { } name)
            {
                positions = [.. positions.SelectMany(position => position.Parents).Distinct()];
                if (positions.Count == 0)
                {
                    return UnvalidatedStep;
                }

                continue;
            }

            positions = TypePosition.Descend(positions, name);
            if (positions.Count == 0)
            {
                return name;
            }
        }

        return null;
    }

    // Keep parent edges, not just the set of types at the previous path segment: an implicit ELEMENT.value
    // is an actual RM level, and only the types that supplied an attribute can be its parents.
    private sealed class TypePosition(RmTypeInfo? type, IReadOnlyList<TypePosition> parents, RmSelection? data = null)
    {
        public IReadOnlyList<TypePosition> Parents => data?.Parent is { } parent ? [At(parent)] : parents;

        public static TypePosition At(RmSelection selection) =>
            new(RmTypeRegistry.TryGetByClrType(selection.Node.GetType(), out var info) ? info : null, [], selection);

        public static List<TypePosition> Descend(List<TypePosition> positions, string name)
        {
            // Share the next level for parents with the same declared attribute type; don't enumerate
            // every possible sequence of concrete subtypes. A primitive still has a parent but no attributes.
            var edges = positions.SelectMany(position => position.Edges(name)).GroupBy(edge => edge.TypeName, StringComparer.Ordinal);
            List<TypePosition> next = [];
            foreach (var group in edges)
            {
                var owners = group.Select(edge => edge.Owner).ToArray();
                next.AddRange(Conforming(group.Key).DefaultIfEmpty().Select(child => new TypePosition(child, owners)));
            }

            return next;
        }

        private IEnumerable<(string TypeName, TypePosition Owner)> Edges(string name)
        {
            if (type?.FindAttribute(name) is { } own)
            {
                yield return (own.RmTypeName, this);
            }
            else if (type?.Conforms("ELEMENT") == true)
            {
                var values = data?.Node is Element { Value: { } value } && RmTypeRegistry.TryGetByClrType(value.GetType(), out var actual)
                    ? [actual] : Conforming("DATA_VALUE");
                foreach (var valueType in values)
                {
                    if (valueType.FindAttribute(name) is { } attribute)
                    {
                        yield return (attribute.RmTypeName, new TypePosition(valueType, [this]));
                    }
                }
            }
        }
    }

    /// <summary>The registered RM types conforming to a declared type (by its generic name, so <c>EVENT</c> covers every closure); none for a primitive.</summary>
    private static IEnumerable<RmTypeInfo> Conforming(string declaredType)
    {
        var generic = declaredType.Split('<')[0].Trim();
        return RmTypeRegistry.All.Where(type => !type.IsEnumeration && type.Conforms(generic));
    }

    private static ArchetypePath[] Split(ArchetypePath path) =>
        [.. path.Segments.Select(segment => ArchetypePath.Parse(path.Text.Substring(segment.Span.Start, segment.Span.Length)).Path!)];
}
