// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// CODE_PHRASE, DV_CODED_TEXT and TERM_MAPPING against Coding and CodeableConcept (IG mappings
/// <c>code-phrase-to-coding</c>, <c>dv-coded-text-to-codeable-concept</c>, <c>term-mapping-to-coding</c>).
/// </summary>
/// <remarks>
/// terminology_id carries the Coding.system URI verbatim; a Coding.version has no slot unless
/// <see cref="ConversionOptions.TerminologyIdVersionFormat"/> joins it in. Inbound, the defining_code is the
/// template-pinned coding, else the one coding marked <c>userSelected</c>, else (reported) the first; every other
/// coding becomes a TERM_MAPPING whose match is <c>?</c>, because FHIR does not say how the codings relate.
/// Outbound, once mappings add codings, only position marks the defining code, and that is reported too.
/// A Coding or CodeableConcept can also be read as plain DV_TEXT when no code can be kept.
/// </remarks>
public sealed partial class DataTypeConverter
{
    private const string FhirCoding = "Coding";
    private const string FhirCodeableConcept = "CodeableConcept";
    private const string RmCodePhrase = "CODE_PHRASE";
    private const string RmDvCodedText = "DV_CODED_TEXT";
    private const string RmTermMapping = "TERM_MAPPING";

    private const string UnknownTerminologyId = "unknown";

    private const string TerminologyIdRow = "code-phrase-to-coding#code-phrase.terminology_id";
    private const string CodeStringRow = "code-phrase-to-coding#code-phrase.code_string";
    private const string CodeWhitespaceRow = "code-phrase-to-coding#code-phrase.code_string.whitespace";
    private const string PreferredTermRow = "code-phrase-to-coding#code-phrase.preferred_term";
    private const string CodingVersionRow = "code-phrase-to-coding#fhir:coding.version";
    private const string CodingSystemAbsentRow = "code-phrase-to-coding#fhir:coding.system.absent";
    private const string CodedTextValueRow = "dv-coded-text-to-codeable-concept#dv-coded-text.value";
    private const string DefiningCodeRow = "dv-coded-text-to-codeable-concept#dv-coded-text.defining_code";
    private const string DefiningCodeWithMappingsRow = "dv-coded-text-to-codeable-concept#dv-coded-text.defining_code.with-mappings";
    private const string CodedTextMappingsRow = "dv-coded-text-to-codeable-concept#dv-coded-text.mappings";
    private const string MappingTargetRow = "term-mapping-to-coding#term-mapping.target";
    private const string MappingMatchRow = "term-mapping-to-coding#term-mapping.match";
    private const string MappingPurposeRow = "term-mapping-to-coding#term-mapping.purpose";

    private static readonly string[] CodingMembers = ["system", "version", "code", "display"];
    private static readonly string[] SelectableCodingMembers = ["system", "version", "code", "display", "userSelected"];
    private static readonly string[] CodeableConceptMembers = ["coding", "text"];

    // ── to FHIR ──────────────────────────────────────────────────────────────

    private static ConversionResult<FhirValue> CodePhraseToFhir(CodePhrase source, ConversionOptions options)
    {
        List<ConversionIssue> issues = [];
        var coding = CodingOf(source, options, issues);
        return FhirOutcome(FhirCoding, options, issues, () => coding!);
    }

    private static ConversionResult<FhirValue> CodedTextToCodeableConcept(DvCodedText source, ConversionOptions options)
    {
        const string path = "DV_CODED_TEXT";
        List<ConversionIssue> issues = [];
        ReportUncarriedTextAttributes(source, path, issues);
        var defining = DefiningCodingOf(source, options, issues);

        // value is also written to CodeableConcept.text below, so using it as the display loses nothing.
        if (options.CodingDisplay == CodingDisplayPolicy.FallbackToValue
            && defining is not null
            && !defining.ContainsKey("display")
            && !string.IsNullOrEmpty(source.Value))
        {
            defining["display"] = source.Value;
        }

        JsonArray codings = [];
        if (defining is not null)
        {
            codings.Add((JsonNode)defining);
        }

        if (source.Mappings is { Count: > 0 } mappings)
        {
            AddWarning(issues, $"{path}.mappings.match", CodedTextMappingsRow, "CodeableConcept.coding cannot say how a TERM_MAPPING target relates to the defining code; match was not carried.");
            if (mappings.Exists(mapping => mapping?.Purpose is not null))
            {
                AddWarning(issues, $"{path}.mappings.purpose", CodedTextMappingsRow, "CodeableConcept.coding has no counterpart for TERM_MAPPING.purpose; it was not carried.");
            }

            foreach (var mapping in mappings)
            {
                var target = mapping?.Target is { } phrase ? CodingOf(phrase, options, issues) : null;
                if (target is null)
                {
                    AddFatal(issues, $"{path}.mappings.target", CodedTextMappingsRow, "A TERM_MAPPING has no target FHIR can hold as a Coding.");
                }
                else
                {
                    codings.Add((JsonNode)target);
                }
            }
        }

        if (codings.Count > 1)
        {
            AddWarning(issues, $"{path}.defining_code[with-mappings]", DefiningCodeWithMappingsRow, "Which coding is the defining_code, and so which are mappings, is carried only by position (the defining code is first), which R5 says SHALL NOT be used to infer meaning; userSelected was not set because it would claim a user chose the code.");
        }

        return FhirOutcome(FhirCodeableConcept, options, issues, () =>
        {
            JsonObject concept = new() { ["coding"] = codings };
            if (source.Value is not null)
            {
                concept["text"] = source.Value;
            }

            return concept;
        });
    }

    private static ConversionResult<FhirValue> CodedTextToCoding(DvCodedText source, ConversionOptions options)
    {
        const string path = "DV_CODED_TEXT";
        List<ConversionIssue> issues = [];
        ReportUncarriedTextAttributes(source, path, issues);
        var coding = DefiningCodingOf(source, options, issues);

        var rubric = source.DefiningCode?.PreferredTerm;
        if (!string.IsNullOrEmpty(rubric) && source.Value is not null && source.Value != rubric)
        {
            AddWarning(issues, $"{path}.value", CodedTextValueRow, "A bare Coding has only display, which carries the preferred term; the differing value was not carried.");
        }

        if (source.Mappings is { Count: > 0 })
        {
            AddWarning(issues, $"{path}.mappings", CodedTextMappingsRow, "A bare Coding holds one code; the mappings were not carried.");
        }

        if (coding is not null && !coding.ContainsKey("display") && !string.IsNullOrEmpty(source.Value))
        {
            coding["display"] = source.Value;
        }

        return FhirOutcome(FhirCoding, options, issues, () => coding!);
    }

    private static ConversionResult<FhirValue> TermMappingToFhir(TermMapping source, ConversionOptions options)
    {
        const string path = "TERM_MAPPING";
        List<ConversionIssue> issues = [];
        AddWarning(issues, $"{path}.match", MappingMatchRow, "A Coding cannot say how it relates to the source concept; match was not carried.");
        if (source.Purpose is not null)
        {
            AddWarning(issues, $"{path}.purpose", MappingPurposeRow, "A Coding has no counterpart for purpose; it was not carried.");
        }

        JsonObject? coding = null;
        if (source.Target is null)
        {
            AddFatal(issues, $"{path}.target", MappingTargetRow, "TERM_MAPPING.target is required.");
        }
        else if ((coding = CodingOf(source.Target, options, issues)) is null)
        {
            AddFatal(issues, $"{path}.target", MappingTargetRow, "TERM_MAPPING.target cannot be a FHIR Coding.");
        }

        return FhirOutcome(FhirCoding, options, issues, () => coding!);
    }

    /// <summary>defining_code as a Coding; null, with the reason reported, when it is absent or FHIR cannot hold it.</summary>
    private static JsonObject? DefiningCodingOf(DvCodedText source, ConversionOptions options, List<ConversionIssue> issues)
    {
        var coding = source.DefiningCode is { } phrase ? CodingOf(phrase, options, issues) : null;
        if (coding is null)
        {
            AddFatal(issues, "DV_CODED_TEXT.defining_code", DefiningCodeRow, "defining_code is required and must be a valid FHIR Coding.");
        }

        return coding;
    }

    /// <summary>A CODE_PHRASE as a Coding; null, with the reason reported, when FHIR cannot hold it.</summary>
    private static JsonObject? CodingOf(CodePhrase source, ConversionOptions options, List<ConversionIssue> issues)
    {
        const string path = "CODE_PHRASE";
        var terminologyId = source.TerminologyId?.Value;
        var code = source.CodeString;
        var valid = true;
        if (string.IsNullOrEmpty(terminologyId))
        {
            AddFatal(issues, $"{path}.terminology_id", TerminologyIdRow, "terminology_id is required.");
            valid = false;
        }

        if (code is null)
        {
            AddFatal(issues, $"{path}.code_string", CodeStringRow, "code_string is required.");
            valid = false;
        }
        else if (!FhirCodePattern().IsMatch(code))
        {
            AddFatal(issues, $"{path}.code_string[whitespace]", CodeWhitespaceRow, $"code_string '{code}' is not a FHIR code: it is empty or has leading, trailing or repeated whitespace.");
            valid = false;
        }

        if (!valid)
        {
            return null;
        }

        var (system, version) = SplitTerminologyId(terminologyId!, options.TerminologyIdVersionFormat);
        JsonObject coding = new() { ["system"] = system };
        if (version is not null)
        {
            coding["version"] = version;
        }

        coding["code"] = code;
        if (!string.IsNullOrEmpty(source.PreferredTerm))
        {
            coding["display"] = source.PreferredTerm;
        }

        return coding;
    }

    /// <summary>
    /// The DV_TEXT attributes a coded FHIR type has no place for. They have no ledger row of their own: the
    /// coded-text mapping does not model them.
    /// </summary>
    private static void ReportUncarriedTextAttributes(DvText source, string path, List<ConversionIssue> issues)
    {
        ReportUncarried(source.Hyperlink, "hyperlink");
        ReportUncarried(source.Formatting, "formatting");
        ReportUncarried(source.Language, "language");
        ReportUncarried(source.Encoding, "encoding");

        void ReportUncarried(object? attribute, string name)
        {
            if (attribute is not null)
            {
                AddWarning(issues, $"{path}.{name}", ledgerRow: null, $"{path}.{name} has no counterpart in the FHIR data type and was not carried.");
            }
        }
    }

    private static (string System, string? Version) SplitTerminologyId(string terminologyId, TerminologyIdVersionFormat format)
    {
        var match = format switch
        {
            TerminologyIdVersionFormat.Pipe => PipeVersionPattern().Match(terminologyId),
            TerminologyIdVersionFormat.Parenthetical => ParentheticalVersionPattern().Match(terminologyId),
            TerminologyIdVersionFormat.Hash => HashVersionPattern().Match(terminologyId),
            _ => Match.Empty,
        };

        return match.Success && match.Groups[1].Length > 0
            ? (match.Groups[1].Value, match.Groups[2].Value)
            : (terminologyId, null);
    }

    // ── to openEHR ───────────────────────────────────────────────────────────

    private static ConversionResult<object> CodingToCodePhrase(FhirValue source, ConversionOptions options)
    {
        if (source.Value is not JsonObject json)
        {
            return Fatal<object>(FhirCoding, ledgerRow: null, $"FHIR Coding must be a JSON object but was {JsonKind(source)}.");
        }

        List<ConversionIssue> issues = [];
        var phrase = PhraseOf(json, CodingMembers, options, issues);
        return Outcome<object>(issues, () => phrase!);
    }

    private static ConversionResult<object> CodingToCodedText(FhirValue source, ConversionOptions options)
    {
        if (source.Value is not JsonObject json)
        {
            return Fatal<object>(FhirCoding, ledgerRow: null, $"FHIR Coding must be a JSON object but was {JsonKind(source)}.");
        }

        List<ConversionIssue> issues = [];
        if (TryReadUserSelected(json, issues, out var userSelected) && userSelected is not null)
        {
            AddWarning(issues, "Coding.userSelected", DefiningCodeRow, "DV_CODED_TEXT has no counterpart for userSelected; it was not carried.");
        }

        var phrase = PhraseOf(json, SelectableCodingMembers, options, issues);
        if (phrase is { PreferredTerm: null })
        {
            AddRawCodeRubric(issues, $"{FhirCoding}.display[absent]");
        }

        return Outcome<object>(issues, () => new DvCodedText { Value = phrase!.PreferredTerm ?? phrase.CodeString, DefiningCode = phrase });
    }

    /// <summary>
    /// DV_CODED_TEXT.value is mandatory, so an ordinary coded value with neither text nor display gets its raw
    /// code as the rubric. A code is not a rubric; the IG says to resolve one through a terminology server.
    /// </summary>
    private static void AddRawCodeRubric(List<ConversionIssue> issues, string path) =>
        AddWarning(issues, path, CodedTextValueRow, "No text or display supplies a rubric; the raw code was written as DV_CODED_TEXT.value. Resolve the rubric from the code through a terminology server.");

    /// <summary>
    /// A Coding as plain DV_TEXT, for a caller that asks for text because the coding cannot be a code: the
    /// display is the text. Every member DV_TEXT cannot hold is reported; a Coding with no display has no text.
    /// </summary>
    private static ConversionResult<object> CodingToText(FhirValue source)
    {
        if (source.Value is not JsonObject json)
        {
            return Fatal<object>(FhirCoding, ledgerRow: null, $"FHIR Coding must be a JSON object but was {JsonKind(source)}.");
        }

        List<ConversionIssue> issues = [];
        ReportUnknownMembers(json, FhirCoding, SelectableCodingMembers, issues);
        var valid = ReportCodingNotCarriedAsText(json, FhirCoding, issues);
        valid &= TryReadOptionalString(json, "display", $"{FhirCoding}.display", PreferredTermRow, issues, out var display);
        if (valid && string.IsNullOrWhiteSpace(display))
        {
            AddFatal(issues, $"{FhirCoding}.display[absent]", CodingSystemAbsentRow, "The Coding has no display to become DV_TEXT.value, and a code is not text.");
        }

        return Outcome<object>(issues, () => new DvText { Value = display });
    }

    /// <summary>
    /// A CodeableConcept as plain DV_TEXT: its <c>text</c>, else the first coding display. Every coding is
    /// reported as not carried, so no code is dropped silently; one with no text anywhere cannot be converted.
    /// </summary>
    private static ConversionResult<object> CodeableConceptToText(FhirValue source)
    {
        const string path = FhirCodeableConcept;
        if (source.Value is not JsonObject json)
        {
            return Fatal<object>(path, ledgerRow: null, $"FHIR CodeableConcept must be a JSON object but was {JsonKind(source)}.");
        }

        List<ConversionIssue> issues = [];
        ReportUnknownMembers(json, path, CodeableConceptMembers, issues);
        var valid = TryReadOptionalString(json, "text", $"{path}.text", ledgerRow: null, issues, out var text);
        List<JsonObject> codings = [];
        if (json.TryGetPropertyValue("coding", out var node) && node is not JsonArray { Count: 0 })
        {
            valid &= TryReadCodings(json, path, DefiningCodeRow, issues, out codings);
        }
        else
        {
            AddWarning(issues, $"{path}.coding[absent]", DefiningCodeRow, "The CodeableConcept has no coding; only its text was read, as DV_TEXT.");
        }

        List<string> displays = [];
        foreach (var coding in codings)
        {
            ReportUnknownMembers(coding, $"{path}.coding", SelectableCodingMembers, issues);
            valid &= ReportCodingNotCarriedAsText(coding, $"{path}.coding", issues);
            valid &= TryReadOptionalString(coding, "display", $"{path}.coding.display", PreferredTermRow, issues, out var display);
            if (!string.IsNullOrWhiteSpace(display))
            {
                displays.Add(display);
            }
        }

        var chosen = !string.IsNullOrWhiteSpace(text) ? text : displays.FirstOrDefault();
        if (valid && chosen is null)
        {
            AddFatal(issues, $"{path}.text[absent]", DefiningCodeRow, "The CodeableConcept has neither text nor a coding display to become DV_TEXT.value, and a code is not text.");
        }

        if (valid && displays.Exists(display => display != chosen))
        {
            AddWarning(issues, $"{path}.coding.display", PreferredTermRow, "A coding display other than the text chosen for DV_TEXT.value was not carried.");
        }

        return Outcome<object>(issues, () => new DvText { Value = chosen });
    }

    /// <summary>
    /// Reports what DV_TEXT drops from a Coding: each member present, and the absence of a system or code that
    /// makes it unusable as a code. False, with a fatal issue, when a member is malformed.
    /// </summary>
    private static bool ReportCodingNotCarriedAsText(JsonObject coding, string path, List<ConversionIssue> issues)
    {
        var valid = TryReadOptionalString(coding, "system", $"{path}.system", TerminologyIdRow, issues, out var system);
        valid &= TryReadOptionalString(coding, "version", $"{path}.version", CodingVersionRow, issues, out var version);
        valid &= TryReadOptionalString(coding, "code", $"{path}.code", CodeStringRow, issues, out var code);
        valid &= TryReadUserSelected(coding, issues, out var userSelected);
        if (!valid)
        {
            return false;
        }

        if (system is null)
        {
            var missing = code is null ? "neither system nor code" : "no system";
            AddWarning(issues, $"{path}.system[absent]", CodingSystemAbsentRow, $"The Coding has {missing}, so it is not a code; it was read as DV_TEXT.");
        }
        else
        {
            AddWarning(issues, $"{path}.system", TerminologyIdRow, "DV_TEXT has no terminology_id; the system was not carried.");
        }

        if (code is null)
        {
            if (system is not null)
            {
                AddWarning(issues, $"{path}.code[absent]", CodeStringRow, "The Coding has a system but no code, so it is not a code; it was read as DV_TEXT.");
            }
        }
        else
        {
            AddWarning(issues, $"{path}.code", CodeStringRow, $"DV_TEXT has no code_string; the code '{code}' was not carried.");
        }

        if (version is not null)
        {
            AddWarning(issues, $"{path}.version", CodingVersionRow, "DV_TEXT has no version; it was not carried.");
        }

        if (userSelected is not null)
        {
            AddWarning(issues, $"{path}.userSelected", DefiningCodeRow, "DV_TEXT has no counterpart for userSelected; it was not carried.");
        }

        return true;
    }

    private static ConversionResult<object> CodingToTermMapping(FhirValue source, ConversionOptions options)
    {
        if (source.Value is not JsonObject json)
        {
            return Fatal<object>(FhirCoding, ledgerRow: null, $"FHIR Coding must be a JSON object but was {JsonKind(source)}.");
        }

        List<ConversionIssue> issues = [];
        var phrase = PhraseOf(json, CodingMembers, options, issues);
        if (phrase is not null)
        {
            AddUnknownMatch(issues);
        }

        return Outcome<object>(issues, () => new TermMapping { Match = '?', Target = phrase });
    }

    private static ConversionResult<object> CodeableConceptToCodedText(FhirValue source, ConversionOptions options)
    {
        const string path = FhirCodeableConcept;
        if (source.Value is not JsonObject json)
        {
            return Fatal<object>(path, ledgerRow: null, $"FHIR CodeableConcept must be a JSON object but was {JsonKind(source)}.");
        }

        List<ConversionIssue> issues = [];
        ReportUnknownMembers(json, path, CodeableConceptMembers, issues);
        TryReadOptionalString(json, "text", $"{path}.text", ledgerRow: null, issues, out var text);
        if (!TryReadCodings(json, path, DefiningCodeRow, issues, out var codings))
        {
            return new(null, Fidelity.Unmapped, issues);
        }

        List<int> selected = [];
        var anyMarked = false;
        for (var i = 0; i < codings.Count; i++)
        {
            if (TryReadUserSelected(codings[i], issues, out var userSelected) && userSelected is not null)
            {
                anyMarked = true;
                if (userSelected == true)
                {
                    selected.Add(i);
                }
            }
        }

        if (anyMarked)
        {
            AddWarning(issues, $"{path}.coding.userSelected", DefiningCodeRow, "DV_CODED_TEXT has no counterpart for userSelected; it was not carried.");
        }

        var pinned = options.TemplateTerminologyId is { } pin
            ? codings.FindIndex(coding => TryReadString(coding["system"], out var system) && string.Equals(system, pin, StringComparison.Ordinal))
            : -1;

        // Only a pin or exactly one userSelected coding says which coding defines the concept. Anything else
        // falls back to order, which R5 says SHALL NOT carry meaning, so it is reported.
        var definingIndex = pinned >= 0 ? pinned : selected.Count == 1 ? selected[0] : 0;
        if (pinned < 0 && selected.Count != 1 && codings.Count > 1)
        {
            AddWarning(issues, $"{path}.coding[unmarked]", DefiningCodeWithMappingsRow, "Several codings arrive and none is pinned by the template or the single one marked userSelected; the first coding was taken as defining_code, though R5 says coding order carries no meaning.");
        }

        var defining = PhraseOf(codings[definingIndex], SelectableCodingMembers, options, issues);
        if (defining is null)
        {
            AddFatal(issues, $"{path}.coding", DefiningCodeRow, "The coding chosen as defining_code cannot be a CODE_PHRASE.");
        }
        else if (text is null && defining.PreferredTerm is null)
        {
            AddRawCodeRubric(issues, $"{path}.text[absent]");
        }

        List<TermMapping> mappings = [];
        for (var i = 0; i < codings.Count; i++)
        {
            if (i == definingIndex)
            {
                continue;
            }

            if (PhraseOf(codings[i], SelectableCodingMembers, options, issues) is { } target)
            {
                AddUnknownMatch(issues);
                mappings.Add(new TermMapping { Match = '?', Target = target });
            }
            else
            {
                AddFatal(issues, $"{path}.coding", CodedTextMappingsRow, "A coding other than the defining one cannot be a TERM_MAPPING target.");
            }
        }

        return Outcome<object>(issues, () => new DvCodedText
        {
            Value = text ?? defining!.PreferredTerm ?? defining!.CodeString,
            DefiningCode = defining,
            Mappings = mappings.Count > 0 ? mappings : null,
        });
    }

    /// <summary>
    /// A Coding as a CODE_PHRASE; null, with the reason reported, when it cannot be one. Members outside
    /// <paramref name="known"/> are reported as not carried.
    /// </summary>
    private static CodePhrase? PhraseOf(JsonObject coding, IReadOnlyCollection<string> known, ConversionOptions options, List<ConversionIssue> issues)
    {
        const string path = FhirCoding;
        ReportUnknownMembers(coding, path, known, issues);
        var valid = TryReadOptionalString(coding, "system", $"{path}.system", TerminologyIdRow, issues, out var system);
        valid &= TryReadOptionalString(coding, "version", $"{path}.version", CodingVersionRow, issues, out var version);
        valid &= TryReadOptionalString(coding, "code", $"{path}.code", CodeStringRow, issues, out var code);
        valid &= TryReadOptionalString(coding, "display", $"{path}.display", PreferredTermRow, issues, out var display);
        if (!valid)
        {
            return null;
        }

        if (code is null)
        {
            AddFatal(issues, $"{path}.code[absent]", CodeStringRow, "CODE_PHRASE.code_string is required but the Coding has no code.");
            return null;
        }

        var terminologyId = system;
        if (terminologyId is null)
        {
            if (options.AbsentCodingSystem == AbsentCodingSystemPolicy.Refuse)
            {
                AddFatal(issues, $"{path}.system[absent]", CodingSystemAbsentRow, "CODE_PHRASE.terminology_id is required but the Coding has no system.");
                return null;
            }

            AddWarning(issues, $"{path}.system[absent]", CodingSystemAbsentRow, $"The Coding has no system; terminology_id '{UnknownTerminologyId}' was written in its place.");
            terminologyId = UnknownTerminologyId;
        }

        if (version is not null)
        {
            if (system is not null && options.TerminologyIdVersionFormat != TerminologyIdVersionFormat.None)
            {
                var format = options.TerminologyIdVersionFormat;
                terminologyId = JoinTerminologyId(system, version, format);
                if (SplitTerminologyId(terminologyId, format) != (system, version))
                {
                    AddFatal(issues, $"{path}.version", CodingVersionRow, $"The system and version cannot be joined as terminology_id '{terminologyId}': splitting it back would not give the original system and version.");
                    return null;
                }
            }
            else
            {
                AddWarning(issues, $"{path}.version", CodingVersionRow, "CODE_PHRASE.terminology_id has no slot for the Coding version; it was not carried.");
            }
        }

        return new CodePhrase { TerminologyId = new TerminologyId { Value = terminologyId }, CodeString = code, PreferredTerm = display };
    }

    /// <summary>
    /// <c>CodeableConcept.coding</c> as objects; false, with the reason reported, when it is absent, empty or
    /// malformed. <paramref name="absentRow"/> is the ledger row an absent coding breaks.
    /// </summary>
    private static bool TryReadCodings(JsonObject concept, string path, string absentRow, List<ConversionIssue> issues, out List<JsonObject> codings)
    {
        codings = [];
        if (!concept.TryGetPropertyValue("coding", out var node) || node is JsonArray { Count: 0 })
        {
            AddFatal(issues, $"{path}.coding[absent]", absentRow, "The CodeableConcept has no coding to carry the code.");
            return false;
        }

        if (node is not JsonArray array)
        {
            AddFatal(issues, $"{path}.coding", ledgerRow: null, $"FHIR {path}.coding must be an array.");
            return false;
        }

        foreach (var entry in array)
        {
            if (entry is not JsonObject coding)
            {
                AddFatal(issues, $"{path}.coding", ledgerRow: null, $"Every entry of FHIR {path}.coding must be a JSON object.");
                return false;
            }

            codings.Add(coding);
        }

        return true;
    }

    /// <summary>Reads <c>userSelected</c>: null when absent; false, with a fatal issue, when it is not a boolean.</summary>
    private static bool TryReadUserSelected(JsonObject coding, List<ConversionIssue> issues, out bool? userSelected)
    {
        userSelected = null;
        if (!coding.TryGetPropertyValue("userSelected", out var node))
        {
            return true;
        }

        if (node is JsonValue value && value.TryGetValue<bool>(out var selected))
        {
            userSelected = selected;
            return true;
        }

        AddFatal(issues, "Coding.userSelected", ledgerRow: null, "FHIR Coding.userSelected must be a boolean.");
        return false;
    }

    /// <summary>
    /// Reads an optional string member: null when absent; false, with a fatal issue, when present but not a
    /// string (JSON null included).
    /// </summary>
    private static bool TryReadOptionalString(JsonObject source, string name, string path, string? ledgerRow, List<ConversionIssue> issues, out string? value)
    {
        value = null;
        if (!source.TryGetPropertyValue(name, out var node))
        {
            return true;
        }

        if (TryReadString(node, out var text))
        {
            value = text;
            return true;
        }

        AddFatal(issues, path, ledgerRow, $"FHIR {path} must be a string.");
        return false;
    }

    private static void AddUnknownMatch(List<ConversionIssue> issues) =>
        AddWarning(issues, "TERM_MAPPING.match", MappingMatchRow, "FHIR does not say how this coding relates to the defining code; match '?' (unknown) was written.");

    private static string JoinTerminologyId(string system, string version, TerminologyIdVersionFormat format) => format switch
    {
        TerminologyIdVersionFormat.Pipe => $"{system}|{version}",
        TerminologyIdVersionFormat.Parenthetical => $"{system} ({version})",
        TerminologyIdVersionFormat.Hash => $"{system}#{version}",
        _ => system,
    };

    /// <summary>The FHIR <c>code</c> primitive: no leading, trailing or repeated whitespace, and not empty.</summary>
    [GeneratedRegex(@"^[^\s]+( [^\s]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex FhirCodePattern();

    [GeneratedRegex(@"^(.*)\|(.+)\z", RegexOptions.CultureInvariant)]
    private static partial Regex PipeVersionPattern();

    [GeneratedRegex(@"^(.*?) \((.+)\)\z", RegexOptions.CultureInvariant)]
    private static partial Regex ParentheticalVersionPattern();

    [GeneratedRegex(@"^(.*)#(.+)\z", RegexOptions.CultureInvariant)]
    private static partial Regex HashVersionPattern();
}
