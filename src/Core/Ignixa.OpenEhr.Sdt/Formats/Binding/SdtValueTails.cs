// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using Ignixa.OpenEhr.Sdt.Ast;

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// The closed table of descriptor-owned sub-paths (design section 4): for each RM type that has any, the segments that
/// may follow a value or helper object of that type, whether each repeats with <c>:i</c>, and the type it reaches.
/// Binding walks a field's sub-path through this table and refuses a segment it does not list; a type absent from the
/// table (an identifier, a code phrase, a link, a scalar) takes no sub-path at all. Whether the suffixes and value at the
/// end fit the reached type is the descriptors' check, not this table's.
/// </summary>
internal static class SdtValueTails
{
    private const string CodePhrase = "CODE_PHRASE";
    private const string CodedText = "DV_CODED_TEXT";
    private const string Identifier = "DV_IDENTIFIER";
    private const string Interval = "DV_INTERVAL";
    private const string Multimedia = "DV_MULTIMEDIA";
    private const string PartyIdentified = "PARTY_IDENTIFIED";
    private const string FeederAuditDetails = "FEEDER_AUDIT_DETAILS";

    private static readonly FrozenDictionary<string, FrozenDictionary<string, Step>> Table = Build();

    /// <summary>What a listed segment reaches: a fixed type, the owner's bound type, or an interval or reference range of the owner.</summary>
    private enum Reach
    {
        Fixed,
        Bound,
        NormalRange,
        ReferenceRange,
    }

    /// <summary>Returns the type a value or helper object of <paramref name="rmType"/> starts its sub-path from.</summary>
    public static SdtTailType Of(string rmType) =>
        WebTemplateRmTypes.IsInterval(rmType) ? new SdtTailType(Interval, WebTemplateRmTypes.IntervalArgument(rmType)) : new SdtTailType(rmType, null);

    /// <summary>
    /// Looks up <paramref name="segment"/> (name and <c>_</c> marker) below <paramref name="owner"/>; on success returns the
    /// type it reaches and whether it repeats (requires <c>:i</c>) or is single (refuses it).
    /// </summary>
    public static bool TryStep(SdtTailType owner, FlatSegment segment, out SdtTailType reached, out bool repeats)
    {
        if (Table.TryGetValue(owner.Name, out FrozenDictionary<string, Step>? steps)
            && steps.TryGetValue(segment.Name, out Step step)
            && step.IsRmAttribute == segment.IsRmAttribute)
        {
            reached = step.Reach switch
            {
                Reach.Bound => new SdtTailType(owner.Bound ?? string.Empty, null),
                Reach.NormalRange => new SdtTailType(Interval, owner.Name),
                Reach.ReferenceRange => new SdtTailType("REFERENCE_RANGE", owner.Name),
                _ => Of(step.Type!),
            };
            repeats = step.Repeats;
            return true;
        }

        (reached, repeats) = (default, false);
        return false;
    }

    private static FrozenDictionary<string, FrozenDictionary<string, Step>> Build()
    {
        Step[] text = [Fixed("_language", CodePhrase), Fixed("_encoding", CodePhrase), Fixed("_mapping", "TERM_MAPPING", repeats: true)];
        Step[] range = [new("normal_range", true, null, Reach.NormalRange, false), new("other_reference_ranges", true, null, Reach.ReferenceRange, true)];
        Step[] temporal = [.. range, Fixed("_accuracy", "DV_DURATION")];
        Step[] parsable = [Fixed("_charset", CodePhrase), Fixed("_language", CodePhrase)];
        Step[] bounds = [new("lower", false, null, Reach.Bound, false), new("upper", false, null, Reach.Bound, false)];
        Step[] identified = [Fixed("_identifier", Identifier, repeats: true)];

        var table = new Dictionary<string, Step[]>(StringComparer.Ordinal)
        {
            ["DV_TEXT"] = text,
            [CodedText] = text,
            ["TERM_MAPPING"] = [Fixed("target", CodePhrase), Fixed("purpose", CodedText)],
            ["DV_QUANTITY"] = range,
            ["DV_COUNT"] = range,
            ["DV_PROPORTION"] = range,
            ["DV_ORDINAL"] = range,
            ["DV_DURATION"] = range,
            ["DV_DATE"] = temporal,
            ["DV_TIME"] = temporal,
            ["DV_DATE_TIME"] = temporal,
            ["DV_PARSABLE"] = parsable,
            [Multimedia] = [.. parsable, Fixed("_thumbnail", Multimedia)],
            [Interval] = bounds,
            ["REFERENCE_RANGE"] = [.. bounds, Fixed("meaning", "DV_TEXT")],
            [PartyIdentified] = identified,
            ["PARTY_RELATED"] = [.. identified, Fixed("_relationship", CodedText)],
            ["PARTY_PROXY"] = [.. identified, Fixed("_relationship", CodedText)],
            ["PARTICIPATION"] = [Fixed("relationship", CodedText)],
            ["FEEDER_AUDIT"] =
            [
                Fixed("originating_system_item_id", Identifier, repeats: true),
                Fixed("feeder_system_item_id", Identifier, repeats: true),
                Fixed("original_content", "DV_PARSABLE"),
                Fixed("original_content_multimedia", Multimedia),
                Fixed("originating_system_audit", FeederAuditDetails),
                Fixed("feeder_system_audit", FeederAuditDetails),
            ],
            [FeederAuditDetails] = [Fixed("subject", "PARTY_PROXY"), Fixed("provider", PartyIdentified), Fixed("location", PartyIdentified)],
        };

        return table.ToFrozenDictionary(
            entry => entry.Key,
            entry => entry.Value.ToFrozenDictionary(step => step.Name, StringComparer.Ordinal),
            StringComparer.Ordinal);
    }

    private static Step Fixed(string spelled, string type, bool repeats = false) =>
        spelled is ['_', .. var name] ? new Step(name, true, type, Reach.Fixed, repeats) : new Step(spelled, false, type, Reach.Fixed, repeats);

    /// <summary>One listed segment: its name without the marker, whether it is spelled with <c>_</c>, and what it reaches.</summary>
    private readonly record struct Step(string Name, bool IsRmAttribute, string? Type, Reach Reach, bool Repeats);
}
