// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// DV_URI and DV_EHR_URI against the FHIR <c>uri</c>, <c>url</c>, <c>canonical</c>, <c>oid</c> and <c>uuid</c>
/// primitives (IG mapping <c>dv-uri-to-uri</c>).
/// </summary>
/// <remarks>
/// A valid URI crosses unchanged, byte for byte: no case, dot-segment or percent-encoding normalisation.
/// openEHR holds plain text where FHIR requires RFC 3986, so outbound a character outside RFC 3986 is
/// percent-encoded (UTF-8, uppercase hex) and reported. DV_EHR_URI is a DV_URI whose scheme is <c>ehr</c>; it maps
/// to <c>uri</c> only.
/// </remarks>
public sealed partial class DataTypeConverter
{
    private const string FhirUri = "uri";
    private const string FhirUrl = "url";
    private const string FhirOid = "oid";
    private const string FhirUuid = "uuid";
    private const string FhirCanonical = "canonical";
    private const string RmDvUri = "DV_URI";
    private const string RmDvEhrUri = "DV_EHR_URI";

    private const string EhrScheme = "ehr:";

    private const string UriValueRow = "dv-uri-to-uri#dv-uri.value";
    private const string UriPlainTextRow = "dv-uri-to-uri#dv-uri.value.plain-text";
    private const string UriNotOidRow = "dv-uri-to-uri#dv-uri.value.not-oid";
    private const string UriNotUuidRow = "dv-uri-to-uri#dv-uri.value.not-uuid";
    private const string EhrUriValueRow = "dv-uri-to-uri#dv-ehr-uri.value";

    private static ConversionResult<FhirValue> UriToFhir(DvUri source, string targetFhirType, ConversionOptions options)
    {
        var path = SourceName(source);
        var valueRow = source is DvEhrUri ? EhrUriValueRow : UriValueRow;
        var text = source.Value;
        if (string.IsNullOrEmpty(text))
        {
            return Fatal<FhirValue>($"{path}.value", valueRow, $"{path}.value is required and must not be empty.");
        }

        List<ConversionIssue> issues = [];
        string value;
        switch (targetFhirType)
        {
            case FhirOid when !OidPattern().IsMatch(text):
                return Fatal<FhirValue>($"{path}.value[not-oid]", UriNotOidRow, $"'{text}' is not an OID URN (urn:oid:) and cannot be a FHIR oid.");
            case FhirUuid when !UuidPattern().IsMatch(text):
                return Fatal<FhirValue>($"{path}.value[not-uuid]", UriNotUuidRow, $"'{text}' is not a lowercase UUID URN (urn:uuid:) and cannot be a FHIR uuid.");
            case FhirOid or FhirUuid:
                value = text;
                break;
            case FhirCanonical:
                if (!TryEncodeCanonical(text, out value, out var changed))
                {
                    return Fatal<FhirValue>($"{path}.value", valueRow, $"'{text}' is not an absolute URL with an optional |version and cannot be a FHIR canonical.");
                }

                ReportPlainText(changed, path, issues);
                break;
            default:
                if (targetFhirType == FhirUrl && !SchemePattern().IsMatch(text))
                {
                    return Fatal<FhirValue>($"{path}.value", valueRow, $"'{text}' has no scheme and cannot be a FHIR url.");
                }

                value = EncodePlainText(text);
                ReportPlainText(value != text, path, issues);
                break;
        }

        return FhirOutcome(targetFhirType, options, issues, () => JsonValue.Create(value)!);
    }

    private static ConversionResult<object> UriToOpenEhr(FhirValue source, string targetRmType)
    {
        if (!TryReadString(source.Value, out var text) || text.Length == 0)
        {
            return Fatal<object>(source.FhirType, UriValueRow, $"FHIR {source.FhirType} must be a non-empty string but was {JsonKind(source)}.");
        }

        var isEhr = text.StartsWith(EhrScheme, StringComparison.Ordinal);
        if (targetRmType == RmDvEhrUri && !isEhr)
        {
            return Fatal<object>(source.FhirType, EhrUriValueRow, $"'{text}' does not use the ehr scheme and cannot be a DV_EHR_URI.");
        }

        DvUri dv = isEhr ? new DvEhrUri { Value = text } : new DvUri { Value = text };
        return Converted<object>(dv, UncarriedPrimitiveElement(source, targetRmType));
    }

    /// <summary>
    /// Percent-encodes every character outside RFC 3986 as UTF-8 with uppercase hex. A valid <c>%XX</c> escape
    /// stays as it is; a bare <c>%</c> is not an escape, so it is encoded.
    /// </summary>
    private static string EncodePlainText(string text)
    {
        StringBuilder builder = new(text.Length);
        for (var i = 0; i < text.Length;)
        {
            var c = text[i];
            if (IsUriCharacter(c))
            {
                builder.Append(c);
                i++;
            }
            else if (c == '%' && i + 2 < text.Length && char.IsAsciiHexDigit(text[i + 1]) && char.IsAsciiHexDigit(text[i + 2]))
            {
                builder.Append(text, i, 3);
                i += 3;
            }
            else
            {
                var length = char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
                foreach (var b in Encoding.UTF8.GetBytes(text.AsSpan(i, length).ToString()))
                {
                    builder.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
                }

                i += length;
            }
        }

        return builder.ToString();
    }

    /// <summary>The RFC 3986 unreserved, gen-delims and sub-delims characters: everything a URI may hold unescaped.</summary>
    private static bool IsUriCharacter(char c) =>
        char.IsAsciiLetterOrDigit(c) || "-._~:/?#[]@!$&'()*+,;=".Contains(c, StringComparison.Ordinal);

    /// <summary>
    /// A canonical is a URL with an optional <c>|version</c>; only the URL part is plain text to encode.
    /// False when the URL has no scheme or the version is empty, repeated or holds whitespace.
    /// </summary>
    private static bool TryEncodeCanonical(string text, out string value, out bool changed)
    {
        value = text;
        changed = false;
        var bar = text.IndexOf('|', StringComparison.Ordinal);
        var url = bar < 0 ? text : text[..bar];
        if (!SchemePattern().IsMatch(url))
        {
            return false;
        }

        var version = bar < 0 ? null : text[(bar + 1)..];
        if (version is not null && (version.Length == 0 || version.Contains('|', StringComparison.Ordinal) || version.Any(char.IsWhiteSpace)))
        {
            return false;
        }

        var encoded = EncodePlainText(url);
        changed = encoded != url;
        value = version is null ? encoded : $"{encoded}|{version}";
        return true;
    }

    private static void ReportPlainText(bool changed, string path, List<ConversionIssue> issues)
    {
        if (changed)
        {
            AddWarning(issues, $"{path}.value[plain-text]", UriPlainTextRow, "openEHR URIs are plain text; characters outside RFC 3986 were percent-encoded for FHIR.");
        }
    }

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9+.\-]*:", RegexOptions.CultureInvariant)]
    private static partial Regex SchemePattern();

    [GeneratedRegex(@"^urn:oid:[0-2](\.(0|[1-9][0-9]*))+\z", RegexOptions.CultureInvariant)]
    private static partial Regex OidPattern();

    [GeneratedRegex(@"^urn:uuid:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\z", RegexOptions.CultureInvariant)]
    private static partial Regex UuidPattern();
}
