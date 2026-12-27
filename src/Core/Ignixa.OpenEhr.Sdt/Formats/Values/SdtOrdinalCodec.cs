// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Collections.Immutable;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;
using RmCodePhrase = Ignixa.OpenEhr.Rm.CodePhrase;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// The descriptor of <c>DV_ORDINAL</c> (design section 4): <c>|ordinal</c> (the value), <c>|code</c> (the symbol's code,
/// required) and <c>|value</c> (the symbol's display), with the ordered extras. There is no <c>|terminology</c>: the
/// symbol's terminology is that of the template's row for the code, or <c>local</c> with an <c>assumed-terminology</c>
/// warning when the template lists no rows. The ordinal and display may be omitted only when exactly one row has the code
/// (and, for the display, the template labels it). An ordinal whose terminology would not be derived identically, or
/// whose symbol carries anything else, needs a fragment.
/// </summary>
internal static class SdtOrdinalCodec
{
    private const string OrdinalPart = "|ordinal";
    private const string Code = "|code";
    private const string Value = "|value";

    private static readonly SdtValueShape Shape = new([OrdinalPart, Code, Value, .. SdtOrderedExtras.OrderedOwn], SdtOrderedExtras.RangeChildren);

    private static readonly FrozenSet<string> Members = SdtOrderedExtras.OrderedMembers.Concat(["symbol", "value"]).ToFrozenSet(StringComparer.Ordinal);
    private static readonly FrozenSet<string> SymbolMembers = FrozenSet.Create(StringComparer.Ordinal, "value", "defining_code");
    private static readonly FrozenSet<string> CodeMembers = FrozenSet.Create(StringComparer.Ordinal, "terminology_id", "code_string");

    public static object Read(SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        input.Expect(Shape);
        string code = SdtScalars.Identifier(input, Code, scope) ?? throw input.Missing();
        Ordinal? row = SdtTerms.OrdinalRow(slot.Constraint, code, scope);
        string terminology;
        if (SdtTerms.ListsOrdinals(slot.Constraint))
        {
            terminology = row?.Symbol.TerminologyId ?? throw input.Unresolved();
        }
        else
        {
            terminology = SdtTerms.Local;
            scope.Warn(SdtIssueCodes.AssumedTerminology, SdtIssueCodes.AssumedTerminologyMessage, input.Path, input.Ordinal);
        }

        var ordinal = new DvOrdinal
        {
            Value = SdtScalars.Int32(input, OrdinalPart, scope) ?? row?.Value ?? throw input.Missing(),
            Symbol = new DvCodedText
            {
                Value = SdtScalars.String(input, Value, scope) ?? (row is null ? null : SdtTerms.OrdinalLabel(slot.Node, code, scope)) ?? throw input.Unresolved(),
                DefiningCode = new RmCodePhrase { TerminologyId = new TerminologyId { Value = terminology }, CodeString = code },
            },
        };
        SdtOrderedExtras.ReadOrdered(ordinal, input, slot, scope);
        return ordinal;
    }

    public static bool Write(object value, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (value.GetType() != typeof(DvOrdinal) || !writer.OnlyHandled(value, Members))
        {
            return false;
        }

        var ordinal = (DvOrdinal)value;
        if (ordinal.Symbol is not { Value: not null, DefiningCode: { CodeString: { } code } phrase } symbol
            || symbol.GetType() != typeof(DvCodedText)
            || !writer.OnlyHandled(symbol, SymbolMembers)
            || phrase.GetType() != typeof(RmCodePhrase)
            || !writer.OnlyHandled(phrase, CodeMembers)
            || phrase.TerminologyId is not { } terminology
            || terminology.GetType() != typeof(TerminologyId)
            || terminology.Value != DerivedTerminology(slot, code, writer.Scope))
        {
            return false;
        }

        writer.Integer(at, "ordinal", ordinal.Value);
        writer.String(at, "code", code);
        writer.String(at, "value", symbol.Value);
        SdtOrderedExtras.WriteOrdered(ordinal, slot, writer, at);
        return true;
    }

    /// <summary>The terminology a read derives for <paramref name="code"/>, or <see langword="null"/> when none is derived.</summary>
    private static string? DerivedTerminology(SdtValueSlot slot, string code, SdtValueScope scope) =>
        SdtTerms.ListsOrdinals(slot.Constraint) ? SdtTerms.OrdinalRow(slot.Constraint, code, scope)?.Symbol.TerminologyId : SdtTerms.Local;
}
