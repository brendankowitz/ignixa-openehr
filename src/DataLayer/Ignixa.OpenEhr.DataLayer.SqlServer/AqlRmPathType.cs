// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Collections.Immutable;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// The RM types a path can have reached after some steps, used to type a path before it runs.
/// </summary>
/// <remarks>
/// A step whose declared type is a family (an abstract ITEM_STRUCTURE or DATA_VALUE) can reach any concrete member of
/// it, so the value is the set of those members. An attribute is accepted when at least one of them has it, which keeps
/// polymorphic projection such as <c>value/magnitude</c> working, and refused with a named reason when none does,
/// instead of becoming a column that is always NULL. A primitive (String, Real, ...) has no attributes. <c>Any</c> is
/// the one declared type that says nothing, so it is open: nothing is known and nothing is refused. A declared generic
/// closure keeps its arguments, so DV_INTERVAL&lt;DV_DATE_TIME&gt; has DV_DATE_TIME bounds and not those of any interval.
/// </remarks>
internal sealed class AqlRmPathType
{
    private const int NamedTypes = 3;
    private static readonly ConcurrentDictionary<string, ImmutableArray<RmTypeInfo>> Concrete = new(StringComparer.Ordinal);

    private readonly ImmutableArray<RmTypeInfo> _types;

    // Some owner declares the attribute as a primitive: accuracy is a Real on DV_QUANTITY, a DV_DURATION on DV_DATE.
    private readonly bool _mayBePrimitive;

    private AqlRmPathType(ImmutableArray<RmTypeInfo> types, bool isOpen, bool mayBePrimitive = false, bool mayBeNumber = false)
    {
        _types = types;
        IsOpen = isOpen;
        _mayBePrimitive = mayBePrimitive;
        MayBeNumber = isOpen || mayBeNumber;
    }

    private static AqlRmPathType Open { get; } = new([], isOpen: true);

    /// <summary>True when nothing is known about the value, so nothing about it is refused.</summary>
    public bool IsOpen { get; }

    /// <summary>
    /// True unless the RM rules a stored JSON number out: some owner declares the attribute as a primitive that is not text
    /// or a boolean, or nothing is known about it.
    /// </summary>
    public bool MayBeNumber { get; }

    /// <summary>True when the value can be a LOCATABLE, that is, a node with its own row.</summary>
    public bool HasLocatable => _types.Any(t => t.Conforms("LOCATABLE"));

    /// <summary>True when the value, if present, is certainly an RM object rather than a primitive.</summary>
    public bool IsObject => !IsOpen && !_mayBePrimitive && !_types.IsEmpty;

    /// <summary>
    /// The attribute the RM orders the value by, when every value the path can hold is a DV_DATE_TIME: its instant. Null
    /// otherwise. A DV_QUANTITY has none, because its magnitudes only compare within one unit, and neither has a value of
    /// several possible types, which is the only way a path reaches a DV_COUNT.
    /// </summary>
    public string? OrderScalar => IsObject && _types is [{ RmName: "DV_DATE_TIME" }] ? "value" : null;

    /// <summary>
    /// True when the value, if present, is certainly a primitive. A value can be neither this nor
    /// <see cref="IsObject"/>; see <see cref="IsAmbiguous"/>.
    /// </summary>
    public bool IsPrimitive => !IsOpen && _types.IsEmpty;

    /// <summary>
    /// True when only the stored value tells whether it is a primitive or an object: its owners disagree, as DV_TEXT and
    /// DV_STATE do about <c>value</c>, or nothing is known about it.
    /// </summary>
    public bool IsAmbiguous => !IsPrimitive && !IsObject;

    /// <summary>
    /// The kinds of value the text at <paramref name="attribute"/> of this value can belong to: only a <c>value</c> is the
    /// text of a date, time or duration. A type without the attribute is left out because it holds no text there.
    /// </summary>
    public AqlTextOwners TextOwners(string attribute)
    {
        if (attribute != "value")
        {
            return AqlTextOwners.Text;
        }

        return IsOpen
            ? AqlTextOwners.Any
            : _types.Where(t => t.FindAttribute(attribute) is not null).Aggregate(AqlTextOwners.None, (owners, t) => owners | t.RmName switch
            {
                "DV_DATE_TIME" => AqlTextOwners.DateTime,
                "DV_DATE" => AqlTextOwners.Date,
                "DV_TIME" => AqlTextOwners.Time,
                "DV_DURATION" => AqlTextOwners.Duration,
                _ => AqlTextOwners.Text,
            });
    }

    /// <summary>The type of a containment variable of a concrete class: exactly its class expression's type.</summary>
    public static AqlRmPathType Of(RmTypeInfo declared) => Of([declared]);

    /// <summary>The type of a containment variable of an abstract class: any member of <paramref name="family"/>.</summary>
    public static AqlRmPathType Of(ImmutableArray<RmTypeInfo> family) => new(family, isOpen: false);

    /// <summary>True when some type this path can have reached has <paramref name="attribute"/>.</summary>
    public bool Has(string attribute) => _types.Any(t => t.FindAttribute(attribute) is not null);

    /// <summary>
    /// The type after reading <paramref name="attribute"/>, whether it is a container, and whether it can multiply rows.
    /// </summary>
    /// <param name="attribute">The attribute name.</param>
    /// <param name="predicated">Whether the step carries an archetype node id predicate, which needs a locatable.</param>
    /// <exception cref="AqlNotSupportedException">No type this path can have reached has the attribute.</exception>
    public (AqlRmPathType Next, bool Multiple, bool MayMultiply) Advance(string attribute, bool predicated)
    {
        if (IsOpen)
        {
            return (Open, false, true);
        }

        if (_types.IsEmpty)
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.Path, $"'{attribute}' is not an attribute: the step before it is a primitive value, which has no attributes.");
        }

        RmAttributeInfo[] owned = [.. _types.Select(t => t.FindAttribute(attribute)).OfType<RmAttributeInfo>()];
        if (owned.Length == 0)
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.Path, $"'{attribute}' is not an attribute of {Describe(_types)} or of any concrete type that can take their place.");
        }

        bool multiple = owned.Any(a => a.IsContainer);
        bool mayMultiply = owned.Any(a => a.IsContainer && a.CardinalityUpper is null or > 1);
        ImmutableArray<RmTypeInfo>.Builder reached = ImmutableArray.CreateBuilder<RmTypeInfo>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        bool mayBePrimitive = false;
        bool mayBeNumber = false;
        foreach (RmAttributeInfo owner in owned)
        {
            // The declared name keeps its generic arguments: DV_INTERVAL<DV_DATE_TIME> is that closure, whose bounds are
            // DV_DATE_TIME, and not every DV_INTERVAL.
            string declared = owner.RmTypeName;
            if (declared == "Any")
            {
                return (Open, multiple, mayMultiply);
            }

            if (!RmTypeRegistry.TryGet(declared, out RmTypeInfo? info))
            {
                mayBePrimitive = true;
                mayBeNumber |= declared is not ("String" or "Boolean" or "Character" or "Uri");
                continue;
            }

            foreach (RmTypeInfo type in ConcreteTypes(info))
            {
                if (seen.Add(type.RmName))
                {
                    reached.Add(type);
                }
            }
        }

        if (!predicated)
        {
            return (new AqlRmPathType(reached.ToImmutable(), isOpen: false, mayBePrimitive, mayBeNumber), multiple, mayMultiply);
        }

        ImmutableArray<RmTypeInfo> locatable = [.. reached.Where(t => t.Conforms("LOCATABLE"))];
        return locatable.IsEmpty
            ? throw new AqlNotSupportedException(AqlUnsupportedReason.Predicate, $"'{attribute}' is of type {(reached.Count == 0 ? "a primitive" : Describe(reached))}, which has no archetype node id to put a predicate on.")
            : (new AqlRmPathType(locatable, isOpen: false), multiple, mayMultiply);
    }

    private static string Describe(IReadOnlyList<RmTypeInfo> types) =>
        types.Count <= NamedTypes
            ? string.Join(", ", types.Select(t => t.RmName))
            : $"{string.Join(", ", types.Take(NamedTypes).Select(t => t.RmName))} and {types.Count - NamedTypes} other types";

    /// <summary>Every concrete type that can stand where <paramref name="declared"/> is declared, itself included.</summary>
    private static ImmutableArray<RmTypeInfo> ConcreteTypes(RmTypeInfo declared) =>
        Concrete.GetOrAdd(
            declared.RmName,
            _ => [.. RmTypeRegistry.All.Where(t => !t.IsAbstract && (t.RmName == declared.RmName || t.Conforms(declared.RmName)))]);
}
