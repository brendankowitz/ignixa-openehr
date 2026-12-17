// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>RM type questions the generator asks of template RM type names, answered from <see cref="RmTypeRegistry"/>.</summary>
internal static class WebTemplateRmTypes
{
    private const string Interval = "DV_INTERVAL";

    /// <summary>Returns the registered type, or <see langword="null"/> for a name the registry does not know (such as <c>STRING</c>).</summary>
    public static RmTypeInfo? Find(string rmType) => RmTypeRegistry.TryGet(rmType, out var info) ? info : null;

    /// <summary>Whether <paramref name="rmType"/> is registered and conforms to <paramref name="ancestor"/> (generic forms included).</summary>
    public static bool Conforms(string rmType, string ancestor) => Find(rmType)?.Conforms(ancestor) == true;

    public static bool IsLocatable(string rmType) => Conforms(rmType, "LOCATABLE");

    /// <summary>
    /// Whether nodes of <paramref name="rmType"/> are walked attribute by attribute and get synthetic RM attribute nodes:
    /// locatables, and the non-locatable structures <c>EVENT_CONTEXT</c>, <c>ISM_TRANSITION</c> and <c>INSTRUCTION_DETAILS</c>.
    /// </summary>
    public static bool IsPathable(string rmType) =>
        Find(rmType) is { } info
        && (info.Conforms("LOCATABLE") || info.Conforms("EVENT_CONTEXT") || info.Conforms("ISM_TRANSITION") || info.Conforms("INSTRUCTION_DETAILS"));

    public static bool IsInterval(string rmType) => rmType == Interval || rmType.StartsWith(Interval + "<", StringComparison.Ordinal);

    /// <summary>Returns the bound type of an interval written with one (<c>DV_COUNT</c> for <c>DV_INTERVAL&lt;DV_COUNT&gt;</c>), or <see langword="null"/>.</summary>
    public static string? IntervalArgument(string rmType)
    {
        var open = rmType.IndexOf('<', StringComparison.Ordinal);
        var close = rmType.LastIndexOf('>');
        return open < 0 || close < open ? null : rmType[(open + 1)..close].Trim();
    }

    /// <summary>The RM type as a web template writes it: the BMM primitive <c>String</c> is <c>STRING</c>.</summary>
    public static string Written(string rmType) => rmType == "String" ? "STRING" : rmType;
}
