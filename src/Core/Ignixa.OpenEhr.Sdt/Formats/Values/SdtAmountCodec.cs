// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Collections.Immutable;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// The descriptors of amounts (design section 4) with the amount extras. <c>DV_QUANTITY</c> is <c>|magnitude</c>
/// (required, a real), <c>|unit</c> (required), <c>|precision</c>, <c>|units_system</c> and <c>|units_display_name</c>;
/// <c>DV_COUNT</c> its bare Int64 magnitude; <c>DV_PROPORTION</c> <c>|numerator</c>, <c>|denominator</c> (nonzero) and
/// <c>|type</c> (0 to 4), all required, and <c>|precision</c>, with the calculated quotient as its bare value: emitted
/// when finite, and on input only checked against the components, never used to replace them. A proportion outside
/// those ranges is refused on input and written as a fragment.
/// </summary>
internal static class SdtAmountCodec
{
    private const string Magnitude = "|magnitude";
    private const string Unit = "|unit";
    private const string Precision = "|precision";
    private const string UnitsSystem = "|units_system";
    private const string UnitsDisplayName = "|units_display_name";
    private const string Numerator = "|numerator";
    private const string Denominator = "|denominator";
    private const string Type = "|type";

    private static readonly SdtValueShape QuantityShape =
        new([Magnitude, Unit, Precision, UnitsSystem, UnitsDisplayName, .. SdtOrderedExtras.AmountOwn], SdtOrderedExtras.RangeChildren);

    private static readonly SdtValueShape CountShape = new([SdtValueShape.Bare, .. SdtOrderedExtras.AmountOwn], SdtOrderedExtras.RangeChildren);

    private static readonly SdtValueShape ProportionShape =
        new([SdtValueShape.Bare, Numerator, Denominator, Type, Precision, .. SdtOrderedExtras.AmountOwn], SdtOrderedExtras.RangeChildren);

    private static readonly FrozenSet<string> QuantityMembers =
        SdtOrderedExtras.AmountMembers.Concat(["magnitude", "precision", "units", "units_system", "units_display_name"]).ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> CountMembers = SdtOrderedExtras.AmountMembers.Append("magnitude").ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> ProportionMembers =
        SdtOrderedExtras.AmountMembers.Concat(["numerator", "denominator", "type", "precision"]).ToFrozenSet(StringComparer.Ordinal);

    public static object ReadQuantity(SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        input.Expect(QuantityShape);
        var quantity = new DvQuantity
        {
            Magnitude = SdtScalars.Real(input, Magnitude, scope) ?? throw input.Missing(),
            Units = SdtScalars.String(input, Unit, scope) ?? throw input.Missing(),
            Precision = SdtScalars.Int32(input, Precision, scope),
            UnitsSystem = SdtScalars.String(input, UnitsSystem, scope),
            UnitsDisplayName = SdtScalars.String(input, UnitsDisplayName, scope),
        };
        SdtOrderedExtras.ReadAmount(quantity, input, slot, scope);
        return quantity;
    }

    public static object ReadCount(SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        input.Expect(CountShape);
        var count = new DvCount { Magnitude = SdtScalars.Int64(input, SdtValueShape.Bare, scope) ?? throw input.Missing() };
        SdtOrderedExtras.ReadAmount(count, input, slot, scope);
        return count;
    }

    /// <summary>
    /// Reads a proportion; a zero denominator, a type outside 0 to 4, or a bare quotient that is not
    /// <c>numerator / denominator</c> as the same binary64 value is <c>invalid-value</c>, in that order.
    /// </summary>
    public static object ReadProportion(SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        input.Expect(ProportionShape);
        var proportion = new DvProportion
        {
            Numerator = SdtScalars.Real(input, Numerator, scope) ?? throw input.Missing(),
            Denominator = SdtScalars.Real(input, Denominator, scope) ?? throw input.Missing(),
            Type = SdtScalars.Int32(input, Type, scope) ?? throw input.Missing(),
            Precision = SdtScalars.Int32(input, Precision, scope),
        };

        if (proportion.Denominator == 0)
        {
            throw input.Invalid(input.Field(Denominator)!);
        }

        if (!IsKind(proportion.Type))
        {
            throw input.Invalid(input.Field(Type)!);
        }

        if (SdtScalars.Real(input, SdtValueShape.Bare, scope) is { } quotient && quotient != proportion.Numerator / proportion.Denominator)
        {
            throw input.Invalid(input.Field(SdtValueShape.Bare)!);
        }

        SdtOrderedExtras.ReadAmount(proportion, input, slot, scope);
        return proportion;
    }

    /// <summary>Writes a quantity; one without its units would be refused on reading, so it needs a fragment.</summary>
    public static bool WriteQuantity(object value, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (value is not DvQuantity { Units: not null } quantity || value.GetType() != typeof(DvQuantity) || !writer.OnlyHandled(value, QuantityMembers))
        {
            return false;
        }

        writer.Real(at, "magnitude", quantity.Magnitude);
        writer.String(at, "unit", quantity.Units);
        writer.Integer(at, "precision", quantity.Precision);
        writer.String(at, "units_system", quantity.UnitsSystem);
        writer.String(at, "units_display_name", quantity.UnitsDisplayName);
        SdtOrderedExtras.WriteAmount(quantity, slot, writer, at);
        return true;
    }

    public static bool WriteCount(object value, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (value.GetType() != typeof(DvCount) || !writer.OnlyHandled(value, CountMembers))
        {
            return false;
        }

        var count = (DvCount)value;
        writer.Integer(at, null, count.Magnitude);
        SdtOrderedExtras.WriteAmount(count, slot, writer, at);
        return true;
    }

    public static bool WriteProportion(object value, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (value is not DvProportion { Denominator: not 0 } proportion
            || !IsKind(proportion.Type)
            || value.GetType() != typeof(DvProportion)
            || !writer.OnlyHandled(value, ProportionMembers))
        {
            return false;
        }

        double quotient = proportion.Numerator / proportion.Denominator;
        if (double.IsFinite(quotient))
        {
            writer.Real(at, null, quotient);
        }

        writer.Real(at, "numerator", proportion.Numerator);
        writer.Real(at, "denominator", proportion.Denominator);
        writer.Integer(at, "type", proportion.Type);
        writer.Integer(at, "precision", proportion.Precision);
        SdtOrderedExtras.WriteAmount(proportion, slot, writer, at);
        return true;
    }

    /// <summary>True for a proportion kind of the RM: ratio, unitary, percent, fraction or integer fraction (0 to 4).</summary>
    private static bool IsKind(int type) => type is >= 0 and <= 4;
}
