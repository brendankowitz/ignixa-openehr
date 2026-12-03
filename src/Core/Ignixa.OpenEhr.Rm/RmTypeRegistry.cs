// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Rm;

/// <summary>
/// Reflection-free lookup of every generated RM type by RM type name (generic forms included) or by
/// CLR type. The data comes from <c>Generated/RmTypeRegistry.g.cs</c>.
/// </summary>
/// <remarks>
/// <para>
/// Generic classes are registered once per closure: each type conforming to a parameter's constraint,
/// or, for unconstrained parameters, <c>Any</c> (CLR <see cref="object"/>), every argument the BMM uses
/// and the versionable content types. A bare generic name (<c>HISTORY</c>) resolves to the closure
/// over the constraint (<c>HISTORY&lt;ITEM_STRUCTURE&gt;</c>) or over <c>Any</c>.
/// </para>
/// <para>Built once by the type initializer and immutable afterwards, so it is safe for concurrent use.</para>
/// </remarks>
public static partial class RmTypeRegistry
{
    // Static fields are initialized in textual order within this file; the generated part declares
    // methods only, so initialization never depends on cross-file field order.
    private static readonly RmTypeInfo[] Types = CreateTypes();
    private static readonly FrozenDictionary<string, RmTypeInfo> ByName = IndexByName();
    private static readonly FrozenDictionary<Type, RmTypeInfo> ByClrType = Types.ToFrozenDictionary(t => t.ClrType);
    private static readonly FrozenDictionary<string, RmTypeInfo[]> ByGenericName = Types
        .GroupBy(t => t.RmGenericName, StringComparer.Ordinal)
        .ToFrozenDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);

    /// <summary>Every registered type (each generic closure separately), ordered by RM name.</summary>
    public static IReadOnlyCollection<RmTypeInfo> All { get; } = Array.AsReadOnly(Types);

    /// <summary>Resolves an RM type name; whitespace inside generic arguments is ignored.</summary>
    public static bool TryGet(string rmTypeName, [NotNullWhen(true)] out RmTypeInfo? info)
    {
        ArgumentNullException.ThrowIfNull(rmTypeName);
        return ByName.TryGetValue(RmTypeNames.Normalize(rmTypeName), out info);
    }

    /// <exception cref="KeyNotFoundException">The name is not registered.</exception>
    public static RmTypeInfo Get(string rmTypeName) =>
        TryGet(rmTypeName, out var info) ? info : throw new KeyNotFoundException($"RM type '{rmTypeName}' is not registered in RmTypeRegistry.");

    public static bool TryGetByClrType(Type clrType, [NotNullWhen(true)] out RmTypeInfo? info)
    {
        ArgumentNullException.ThrowIfNull(clrType);
        return ByClrType.TryGetValue(clrType, out info);
    }

    /// <summary>Every registered closure of a generic name (the single type for non-generic names), ordered by RM name.</summary>
    internal static IReadOnlyList<RmTypeInfo> ClosuresOf(string rmGenericName) =>
        ByGenericName.TryGetValue(rmGenericName, out var closures) ? closures : [];

    /// <summary>Generated: every registered type, ordered by RM name.</summary>
    private static partial RmTypeInfo[] CreateTypes();

    /// <summary>Generated: bare generic name to the RM name of its default closure.</summary>
    private static partial KeyValuePair<string, string>[] DefaultClosures();

    private static FrozenDictionary<string, RmTypeInfo> IndexByName()
    {
        var byName = Types.ToDictionary(t => t.RmName, StringComparer.Ordinal);
        foreach (var (genericName, defaultClosure) in DefaultClosures())
        {
            byName.Add(genericName, byName[defaultClosure]);
        }

        return byName.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
