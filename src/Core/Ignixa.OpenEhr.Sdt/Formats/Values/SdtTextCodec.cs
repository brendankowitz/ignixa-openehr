// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Collections.Immutable;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// The descriptors of text and codes (design section 4). <c>DV_TEXT</c> is its required bare value (or <c>|value</c>),
/// on a merged coded leaf its <c>|other</c>, with <c>|formatting</c>, <c>/_language</c>, <c>/_encoding</c> and
/// <c>/_mapping:i</c>; a hyperlink needs a fragment. <c>DV_CODED_TEXT</c> adds <c>|code</c>, <c>|terminology</c>,
/// <c>|preferred_term</c> and its display <c>|value</c>: the code is required, and the terminology and display may be
/// omitted only when the template lists the code as a local or openEHR code (with a label for the display). A
/// <c>CODE_PHRASE</c> is <c>|code</c>, <c>|terminology</c> and <c>|preferred_term</c>; a <c>TERM_MAPPING</c> is
/// <c>|match</c> and <c>/target</c> (both required) and <c>/purpose</c>. Writing always emits the full code triple; a
/// value lacking a part the reader requires needs a fragment.
/// </summary>
internal static class SdtTextCodec
{
    private const string Code = "|code";
    private const string Terminology = "|terminology";
    private const string PreferredTerm = "|preferred_term";
    private const string Value = "|value";
    private const string Formatting = "|formatting";
    private const string Other = "|other";
    private const string Match = "|match";
    private const string LanguageStep = "_language";
    private const string EncodingStep = "_encoding";
    private const string MappingStep = "_mapping";
    private const string Target = "target";
    private const string Purpose = "purpose";
    private const string CodePhraseType = "CODE_PHRASE";
    private const string CodedTextType = "DV_CODED_TEXT";

    private static readonly string[] TextChildren = [LanguageStep, EncodingStep, MappingStep];
    private static readonly SdtValueShape TextShape = new([SdtValueShape.Bare, Value, Formatting], TextChildren);
    private static readonly SdtValueShape MergedTextShape = new([Other, Formatting], TextChildren);
    private static readonly SdtValueShape CodedShape = new([Code, Terminology, PreferredTerm, Value, Formatting], TextChildren);
    private static readonly SdtValueShape CodePhraseShape = new([Code, Terminology, PreferredTerm], []);
    private static readonly SdtValueShape MappingShape = new([Match], [Target, Purpose]);

    private static readonly FrozenSet<string> TextMembers = FrozenSet.Create(StringComparer.Ordinal, "value", "formatting", "mappings", "language", "encoding");
    private static readonly FrozenSet<string> CodedMembers = TextMembers.Append("defining_code").ToFrozenSet(StringComparer.Ordinal);
    private static readonly FrozenSet<string> CodePhraseMembers = FrozenSet.Create(StringComparer.Ordinal, "terminology_id", "code_string", "preferred_term");
    private static readonly FrozenSet<string> TerminologyIdMembers = FrozenSet.Create(StringComparer.Ordinal, "value");
    private static readonly FrozenSet<string> MappingMembers = FrozenSet.Create(StringComparer.Ordinal, "match", "purpose", "target");

    /// <summary>Reads a text; a slot that also takes a coded text reads one when a code part is present.</summary>
    public static object ReadText(SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        if (slot.AcceptsCodedText && (input.Field(Code) ?? input.Field(Terminology) ?? input.Field(PreferredTerm)) is not null)
        {
            return ReadCoded(input, slot, scope);
        }

        input.Expect(slot.IsMergedText ? MergedTextShape : TextShape);
        var text = new DvText { Value = (slot.IsMergedText ? SdtScalars.String(input, Other, scope) : BareOrValue(input, scope)) ?? throw input.Missing() };
        ReadMetadata(text, input, slot, scope);
        return text;
    }

    /// <summary>Reads a coded text; see the type's summary for what may be derived.</summary>
    public static object ReadCoded(SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        input.Expect(CodedShape);
        string code = SdtScalars.Identifier(input, Code, scope) ?? throw input.Missing();
        string? terminology = SdtScalars.Identifier(input, Terminology, scope);
        string? display = SdtScalars.String(input, Value, scope);
        if (terminology is null || display is null)
        {
            if (!SdtTerms.TryCoded(slot.Node, code, scope, out string derived, out WebTemplateInputValue? listed, out bool assumed))
            {
                throw input.Unresolved();
            }

            if (terminology is null)
            {
                terminology = derived;
                WarnAssumed(assumed, input, scope);
            }

            // The label (a lookup of the language) is taken only when the display is derived.
            display ??= terminology == derived && SdtTerms.Label(listed, scope) is { } label ? label : throw input.Unresolved();
        }

        var coded = new DvCodedText { Value = display, DefiningCode = Phrase(terminology, code, SdtScalars.String(input, PreferredTerm, scope)) };
        ReadMetadata(coded, input, slot, scope);
        return coded;
    }

    /// <summary>Reads a code phrase; the terminology may be omitted only for a code the template lists as local or openEHR.</summary>
    public static object ReadCodePhrase(SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        input.Expect(CodePhraseShape);
        string code = SdtScalars.Identifier(input, Code, scope) ?? throw input.Missing();
        string? terminology = SdtScalars.Identifier(input, Terminology, scope);
        if (terminology is null)
        {
            terminology = SdtTerms.TryCoded(slot.Node, code, scope, out string derived, out _, out bool assumed) ? derived : throw input.Unresolved();
            WarnAssumed(assumed, input, scope);
        }

        return Phrase(terminology, code, SdtScalars.String(input, PreferredTerm, scope));
    }

    /// <summary>
    /// Reports <c>assumed-terminology</c> for a terminology derived from a template list that names none (so <c>local</c>
    /// was assumed), as context resolution does for the defaults it applies from such a list.
    /// </summary>
    private static void WarnAssumed(bool assumed, SdtValueInput input, SdtValueScope scope)
    {
        if (assumed)
        {
            scope.Warn(SdtIssueCodes.AssumedTerminology, SdtIssueCodes.AssumedTerminologyMessage, input.Path, input.Ordinal < 0 ? null : input.Ordinal);
        }
    }

    /// <summary>Reads a term mapping; its match (a Character, which has no absent value) and its target are required.</summary>
    public static object ReadMapping(SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        input.Expect(MappingShape);
        return new TermMapping
        {
            Match = SdtScalars.Character(input, Match, scope) ?? throw input.Missing(),
            Target = input.Child(Target, "target") is { } target ? (CodePhrase)SdtValueCodec.Read(target, slot.Member("target", CodePhraseType), scope) : throw input.Missing(),
            Purpose = input.Child(Purpose, "purpose") is { } purpose ? (DvCodedText)SdtValueCodec.Read(purpose, slot.Member("purpose", CodedTextType), scope) : null,
        };
    }

    /// <summary>Writes a text of exactly <c>DV_TEXT</c>, or a coded text where the slot takes one.</summary>
    public static bool WriteText(object value, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (value is DvCodedText && slot.AcceptsCodedText)
        {
            return WriteCoded(value, slot, writer, at);
        }

        if (value.GetType() != typeof(DvText) || !writer.OnlyHandled(value, TextMembers))
        {
            return false;
        }

        var text = (DvText)value;
        if (text.Value is not { } content)
        {
            return false;
        }

        writer.String(at, slot.IsMergedText ? "other" : null, content);

        WriteMetadata(text, slot, writer, at);
        return true;
    }

    /// <summary>Writes a coded text with its full code triple; a missing code, terminology or display needs a fragment.</summary>
    public static bool WriteCoded(object value, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (value.GetType() != typeof(DvCodedText) || !writer.OnlyHandled(value, CodedMembers))
        {
            return false;
        }

        var coded = (DvCodedText)value;
        if (coded.Value is null || coded.DefiningCode is not { } phrase || !IsCarried(phrase, writer))
        {
            return false;
        }

        writer.String(at, "code", phrase.CodeString);
        writer.String(at, "value", coded.Value);
        writer.String(at, "terminology", phrase.TerminologyId!.Value);
        writer.String(at, "preferred_term", phrase.PreferredTerm);
        WriteMetadata(coded, slot, writer, at);
        return true;
    }

    public static bool WriteCodePhrase(object value, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (value is not CodePhrase phrase || !IsCarried(phrase, writer))
        {
            return false;
        }

        writer.String(at, "code", phrase.CodeString);
        writer.String(at, "terminology", phrase.TerminologyId!.Value);
        writer.String(at, "preferred_term", phrase.PreferredTerm);
        return true;
    }

    public static bool WriteMapping(object value, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (value.GetType() != typeof(TermMapping) || !writer.OnlyHandled(value, MappingMembers))
        {
            return false;
        }

        var mapping = (TermMapping)value;
        if (mapping.Target is null)
        {
            return false;
        }

        writer.Character(at, "match", mapping.Match);
        writer.Value(at.Then(Target, false), mapping.Target, slot.Member("target", CodePhraseType));
        writer.Value(at.Then(Purpose, false), mapping.Purpose, slot.Member("purpose", CodedTextType));
        return true;
    }

    /// <summary>A code phrase whose code and terminology the fields carry: exactly these types, no other member, neither part missing.</summary>
    private static bool IsCarried(CodePhrase phrase, SdtValueWriter writer) =>
        phrase.GetType() == typeof(CodePhrase)
        && writer.OnlyHandled(phrase, CodePhraseMembers)
        && phrase.CodeString is not null
        && phrase.TerminologyId is { Value: not null } terminology
        && terminology.GetType() == typeof(TerminologyId)
        && writer.OnlyHandled(terminology, TerminologyIdMembers);

    private static CodePhrase Phrase(string terminology, string code, string? preferredTerm) =>
        new() { TerminologyId = new TerminologyId { Value = terminology }, CodeString = code, PreferredTerm = preferredTerm };

    /// <summary>The text value of a bare value or <c>|value</c>; both are one slot (<c>conflict</c>).</summary>
    private static string? BareOrValue(SdtValueInput input, SdtValueScope scope)
    {
        if (input.Field(SdtValueShape.Bare) is { } bare && input.Field(Value) is { } value)
        {
            throw input.Conflict(Math.Max(bare.Ordinal, value.Ordinal));
        }

        return SdtScalars.String(input, SdtValueShape.Bare, scope) ?? SdtScalars.String(input, Value, scope);
    }

    private static void ReadMetadata(DvText text, SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        text.Formatting = SdtScalars.String(input, Formatting, scope);
        if (input.Child(LanguageStep, "language") is { } language)
        {
            text.Language = (CodePhrase)SdtValueCodec.Read(language, slot.Member("language", CodePhraseType), scope);
        }

        if (input.Child(EncodingStep, "encoding") is { } encoding)
        {
            text.Encoding = (CodePhrase)SdtValueCodec.Read(encoding, slot.Member("encoding", CodePhraseType), scope);
        }

        IReadOnlyList<SdtValueInput> mappings = input.Children(MappingStep, "mappings", scope.Ledger);
        if (mappings.Count > 0)
        {
            SdtValueSlot mappingSlot = slot.Member("mappings", "TERM_MAPPING");
            text.Mappings = [.. mappings.Select(mapping => (TermMapping)SdtValueCodec.Read(mapping, mappingSlot, scope))];
        }
    }

    private static void WriteMetadata(DvText text, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        writer.String(at, "formatting", text.Formatting);
        writer.Value(at.Then("language", true), text.Language, slot.Member("language", CodePhraseType));
        writer.Value(at.Then("encoding", true), text.Encoding, slot.Member("encoding", CodePhraseType));
        if (text.Mappings is not { } mappings)
        {
            return;
        }

        SdtValueSlot mappingSlot = slot.Member("mappings", "TERM_MAPPING");
        for (int index = 0; index < mappings.Count; index++)
        {
            if (mappings[index] is not { } mapping)
            {
                writer.Fail();
                return;
            }

            writer.Value(at.Then("mapping", true, index), mapping, mappingSlot);
        }
    }
}
