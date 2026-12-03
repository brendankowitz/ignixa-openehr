// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Rm;

/// <summary>
/// Metadata and accessors for one attribute of a registered RM type, including inherited ones.
/// Accessors are compiled delegates emitted by the generator; no reflection is involved.
/// </summary>
public sealed class RmAttributeInfo
{
    private readonly Func<object, object?> _getter;
    private readonly Action<object, object?> _setter;

    internal RmAttributeInfo(
        string name,
        string rmTypeName,
        Type clrType,
        Type elementClrType,
        string? containerType,
        bool isMandatory,
        bool acceptsNull,
        int? cardinalityLower,
        int? cardinalityUpper,
        Func<object, object?> getter,
        Action<object, object?> setter)
    {
        Name = name;
        RmTypeName = rmTypeName;
        ClrType = clrType;
        ElementClrType = elementClrType;
        ContainerType = containerType;
        IsMandatory = isMandatory;
        AcceptsNull = acceptsNull;
        CardinalityLower = cardinalityLower;
        CardinalityUpper = cardinalityUpper;
        _getter = getter;
        _setter = setter;
    }

    /// <summary>RM attribute name, e.g. <c>archetype_node_id</c>.</summary>
    public string Name { get; }

    /// <summary>
    /// Declared RM type with generic arguments substituted for the owning closure. For containers this
    /// is the element type (the value type of a <c>Hash</c>). Where a descendant redefines the
    /// attribute, this is the redefined (narrower) type, which may be narrower than <see cref="ClrType"/>.
    /// </summary>
    public string RmTypeName { get; }

    /// <summary>The CLR property type, e.g. <c>List&lt;Event&lt;ItemTree&gt;&gt;</c> or <c>int?</c>.</summary>
    public Type ClrType { get; }

    /// <summary>
    /// The CLR type one value of this attribute must be assignable to: the element type for containers
    /// (<c>Event&lt;ItemTree&gt;</c> for <c>List&lt;Event&lt;ItemTree&gt;&gt;</c>, the value type for a
    /// <c>Hash</c>, <c>byte</c> for <c>Array&lt;Octet&gt;</c>), otherwise <see cref="ClrType"/>.
    /// </summary>
    public Type ElementClrType { get; }

    public bool IsContainer => ContainerType is not null;

    /// <summary><c>List</c>, <c>Set</c>, <c>Array</c> or <c>Hash</c>; null for single-valued attributes.</summary>
    public string? ContainerType { get; }

    public bool IsMandatory { get; }

    /// <summary>
    /// Whether the CLR property is nullable (reference types, generic parameters, and value types the
    /// BMM declares optional), i.e. whether <see cref="Set"/> accepts null. Emitted by the generator.
    /// </summary>
    public bool AcceptsNull { get; }

    /// <summary>BMM cardinality lower bound; containers declared with a cardinality only.</summary>
    public int? CardinalityLower { get; }

    /// <summary>BMM cardinality upper bound; null when unbounded or not declared.</summary>
    public int? CardinalityUpper { get; }

    /// <summary>Reads the attribute from an instance of the owning type.</summary>
    /// <exception cref="InvalidCastException"><paramref name="instance"/> is not of the owning type.</exception>
    public object? Get(object instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return _getter(instance);
    }

    /// <summary>Writes the attribute on an instance of the owning type.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null for a non-nullable value type.</exception>
    /// <exception cref="ArgumentException"><paramref name="value"/> is not assignable to <see cref="ClrType"/>.</exception>
    /// <exception cref="InvalidCastException"><paramref name="instance"/> is not of the owning type.</exception>
    public void Set(object instance, object? value)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (value is null)
        {
            if (!AcceptsNull)
            {
                throw new ArgumentNullException(nameof(value), $"RM attribute '{Name}' has non-nullable type {ClrType} and cannot be set to null.");
            }
        }
        else if (!ClrType.IsInstanceOfType(value))
        {
            throw new ArgumentException($"RM attribute '{Name}' has type {ClrType}; a {value.GetType()} cannot be assigned.", nameof(value));
        }

        _setter(instance, value);
    }

    /// <summary>
    /// Resolves the RM type of one value of this attribute (for example a canonical-JSON <c>_type</c>)
    /// into the RM type the value has and the registered closure that the attribute's CLR property
    /// can store.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Logical type.</b> A name with generic arguments must be registered as written. A non-generic
    /// name must be registered. A bare generic name is inferred from this attribute's
    /// <see cref="RmTypeName"/>: the declared closure when the generic names match (<c>DV_INTERVAL</c>
    /// under <c>DV_QUANTITY.normal_range</c> is <c>DV_INTERVAL&lt;DV_QUANTITY&gt;</c>); otherwise the
    /// requested class closed over the declared type's arguments when that is registered and conforms
    /// (<c>POINT_EVENT</c> under <c>HISTORY&lt;ITEM_TREE&gt;.events</c> is <c>POINT_EVENT&lt;ITEM_TREE&gt;</c>);
    /// otherwise the default closure. In every case the logical type must conform to
    /// <see cref="RmTypeName"/>, generic arguments included.
    /// </para>
    /// <para>
    /// <b>Storage type.</b> The CLR property is declared once with the widest type, so the logical
    /// closure may not be storable (<c>DV_QUANTITY.normal_range</c> stores a
    /// <c>DvInterval&lt;DvOrdered&gt;</c>). Storage is the logical closure when its CLR type is
    /// assignable to <see cref="ElementClrType"/>, otherwise the single closure with the same generic
    /// name that is. Unknown or non-conforming names and ambiguous storage resolve to false. No
    /// reflection beyond <see cref="Type.IsAssignableFrom(Type)"/> is used.
    /// </para>
    /// </remarks>
    public bool TryResolveValueType(string rmTypeName, [NotNullWhen(true)] out RmValueTypeResolution? resolution)
    {
        ArgumentNullException.ThrowIfNull(rmTypeName);
        resolution = null;
        var logical = ResolveLogical(RmTypeNames.Normalize(rmTypeName));
        if (logical is null || !RmConformance.ConformsTo(logical, RmTypeName))
        {
            return false;
        }

        var storage = ElementClrType.IsAssignableFrom(logical.ClrType) ? logical : UniqueStorableClosure(logical.RmGenericName);
        if (storage is null)
        {
            return false;
        }

        resolution = new RmValueTypeResolution(logical, storage);
        return true;
    }

    public override string ToString() => $"{Name}: {RmTypeName}";

    private RmTypeInfo? ResolveLogical(string rmTypeName)
    {
        var isBareGenericName = RmTypeNames.Arguments(rmTypeName).Count == 0
            && RmTypeRegistry.TryGet(rmTypeName, out var defaultClosure)
            && defaultClosure.RmName != rmTypeName;
        if (!isBareGenericName)
        {
            return RmTypeRegistry.TryGet(rmTypeName, out var named) ? named : null;
        }

        if (RmTypeNames.GenericName(RmTypeName) == rmTypeName)
        {
            return RmTypeRegistry.TryGet(RmTypeName, out var declared) ? declared : null;
        }

        var declaredArguments = RmTypeNames.Arguments(RmTypeName);
        if (declaredArguments.Count > 0
            && RmTypeRegistry.TryGet($"{rmTypeName}<{string.Join(",", declaredArguments)}>", out var closedLikeDeclared)
            && RmConformance.ConformsTo(closedLikeDeclared, RmTypeName))
        {
            return closedLikeDeclared;
        }

        return RmTypeRegistry.Get(rmTypeName);
    }

    private RmTypeInfo? UniqueStorableClosure(string rmGenericName)
    {
        var candidates = RmTypeRegistry.ClosuresOf(rmGenericName).Where(c => ElementClrType.IsAssignableFrom(c.ClrType)).Take(2).ToList();
        return candidates.Count == 1 ? candidates[0] : null;
    }
}
