// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Collections.Immutable;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// The extras every ordered value shares (design section 4, Extras): range (<c>/_normal_range</c>, an interval of the
/// value's own type, and <c>/_other_reference_ranges:i</c>), status (<c>|normal_status</c>, an openEHR normal-status
/// code, and for quantified values <c>|magnitude_status</c>) and, for amounts, <c>|accuracy</c> and
/// <c>|accuracy_is_percent</c>. A temporal value's accuracy is a duration at <c>/_accuracy</c>, read by its own descriptor.
/// </summary>
internal static class SdtOrderedExtras
{
    private const string NormalStatus = "|normal_status";
    private const string MagnitudeStatus = "|magnitude_status";
    private const string Accuracy = "|accuracy";
    private const string AccuracyIsPercent = "|accuracy_is_percent";
    private const string NormalRange = "_normal_range";
    private const string OtherReferenceRanges = "_other_reference_ranges";

    /// <summary>The range sub-paths of every ordered value.</summary>
    public static readonly string[] RangeChildren = [NormalRange, OtherReferenceRanges];

    /// <summary>The own parts of an ordered value that is not quantified (an ordinal).</summary>
    public static readonly string[] OrderedOwn = [NormalStatus];

    /// <summary>The own parts of a quantified value (temporal values).</summary>
    public static readonly string[] QuantifiedOwn = [NormalStatus, MagnitudeStatus];

    /// <summary>The own parts of an amount.</summary>
    public static readonly string[] AmountOwn = [NormalStatus, MagnitudeStatus, Accuracy, AccuracyIsPercent];

    /// <summary>The registered members an ordered value's extras carry.</summary>
    public static readonly FrozenSet<string> OrderedMembers = FrozenSet.Create(StringComparer.Ordinal, "normal_status", "normal_range", "other_reference_ranges");

    /// <summary>The registered members a quantified value's extras carry; a temporal value's <c>accuracy</c> is checked by its descriptor.</summary>
    public static readonly FrozenSet<string> QuantifiedMembers = OrderedMembers.Concat(["magnitude_status", "accuracy"]).ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The registered members an amount's extras carry.</summary>
    public static readonly FrozenSet<string> AmountMembers = QuantifiedMembers.Append("accuracy_is_percent").ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> CodePhraseMembers = FrozenSet.Create(StringComparer.Ordinal, "terminology_id", "code_string");

    public static void ReadOrdered(DvOrdered value, SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        if (SdtScalars.String(input, NormalStatus, scope) is { } status)
        {
            value.NormalStatus = new CodePhrase { TerminologyId = new TerminologyId { Value = SdtTerms.OpenEhr }, CodeString = status };
        }

        if (input.Child(NormalRange, "normal_range") is { } range)
        {
            value.NormalRange = (DvInterval<DvOrdered>)SdtValueCodec.Read(range, NormalRangeSlot(slot), scope);
        }

        IReadOnlyList<SdtValueInput> others = input.Children(OtherReferenceRanges, "other_reference_ranges", scope.Ledger);
        if (others.Count > 0)
        {
            SdtValueSlot otherSlot = OtherReferenceRangeSlot(slot);
            value.OtherReferenceRanges = [.. others.Select(other => (ReferenceRange<DvOrdered>)SdtValueCodec.Read(other, otherSlot, scope))];
        }
    }

    public static void ReadQuantified(DvQuantified value, SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        ReadOrdered(value, input, slot, scope);
        value.MagnitudeStatus = SdtScalars.String(input, MagnitudeStatus, scope);
    }

    public static void ReadAmount(DvAmount value, SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        ReadQuantified(value, input, slot, scope);
        if (SdtScalars.Real(input, Accuracy, scope) is { } accuracy)
        {
            value.Accuracy = accuracy;
        }

        value.AccuracyIsPercent = SdtScalars.Boolean(input, AccuracyIsPercent, scope);
    }

    /// <summary>Writes the ordered extras; a normal status other than a plain openEHR code fails the value.</summary>
    public static void WriteOrdered(DvOrdered value, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (value.NormalStatus is { } status)
        {
            if (!IsOpenEhrCode(status, writer))
            {
                writer.Fail();
                return;
            }

            writer.String(at, "normal_status", status.CodeString);
        }

        writer.Value(at.Then("normal_range", true), value.NormalRange, NormalRangeSlot(slot));
        if (value.OtherReferenceRanges is not { } others)
        {
            return;
        }

        SdtValueSlot otherSlot = OtherReferenceRangeSlot(slot);
        for (int index = 0; index < others.Count; index++)
        {
            if (others[index] is not { } other)
            {
                writer.Fail();
                return;
            }

            writer.Value(at.Then("other_reference_ranges", true, index), other, otherSlot);
        }
    }

    public static void WriteQuantified(DvQuantified value, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        writer.String(at, "magnitude_status", value.MagnitudeStatus);
        WriteOrdered(value, slot, writer, at);
    }

    /// <summary>Writes the amount extras; an accuracy that is not a real fails the value.</summary>
    public static void WriteAmount(DvAmount value, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        WriteQuantified(value, slot, writer, at);
        switch (value.Accuracy)
        {
            case null:
                break;
            case double accuracy:
                writer.Real(at, "accuracy", accuracy);
                break;
            default:
                writer.Fail();
                break;
        }

        writer.Boolean(at, "accuracy_is_percent", value.AccuracyIsPercent);
    }

    private static SdtValueSlot NormalRangeSlot(SdtValueSlot slot) => slot.Member("normal_range", $"DV_INTERVAL<{slot.LogicalType}>");

    private static SdtValueSlot OtherReferenceRangeSlot(SdtValueSlot slot) => slot.Member("other_reference_ranges", $"REFERENCE_RANGE<{slot.LogicalType}>");

    private static bool IsOpenEhrCode(CodePhrase status, SdtValueWriter writer) =>
        status.GetType() == typeof(CodePhrase)
        && writer.OnlyHandled(status, CodePhraseMembers)
        && status.CodeString is not null
        && status.TerminologyId is { Value: SdtTerms.OpenEhr } terminology
        && terminology.GetType() == typeof(TerminologyId);
}
