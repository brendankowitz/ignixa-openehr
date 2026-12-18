// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Collections.Immutable;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// The descriptors of dates, times, date-times and durations (design section 4, Temporal contract). The bare value is
/// the ISO 8601 string, kept exactly as decoded (basic or extended form, reduced precision, comma or period, fraction
/// digits, offset or none) and checked only lexically with the RM's ISO 8601 readers, never through a CLR date. A
/// date, time or date-time takes the quantified extras and a duration accuracy at <c>/_accuracy</c>; a duration takes
/// the amount extras, whose real accuracy is a different thing.
/// </summary>
internal static class SdtTemporalCodec
{
    private const string AccuracyStep = "_accuracy";
    private const string DurationType = "DV_DURATION";

    private static readonly SdtValueShape TemporalShape =
        new([SdtValueShape.Bare, .. SdtOrderedExtras.QuantifiedOwn], [.. SdtOrderedExtras.RangeChildren, AccuracyStep]);

    private static readonly SdtValueShape DurationShape = new([SdtValueShape.Bare, .. SdtOrderedExtras.AmountOwn], SdtOrderedExtras.RangeChildren);

    private static readonly FrozenSet<string> TemporalMembers = SdtOrderedExtras.QuantifiedMembers.Append("value").ToFrozenSet(StringComparer.Ordinal);
    private static readonly FrozenSet<string> DurationMembers = SdtOrderedExtras.AmountMembers.Append("value").ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Reads a date, time or date-time of the slot's type; a string the type's ISO 8601 reader refuses is <c>invalid-value</c>.</summary>
    public static object Read(SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        input.Expect(TemporalShape);
        string? text = SdtScalars.String(input, SdtValueShape.Bare, scope);
        if (text is not null && !IsLexical(slot.Descriptor, text, scope))
        {
            throw input.Invalid(input.Field(SdtValueShape.Bare)!);
        }

        DvTemporal temporal = slot.Descriptor switch
        {
            "DV_DATE" => new DvDate { Value = text },
            "DV_TIME" => new DvTime { Value = text },
            _ => new DvDateTime { Value = text },
        };

        SdtOrderedExtras.ReadQuantified(temporal, input, slot, scope);
        if (input.Child(AccuracyStep, "accuracy") is { } accuracy)
        {
            temporal.Accuracy = SdtValueCodec.Read(accuracy, slot.Member("accuracy", DurationType), scope);
        }

        return temporal;
    }

    public static object ReadDuration(SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        input.Expect(DurationShape);
        string? text = SdtScalars.String(input, SdtValueShape.Bare, scope);
        if (text is not null && !IsLexical(DurationType, text, scope))
        {
            throw input.Invalid(input.Field(SdtValueShape.Bare)!);
        }

        var duration = new DvDuration { Value = text };
        SdtOrderedExtras.ReadAmount(duration, input, slot, scope);
        return duration;
    }

    /// <summary>Writes a temporal value whose string reads back lexically and whose accuracy is a duration; otherwise it needs a fragment.</summary>
    public static bool Write(object value, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        Type expected = slot.Descriptor switch
        {
            "DV_DATE" => typeof(DvDate),
            "DV_TIME" => typeof(DvTime),
            _ => typeof(DvDateTime),
        };

        if (value.GetType() != expected || !writer.OnlyHandled(value, TemporalMembers))
        {
            return false;
        }

        var temporal = (DvTemporal)value;
        string? text = Text(temporal);
        if ((text is not null && !IsLexical(slot.Descriptor, text, writer.Scope)) || temporal.Accuracy is not (null or DvDuration))
        {
            return false;
        }

        writer.String(at, null, text);
        SdtOrderedExtras.WriteQuantified(temporal, slot, writer, at);
        writer.Value(at.Then("accuracy", true), temporal.Accuracy, slot.Member("accuracy", DurationType));
        return true;
    }

    public static bool WriteDuration(object value, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (value.GetType() != typeof(DvDuration) || !writer.OnlyHandled(value, DurationMembers))
        {
            return false;
        }

        var duration = (DvDuration)value;
        if (duration.Value is { } text && !IsLexical(DurationType, text, writer.Scope))
        {
            return false;
        }

        writer.String(at, null, duration.Value);
        SdtOrderedExtras.WriteAmount(duration, slot, writer, at);
        return true;
    }

    private static string? Text(DvTemporal temporal) => temporal switch
    {
        DvDate date => date.Value,
        DvTime time => time.Value,
        _ => ((DvDateTime)temporal).Value,
    };

    /// <summary>True when <paramref name="text"/> is valid for its type by the RM's ISO 8601 grammar; the scan is charged.</summary>
    private static bool IsLexical(string descriptor, string text, SdtValueScope scope)
    {
        scope.Ledger.ChargeWork(1 + Fields.SdtLedger.ScanUnits(text.Length));
        return descriptor switch
        {
            "DV_DATE" => Iso8601Date.TryParse(text, out _),
            "DV_TIME" => Iso8601Time.TryParse(text, out _),
            "DV_DATE_TIME" => Iso8601DateTime.TryParse(text, out _),
            _ => Iso8601Duration.TryParse(text, out _),
        };
    }
}
