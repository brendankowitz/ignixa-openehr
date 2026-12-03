// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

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

    public override string ToString() => $"{Name}: {RmTypeName}";
}
