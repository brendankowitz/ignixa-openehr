// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;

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
    /// <param name="factory">Creates an instance; must be null exactly when <paramref name="isAbstract"/>.</param>
    internal RmTypeInfo(string rmName, Type clrType, bool isAbstract, string[] ancestors, RmAttributeInfo[] attributes, Func<object>? factory)
    {
        if (isAbstract != (factory is null))
        {
            throw new ArgumentException($"RM type {rmName}: a factory is required exactly for concrete types.", nameof(factory));
        }

        RmName = rmName;
        RmGenericName = RmTypeNames.GenericName(rmName);
        ClrType = clrType;
        IsAbstract = isAbstract;
        Ancestors = Array.AsReadOnly(ancestors);
        Attributes = Array.AsReadOnly(attributes);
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

    /// <summary>Finds an attribute by RM name (<c>archetype_node_id</c>); null when the type has none.</summary>
    public RmAttributeInfo? FindAttribute(string rmAttributeName)
    {
        ArgumentNullException.ThrowIfNull(rmAttributeName);
        return _attributesByName.GetValueOrDefault(rmAttributeName);
    }

    /// <summary>Creates a new, empty instance of <see cref="ClrType"/>.</summary>
    /// <exception cref="InvalidOperationException">The type is abstract.</exception>
    public object Create() =>
        _factory is null ? throw new InvalidOperationException($"RM type {RmName} is abstract and cannot be instantiated.") : _factory();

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

    public override string ToString() => RmName;
}
