// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.CompilerServices;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// RM type questions the generator, the FLAT and STRUCTURED formats and the example generator ask of template RM type
/// names, answered from <see cref="RmTypeRegistry"/>: the one gateway from a template's type name to the registry.
/// </summary>
/// <remarks>
/// The OPT keeps an <c>rm_type_name</c> of any length, and the registry strips whitespace from a name and hashes it on
/// every lookup. A name no longer than <see cref="MaxNameLength"/> is looked up as it is, at bounded cost. A longer one
/// is either an unregistered name or a registered one padded with whitespace: it is normalized once (<see cref="Prepare"/>,
/// charged by the caller before it runs) and its resolution is kept for that string instance, which every later question
/// reads in constant time. The generator prepares the name of every object it takes from the template
/// (<see cref="WebTemplateReferences"/>, the root, an interval's bound type), and the web template's node and route types
/// are those very instances, so the formats and the example only read prepared names. The kept resolution is a pure
/// function of the string, shared process-wide and safe for concurrent use; it lives as long as the string does.
/// </remarks>
internal static class WebTemplateRmTypes
{
    private const string Interval = "DV_INTERVAL";

    /// <summary>
    /// The longest registered RM type name (a generic closure). A whitespace-free name longer than this is no registered
    /// type, so the registry is not asked about it.
    /// </summary>
    public static readonly int MaxNameLength = RmTypeRegistry.All.Max(type => type.RmName.Length);

    private static readonly ConditionalWeakTable<string, Resolution> Resolutions = new();

    /// <summary>
    /// Takes a type name from the template: a long one is charged <paramref name="charge"/> one unit per whole KiB (the
    /// object it names is charged its own unit where it is taken), before it is normalized, once for every later question
    /// about this string instance. The charge is made at every take, whether or not the string was normalized before, so a
    /// call's work never depends on what an earlier call left behind. A name no longer than <see cref="MaxNameLength"/>
    /// costs nothing.
    /// </summary>
    public static void Prepare(string rmType, Action<long> charge)
    {
        if (rmType.Length > MaxNameLength)
        {
            charge(rmType.Length / 1024);
            _ = ResolutionOf(rmType);
        }
    }

    /// <summary>
    /// The name the registry would read: <paramref name="rmType"/> itself when it is no longer than
    /// <see cref="MaxNameLength"/>, else its whitespace-free form, which is no longer than that only when it is registered.
    /// </summary>
    public static string Canonical(string rmType) => rmType.Length <= MaxNameLength ? rmType : ResolutionOf(rmType).Canonical;

    /// <summary>Returns the registered type, or <see langword="null"/> for a name the registry does not know (such as <c>STRING</c>).</summary>
    public static RmTypeInfo? Find(string rmType) =>
        rmType.Length <= MaxNameLength ? (RmTypeRegistry.TryGet(rmType, out var info) ? info : null) : ResolutionOf(rmType).Info;

    /// <summary>
    /// <see cref="RmAttributeInfo.TryResolveValueType"/> of the canonical name: a long name that is no registered type
    /// resolves to nothing without the registry reading it.
    /// </summary>
    public static bool TryResolveValueType(RmAttributeInfo attribute, string rmType, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out RmValueTypeResolution? resolution)
    {
        var canonical = Canonical(rmType);
        if (canonical.Length > MaxNameLength)
        {
            resolution = null;
            return false;
        }

        return attribute.TryResolveValueType(canonical, out resolution);
    }

    /// <summary>Whether <paramref name="type"/> conforms to the template's type name <paramref name="rmType"/>, read in its canonical form.</summary>
    public static bool ConformsTo(RmTypeInfo type, string rmType) =>
        Canonical(rmType) is var canonical && canonical.Length <= MaxNameLength && type.Conforms(canonical);

    /// <summary>The resolution of a long name, normalized on its first take (a charged <see cref="Prepare"/>) and kept.</summary>
    private static Resolution ResolutionOf(string rmType) => Resolutions.GetValue(rmType, Resolve);

    private static Resolution Resolve(string rmType)
    {
        // The registry's own rule (RmTypeNames.Normalize): every whitespace character is removed.
        var canonical = rmType.Any(char.IsWhiteSpace) ? string.Concat(rmType.Where(character => !char.IsWhiteSpace(character))) : rmType;
        return new Resolution(canonical, canonical.Length <= MaxNameLength && RmTypeRegistry.TryGet(canonical, out var info) ? info : null);
    }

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

    /// <summary>A long name's whitespace-free form and its registered type, if any.</summary>
    private sealed record Resolution(string Canonical, RmTypeInfo? Info);
}
