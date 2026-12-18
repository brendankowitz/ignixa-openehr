// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// The explicit allowlist of <c>_</c> RM attribute segments on structural owners (design section 3, RM access surface):
/// each spelling names one registered attribute of one owner class, and is verified against
/// <see cref="RmTypeRegistry"/> for the owner's actual type. This is not general attribute access: names outside the
/// list (<c>_archetype_node_id</c>, <c>_items</c>, <c>_data</c>, ...) are unknown fields. Which segments may follow an
/// attribute or a value is <see cref="SdtValueTails"/>' closed table, not this list.
/// </summary>
internal static class SdtRmAttributes
{
    /// <summary>The fragment-only archetype metadata of an archetype root.</summary>
    public const string ArchetypeDetails = "archetype_details";

    /// <summary>The element's null flavour, which excludes any value.</summary>
    public const string NullFlavour = "null_flavour";

    /// <summary>The number of samples of an interval event, written as the event's <c>|sample_count</c>.</summary>
    public const string SampleCount = "sample_count";

    private const string IntervalEvent = "INTERVAL_EVENT";

    private const string DateTimeType = "DV_DATE_TIME";

    /// <summary>
    /// Each spelling's owner class, registered attribute and the type its descriptor-owned sub-path starts from, or
    /// <see langword="null"/> for a leaf that takes suffixes only. Identifiers, the string location, references and the
    /// null flavour and reason are leaves; <c>_name</c> is text, so it takes the text sub-paths (mappings, language,
    /// encoding) a coded name may carry; the date-times <c>_end_time</c> and <c>_expiry_time</c> take a date-time's
    /// sub-paths (<c>/_accuracy</c>, ranges) like the generated node of the same attribute, since one RM slot takes the
    /// same sub-paths whichever spelling reaches it.
    /// </summary>
    private static readonly FrozenDictionary<string, (string Owner, string Attribute, string? SubPath)> Allowlist = new Dictionary<string, (string, string, string?)>(StringComparer.Ordinal)
    {
        ["uid"] = ("LOCATABLE", "uid", null),
        ["link"] = ("LOCATABLE", "links", null),
        ["feeder_audit"] = ("LOCATABLE", "feeder_audit", "FEEDER_AUDIT"),
        ["name"] = ("LOCATABLE", "name", "DV_TEXT"),
        [ArchetypeDetails] = ("LOCATABLE", ArchetypeDetails, null),
        ["end_time"] = ("EVENT_CONTEXT", "end_time", DateTimeType),
        ["location"] = ("EVENT_CONTEXT", "location", null),
        ["health_care_facility"] = ("EVENT_CONTEXT", "health_care_facility", "PARTY_IDENTIFIED"),
        ["participation"] = ("EVENT_CONTEXT", "participations", "PARTICIPATION"),
        ["provider"] = ("ENTRY", "provider", "PARTY_PROXY"),
        ["other_participation"] = ("ENTRY", "other_participations", "PARTICIPATION"),
        ["work_flow_id"] = ("ENTRY", "workflow_id", null),
        ["guideline_id"] = ("CARE_ENTRY", "guideline_id", null),
        ["expiry_time"] = ("INSTRUCTION", "expiry_time", DateTimeType),
        ["wf_definition"] = ("INSTRUCTION", "wf_definition", "DV_PARSABLE"),
        ["reason"] = ("ISM_TRANSITION", "reason", "DV_TEXT"),
        ["instruction_details"] = ("ACTION", "instruction_details", null),
        [NullFlavour] = ("ELEMENT", NullFlavour, null),
        ["null_reason"] = ("ELEMENT", "null_reason", null),
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenSet<string> StructuralTypes = FrozenSet.Create(StringComparer.Ordinal, "EVENT_CONTEXT", "ISM_TRANSITION", "INSTRUCTION_DETAILS");

    /// <summary>
    /// Returns the registered attribute <paramref name="spelling"/> names on an owner of RM type
    /// <paramref name="ownerRmType"/>, or <see langword="null"/> when the spelling is not allowlisted for that owner.
    /// </summary>
    public static RmAttributeInfo? Resolve(string spelling, string ownerRmType) =>
        Allowlist.TryGetValue(spelling, out (string Owner, string Attribute, string? SubPath) entry)
        && RmTypeRegistry.TryGet(ownerRmType, out RmTypeInfo? owner)
        && owner.Conforms(entry.Owner)
            ? owner.FindAttribute(entry.Attribute)
            : null;

    /// <summary>
    /// Returns the type the sub-path below allowlisted <paramref name="spelling"/> starts from, or <see langword="null"/>
    /// when the attribute is a leaf (no segment may follow it).
    /// </summary>
    public static SdtTailType? SubPathOf(string spelling) =>
        Allowlist.TryGetValue(spelling, out (string Owner, string Attribute, string? SubPath) entry) && entry.SubPath is { } type
            ? SdtValueTails.Of(type)
            : null;

    /// <summary>
    /// Returns the <c>_</c> spelling of registered attribute <paramref name="attribute"/> on an owner of RM type
    /// <paramref name="ownerRmType"/> (the inverse of <see cref="Resolve"/>), or <see langword="null"/> when the allowlist
    /// has none. <c>name</c> and <c>archetype_details</c> are identity, which the writer handles itself.
    /// </summary>
    public static string? SpellingOf(string attribute, string ownerRmType)
    {
        if (!RmTypeRegistry.TryGet(ownerRmType, out RmTypeInfo? owner))
        {
            return null;
        }

        foreach ((string spelling, (string Owner, string Attribute, string? SubPath) entry) in Allowlist)
        {
            if (entry.Attribute == attribute && spelling is not ("name" or ArchetypeDetails) && owner.Conforms(entry.Owner))
            {
                return spelling;
            }
        }

        return null;
    }

    /// <summary>
    /// True when allowlisted <paramref name="spelling"/> takes a descriptor-owned sub-path (<see cref="SubPathOf"/>);
    /// a leaf takes suffixes only.
    /// </summary>
    public static bool TakesSubPath(string spelling) => Allowlist.TryGetValue(spelling, out (string Owner, string Attribute, string? SubPath) entry) && entry.SubPath is not null;

    /// <summary>
    /// True when a node of <paramref name="rmType"/> is a structure that holds fields rather than a value: a locatable,
    /// or an event context, ISM transition or instruction details.
    /// </summary>
    public static bool IsStructural(string rmType) =>
        StructuralTypes.Contains(rmType) || (RmTypeRegistry.TryGet(rmType, out RmTypeInfo? info) && info.Conforms("LOCATABLE"));

    /// <summary>Returns the registered <c>sample_count</c> of an event of <paramref name="rmType"/>, which only an interval event has.</summary>
    public static RmAttributeInfo? SampleCountOf(string rmType) =>
        rmType is "EVENT" or IntervalEvent || (RmTypeRegistry.TryGet(rmType, out RmTypeInfo? info) && info.Conforms(IntervalEvent))
            ? RmTypeRegistry.Get(IntervalEvent).FindAttribute(SampleCount)
            : null;

    /// <summary>
    /// True when attribute <paramref name="attribute"/> of <paramref name="ownerRmType"/> holds a list, from the registry,
    /// else from whether the template's constraint is a multiple attribute.
    /// </summary>
    public static bool IsContainer(string ownerRmType, string attribute, Templates.CAttribute? constraint) =>
        RmTypeRegistry.TryGet(ownerRmType, out RmTypeInfo? owner) && owner.FindAttribute(attribute) is { } info
            ? info.IsContainer
            : constraint?.IsMultiple ?? false;

    /// <summary>Returns the registered type of <paramref name="attribute"/> of <paramref name="ownerRmType"/>, or <see langword="null"/>.</summary>
    public static string? AttributeType(string ownerRmType, string attribute) =>
        RmTypeRegistry.TryGet(ownerRmType, out RmTypeInfo? owner) ? owner.FindAttribute(attribute)?.RmTypeName : null;
}
