// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm.Generator.Bmm;

namespace Ignixa.OpenEhr.Rm.Generator.Model;

/// <summary>Rendering and substitution of BMM type expressions.</summary>
internal static class BmmTypes
{
    public const string Any = "Any";

    /// <summary>Canonical RM spelling, e.g. <c>DV_INTERVAL&lt;DV_QUANTITY&gt;</c> or <c>List&lt;ITEM&gt;</c>.</summary>
    public static string RmName(BmmType type) => type switch
    {
        BmmNamedType { Arguments.Count: 0 } named => named.Name,
        BmmNamedType named => $"{named.Name}<{string.Join(",", named.Arguments.Select(RmName))}>",
        BmmContainerType { Key: { } key } container => $"{container.Container}<{RmName(key)},{RmName(container.Element)}>",
        BmmContainerType container => $"{container.Container}<{RmName(container.Element)}>",
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    /// <summary>The element type's RM name for containers (the value type for <c>Hash</c>); otherwise the type's.</summary>
    public static string ElementRmName(BmmType type) =>
        type is BmmContainerType container ? RmName(container.Element) : RmName(type);

    /// <summary>Replaces formal generic parameters (argument-less names that are keys of <paramref name="arguments"/>).</summary>
    public static BmmType Substitute(BmmType type, IReadOnlyDictionary<string, BmmType> arguments) => type switch
    {
        BmmNamedType { Arguments.Count: 0 } named when arguments.TryGetValue(named.Name, out var argument) => argument,
        BmmNamedType named => named with { Arguments = [.. named.Arguments.Select(a => Substitute(a, arguments))] },
        BmmContainerType container => container with
        {
            Key = container.Key is null ? null : Substitute(container.Key, arguments),
            Element = Substitute(container.Element, arguments),
        },
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    public static BmmNamedType Substitute(BmmNamedType type, IReadOnlyDictionary<string, BmmType> arguments) =>
        (BmmNamedType)Substitute((BmmType)type, arguments);
}
