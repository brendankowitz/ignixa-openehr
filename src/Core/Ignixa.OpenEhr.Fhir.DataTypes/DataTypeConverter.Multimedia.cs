// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.IO.Compression;
using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// DV_MULTIMEDIA against the FHIR <c>Attachment</c> (IG mapping <c>dv-multimedia-to-attachment</c>).
/// </summary>
/// <remarks>
/// <para>
/// R4 and R5 differ in the output: <c>Attachment.size</c> is a JSON number in R4 and an <c>integer64</c>, hence a
/// JSON string, in R5 (inbound reads either), and R5 adds <c>height</c>, <c>width</c>, <c>frames</c>,
/// <c>duration</c> and <c>pages</c>, which DV_MULTIMEDIA cannot hold.
/// </para>
/// <para>
/// <c>Attachment.hash</c> is SHA-1 by definition, so a SHA-1 integrity check is a <c>hash</c>; every other
/// algorithm travels in the <c>alternate-hash</c> extension. FHIR holds no compression, so inline compressed data is
/// decompressed (its size and integrity check then describe the compressed bytes and cannot be carried) and
/// content that cannot be decompressed is unmapped.
/// </para>
/// <para>
/// A thumbnail travels in the <c>attachment-thumbnail</c> extension. That is the pinned draft extension, not a
/// published stable one, so a thumbnail may not be understood by other FHIR systems. A thumbnail that cannot be
/// converted is dropped with a warning that keeps the reasons, and the parent still converts.
/// </para>
/// </remarks>
public sealed partial class DataTypeConverter
{
    private const string FhirAttachment = "Attachment";
    private const string RmDvMultimedia = "DV_MULTIMEDIA";

    private const string MediaTypeTerminology = "IANA_media-types";
    private const string CharsetTerminology = "IANA_character-sets";
    private const string IntegrityAlgorithmSystem = "http://hl7.org/fhir/CodeSystem/integrity-check-algorithms";
    private const string Sha1 = "SHA-1";

    private const string ThumbnailUrl = "http://hl7.org/fhir/StructureDefinition/attachment-thumbnail";
    private const string IsThumbnailUrl = "http://hl7.org/fhir/StructureDefinition/attachment-isThumbnail";
    private const string AlternateHashUrl = "http://hl7.org/fhir/StructureDefinition/alternate-hash";

    /// <summary>The most a compressed attachment may expand to; a guard against decompression bombs.</summary>
    private const int MaxDecompressedBytes = 64 * 1024 * 1024;

    private const string MultimediaMapping = "dv-multimedia-to-attachment#";
    private const string MultimediaDataRow = MultimediaMapping + "dv-multimedia.data";
    private const string MultimediaUriRow = MultimediaMapping + "dv-multimedia.uri";
    private const string MultimediaUriPlainTextRow = MultimediaMapping + "dv-multimedia.uri.plain-text";
    private const string MultimediaMediaTypeRow = MultimediaMapping + "dv-multimedia.media_type";
    private const string MultimediaSizeRow = MultimediaMapping + "dv-multimedia.size";
    private const string MultimediaSizeOverflowRow = MultimediaMapping + "fhir:attachment.size.overflow";
    private const string MultimediaAlternateTextRow = MultimediaMapping + "dv-multimedia.alternate_text";
    private const string MultimediaIntegrityCheckRow = MultimediaMapping + "dv-multimedia.integrity_check";
    private const string MultimediaNoAlgorithmRow = MultimediaMapping + "dv-multimedia.integrity_check.no-algorithm";
    private const string MultimediaIntegrityAlgorithmRow = MultimediaMapping + "dv-multimedia.integrity_check_algorithm";
    private const string MultimediaHashWithAlternateRow = MultimediaMapping + "fhir:attachment.hash.with-alternate";
    private const string MultimediaNotDecompressibleRow = MultimediaMapping + "dv-multimedia.compression_algorithm.not-decompressible";
    private const string MultimediaCompressedRow = MultimediaMapping + "dv-multimedia.data.compressed";
    private const string MultimediaSizeDecompressedRow = MultimediaMapping + "dv-multimedia.size.decompressed";
    private const string MultimediaCheckDecompressedRow = MultimediaMapping + "dv-multimedia.integrity_check.decompressed";
    private const string MultimediaAlgorithmDecompressedRow = MultimediaMapping + "dv-multimedia.integrity_check_algorithm.decompressed";
    private const string MultimediaThumbnailNotConvertibleRow = MultimediaMapping + "dv-multimedia.thumbnail.not-convertible";
    private const string AttachmentThumbnailAdditionalRow = MultimediaMapping + "fhir:attachment.thumbnail.additional";
    private const string AttachmentThumbnailNotConvertibleRow = MultimediaMapping + "fhir:attachment.thumbnail.not-convertible";
    private const string AttachmentIsThumbnailRow = MultimediaMapping + "fhir:attachment.isthumbnail";
    private const string EncapsulatedLanguageRow = MultimediaMapping + "dv-encapsulated.language";
    private const string MultimediaCharsetRow = MultimediaMapping + "dv-multimedia.charset";

    private static readonly string[] IntegrityAlgorithms = [Sha1, "SHA-224", "SHA-256", "SHA-384", "SHA-512", "SHA-512/224", "SHA-512/256"];

    private static readonly string[] AttachmentMembersR4 = ["extension", "contentType", "language", "data", "url", "size", "hash", "title", "creation"];
    private static readonly string[] AttachmentMembersR5 = [.. AttachmentMembersR4, "height", "width", "frames", "duration", "pages"];
    private static readonly string[] AttachmentExtensionUrls = [ThumbnailUrl, AlternateHashUrl, IsThumbnailUrl];

    /// <summary>The Attachment elements no DV_MULTIMEDIA field holds, with the ledger row that records each; all but <c>creation</c> are R5 only.</summary>
    private static readonly string[] AttachmentUnmappedMembers = ["creation", "height", "width", "frames", "duration", "pages"];

    // ── to FHIR ──────────────────────────────────────────────────────────────

    private static ConversionResult<FhirValue> MultimediaToFhir(DvMultimedia source, ConversionOptions options)
    {
        List<ConversionIssue> issues = [];
        var attachment = AttachmentOf(source, RmDvMultimedia, options, issues);
        return Outcome(issues, () => new FhirValue(FhirAttachment, options.FhirVersion, attachment, primitiveElement: null));
    }

    /// <summary>
    /// The Attachment for <paramref name="source"/>; reported at <paramref name="path"/> so that a thumbnail's
    /// issues read as <c>DV_MULTIMEDIA.thumbnail.…</c>. A fatal issue leaves the result unusable.
    /// </summary>
    private static JsonObject AttachmentOf(DvMultimedia source, string path, ConversionOptions options, List<ConversionIssue> issues)
    {
        JsonArray extensions = [];
        var data = source.Data;
        var size = (long)source.Size;
        var carryIntegrity = true;

        if (source.CompressionAlgorithm is { } compression)
        {
            carryIntegrity = false;
            if (data is null || !TryDecompress(compression.CodeString, data, out var decompressed))
            {
                AddFatal(
                    issues,
                    $"{path}.compression_algorithm[not-decompressible]",
                    MultimediaNotDecompressibleRow,
                    "FHIR holds no compression, and the inline data could not be decompressed (it is held at a URI, uses an algorithm without a decoder, or is not valid).");
            }
            else
            {
                AddWarning(issues, $"{path}.data[compressed]", MultimediaCompressedRow, "The data was decompressed for FHIR.");
                if (size != decompressed.Length)
                {
                    AddWarning(issues, $"{path}.size[decompressed]", MultimediaSizeDecompressedRow, "size was replaced by the decompressed length.");
                }

                size = decompressed.Length;
                data = decompressed;
                if (source.IntegrityCheck is not null)
                {
                    AddWarning(issues, $"{path}.integrity_check[decompressed]", MultimediaCheckDecompressedRow, "integrity_check covers the compressed bytes and was not carried.");
                }

                if (source.IntegrityCheckAlgorithm is not null)
                {
                    AddWarning(issues, $"{path}.integrity_check_algorithm[decompressed]", MultimediaAlgorithmDecompressedRow, "integrity_check_algorithm covers the compressed bytes and was not carried.");
                }
            }
        }

        JsonNode? hash = null;
        if (carryIntegrity)
        {
            hash = IntegrityToFhir(source, path, extensions, issues);
        }

        if (source.Thumbnail is { } thumbnail)
        {
            List<ConversionIssue> nested = [];
            var thumbnailAttachment = AttachmentOf(thumbnail, $"{path}.thumbnail", options, nested);
            if (HasFatal(nested))
            {
                AddAsWarnings(issues, nested);
                AddWarning(issues, $"{path}.thumbnail[not-convertible]", MultimediaThumbnailNotConvertibleRow, "The thumbnail could not be converted and was not carried.");
            }
            else
            {
                issues.AddRange(nested);
                extensions.Add((JsonNode)new JsonObject { ["url"] = ThumbnailUrl, ["valueAttachment"] = thumbnailAttachment });
            }
        }

        JsonObject attachment = [];
        if (extensions.Count > 0)
        {
            attachment["extension"] = extensions;
        }

        if (ContentTypeOf(source, path, issues) is { } contentType)
        {
            attachment["contentType"] = contentType;
        }

        if (source.Language is { } language)
        {
            if (string.IsNullOrEmpty(language.CodeString))
            {
                AddWarning(issues, $"{path}.language", EncapsulatedLanguageRow, $"{path}.language has no code_string; it was not carried.");
            }
            else
            {
                attachment["language"] = language.CodeString;
                AddWarning(issues, $"{path}.language.terminology_id", EncapsulatedLanguageRow, "Attachment.language holds a BCP 47 tag only; terminology_id was not carried.");
            }
        }

        if (data is { Length: > 0 })
        {
            attachment["data"] = Convert.ToBase64String(data);
        }

        if (source.Uri is { } uri)
        {
            if (string.IsNullOrEmpty(uri.Value))
            {
                AddFatal(issues, $"{path}.uri", MultimediaUriRow, $"{path}.uri has no value.");
            }
            else
            {
                var url = EncodePlainText(uri.Value);
                attachment["url"] = url;
                if (url != uri.Value)
                {
                    AddWarning(issues, $"{path}.uri[plain-text]", MultimediaUriPlainTextRow, "openEHR URIs are plain text; characters outside RFC 3986 were percent-encoded for FHIR.");
                }
            }
        }

        if (size < 0)
        {
            AddFatal(issues, $"{path}.size", MultimediaSizeRow, $"{path}.size must not be negative.");
        }
        else
        {
            // R5 Attachment.size is integer64, which FHIR JSON writes as a string.
            attachment["size"] = options.FhirVersion == FhirVersion.R5
                ? JsonValue.Create(size.ToString(CultureInfo.InvariantCulture))
                : JsonValue.Create(size);
        }

        if (hash is not null)
        {
            attachment["hash"] = hash;
        }

        if (!string.IsNullOrEmpty(source.AlternateText))
        {
            attachment["title"] = source.AlternateText;
        }

        return attachment;
    }

    /// <summary>The <c>contentType</c>: the media type with the charset as a MIME parameter; null, with a fatal issue, without a media type.</summary>
    private static string? ContentTypeOf(DvMultimedia source, string path, List<ConversionIssue> issues)
    {
        var mediaType = source.MediaType?.CodeString;
        if (string.IsNullOrEmpty(mediaType))
        {
            AddFatal(issues, $"{path}.media_type", MultimediaMediaTypeRow, $"{path}.media_type is required: it becomes Attachment.contentType.");
            return null;
        }

        WarnIfPreferredTermDropped(source.MediaType, $"{path}.media_type", MultimediaMediaTypeRow, issues);
        if (source.Charset is not { } charset)
        {
            return mediaType;
        }

        if (string.IsNullOrEmpty(charset.CodeString))
        {
            AddWarning(issues, $"{path}.charset", MultimediaCharsetRow, $"{path}.charset has no code_string; it was not carried.");
            return mediaType;
        }

        WarnIfPreferredTermDropped(charset, $"{path}.charset", MultimediaCharsetRow, issues);
        return $"{mediaType}; charset={charset.CodeString}";
    }

    /// <summary>
    /// A CODE_PHRASE carried as its <c>code_string</c> alone loses <c>preferred_term</c>. Call it only where the
    /// code is carried: a field that failed or was dropped whole already has its own issue.
    /// </summary>
    private static void WarnIfPreferredTermDropped(CodePhrase? phrase, string path, string ledgerRow, List<ConversionIssue> issues)
    {
        if (!string.IsNullOrEmpty(phrase?.PreferredTerm))
        {
            AddWarning(issues, $"{path}.preferred_term", ledgerRow, $"{path} is carried as its code_string only; preferred_term was not carried.");
        }
    }

    /// <summary>
    /// The integrity check for an uncompressed attachment: a SHA-1 check is returned as the <c>hash</c> value; any
    /// other known algorithm is added to <paramref name="extensions"/> as an <c>alternate-hash</c>.
    /// </summary>
    private static JsonNode? IntegrityToFhir(DvMultimedia source, string path, JsonArray extensions, List<ConversionIssue> issues)
    {
        var algorithm = source.IntegrityCheckAlgorithm?.CodeString;
        if (source.IntegrityCheck is not { Length: > 0 } check)
        {
            if (source.IntegrityCheckAlgorithm is not null)
            {
                AddWarning(issues, $"{path}.integrity_check_algorithm", MultimediaIntegrityAlgorithmRow, "integrity_check_algorithm names an algorithm but there is no integrity_check; it was not carried.");
            }

            return null;
        }

        if (string.IsNullOrEmpty(algorithm))
        {
            AddWarning(issues, $"{path}.integrity_check[no-algorithm]", MultimediaNoAlgorithmRow, "integrity_check has no integrity_check_algorithm, so it cannot be interpreted and was not carried.");
            return null;
        }

        if (!IntegrityAlgorithms.Contains(algorithm))
        {
            AddWarning(issues, $"{path}.integrity_check_algorithm", MultimediaIntegrityAlgorithmRow, $"'{algorithm}' is not a FHIR integrity-check algorithm; integrity_check was not carried.");
            return null;
        }

        WarnIfPreferredTermDropped(source.IntegrityCheckAlgorithm, $"{path}.integrity_check_algorithm", MultimediaIntegrityAlgorithmRow, issues);
        var encoded = Convert.ToBase64String(check);
        if (algorithm == Sha1)
        {
            return JsonValue.Create(encoded);
        }

        extensions.Add((JsonNode)new JsonObject
        {
            ["url"] = AlternateHashUrl,
            ["extension"] = new JsonArray(
                (JsonNode)new JsonObject
                {
                    ["url"] = "algorithm",
                    ["valueCoding"] = new JsonObject { ["system"] = IntegrityAlgorithmSystem, ["code"] = algorithm },
                },
                (JsonNode)new JsonObject { ["url"] = "hash", ["valueString"] = encoded }),
        });
        return null;
    }

    /// <summary>
    /// Inflates gzip, zlib or deflate data. False for any other algorithm, for data that is not valid in that
    /// format, and for data that expands past <see cref="MaxDecompressedBytes"/>.
    /// </summary>
    private static bool TryDecompress(string? algorithm, byte[] data, out byte[] decompressed)
    {
        decompressed = [];
        using MemoryStream input = new(data);
        switch (algorithm)
        {
            case "gzip":
                using (GZipStream gzip = new(input, CompressionMode.Decompress))
                {
                    return TryInflate(gzip, out decompressed);
                }

            case "zlib":
                using (ZLibStream zlib = new(input, CompressionMode.Decompress))
                {
                    return TryInflate(zlib, out decompressed);
                }

            case "deflate":
                using (DeflateStream deflate = new(input, CompressionMode.Decompress))
                {
                    return TryInflate(deflate, out decompressed);
                }

            default:
                return false;
        }
    }

    private static bool TryInflate(Stream decoder, out byte[] decompressed)
    {
        decompressed = [];
        using MemoryStream output = new();
        var buffer = new byte[81920];
        try
        {
            int read;
            while ((read = decoder.Read(buffer)) > 0)
            {
                if (output.Length + read > MaxDecompressedBytes)
                {
                    return false;
                }

                output.Write(buffer, 0, read);
            }
        }
        catch (InvalidDataException)
        {
            return false;
        }

        decompressed = output.ToArray();
        return true;
    }

    // ── to openEHR ───────────────────────────────────────────────────────────

    private static ConversionResult<object> AttachmentToOpenEhr(FhirValue source)
    {
        if (source.Value is not JsonObject json)
        {
            return Fatal<object>(FhirAttachment, ledgerRow: null, $"FHIR Attachment must be a JSON object but was {JsonKind(source)}.");
        }

        List<ConversionIssue> issues = [];
        var dv = MultimediaOf(json, FhirAttachment, source.FhirVersion, issues);
        return Outcome<object>(issues, () => dv);
    }

    /// <summary>The DV_MULTIMEDIA for an Attachment object, reported at <paramref name="path"/>; a fatal issue leaves it unusable.</summary>
    private static DvMultimedia MultimediaOf(JsonObject json, string path, FhirVersion version, List<ConversionIssue> issues)
    {
        var isR5 = version == FhirVersion.R5;
        DvMultimedia dv = new();
        ReportUnknownMembers(json, path, isR5 ? AttachmentMembersR5 : AttachmentMembersR4, issues);
        foreach (var name in AttachmentUnmappedMembers)
        {
            if (json.ContainsKey(name) && (isR5 || name == "creation"))
            {
                AddWarning(issues, $"{path}.{name}", $"{MultimediaMapping}fhir:attachment.{name}", $"DV_MULTIMEDIA has no counterpart for Attachment.{name}; it was not carried.");
            }
        }

        ReadContentType(json, path, dv, issues);
        if (TryReadOptionalString(json, "language", $"{path}.language", EncapsulatedLanguageRow, issues, out var tag) && tag is not null)
        {
            dv.Language = NarrowLanguage(tag, $"{path}.language", EncapsulatedLanguageRow, issues);
        }

        if (TryReadBinary(json, "data", path, MultimediaDataRow, issues, out var data) && data is { Length: > 0 })
        {
            dv.Data = data;
        }

        if (TryReadOptionalString(json, "url", $"{path}.url", MultimediaUriRow, issues, out var url))
        {
            if (string.IsNullOrEmpty(url))
            {
                if (url is not null)
                {
                    AddWarning(issues, $"{path}.url", MultimediaUriRow, "FHIR Attachment.url is empty; it was not carried.");
                }
            }
            else
            {
                dv.Uri = new DvUri { Value = url };
            }
        }

        ReadSize(json, path, dv, issues);
        if (TryReadOptionalString(json, "title", $"{path}.title", MultimediaAlternateTextRow, issues, out var title))
        {
            dv.AlternateText = title;
        }

        TryReadBinary(json, "hash", path, MultimediaIntegrityCheckRow, issues, out var hash);
        ReadExtensions(json, path, version, hash, dv, issues);
        return dv;
    }

    /// <summary>
    /// Splits <c>contentType</c> into <c>media_type</c> and, from a <c>charset</c> parameter, <c>charset</c>.
    /// Any other MIME parameter has no home in DV_MULTIMEDIA and is reported.
    /// </summary>
    private static void ReadContentType(JsonObject json, string path, DvMultimedia dv, List<ConversionIssue> issues)
    {
        if (!TryReadOptionalString(json, "contentType", $"{path}.contentType", MultimediaMediaTypeRow, issues, out var contentType))
        {
            return;
        }

        if (contentType is null)
        {
            AddFatal(issues, $"{path}.contentType[absent]", MultimediaMediaTypeRow, "The Attachment has no contentType to become DV_MULTIMEDIA.media_type.");
            return;
        }

        var parts = contentType.Split(';');
        var mediaType = parts[0].Trim();
        if (mediaType.Length == 0)
        {
            AddFatal(issues, $"{path}.contentType", MultimediaMediaTypeRow, "FHIR Attachment.contentType must not be empty.");
            return;
        }

        dv.MediaType = new CodePhrase { TerminologyId = new TerminologyId { Value = MediaTypeTerminology }, CodeString = mediaType };
        var otherParameters = false;
        foreach (var parameter in parts.Skip(1))
        {
            var equals = parameter.IndexOf('=', StringComparison.Ordinal);
            var name = equals < 0 ? parameter.Trim() : parameter[..equals].Trim();
            var value = equals < 0 ? string.Empty : parameter[(equals + 1)..].Trim().Trim('"');
            if (name.Equals("charset", StringComparison.OrdinalIgnoreCase) && value.Length > 0 && dv.Charset is null)
            {
                dv.Charset = new CodePhrase { TerminologyId = new TerminologyId { Value = CharsetTerminology }, CodeString = value };
            }
            else if (name.Length > 0 || value.Length > 0)
            {
                otherParameters = true;
            }
        }

        if (otherParameters)
        {
            AddWarning(issues, $"{path}.contentType[parameters]", MultimediaMediaTypeRow, "DV_MULTIMEDIA.media_type holds the type only; MIME parameters other than charset were not carried.");
        }
    }

    /// <summary>
    /// Reads <c>size</c>, a JSON number in R4 and a JSON string in R5; either is accepted in either version.
    /// DV_MULTIMEDIA.size is an Integer, so a larger size is unmapped.
    /// </summary>
    private static void ReadSize(JsonObject json, string path, DvMultimedia dv, List<ConversionIssue> issues)
    {
        if (!json.TryGetPropertyValue("size", out var node))
        {
            AddFatal(issues, $"{path}.size[absent]", MultimediaSizeRow, "The Attachment has no size to become DV_MULTIMEDIA.size.");
        }
        else if (!TryReadSize(node, out var size))
        {
            AddFatal(issues, $"{path}.size", MultimediaSizeRow, "FHIR Attachment.size must be a whole, non-negative number (a JSON string in R5).");
        }
        else if (size > int.MaxValue)
        {
            AddFatal(issues, $"{path}.size[overflow]", MultimediaSizeOverflowRow, $"Attachment.size {size} exceeds the largest DV_MULTIMEDIA.size ({int.MaxValue}).");
        }
        else
        {
            dv.Size = (int)size;
        }
    }

    /// <summary>A whole, non-negative size; a digit string too large for a <see cref="long"/> reads as <see cref="long.MaxValue"/>, which overflows an Integer all the same.</summary>
    private static bool TryReadSize(JsonNode? node, out long size)
    {
        size = 0;
        if (TryReadString(node, out var text))
        {
            if (text.Length == 0 || !text.All(char.IsAsciiDigit))
            {
                return false;
            }

            size = long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : long.MaxValue;
            return true;
        }

        return TryReadWhole(node, out size) && size >= 0;
    }

    /// <summary>Reads an optional base64Binary member: null when absent; false, with a fatal issue, when present but not valid base64.</summary>
    private static bool TryReadBinary(JsonObject json, string name, string path, string ledgerRow, List<ConversionIssue> issues, out byte[]? bytes)
    {
        bytes = null;
        if (!TryReadOptionalString(json, name, $"{path}.{name}", ledgerRow, issues, out var text))
        {
            return false;
        }

        if (text is null)
        {
            return true;
        }

        if (!TryDecodeBase64(text, out bytes))
        {
            AddFatal(issues, $"{path}.{name}", ledgerRow, $"FHIR {path}.{name} is not valid base64.");
            return false;
        }

        return true;
    }

    private static bool TryDecodeBase64(string text, out byte[]? bytes)
    {
        var buffer = new byte[((text.Length / 4) + 1) * 3];
        if (!Convert.TryFromBase64String(text, buffer, out var written))
        {
            bytes = null;
            return false;
        }

        bytes = buffer[..written];
        return true;
    }

    /// <summary>
    /// The extensions: the first thumbnail and the integrity check. An <c>alternate-hash</c> names its algorithm,
    /// so it wins over the SHA-1 <paramref name="hash"/>, which is then reported.
    /// </summary>
    private static void ReadExtensions(JsonObject json, string path, FhirVersion version, byte[]? hash, DvMultimedia dv, List<ConversionIssue> issues)
    {
        var thumbnails = 0;
        var alternateHashes = 0;
        foreach (var (url, extension) in ReadExtensions(json, path, AttachmentExtensionUrls, issues))
        {
            var extensionPath = $"{path}.extension[{ExtensionName(url)}]";
            switch (url)
            {
                case ThumbnailUrl when ++thumbnails > 1:
                    AddWarning(issues, $"{extensionPath}[additional]", AttachmentThumbnailAdditionalRow, "DV_MULTIMEDIA holds one thumbnail; this one was not carried.");
                    break;
                case ThumbnailUrl:
                    dv.Thumbnail = ThumbnailOf(extension, extensionPath, version, issues);
                    break;
                case AlternateHashUrl when ++alternateHashes > 1:
                    AddWarning(issues, extensionPath, MultimediaIntegrityAlgorithmRow, "DV_MULTIMEDIA holds one integrity check; this alternate hash was not carried.");
                    break;
                case AlternateHashUrl:
                    ReadAlternateHash(extension, extensionPath, dv, issues);
                    break;
                default:
                    AddWarning(issues, extensionPath, AttachmentIsThumbnailRow, "DV_MULTIMEDIA has no counterpart for attachment-isThumbnail; it was not carried.");
                    break;
            }
        }

        if (hash is not { Length: > 0 })
        {
            return;
        }

        if (dv.IntegrityCheck is not null)
        {
            AddWarning(issues, $"{path}.hash[with-alternate-hash]", MultimediaHashWithAlternateRow, "The alternate-hash extension was kept as the integrity check; the SHA-1 hash was not carried.");
        }
        else
        {
            dv.IntegrityCheck = hash;
            dv.IntegrityCheckAlgorithm = new CodePhrase { TerminologyId = new TerminologyId { Value = OpenEhrTerminology }, CodeString = Sha1 };
        }
    }

    /// <summary>The thumbnail for an <c>attachment-thumbnail</c> extension; null, reported, when it cannot be a DV_MULTIMEDIA.</summary>
    private static DvMultimedia? ThumbnailOf(JsonObject extension, string path, FhirVersion version, List<ConversionIssue> issues)
    {
        if (extension["valueAttachment"] is JsonObject attachment)
        {
            List<ConversionIssue> nested = [];
            var thumbnail = MultimediaOf(attachment, path, version, nested);
            if (!HasFatal(nested))
            {
                issues.AddRange(nested);
                return thumbnail;
            }

            AddAsWarnings(issues, nested);
        }

        AddWarning(issues, $"{path}[not-convertible]", AttachmentThumbnailNotConvertibleRow, "The thumbnail is not a valid Attachment for a DV_MULTIMEDIA and was not carried.");
        return null;
    }

    /// <summary>
    /// Keeps why a thumbnail was dropped: its fatal issues, as warnings, because the parent still converts.
    /// </summary>
    private static void AddAsWarnings(List<ConversionIssue> issues, List<ConversionIssue> nested)
    {
        foreach (var issue in nested.Where(issue => issue.Severity == ConversionIssueSeverity.Fatal))
        {
            AddWarning(issues, issue.Path, issue.LedgerRow, issue.Message);
        }
    }

    /// <summary>Reads an <c>alternate-hash</c> extension (an <c>algorithm</c> coding and a base64 <c>hash</c>); reported, and not carried, when it is not usable.</summary>
    private static void ReadAlternateHash(JsonObject extension, string path, DvMultimedia dv, List<ConversionIssue> issues)
    {
        string? algorithm = null;
        byte[]? check = null;
        if (extension["extension"] is JsonArray parts)
        {
            foreach (var part in parts.OfType<JsonObject>())
            {
                // A part whose url is not a string is skipped; the missing algorithm or hash is then reported below.
                if (!TryReadString(part["url"], out var partUrl))
                {
                    continue;
                }

                if (partUrl == "algorithm" && part["valueCoding"] is JsonObject coding)
                {
                    TryReadString(coding["code"], out algorithm!);
                }
                else if (partUrl == "hash" && TryReadString(part["valueString"], out var text))
                {
                    TryDecodeBase64(text, out check);
                }
            }
        }

        if (check is { Length: > 0 } && algorithm is not null && IntegrityAlgorithms.Contains(algorithm))
        {
            dv.IntegrityCheck = check;
            dv.IntegrityCheckAlgorithm = new CodePhrase { TerminologyId = new TerminologyId { Value = OpenEhrTerminology }, CodeString = algorithm };
        }
        else
        {
            AddWarning(issues, path, MultimediaIntegrityAlgorithmRow, "The alternate-hash extension has no known algorithm and valid base64 hash; it was not carried.");
        }
    }
}
