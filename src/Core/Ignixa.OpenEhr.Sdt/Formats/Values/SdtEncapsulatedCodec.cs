// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Collections.Immutable;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// The descriptors of encapsulated data (design section 4). <c>DV_PARSABLE</c> is <c>|value</c> (or its bare value) and
/// <c>|formalism</c>, both required. <c>DV_MULTIMEDIA</c> is its bare URI, <c>|mediatype</c> (an <c>IANA_media-types</c>
/// code, required),
/// <c>|size</c> (required, kept as supplied), <c>|alternatetext</c>, <c>|data</c> and <c>|integrity_check</c> (canonical
/// base64), <c>|compression_algorithm</c> and <c>|integrity_check_algorithm</c> (openEHR codes) and
/// <c>/_thumbnail</c>, itself a multimedia. Both take <c>/_charset</c> and <c>/_language</c>. A richer URI, another
/// terminology or code metadata needs a fragment; whether the size matches the data is left to RM validation.
/// </summary>
internal static class SdtEncapsulatedCodec
{
    private const string Value = "|value";
    private const string Formalism = "|formalism";
    private const string MediaType = "|mediatype";
    private const string Size = "|size";
    private const string AlternateText = "|alternatetext";
    private const string Data = "|data";
    private const string CompressionAlgorithm = "|compression_algorithm";
    private const string IntegrityCheckAlgorithm = "|integrity_check_algorithm";
    private const string IntegrityCheck = "|integrity_check";
    private const string CharsetStep = "_charset";
    private const string LanguageStep = "_language";
    private const string ThumbnailStep = "_thumbnail";
    private const string MediaTypes = "IANA_media-types";
    private const string CodePhraseType = "CODE_PHRASE";

    private static readonly SdtValueShape ParsableShape = new([SdtValueShape.Bare, Value, Formalism], [CharsetStep, LanguageStep]);

    private static readonly SdtValueShape MultimediaShape = new(
        [SdtValueShape.Bare, MediaType, Size, AlternateText, Data, CompressionAlgorithm, IntegrityCheckAlgorithm, IntegrityCheck],
        [ThumbnailStep, CharsetStep, LanguageStep]);

    private static readonly FrozenSet<string> ParsableMembers = FrozenSet.Create(StringComparer.Ordinal, "charset", "language", "value", "formalism");

    private static readonly FrozenSet<string> MultimediaMembers = FrozenSet.Create(
        StringComparer.Ordinal,
        "charset",
        "language",
        "alternate_text",
        "uri",
        "data",
        "media_type",
        "compression_algorithm",
        "integrity_check",
        "integrity_check_algorithm",
        "thumbnail",
        "size");

    private static readonly FrozenSet<string> UriMembers = FrozenSet.Create(StringComparer.Ordinal, "value");
    private static readonly FrozenSet<string> CodeMembers = FrozenSet.Create(StringComparer.Ordinal, "terminology_id", "code_string");

    /// <summary>Reads a parsable value; its value and formalism are required, and the bare value and <c>|value</c> are one slot (<c>conflict</c>).</summary>
    public static object ReadParsable(SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        input.Expect(ParsableShape);
        if (input.Field(SdtValueShape.Bare) is { } bare && input.Field(Value) is { } value)
        {
            throw input.Conflict(Math.Max(bare.Ordinal, value.Ordinal));
        }

        var parsable = new DvParsable
        {
            Value = SdtScalars.String(input, Value, scope) ?? SdtScalars.String(input, SdtValueShape.Bare, scope) ?? throw input.Missing(),
            Formalism = SdtScalars.String(input, Formalism, scope) ?? throw input.Missing(),
        };
        ReadEncapsulated(parsable, input, slot, scope);
        return parsable;
    }

    public static object ReadMultimedia(SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        input.Expect(MultimediaShape);
        var multimedia = new DvMultimedia
        {
            Uri = SdtScalars.String(input, SdtValueShape.Bare, scope) is { } uri ? new DvUri { Value = uri } : null,
            MediaType = Code(MediaTypes, SdtScalars.Identifier(input, MediaType, scope) ?? throw input.Missing()),
            Size = SdtScalars.Int32(input, Size, scope) ?? throw input.Missing(),
            AlternateText = SdtScalars.String(input, AlternateText, scope),
            Data = SdtScalars.Base64(input, Data, scope),
            CompressionAlgorithm = Code(SdtTerms.OpenEhr, SdtScalars.Identifier(input, CompressionAlgorithm, scope)),
            IntegrityCheckAlgorithm = Code(SdtTerms.OpenEhr, SdtScalars.Identifier(input, IntegrityCheckAlgorithm, scope)),
            IntegrityCheck = SdtScalars.Base64(input, IntegrityCheck, scope),
        };

        // The thumbnail is a sub-path of its own segment, so its nesting is bounded by the key's segments.
        if (input.Child(ThumbnailStep, "thumbnail") is { } thumbnail)
        {
            multimedia.Thumbnail = (DvMultimedia)SdtValueCodec.Read(thumbnail, slot.Member("thumbnail", "DV_MULTIMEDIA"), scope);
        }

        ReadEncapsulated(multimedia, input, slot, scope);
        return multimedia;
    }

    /// <summary>Writes a parsable value; one without its value or formalism would be refused on reading, so it needs a fragment.</summary>
    public static bool WriteParsable(object value, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (value is not DvParsable { Value: not null, Formalism: not null } parsable
            || value.GetType() != typeof(DvParsable)
            || !writer.OnlyHandled(value, ParsableMembers))
        {
            return false;
        }

        writer.String(at, "value", parsable.Value);
        writer.String(at, "formalism", parsable.Formalism);
        WriteEncapsulated(parsable, slot, writer, at);
        return true;
    }

    /// <summary>
    /// Writes a multimedia value that has its media type, whose URI is a plain <c>DV_URI</c> and whose codes are plain
    /// codes of their fixed terminologies; the thumbnail is written by this descriptor again, its depth bounded by the writer.
    /// </summary>
    public static bool WriteMultimedia(object value, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (value.GetType() != typeof(DvMultimedia) || !writer.OnlyHandled(value, MultimediaMembers))
        {
            return false;
        }

        var multimedia = (DvMultimedia)value;
        if (multimedia.MediaType is null
            || !IsPlainUri(multimedia.Uri, writer)
            || !IsPlainCode(multimedia.MediaType, MediaTypes, writer)
            || !IsPlainCode(multimedia.CompressionAlgorithm, SdtTerms.OpenEhr, writer)
            || !IsPlainCode(multimedia.IntegrityCheckAlgorithm, SdtTerms.OpenEhr, writer))
        {
            return false;
        }

        writer.String(at, null, multimedia.Uri?.Value);
        writer.String(at, "mediatype", multimedia.MediaType?.CodeString);
        writer.Integer(at, "size", multimedia.Size);
        writer.String(at, "alternatetext", multimedia.AlternateText);
        writer.Base64(at, "data", multimedia.Data);
        writer.String(at, "compression_algorithm", multimedia.CompressionAlgorithm?.CodeString);
        writer.String(at, "integrity_check_algorithm", multimedia.IntegrityCheckAlgorithm?.CodeString);
        writer.Base64(at, "integrity_check", multimedia.IntegrityCheck);
        writer.Value(at.Then("thumbnail", true), multimedia.Thumbnail, slot.Member("thumbnail", "DV_MULTIMEDIA"));
        WriteEncapsulated(multimedia, slot, writer, at);
        return true;
    }

    private static CodePhrase? Code(string terminology, string? code) =>
        code is null ? null : new CodePhrase { TerminologyId = new TerminologyId { Value = terminology }, CodeString = code };

    private static void ReadEncapsulated(DvEncapsulated value, SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        if (input.Child(CharsetStep, "charset") is { } charset)
        {
            value.Charset = (CodePhrase)SdtValueCodec.Read(charset, slot.Member("charset", CodePhraseType), scope);
        }

        if (input.Child(LanguageStep, "language") is { } language)
        {
            value.Language = (CodePhrase)SdtValueCodec.Read(language, slot.Member("language", CodePhraseType), scope);
        }
    }

    private static void WriteEncapsulated(DvEncapsulated value, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        writer.Value(at.Then("charset", true), value.Charset, slot.Member("charset", CodePhraseType));
        writer.Value(at.Then("language", true), value.Language, slot.Member("language", CodePhraseType));
    }

    /// <summary>True for no URI or a plain <c>DV_URI</c> with a value; a subtype keeps its type only in a fragment.</summary>
    private static bool IsPlainUri(DvUri? uri, SdtValueWriter writer) =>
        uri is null || (uri.GetType() == typeof(DvUri) && uri.Value is not null && writer.OnlyHandled(uri, UriMembers));

    /// <summary>True for no code, or a code of exactly <paramref name="terminology"/> with nothing but its code string.</summary>
    private static bool IsPlainCode(CodePhrase? code, string terminology, SdtValueWriter writer) =>
        code is null
        || (code.GetType() == typeof(CodePhrase)
            && code.CodeString is not null
            && writer.OnlyHandled(code, CodeMembers)
            && code.TerminologyId is { } id
            && id.GetType() == typeof(TerminologyId)
            && id.Value == terminology);
}
