// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Collections.Immutable;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// The descriptors of <c>DV_INTERVAL&lt;T&gt;</c> and <c>REFERENCE_RANGE&lt;T&gt;</c> (design section 4). The bounds
/// <c>/lower</c> and <c>/upper</c> (a sub-path, or the interval's bound template nodes) are read by the descriptor of the
/// logical <c>T</c>, which the slot fixes; the flags are <c>|lower_unbounded</c>, <c>|upper_unbounded</c>,
/// <c>|lower_included</c> and <c>|upper_included</c>. A side is unbounded exactly when it has no bound: an unbounded side
/// with a bound is a <c>conflict</c>, a bounded side without one is <c>missing-required</c>. A side's unbounded flag
/// defaults to false, its included flag to true when bounded and false when unbounded (the RM requires an unbounded
/// side not to be included). Written are a true unbounded flag and every false included flag, as in the
/// specification's example, plus a true included flag on an unbounded side, the one value the read default would
/// change. A reference range carries
/// <c>/meaning</c> (text or coded, required) and the same bounds and flags at its own level, for its <c>range</c>. Objects are
/// created as the slot's storage closure through the registry, so a widened bound slot keeps its logical type. A bound
/// keyed at a template node of its own (the interval value node's <c>lower</c> or <c>upper</c> child) takes that node and
/// its constraint, on reading and on writing alike, so an ordinal bound's terminology comes from the bound's own rows both
/// ways. A bound without one takes the slot's template evidence: an ordered value's range passes the value's, so an
/// ordinal bound in <c>_normal_range</c> derives its terminology from the element's rows.
/// </summary>
internal static class SdtIntervalCodec
{
    private const string LowerUnbounded = "|lower_unbounded";
    private const string UpperUnbounded = "|upper_unbounded";
    private const string LowerIncluded = "|lower_included";
    private const string UpperIncluded = "|upper_included";
    private const string Lower = "lower";
    private const string Upper = "upper";
    private const string Meaning = "meaning";
    private const string Range = "range";

    private static readonly SdtValueShape IntervalShape = new([LowerUnbounded, UpperUnbounded, LowerIncluded, UpperIncluded], [Lower, Upper]);
    private static readonly SdtValueShape ReferenceRangeShape = IntervalShape.With([], [Meaning]);

    private static readonly FrozenSet<string> IntervalMembers =
        FrozenSet.Create(StringComparer.Ordinal, "lower", "upper", "lower_unbounded", "upper_unbounded", "lower_included", "upper_included");

    private static readonly FrozenSet<string> ReferenceRangeMembers = FrozenSet.Create(StringComparer.Ordinal, "meaning", "range");

    public static object ReadInterval(SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        input.Expect(IntervalShape);
        object interval = slot.Storage!.Create();
        ReadBounds(interval, slot, input, levels: 1, scope);
        return interval;
    }

    public static object ReadReferenceRange(SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        input.Expect(ReferenceRangeShape);
        object range = slot.Storage!.Create();
        SdtValueInput meaning = input.Child(Meaning, Meaning) ?? throw input.Missing();
        SdtValueSlot meaningSlot = slot.Member(Meaning, "DV_TEXT") with { AcceptsCodedText = true };
        slot.Storage.FindAttribute(Meaning)!.Set(range, SdtValueCodec.Read(meaning, meaningSlot, scope));

        SdtValueSlot intervalSlot = RangeSlot(slot);
        object interval = intervalSlot.Storage!.Create();
        ReadBounds(interval, intervalSlot, input, levels: 2, scope);
        slot.Storage.FindAttribute(Range)!.Set(range, interval);
        return range;
    }

    public static bool WriteInterval(object value, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at) =>
        IsGeneric(value, "DV_INTERVAL", out RmTypeInfo? info)
        && writer.OnlyHandled(value, IntervalMembers)
        && WriteBounds(value, info, slot, writer, at);

    /// <summary>
    /// Writes a reference range; one without a range cannot be carried, since a read always creates it, and one without
    /// its meaning would be refused on reading, so either needs a fragment.
    /// </summary>
    public static bool WriteReferenceRange(object value, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (!IsGeneric(value, "REFERENCE_RANGE", out RmTypeInfo? info) || !writer.OnlyHandled(value, ReferenceRangeMembers)
            || info.FindAttribute(Meaning)!.Get(value) is not { } meaning
            || info.FindAttribute(Range)!.Get(value) is not { } interval
            || !IsGeneric(interval, "DV_INTERVAL", out RmTypeInfo? intervalInfo) || !writer.OnlyHandled(interval, IntervalMembers))
        {
            return false;
        }

        SdtValueSlot meaningSlot = slot.Member(Meaning, "DV_TEXT") with { AcceptsCodedText = true };
        writer.Value(at.Then(Meaning, false), meaning, meaningSlot);
        return WriteBounds(interval, intervalInfo, RangeSlot(slot), writer, at);
    }

    /// <summary>The logical type of the bounds: the slot's generic argument (<c>DV_QUANTITY</c> of <c>DV_INTERVAL&lt;DV_QUANTITY&gt;</c>).</summary>
    private static string BoundType(SdtValueSlot slot) => slot.LogicalType[(slot.LogicalType.IndexOf('<', StringComparison.Ordinal) + 1)..^1];

    /// <summary>The slot of a reference range's <c>range</c>, which carries the reference range's template evidence to the bounds.</summary>
    private static SdtValueSlot RangeSlot(SdtValueSlot slot) =>
        slot.Member(Range, $"DV_INTERVAL<{BoundType(slot)}>") with { Node = slot.Node, Constraint = slot.Constraint };

    /// <summary>
    /// The slot of a bound: the template node it is keyed at and that node's constraint when it has one, else the
    /// interval's evidence. Reading and writing pass the same node, so a bound derives its parts from the same constraint.
    /// </summary>
    private static SdtValueSlot BoundSlot(SdtValueSlot slot, string side, WebTemplateNode? node, CObject? constraint) =>
        slot.Member(side, BoundType(slot)) with { Node = node ?? slot.Node, Constraint = constraint ?? slot.Constraint };

    /// <summary>
    /// The bound node a bound written at <paramref name="at"/> is keyed at, as binding resolves it: the child of the
    /// interval's value node with the bound's id, only when the interval is that node's value itself (a range's bounds
    /// are a sub-path, keyed at no node). <see langword="null"/> when there is none.
    /// </summary>
    private static WebTemplateNode? KeyedBoundNode(SdtValueSlot slot, string side, ImmutableArray<SdtValueStep> at, SdtValueWriter writer)
    {
        if (!at.IsEmpty || slot.Node is not { } node)
        {
            return null;
        }

        writer.Scope.Ledger.ChargeWork(1 + node.Children.Count);
        return node.Children.FirstOrDefault(child => child.Id == side);
    }

    /// <summary>The effective constraint staging gives a bound node's object, which reading takes from the staged bound.</summary>
    private static CObject? StagedConstraint(WebTemplateNode node) => node.Route[SdtRmPath.ObjectStep(node)].Effective;

    private static void ReadBounds(object interval, SdtValueSlot slot, SdtValueInput input, int levels, SdtValueScope scope)
    {
        RmTypeInfo storage = slot.Storage!;
        ReadSide(interval, storage, slot, input, Lower, LowerUnbounded, LowerIncluded, levels, scope);
        ReadSide(interval, storage, slot, input, Upper, UpperUnbounded, UpperIncluded, levels, scope);
    }

    private static void ReadSide(
        object interval, RmTypeInfo storage, SdtValueSlot slot, SdtValueInput input, string side, string unboundedKey, string includedKey, int levels, SdtValueScope scope)
    {
        object? bound = null;
        string attribute = levels == 2 ? Range + "/" + side : side;
        if (input.Child(side, attribute, levels) is { } boundInput)
        {
            bound = SdtValueCodec.Read(boundInput, BoundSlot(slot, side, boundInput.Node, boundInput.Constraint), scope);
        }

        bool unbounded = SdtScalars.Boolean(input, unboundedKey, scope) ?? false;
        if (unbounded && bound is not null)
        {
            throw input.Conflict(Math.Max(input.Field(unboundedKey)!.Ordinal, input.Child(side, attribute, levels)!.Ordinal));
        }

        if (!unbounded && bound is null)
        {
            throw input.Missing();
        }

        storage.FindAttribute(side)!.Set(interval, bound);
        storage.FindAttribute(side + "_unbounded")!.Set(interval, unbounded);

        // Decision: an absent included flag defaults to true on a bounded side (the spec's default) but to false on an
        // unbounded one, as the RM requires an unbounded side not to be included. The writer never relies on this: it
        // emits every false included flag, unbounded side or not, as the specification's example does.
        storage.FindAttribute(side + "_included")!.Set(interval, SdtScalars.Boolean(input, includedKey, scope) ?? !unbounded);
    }

    /// <summary>Writes both sides; a side whose bound and unbounded flag disagree cannot be read back and needs a fragment.</summary>
    private static bool WriteBounds(object interval, RmTypeInfo info, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at) =>
        WriteSide(interval, info, slot, Lower, writer, at) && WriteSide(interval, info, slot, Upper, writer, at);

    private static bool WriteSide(object interval, RmTypeInfo info, SdtValueSlot slot, string side, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        object? bound = info.FindAttribute(side)!.Get(interval);
        bool unbounded = (bool)info.FindAttribute(side + "_unbounded")!.Get(interval)!;
        bool included = (bool)info.FindAttribute(side + "_included")!.Get(interval)!;
        if (unbounded != bound is null)
        {
            return false;
        }

        WebTemplateNode? node = KeyedBoundNode(slot, side, at, writer);
        writer.Value(at.Then(side, false), bound, BoundSlot(slot, side, node, node is null ? null : StagedConstraint(node)));
        if (unbounded)
        {
            writer.Boolean(at, side + "_unbounded", true);
        }

        // A false included flag is always written (spec section 5.43 example: |upper_unbounded true with |upper_included
        // false); a true one only where a reader would otherwise default it to false, on an unbounded side.
        if (unbounded || !included)
        {
            writer.Boolean(at, side + "_included", included);
        }

        return true;
    }

    private static bool IsGeneric(object value, string genericName, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out RmTypeInfo? info) =>
        RmTypeRegistry.TryGetByClrType(value.GetType(), out info) && info.RmGenericName == genericName;
}
