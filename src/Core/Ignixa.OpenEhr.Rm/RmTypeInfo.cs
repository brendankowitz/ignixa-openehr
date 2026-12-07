// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Rm;

/// <summary>
/// A registered RM type: a non-generic RM/BASE class, or one closure of a generic class
/// (<c>HISTORY&lt;ITEM_TREE&gt;</c>). Instances are immutable and shared.
/// </summary>
public sealed class RmTypeInfo
{
    private readonly Func<object>? _factory;
    private readonly FrozenDictionary<string, RmAttributeInfo> _attributesByName;
    private readonly FrozenSet<string> _conformingNames;

    /// <param name="rmName">Canonical RM name, e.g. <c>DV_INTERVAL&lt;DV_QUANTITY&gt;</c>.</param>
    /// <param name="clrType">The closed CLR type.</param>
    /// <param name="isAbstract">Whether BMM declares the class abstract.</param>
    /// <param name="ancestors">All RM ancestor names, transitive, nearest first.</param>
    /// <param name="attributes">All attributes, inherited first, in RM order.</param>
    /// <param name="factory">Creates an instance; null exactly for abstract types and enumerations.</param>
    /// <param name="enumerationItems">The items of a BMM enumeration (non-null exactly for enumerations).</param>
    internal RmTypeInfo(
        string rmName,
        Type clrType,
        bool isAbstract,
        string[] ancestors,
        RmAttributeInfo[] attributes,
        Func<object>? factory,
        RmEnumerationItem[]? enumerationItems = null)
    {
        var isEnumeration = enumerationItems is not null;
        if ((factory is null) != (isAbstract || isEnumeration))
        {
            throw new ArgumentException($"RM type {rmName}: a factory is required exactly for concrete, non-enumeration types.", nameof(factory));
        }

        if (isEnumeration && (isAbstract || attributes.Length > 0))
        {
            throw new ArgumentException($"RM type {rmName}: an enumeration is neither abstract nor has attributes.", nameof(enumerationItems));
        }

        RmName = rmName;
        RmGenericName = RmTypeNames.GenericName(rmName);
        ClrType = clrType;
        IsAbstract = isAbstract;
        Ancestors = Array.AsReadOnly(ancestors);
        Attributes = Array.AsReadOnly(attributes);
        IsEnumeration = isEnumeration;
        EnumerationItems = Array.AsReadOnly(enumerationItems ?? []);
        _factory = factory;
        _attributesByName = attributes.ToFrozenDictionary(a => a.Name, StringComparer.Ordinal);
        _conformingNames = ancestors
            .Prepend(rmName)
            .SelectMany(name => new[] { name, RmTypeNames.GenericName(name) })
            .ToFrozenSet(StringComparer.Ordinal);
    }

    /// <summary>Canonical RM name, e.g. <c>DV_QUANTITY</c>, <c>DV_INTERVAL&lt;DV_QUANTITY&gt;</c>, <c>HISTORY&lt;ITEM_TREE&gt;</c>.</summary>
    public string RmName { get; }

    /// <summary>The RM name without generic arguments (<c>DV_INTERVAL</c> for every closure); <see cref="RmName"/> for non-generic types.</summary>
    public string RmGenericName { get; }

    public Type ClrType { get; }

    public bool IsAbstract { get; }

    /// <summary>All RM ancestor names, transitive, nearest first; generic ancestors are closed (<c>EVENT&lt;ITEM_TREE&gt;</c>).</summary>
    public IReadOnlyList<string> Ancestors { get; }

    /// <summary>All attributes: inherited first (root-most ancestor first), then own, in BMM declaration order.</summary>
    public IReadOnlyList<RmAttributeInfo> Attributes { get; }

    /// <summary>
    /// Whether this is a BMM enumeration: <see cref="ClrType"/> is a C# enum, there are no attributes,
    /// and <see cref="Create"/> throws; the values are <see cref="EnumerationItems"/>.
    /// </summary>
    public bool IsEnumeration { get; }

    /// <summary>The items of an enumeration in BMM order; empty for every other type.</summary>
    public IReadOnlyList<RmEnumerationItem> EnumerationItems { get; }

    /// <summary>Finds an attribute by RM name (<c>archetype_node_id</c>); null when the type has none.</summary>
    public RmAttributeInfo? FindAttribute(string rmAttributeName)
    {
        ArgumentNullException.ThrowIfNull(rmAttributeName);
        return _attributesByName.GetValueOrDefault(rmAttributeName);
    }

    /// <summary>Creates a new, empty instance of <see cref="ClrType"/>.</summary>
    /// <exception cref="InvalidOperationException">The type is abstract or an enumeration.</exception>
    public object Create() =>
        _factory?.Invoke()
        ?? throw new InvalidOperationException(
            IsEnumeration
                ? $"RM type {RmName} is an enumeration; its values are listed in EnumerationItems."
                : $"RM type {RmName} is abstract and cannot be instantiated.");

    /// <summary>
    /// True when <paramref name="rmTypeName"/> names this type or one of its ancestors, either exactly
    /// (whitespace-insensitive) or by generic name (<c>EVENT</c> matches <c>EVENT&lt;ITEM_TREE&gt;</c>).
    /// Generic arguments are compared by name, not by conformance.
    /// </summary>
    public bool Conforms(string rmTypeName)
    {
        ArgumentNullException.ThrowIfNull(rmTypeName);
        return _conformingNames.Contains(RmTypeNames.Normalize(rmTypeName));
    }

    /// <summary>
    /// Resolves the RM type of a value whose static type is this type, such as the <c>_type</c> of a
    /// canonical-JSON document read as <c>COMPOSITION</c> or <c>ORIGINAL_VERSION&lt;COMPOSITION&gt;</c>.
    /// The rules are those of <see cref="RmAttributeInfo.TryResolveValueType"/> for an attribute declared
    /// with this type: a bare generic name with this type's generic name is this closure, the logical type
    /// must conform to <see cref="RmName"/> (generic arguments included), and the storage closure must be
    /// assignable to <see cref="ClrType"/>.
    /// </summary>
    public bool TryResolveValueType(string rmTypeName, [NotNullWhen(true)] out RmValueTypeResolution? resolution)
    {
        ArgumentNullException.ThrowIfNull(rmTypeName);
        return RmValueTypeResolver.TryResolve(RmName, ClrType, rmTypeName, out resolution);
    }

    public override string ToString() => RmName;
}
