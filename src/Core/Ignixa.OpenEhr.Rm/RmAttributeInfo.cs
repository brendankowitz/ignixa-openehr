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
    private const string AnyRmType = "Any";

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
    /// to a registered type whose instances this attribute can store.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The CLR property of an attribute is declared once, so a value's registered closure may not be
    /// storable as-is: <c>DV_QUANTITY.normal_range</c> is RM-typed <c>DV_INTERVAL&lt;DV_QUANTITY&gt;</c>
    /// but stores a <c>DvInterval&lt;DvOrdered&gt;</c>. Resolution therefore uses the exact closure
    /// named by <paramref name="rmTypeName"/> when its <see cref="RmTypeInfo.ClrType"/> is assignable
    /// to <see cref="ElementClrType"/>, and otherwise the single closure with the same generic name
    /// that is (so <c>DV_INTERVAL&lt;DV_QUANTITY&gt;</c> or <c>DV_INTERVAL</c> resolves to
    /// <c>DV_INTERVAL&lt;DV_ORDERED&gt;</c>, and <c>POINT_EVENT</c> under
    /// <c>HISTORY&lt;ITEM_TREE&gt;.events</c> to <c>POINT_EVENT&lt;ITEM_TREE&gt;</c>).
    /// </para>
    /// <para>
    /// The result must also conform to <see cref="RmTypeName"/> (by name or generic name; <c>Any</c>
    /// accepts every type), which matters where the CLR property is <see cref="object"/>. Unknown names,
    /// non-conforming types and ambiguous candidates resolve to false. No reflection beyond
    /// <see cref="Type.IsAssignableFrom(Type)"/> is used.
    /// </para>
    /// </remarks>
    public bool TryResolveValueType(string rmTypeName, [NotNullWhen(true)] out RmTypeInfo? info)
    {
        ArgumentNullException.ThrowIfNull(rmTypeName);
        if (RmTypeRegistry.TryGet(rmTypeName, out var exact) && CanHold(exact))
        {
            info = exact;
            return true;
        }

        var candidates = RmTypeRegistry.ClosuresOf(RmTypeNames.GenericName(RmTypeNames.Normalize(rmTypeName))).Where(CanHold).Take(2).ToList();
        info = candidates.Count == 1 ? candidates[0] : null;
        return info is not null;
    }

    private bool CanHold(RmTypeInfo candidate) =>
        ElementClrType.IsAssignableFrom(candidate.ClrType)
        && (RmTypeName == AnyRmType || candidate.Conforms(RmTypeName) || candidate.Conforms(RmTypeNames.GenericName(RmTypeName)));

    public override string ToString() => $"{Name}: {RmTypeName}";
}
