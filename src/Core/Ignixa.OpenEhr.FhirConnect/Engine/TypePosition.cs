// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

// Keep parent edges, not just the set of types at the previous path segment: an implicit ELEMENT.value
// is an actual RM level, and only the types that supplied an attribute can be its parents.
internal sealed class TypePosition(RmTypeInfo? type, IReadOnlyList<TypePosition> parents, RmSelection? data = null, RmTypeInfo? declared = null)
{
    public IReadOnlyList<TypePosition> Parents => data?.Parent is { } parent ? [At(parent)] : parents;

    public bool DeclaresEvent => (declared ?? type)?.Conforms("EVENT") == true;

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
            RmTypeRegistry.TryGet(group.Key, out var declared);
            next.AddRange(Conforming(group.Key).DefaultIfEmpty().Select(child => new TypePosition(child, owners, declared: declared)));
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
            var values = data?.Node is Element { Value: { } value }
                ? (RmTypeRegistry.TryGetByClrType(value.GetType(), out var actual) ? [actual] : Enumerable.Empty<RmTypeInfo>())
                : Conforming("DATA_VALUE");
            foreach (var valueType in values)
            {
                if (valueType.FindAttribute(name) is { } attribute)
                {
                    yield return (attribute.RmTypeName, new TypePosition(valueType, [this]));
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
}
