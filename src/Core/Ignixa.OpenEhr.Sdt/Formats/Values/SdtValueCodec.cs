// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Sdt.Formats.Values.Objects;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// The bidirectional value descriptors of design section 4, selected by the slot's logical RM type (never by the
/// input's token shape). <see cref="Read"/> turns the fields of one value slot into a fresh RM value, or refuses with a
/// fixed issue; <see cref="Write"/> turns an RM value into the fields of its primary form, such that reading them
/// gives a value with the same canonical JSON. A type with no descriptor (<c>DV_STATE</c>, <c>DV_SCALE</c>, ...) is
/// carried by a typed fragment only. Stateless and thread-safe; all state is in the call's scope, input and writer.
/// </summary>
internal static class SdtValueCodec
{
    private static readonly SdtValueShape FragmentOnly = new([], []);

    /// <summary>Reads the value of <paramref name="slot"/> from <paramref name="input"/>: its fragment, or its descriptor's fields.</summary>
    public static object Read(SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(slot);
        ArgumentNullException.ThrowIfNull(scope);
        if (input.Raw is { } raw)
        {
            return SdtRawFragment.Read(input, raw, slot, scope);
        }

        return slot.Descriptor switch
        {
            SdtSimpleCodec.StringType => SdtSimpleCodec.ReadString(input, scope),
            "DV_BOOLEAN" => SdtSimpleCodec.ReadBoolean(input, scope),
            "DV_URI" or "DV_EHR_URI" => SdtSimpleCodec.ReadUri(input, slot, scope),
            "DV_IDENTIFIER" => SdtSimpleCodec.ReadIdentifier(input, scope),
            "DV_TEXT" => SdtTextCodec.ReadText(input, slot, scope),
            "DV_CODED_TEXT" => SdtTextCodec.ReadCoded(input, slot, scope),
            "CODE_PHRASE" => SdtTextCodec.ReadCodePhrase(input, slot, scope),
            "TERM_MAPPING" => SdtTextCodec.ReadMapping(input, slot, scope),
            "DV_QUANTITY" => SdtAmountCodec.ReadQuantity(input, slot, scope),
            "DV_COUNT" => SdtAmountCodec.ReadCount(input, slot, scope),
            "DV_PROPORTION" => SdtAmountCodec.ReadProportion(input, slot, scope),
            "DV_ORDINAL" => SdtOrdinalCodec.Read(input, slot, scope),
            "DV_DATE" or "DV_TIME" or "DV_DATE_TIME" => SdtTemporalCodec.Read(input, slot, scope),
            "DV_DURATION" => SdtTemporalCodec.ReadDuration(input, slot, scope),
            "DV_PARSABLE" => SdtEncapsulatedCodec.ReadParsable(input, slot, scope),
            "DV_MULTIMEDIA" => SdtEncapsulatedCodec.ReadMultimedia(input, slot, scope),
            "DV_INTERVAL" => SdtIntervalCodec.ReadInterval(input, slot, scope),
            "REFERENCE_RANGE" => SdtIntervalCodec.ReadReferenceRange(input, slot, scope),
            "UID_BASED_ID" or "HIER_OBJECT_ID" or "OBJECT_VERSION_ID" => SdtUidCodec.Read(input, scope),
            "OBJECT_REF" => SdtObjectRefCodec.Read(input, scope),
            "PARTY_PROXY" or "PARTY_SELF" or "PARTY_IDENTIFIED" or "PARTY_RELATED" => SdtPartyCodec.Read(input, slot, scope),
            "PARTICIPATION" => SdtParticipationCodec.Read(input, scope),
            "LINK" => SdtLinkCodec.Read(input, scope),
            "FEEDER_AUDIT" => SdtFeederAuditCodec.ReadAudit(input, slot, scope),
            "FEEDER_AUDIT_DETAILS" => SdtFeederAuditCodec.ReadDetails(input, slot, scope),
            "INSTRUCTION_DETAILS" => SdtInstructionDetailsCodec.Read(input, scope),
            _ => FragmentRequired(input),
        };
    }

    /// <summary>
    /// Writes <paramref name="value"/> for <paramref name="slot"/>: the fields of its primary form, or
    /// <see cref="SdtValueEmission.Fragment"/> when a member of the value itself has no field (the caller then chooses
    /// the fragment's place). A value whose descriptor would emit nothing needs a fragment too: an absent field is no value.
    /// </summary>
    public static SdtValueEmission Write(object value, SdtValueSlot slot, SdtValueScope scope)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(slot);
        ArgumentNullException.ThrowIfNull(scope);
        var writer = new SdtValueWriter(scope);
        return TryWrite(value, slot, writer, []) ? SdtValueEmission.Of(writer.Fields) : SdtValueEmission.Fragment;
    }

    /// <summary>
    /// Writes <paramref name="value"/> at sub-path <paramref name="at"/>; false, with nothing written, when its descriptor
    /// cannot carry it or would emit no field.
    /// </summary>
    internal static bool TryWrite(object value, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        (int Fields, int Failures) mark = writer.Mark();
        bool written = slot.Descriptor switch
        {
            SdtSimpleCodec.StringType => SdtSimpleCodec.WriteString(value, writer, at),
            "DV_BOOLEAN" => SdtSimpleCodec.WriteBoolean(value, writer, at),
            "DV_URI" or "DV_EHR_URI" => SdtSimpleCodec.WriteUri(value, slot, writer, at),
            "DV_IDENTIFIER" => SdtSimpleCodec.WriteIdentifier(value, writer, at),
            "DV_TEXT" => SdtTextCodec.WriteText(value, slot, writer, at),
            "DV_CODED_TEXT" => SdtTextCodec.WriteCoded(value, slot, writer, at),
            "CODE_PHRASE" => SdtTextCodec.WriteCodePhrase(value, writer, at),
            "TERM_MAPPING" => SdtTextCodec.WriteMapping(value, slot, writer, at),
            "DV_QUANTITY" => SdtAmountCodec.WriteQuantity(value, slot, writer, at),
            "DV_COUNT" => SdtAmountCodec.WriteCount(value, slot, writer, at),
            "DV_PROPORTION" => SdtAmountCodec.WriteProportion(value, slot, writer, at),
            "DV_ORDINAL" => SdtOrdinalCodec.Write(value, slot, writer, at),
            "DV_DATE" or "DV_TIME" or "DV_DATE_TIME" => SdtTemporalCodec.Write(value, slot, writer, at),
            "DV_DURATION" => SdtTemporalCodec.WriteDuration(value, slot, writer, at),
            "DV_PARSABLE" => SdtEncapsulatedCodec.WriteParsable(value, slot, writer, at),
            "DV_MULTIMEDIA" => SdtEncapsulatedCodec.WriteMultimedia(value, slot, writer, at),
            "DV_INTERVAL" => SdtIntervalCodec.WriteInterval(value, slot, writer, at),
            "REFERENCE_RANGE" => SdtIntervalCodec.WriteReferenceRange(value, slot, writer, at),
            "UID_BASED_ID" or "HIER_OBJECT_ID" or "OBJECT_VERSION_ID" => SdtUidCodec.Write(value, writer, at),
            "OBJECT_REF" => SdtObjectRefCodec.Write(value, writer, at),
            "PARTY_PROXY" or "PARTY_SELF" or "PARTY_IDENTIFIED" or "PARTY_RELATED" => SdtPartyCodec.Write(value, slot, writer, at),
            "PARTICIPATION" => SdtParticipationCodec.Write(value, writer, at),
            "LINK" => SdtLinkCodec.Write(value, writer, at),
            "FEEDER_AUDIT" => SdtFeederAuditCodec.WriteAudit(value, slot, writer, at),
            "FEEDER_AUDIT_DETAILS" => SdtFeederAuditCodec.WriteDetails(value, slot, writer, at),
            "INSTRUCTION_DETAILS" => SdtInstructionDetailsCodec.Write(value, writer, at),
            _ => false,
        };

        written = written && writer.SucceededSince(mark) && writer.Mark().Fields > mark.Fields;
        if (!written)
        {
            writer.Rewind(mark);
        }

        return written;
    }

    /// <summary>A type without a descriptor: any field but a fragment is unknown.</summary>
    private static object FragmentRequired(SdtValueInput input)
    {
        input.Expect(FragmentOnly);
        throw input.Missing();
    }
}
