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
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            foreach (var selection in current)
            {
                foreach (var child in Step(selection, steps[index], segment))
                {
                    // Several current selections can reach one RM object (through '..'); primitives are values, not occurrences.
                    if (bindings.Allows(child, segment.NodeId?.Value) && (child.Node is string || child.Node.GetType().IsValueType || seen.Add(child.Node)))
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
    /// any data value, as <see cref="Step"/> reads). Null when every name exists on some reachable type, or when a
    /// <c>..</c> step makes the type unknown. At-codes cannot be checked without the template, so only names are.
    /// </summary>
    private static string? UnknownAttribute(IReadOnlyList<RmSelection> current, IReadOnlyList<ArchetypePathSegment> segments, int from)
    {
        var types = current.Select(selection => RmTypeRegistry.TryGetByClrType(selection.Node.GetType(), out var info) ? info : null).OfType<RmTypeInfo>().ToList();
        for (var index = from; index < segments.Count; index++)
        {
            if (segments[index].Attribute is not { } name)
            {
                return null;
            }

            var attributes = types.SelectMany(type => AttributesNamed(type, name)).ToList();
            if (attributes.Count == 0)
            {
                return name;
            }

            types = [.. attributes.Select(attribute => attribute.RmTypeName).Distinct(StringComparer.Ordinal).SelectMany(Conforming).Distinct()];
        }

        return null;
    }

    private static IEnumerable<RmAttributeInfo> AttributesNamed(RmTypeInfo type, string name)
    {
        if (type.FindAttribute(name) is { } own)
        {
            return [own];
        }

        return type.Conforms("ELEMENT") ? Conforming("DATA_VALUE").Select(value => value.FindAttribute(name)).OfType<RmAttributeInfo>() : [];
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
