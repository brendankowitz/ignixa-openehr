// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// DV_TEXT against the FHIR <c>string</c> and <c>markdown</c> primitives (IG mapping <c>dv-text-to-string</c>).
/// Formatting and language travel as extensions on the primitive's <c>_name</c> element.
/// </summary>
/// <remarks>
/// openEHR binds DV_TEXT.language to ISO_639-1, which holds alpha-2 codes only: inbound, a BCP 47 tag is
/// narrowed to its alpha-2 primary subtag when it has one and dropped when it does not, and either is reported.
/// </remarks>
public sealed partial class DataTypeConverter
{
    private const string FhirString = "string";
    private const string FhirMarkdown = "markdown";
    private const string RmDvText = "DV_TEXT";

    private const string MarkdownFormatting = "markdown";
    private const string LanguageCodeSet = "ISO_639-1";

    private const string RenderingMarkdownUrl = "http://hl7.org/fhir/StructureDefinition/rendering-markdown";
    private const string RenderingXhtmlUrl = "http://hl7.org/fhir/StructureDefinition/rendering-xhtml";
    private const string LanguageUrl = "http://hl7.org/fhir/StructureDefinition/language";

    private const string TextValueRow = "dv-text-to-string#dv-text.value";
    private const string TextFormattingRow = "dv-text-to-string#dv-text.formatting";
    private const string TextXhtmlRow = "dv-text-to-string#dv-text.formatting.xhtml";
    private const string TextLanguageRow = "dv-text-to-string#dv-text.language";
    private const string TextEncodingRow = "dv-text-to-string#dv-text.encoding";
    private const string TextHyperlinkRow = "dv-text-to-string#dv-text.hyperlink";
    private const string TextMappingsRow = "dv-text-to-string#dv-text.mappings";

    private static readonly string[] TextElementMembers = ["extension"];
    private static readonly string[] TextExtensionUrls = [RenderingMarkdownUrl, RenderingXhtmlUrl, LanguageUrl];

    private static ConversionResult<FhirValue> TextToFhir(DvText source, string targetFhirType, ConversionOptions options)
    {
        const string path = RmDvText;
        List<ConversionIssue> issues = [];
        JsonArray extensions = [];

        // FHIR forbids an empty string, and DV_TEXT.value is mandatory and non-empty.
        if (string.IsNullOrEmpty(source.Value))
        {
            AddFatal(issues, $"{path}.value", TextValueRow, "DV_TEXT.value is required and must not be empty.");
        }

        if (targetFhirType == FhirString && source.Formatting == MarkdownFormatting)
        {
            extensions.Add((JsonNode)new JsonObject { ["url"] = RenderingMarkdownUrl, ["valueMarkdown"] = source.Value });
        }
        else if (targetFhirType == FhirMarkdown ? source.Formatting != MarkdownFormatting : source.Formatting is not null)
        {
            AddWarning(issues, $"{path}.formatting", TextFormattingRow, $"FHIR {targetFhirType} cannot carry formatting '{source.Formatting}'; it was not carried.");
        }

        if (source.Language is { } language)
        {
            if (string.IsNullOrEmpty(language.CodeString))
            {
                AddWarning(issues, $"{path}.language", TextLanguageRow, "DV_TEXT.language has no code_string; it was not carried.");
            }
            else
            {
                extensions.Add((JsonNode)new JsonObject { ["url"] = LanguageUrl, ["valueCode"] = language.CodeString });
                AddWarning(issues, $"{path}.language.terminology_id", TextLanguageRow, "The language extension holds a BCP 47 tag only; terminology_id was not carried.");
            }
        }

        if (source.Encoding is not null)
        {
            AddWarning(issues, $"{path}.encoding", TextEncodingRow, "FHIR text is always Unicode; encoding was not carried.");
        }

        if (source.Hyperlink is not null)
        {
            AddWarning(issues, $"{path}.hyperlink", TextHyperlinkRow, "A FHIR string has no hyperlink; it was not carried.");
        }

        if (source.Mappings is { Count: > 0 })
        {
            AddWarning(issues, $"{path}.mappings", TextMappingsRow, "A FHIR string has no term mappings; they were not carried.");
        }

        return Outcome(issues, () => new FhirValue(
            targetFhirType,
            options.FhirVersion,
            JsonValue.Create(source.Value!),
            extensions.Count > 0 ? new JsonObject { ["extension"] = extensions } : null));
    }

    private static ConversionResult<object> TextToOpenEhr(FhirValue source)
    {
        if (!TryReadString(source.Value, out var text))
        {
            return Malformed(source, TextValueRow, "a JSON string");
        }

        if (text.Length == 0)
        {
            return Fatal<object>(source.FhirType, TextValueRow, $"FHIR {source.FhirType} must not be empty.");
        }

        var path = source.FhirType;
        List<ConversionIssue> issues = [];
        DvText dv = new() { Value = text, Formatting = source.FhirType == FhirMarkdown ? MarkdownFormatting : null };
        if (source.PrimitiveElement is not { } element)
        {
            return Converted<object>(dv, issues);
        }

        ReportUnknownMembers(element, path, TextElementMembers, issues);
        foreach (var (url, extension) in ReadExtensions(element, path, TextExtensionUrls, issues))
        {
            var extensionPath = $"{path}.extension[{ExtensionName(url)}]";
            switch (url)
            {
                case RenderingMarkdownUrl:
                    dv.Formatting = MarkdownFormatting;
                    if (TryReadString(extension["valueMarkdown"], out var markdown) && markdown.Length > 0 && markdown != text)
                    {
                        // The markdown is the formatted rendering the extension exists to carry; keep it with its formatting.
                        dv.Value = markdown;
                        AddWarning(issues, extensionPath, TextValueRow, "The rendering-markdown value differs from the plain string; the markdown was kept and the plain string was not carried.");
                    }

                    break;
                case RenderingXhtmlUrl:
                    AddWarning(issues, extensionPath, TextXhtmlRow, "openEHR has no XHTML formatting; the rendering was not carried and the plain value was kept.");
                    break;
                default:
                    dv.Language = LanguageOf(extension, extensionPath, issues);
                    break;
            }
        }

        return Converted<object>(dv, issues);
    }

    /// <summary>A language extension's tag as an ISO_639-1 CODE_PHRASE; null, with the reason reported, when the code set has no code for it.</summary>
    private static CodePhrase? LanguageOf(JsonObject extension, string path, List<ConversionIssue> issues)
    {
        if (!TryReadString(extension["valueCode"], out var tag))
        {
            AddWarning(issues, path, TextLanguageRow, "The language extension has no valueCode; it was not carried.");
            return null;
        }

        return NarrowLanguage(tag, path, TextLanguageRow, issues);
    }

    /// <summary>
    /// A BCP 47 tag as an ISO_639-1 CODE_PHRASE, narrowed to its alpha-2 primary subtag; null, with the reason
    /// reported against <paramref name="ledgerRow"/>, when the code set has no code for it.
    /// </summary>
    private static CodePhrase? NarrowLanguage(string tag, string path, string ledgerRow, List<ConversionIssue> issues)
    {
        var match = LanguageTagPattern().Match(tag);
        if (!match.Success)
        {
            AddWarning(issues, $"{path}[outside-code-set]", ledgerRow, $"ISO_639-1 has no code for the language tag '{tag}'; no language was written.");
            return null;
        }

        var alpha2 = match.Groups[1].Value;
        if (alpha2.Length != tag.Length)
        {
            AddWarning(issues, $"{path}[region-subtag]", ledgerRow, $"ISO_639-1 holds alpha-2 codes only; the tag '{tag}' was narrowed to '{alpha2}'.");
        }

        return new CodePhrase { TerminologyId = new TerminologyId { Value = LanguageCodeSet }, CodeString = alpha2 };
    }

    /// <summary>A BCP 47 tag whose primary subtag is an ISO 639-1 alpha-2 code, optionally followed by more subtags.</summary>
    [GeneratedRegex(@"^([a-z]{2})(?:-.+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex LanguageTagPattern();
}
