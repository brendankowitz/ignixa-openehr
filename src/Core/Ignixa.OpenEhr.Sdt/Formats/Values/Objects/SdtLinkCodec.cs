// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Collections.Immutable;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Sdt.Formats.Values.Objects;

/// <summary>
/// <c>LINK</c> (Simplified Formats 5.9, 4.2.5): <c>|type</c> text, <c>|target</c> an <c>DV_EHR_URI</c>, and the meaning
/// as text at <c>|meaning</c> or coded at <c>|meaning|code</c>, <c>|meaning|value</c>, <c>|meaning|terminology</c> and
/// <c>|meaning|preferred_term</c>, never both. All three are required. A coded meaning needs its terminology and display
/// (<c>unresolved-term</c>): no code system is invented for it. Richer texts or targets need a fragment.
/// </summary>
internal static class SdtLinkCodec
{
    private const string Type = "|type";
    private const string Target = "|target";
    private const string Meaning = "|meaning";
    private const string MeaningCode = "|meaning|code";
    private const string MeaningValue = "|meaning|value";
    private const string MeaningTerminology = "|meaning|terminology";
    private const string MeaningPreferredTerm = "|meaning|preferred_term";

    private static readonly string[] CodedMeaning = [MeaningCode, MeaningValue, MeaningTerminology, MeaningPreferredTerm];
    private static readonly SdtValueShape Shape = new([Type, Target, Meaning, .. CodedMeaning], []);

    private static readonly FrozenSet<string> Members = FrozenSet.Create(StringComparer.Ordinal, "meaning", "type", "target");
    private static readonly FrozenSet<string> ValueMembers = FrozenSet.Create(StringComparer.Ordinal, "value");
    private static readonly FrozenSet<string> CodedMembers = FrozenSet.Create(StringComparer.Ordinal, "value", "defining_code");
    private static readonly FrozenSet<string> PhraseMembers = FrozenSet.Create(StringComparer.Ordinal, "terminology_id", "code_string", "preferred_term");

    public static object Read(SdtValueInput input, SdtValueScope scope)
    {
        input.Expect(Shape);
        return new Link
        {
            Type = new DvText { Value = SdtScalars.String(input, Type, scope) ?? throw input.Missing() },
            Meaning = ReadMeaning(input, scope),
            Target = new DvEhrUri { Value = SdtScalars.String(input, Target, scope) ?? throw input.Missing() },
        };
    }

    public static bool Write(object value, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (value.GetType() != typeof(Link) || !writer.OnlyHandled(value, Members))
        {
            return false;
        }

        var link = (Link)value;
        if (PlainText(link.Type, typeof(DvText), writer) is not { } type
            || PlainText(link.Target, typeof(DvEhrUri), writer) is not { } target
            || link.Meaning is null)
        {
            return false;
        }

        writer.String(at, "type", type);
        if (PlainText(link.Meaning, typeof(DvText), writer) is { } meaning)
        {
            writer.String(at, "meaning", meaning);
        }
        else if (!WriteCodedMeaning(link.Meaning, writer, at))
        {
            return false;
        }

        writer.String(at, "target", target);
        return true;
    }

    private static DvText ReadMeaning(SdtValueInput input, SdtValueScope scope)
    {
        int coded = HighestCoded(input);
        if (input.Field(Meaning) is { } text)
        {
            return coded < 0 ? new DvText { Value = SdtScalars.String(text, input, scope) } : throw input.Conflict(Math.Max(text.Ordinal, coded));
        }

        if (coded < 0)
        {
            throw input.Missing();
        }

        string code = SdtScalars.Identifier(input, MeaningCode, scope) ?? throw input.Missing();
        return new DvCodedText
        {
            Value = SdtScalars.String(input, MeaningValue, scope) ?? throw input.Unresolved(),
            DefiningCode = new CodePhrase
            {
                TerminologyId = new TerminologyId { Value = SdtScalars.Identifier(input, MeaningTerminology, scope) ?? throw input.Unresolved() },
                CodeString = code,
                PreferredTerm = SdtScalars.String(input, MeaningPreferredTerm, scope),
            },
        };
    }

    /// <summary>The highest ordinal of the coded meaning parts, or -1 when none is supplied.</summary>
    private static int HighestCoded(SdtValueInput input)
    {
        int highest = -1;
        foreach (string key in CodedMeaning)
        {
            highest = Math.Max(highest, input.Field(key)?.Ordinal ?? -1);
        }

        return highest;
    }

    /// <summary>Returns the value of exactly <paramref name="type"/> with no member but its value, else <see langword="null"/>.</summary>
    private static string? PlainText(object? value, Type type, SdtValueWriter writer) =>
        value?.GetType() == type && writer.OnlyHandled(value, ValueMembers)
            ? value switch
            {
                DvText text => text.Value,
                DvUri uri => uri.Value,
                _ => null,
            }
            : null;

    private static bool WriteCodedMeaning(DvText meaning, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (meaning.GetType() != typeof(DvCodedText)
            || !writer.OnlyHandled(meaning, CodedMembers)
            || meaning is not DvCodedText { Value: { } display, DefiningCode: { CodeString: { } code, TerminologyId: { Value: { } terminology } id } phrase }
            || phrase.GetType() != typeof(CodePhrase)
            || id.GetType() != typeof(TerminologyId)
            || !writer.OnlyHandled(phrase, PhraseMembers)
            || !writer.OnlyHandled(id, ValueMembers))
        {
            return false;
        }

        writer.String(at, "meaning|code", code);
        writer.String(at, "meaning|value", display);
        writer.String(at, "meaning|terminology", terminology);
        writer.String(at, "meaning|preferred_term", phrase.PreferredTerm);
        return true;
    }
}
