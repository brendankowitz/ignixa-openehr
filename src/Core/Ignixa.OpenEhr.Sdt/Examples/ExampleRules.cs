// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Examples;

/// <summary>
/// The fixed rules example generation applies to template nodes and RM attributes: which nodes the reading pipeline's
/// context resolution fills, which mandatory RM attributes it or the identity rules supply, and the effective integer
/// bounds of an OPT interval (an excluded end counts one inward, as the template validator reads it).
/// </summary>
internal static class ExampleRules
{
    /// <summary>
    /// Returns what an example does with <paramref name="child"/> of an occurrence of <paramref name="parent"/>; the owner's
    /// RM type is resolved once, charged (<see cref="Type"/>).
    /// </summary>
    public static ExampleDisposition Disposition(SdtLedger ledger, WebTemplateNode parent, WebTemplateNode child)
    {
        if (child.Max == 0 || child.Route.Count == 0 || SdtRmPath.ObjectStep(child) < 0)
        {
            return ExampleDisposition.Skip;
        }

        (string owner, string attribute) = Owner(parent, child);
        RmTypeInfo? type = Type(ledger, owner);
        if (attribute == "offset" && Conforms(type, "EVENT"))
        {
            return ExampleDisposition.Skip;
        }

        bool unlisted = !child.Inputs.Any(input => input.Suffix == "code" && input.List.Count > 0);
        bool reader = (Conforms(type, "COMPOSITION") && attribute is "language" or "territory" or "composer")
            || (Conforms(type, "ENTRY") && attribute is "language" or "encoding" or "subject")
            || (Conforms(type, "EVENT") && attribute == "time")
            || (Conforms(type, "ACTION") && attribute == "time")
            || (Conforms(type, "EVENT_CONTEXT") && (attribute == "start_time" || (attribute == "setting" && unlisted)))
            || (Conforms(type, "ACTIVITY") && attribute == "action_archetype_id")
            || (Conforms(type, "HISTORY") && attribute == "origin");
        return reader ? ExampleDisposition.Reader : ExampleDisposition.Emit;
    }

    /// <summary>The RM type that owns the attribute <paramref name="child"/>'s own object or value hangs from, and that attribute.</summary>
    public static (string Owner, string Attribute) Owner(WebTemplateNode parent, WebTemplateNode child)
    {
        int objectStep = SdtRmPath.ObjectStep(child);
        WebTemplateRouteStep step = child.Route[objectStep];
        string owner = objectStep == 0 ? parent.RmType : child.Route[objectStep - 1].RmType ?? parent.RmType;
        return (owner, step.Attribute);
    }

    /// <summary>
    /// Whether the reading pipeline supplies mandatory attribute <paramref name="attribute"/> of an object of the resolved
    /// <paramref name="rmType"/> without a field: identity, the context and the history and event times.
    /// </summary>
    public static bool ReaderSupplies(RmTypeInfo? rmType, string attribute) =>
        (Conforms(rmType, "LOCATABLE") && attribute is "name" or "archetype_node_id" or "archetype_details" or "uid")
        || (Conforms(rmType, "COMPOSITION") && attribute is "language" or "territory" or "composer" or "category")
        || (Conforms(rmType, "ENTRY") && attribute is "language" or "encoding" or "subject")
        || (Conforms(rmType, "HISTORY") && attribute == "origin")
        || (Conforms(rmType, "EVENT") && attribute == "time")
        || (Conforms(rmType, "ACTION") && attribute == "time")
        || (Conforms(rmType, "EVENT_CONTEXT") && attribute is "start_time" or "setting")
        || (Conforms(rmType, "ACTIVITY") && attribute == "action_archetype_id");

    /// <summary>The effective lower bound of an OPT integer interval; 0 when unbounded or absent.</summary>
    public static long Lower(Interval<int>? interval) =>
        interval?.Lower is { } lower ? (long)lower + (interval.LowerIncluded ? 0 : 1) : 0;

    /// <summary>The effective upper bound of an OPT integer interval; <see cref="long.MaxValue"/> when unbounded or absent.</summary>
    public static long Upper(Interval<int>? interval) =>
        interval?.Upper is { } upper ? (long)upper - (interval.UpperIncluded ? 0 : 1) : long.MaxValue;

    /// <summary>The upper bound of a web template node's occurrences; <see cref="long.MaxValue"/> when unbounded.</summary>
    public static long Max(WebTemplateNode node) => node.Max < 0 ? long.MaxValue : node.Max;

    /// <summary>
    /// Whether a node of <paramref name="node"/> is a structure whose children are planned, not a value. Its RM type is
    /// looked up in the structural set and then the registry, each charged one unit per started KiB of the name first.
    /// </summary>
    public static bool IsStructural(SdtLedger ledger, WebTemplateNode node)
    {
        if (node.Kind is WebTemplateNodeKind.ElementValue or WebTemplateNodeKind.ElementChoice || IsChoiceElement(node))
        {
            return false;
        }

        ledger.ChargeWork(2 * SdtLedger.ScanUnits(node.RmType.Length));
        return SdtRmAttributes.IsStructural(node.RmType);
    }

    /// <summary>Whether <paramref name="node"/> is an element whose value is one of its choice children.</summary>
    public static bool IsChoiceElement(WebTemplateNode node) => node.Kind == WebTemplateNodeKind.Archetyped && node.RmType == "ELEMENT";

    /// <summary>
    /// The registered RM type a template names, or <see langword="null"/>. The registry strips whitespace from the name
    /// (which the OPT may pad to any length) and hashes it, so the resolution is charged one unit per started KiB of the
    /// name before it runs; a caller resolves a name once and asks the resolved type.
    /// </summary>
    public static RmTypeInfo? Type(SdtLedger ledger, string rmType)
    {
        ledger.ChargeWork(SdtLedger.ScanUnits(rmType.Length));
        return RmTypeRegistry.TryGet(rmType, out RmTypeInfo? info) ? info : null;
    }

    /// <summary>Whether the resolved <paramref name="type"/> conforms to <paramref name="ancestor"/>; an unregistered type conforms to nothing.</summary>
    public static bool Conforms(RmTypeInfo? type, string ancestor) => type?.Conforms(ancestor) == true;
}
