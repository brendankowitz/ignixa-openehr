// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// The FHIR <c>code</c> primitive against CODE_PHRASE and DV_CODED_TEXT, for an element such as the KDS
/// Laborbericht <c>DiagnosticReport.status</c> that is a bare code on the FHIR side and a coded text on the
/// openEHR side.
/// </summary>
/// <remarks>
/// <para>
/// The IG has no row for this pair: it is a local addition, so its issues cite no ledger row (the raw-code
/// rubric reuses the existing DV_CODED_TEXT.value row, as the Coding mapping does).
/// </para>
/// <para>
/// Outbound, the result is the actual code_string. A <c>code</c> cannot hold a terminology, a preferred term
/// or a text, so each of those that is present is its own warning, and the result is lossless only when the
/// code was all there was. Inbound, a <c>code</c> has no system, so the caller supplies the terminology
/// through <see cref="ConversionOptions.TemplateTerminologyId"/> and it is used verbatim, never split by
/// <see cref="ConversionOptions.TerminologyIdVersionFormat"/>; without it nothing is produced, because a
/// terminology is never guessed. DV_CODED_TEXT.value comes from <see cref="ConversionOptions.PrimitiveCodeText"/>.
/// A <c>code</c> must be non-empty, with no leading or trailing whitespace and only single ASCII spaces
/// between tokens, in both directions.
/// </para>
/// </remarks>
public sealed partial class DataTypeConverter
{
    private const string FhirCode = "code";

    private static ConversionResult<FhirValue> CodePhraseToCode(CodePhrase source, ConversionOptions options)
    {
        const string path = "CODE_PHRASE";
        List<ConversionIssue> issues = [];
        var code = ReadOutboundCode(source, path, issues);
        if (code is not null)
        {
            ReportUncarriedCodingParts(source, path, issues);
        }

        return Outcome(issues, () => PrimitiveCode(code!, options));
    }

    private static ConversionResult<FhirValue> CodedTextToCode(DvCodedText source, ConversionOptions options)
    {
        const string path = "DV_CODED_TEXT";
        const string definingPath = $"{path}.defining_code";
        List<ConversionIssue> issues = [];
        string? code = null;
        if (source.DefiningCode is { } defining)
        {
            code = ReadOutboundCode(defining, definingPath, issues);
            if (code is not null)
            {
                ReportUncarriedCodingParts(defining, definingPath, issues);
            }
        }
        else
        {
            AddFatal(issues, definingPath, ledgerRow: null, "defining_code is required.");
        }

        if (code is not null)
        {
            if (!string.IsNullOrEmpty(source.Value))
            {
                AddWarning(issues, $"{path}.value", ledgerRow: null, "A FHIR code carries no text; the DV_CODED_TEXT.value was not carried.");
            }

            if (source.Mappings is { Count: > 0 })
            {
                AddWarning(issues, $"{path}.mappings", ledgerRow: null, "A FHIR code holds one code; the mappings were not carried.");
            }

            ReportUncarriedTextAttributes(source, path, issues);
        }

        return Outcome(issues, () => PrimitiveCode(code!, options));
    }

    private static ConversionResult<object> CodeToCodePhrase(FhirValue source, ConversionOptions options)
    {
        List<ConversionIssue> issues = [];
        var phrase = InboundPhrase(source, options, issues, RmCodePhrase);
        return Outcome<object>(issues, () => phrase!);
    }

    private static ConversionResult<object> CodeToCodedText(FhirValue source, ConversionOptions options)
    {
        List<ConversionIssue> issues = [];
        var phrase = InboundPhrase(source, options, issues, RmDvCodedText);
        var text = options.PrimitiveCodeText;
        if (phrase is not null && string.IsNullOrEmpty(text))
        {
            AddRawCodeRubric(issues, $"{FhirCode}.text[absent]");
        }

        return Outcome<object>(issues, () => new DvCodedText { Value = string.IsNullOrEmpty(text) ? phrase!.CodeString : text, DefiningCode = phrase });
    }

    private static FhirValue PrimitiveCode(string code, ConversionOptions options) =>
        new(FhirCode, options.FhirVersion, JsonValue.Create(code), primitiveElement: null);

    /// <summary>The code_string of <paramref name="source"/>; null, with the reason reported, when it is absent or not a FHIR code.</summary>
    private static string? ReadOutboundCode(CodePhrase source, string path, List<ConversionIssue> issues)
    {
        if (source.CodeString is not { } code)
        {
            AddFatal(issues, $"{path}.code_string", ledgerRow: null, "code_string is required.");
            return null;
        }

        if (!FhirCodePattern().IsMatch(code))
        {
            AddFatal(issues, $"{path}.code_string[whitespace]", ledgerRow: null, $"code_string '{code}' is not a FHIR code: it is empty or has leading, trailing or repeated whitespace.");
            return null;
        }

        return code;
    }

    /// <summary>Reports the terminology and preferred term, each present one on its own, that a bare FHIR code cannot hold.</summary>
    private static void ReportUncarriedCodingParts(CodePhrase source, string path, List<ConversionIssue> issues)
    {
        if (source.TerminologyId is not null)
        {
            AddWarning(issues, $"{path}.terminology_id", ledgerRow: null, "A FHIR code carries no terminology; the terminology_id was not carried.");
        }

        if (!string.IsNullOrEmpty(source.PreferredTerm))
        {
            AddWarning(issues, $"{path}.preferred_term", ledgerRow: null, "A FHIR code carries no display; the preferred_term was not carried.");
        }
    }

    /// <summary>
    /// The code as a CODE_PHRASE in the caller's terminology; null, with every reason reported, when it is not
    /// a string, not a FHIR code, or no terminology was supplied. A primitive's own <c>id</c> and
    /// <c>extension</c> are reported as not carried.
    /// </summary>
    private static CodePhrase? InboundPhrase(FhirValue source, ConversionOptions options, List<ConversionIssue> issues, string targetRmType)
    {
        issues.AddRange(UncarriedPrimitiveElement(source, targetRmType));
        var terminologyId = options.TemplateTerminologyId;
        var valid = true;
        if (string.IsNullOrWhiteSpace(terminologyId))
        {
            AddFatal(issues, $"{FhirCode}[terminology-absent]", ledgerRow: null, "A FHIR code has no system and no template terminology was supplied (ConversionOptions.TemplateTerminologyId), so terminology_id cannot be written.");
            valid = false;
        }

        if (!TryReadString(source.Value, out var code))
        {
            AddFatal(issues, FhirCode, ledgerRow: null, $"FHIR code must be a JSON string but was {JsonKind(source)}.");
            return null;
        }

        if (!FhirCodePattern().IsMatch(code))
        {
            AddFatal(issues, $"{FhirCode}[whitespace]", ledgerRow: null, $"FHIR code '{code}' is not a code: it is empty or has leading, trailing or repeated whitespace.");
            valid = false;
        }

        return valid ? new CodePhrase { TerminologyId = new TerminologyId { Value = terminologyId! }, CodeString = code } : null;
    }
}
