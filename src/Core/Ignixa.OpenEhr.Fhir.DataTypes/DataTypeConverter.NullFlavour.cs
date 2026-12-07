// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// ELEMENT.null_flavour against data-absent-reason (IG mapping <c>null-flavour-to-data-absent-reason</c>): the
/// native element form (Observation.dataAbsentReason, a CodeableConcept) and the generic
/// <c>data-absent-reason</c> extension are independent targets.
/// </summary>
/// <remarks>
/// Neither code set is a subset of the other: openEHR 271 (no information) becomes <c>unknown</c>, and
/// several data-absent-reason codes collapse onto one null flavour; each such conflation is reported. The
/// codes with a direct counterpart (253, 272, 273) convert losslessly. The ISO 21090 nullFlavor gap is reported
/// only when an inbound instance carries that extension, which openEHR cannot hold.
/// </remarks>
public sealed partial class DataTypeConverter
{
    private const string FhirExtension = "Extension";
    private const string RmNullFlavour = "NULL_FLAVOUR";

    private const string DataAbsentReasonSystem = "http://terminology.hl7.org/CodeSystem/data-absent-reason";
    private const string DataAbsentReasonUrl = "http://hl7.org/fhir/StructureDefinition/data-absent-reason";
    private const string OpenEhrTerminology = "openehr";

    private const string NullFlavourTerminologyRow = "null-flavour-to-data-absent-reason#null-flavour.terminology_id";
    private const string NullFlavourCodeRow = "null-flavour-to-data-absent-reason#null-flavour.code_string";
    private const string NullFlavourValueRow = "null-flavour-to-data-absent-reason#null-flavour.value";
    private const string NullFlavourExtensionRow = "null-flavour-to-data-absent-reason#null-flavour.observation-data-absent-reason";
    private const string NullFlavourIsoRow = "null-flavour-to-data-absent-reason#fhir:iso21090-nullflavor";

    private const string DarExtensionPath = "Element.extension[data-absent-reason]";

    private const string IsoNullFlavourUrl = "http://hl7.org/fhir/StructureDefinition/iso21090-nullFlavor";

    private static readonly string[] DarConceptMembers = ["coding", "text", "extension"];
    private static readonly string[] DarCodingMembers = ["system", "code", "display", "extension"];
    private static readonly string[] DarExtensionMembers = ["url", "valueCode"];
    private static readonly string[] IsoNullFlavourUrls = [IsoNullFlavourUrl];

    /// <summary>The displays the data-absent-reason code system gives its own codes; carrying none of them loses nothing.</summary>
    private static readonly HashSet<string> StandardDarDisplays = new(StringComparer.OrdinalIgnoreCase)
    {
        "Unknown", "Asked But Unknown", "Temp Unknown", "Not Asked", "Asked & Declined", "Masked", "Not Applicable",
        "Unsupported", "As Text", "Error", "Not a Number", "Negative Infinity", "Positive Infinity", "Not Performed", "Not Permitted",
    };

    // ── to FHIR ──────────────────────────────────────────────────────────────

    private static ConversionResult<FhirValue> NullFlavourToFhir(NullFlavour source, string targetFhirType, ConversionOptions options)
    {
        const string path = RmNullFlavour;
        var flavour = source.Value;
        List<ConversionIssue> issues = [];
        ReportUncarriedTextAttributes(flavour, path, issues);
        if (flavour.Mappings is { Count: > 0 })
        {
            AddWarning(issues, $"{path}.mappings", ledgerRow: null, "data-absent-reason has no counterpart for mappings; they were not carried.");
        }

        var dar = DataAbsentReasonOf(flavour.DefiningCode, issues);
        if (dar is not null && targetFhirType == FhirExtension && flavour.Value is not null && flavour.Value != RubricOfDar(dar))
        {
            AddWarning(issues, $"{path}.value", NullFlavourValueRow, "The data-absent-reason extension has only a code; the value text was not carried.");
        }

        return FhirOutcome(targetFhirType, options, issues, () =>
        {
            if (targetFhirType == FhirExtension)
            {
                return new JsonObject { ["url"] = DataAbsentReasonUrl, ["valueCode"] = dar };
            }

            JsonObject concept = new() { ["coding"] = new JsonArray(new JsonObject { ["system"] = DataAbsentReasonSystem, ["code"] = dar }) };
            if (flavour.Value is not null)
            {
                concept["text"] = flavour.Value;
            }

            return concept;
        });
    }

    /// <summary>The data-absent-reason code for a null flavour defining_code; null, with the reason reported, when there is none.</summary>
    private static string? DataAbsentReasonOf(CodePhrase? definingCode, List<ConversionIssue> issues)
    {
        const string path = "NULL_FLAVOUR.defining_code";
        if (definingCode is null)
        {
            AddFatal(issues, path, NullFlavourCodeRow, "A null flavour needs a defining_code.");
            return null;
        }

        var valid = true;
        if (definingCode.TerminologyId?.Value != OpenEhrTerminology)
        {
            AddFatal(issues, $"{path}.terminology_id", NullFlavourTerminologyRow, $"A null flavour is coded in terminology '{OpenEhrTerminology}', not '{definingCode.TerminologyId?.Value}'.");
            valid = false;
        }

        // The RI writes 'unknown' for a code outside the null_flavours set; a code that is not a null flavour is
        // refused instead, because it says nothing about why the value is absent.
        string? dar = definingCode.CodeString switch
        {
            "253" => "unknown",
            "271" => "unknown",
            "272" => "masked",
            "273" => "not-applicable",
            _ => null,
        };

        if (dar is null)
        {
            AddFatal(issues, $"{path}.code_string", NullFlavourCodeRow, $"'{definingCode.CodeString}' is not an openEHR null_flavours code (253, 271, 272, 273).");
            valid = false;
        }
        else if (definingCode.CodeString == "271")
        {
            AddWarning(issues, $"{path}.code_string", NullFlavourCodeRow, "data-absent-reason has no 'no information' code; 271 was written as 'unknown', which reads back as 253.");
        }

        return valid ? dar : null;
    }

    // ── to openEHR ───────────────────────────────────────────────────────────

    private static ConversionResult<object> CodeableConceptToNullFlavour(FhirValue source, ConversionOptions options)
    {
        const string path = FhirCodeableConcept;
        List<ConversionIssue> issues = [];
        if (source.Value is not JsonObject json)
        {
            AddFatal(issues, path, ledgerRow: null, $"FHIR CodeableConcept must be a JSON object but was {JsonKind(source)}.");
            return new(null, Fidelity.Unmapped, issues);
        }

        ReportUnknownMembers(json, path, DarConceptMembers, issues);
        var isoExtension = ReadExtensions(json, path, IsoNullFlavourUrls, issues).Count > 0;
        TryReadOptionalString(json, "text", $"{path}.text", ledgerRow: null, issues, out var text);
        if (!TryReadCodings(json, path, NullFlavourCodeRow, issues, out var codings))
        {
            return new(null, Fidelity.Unmapped, issues);
        }

        // Only a data-absent-reason coding says why the value is absent; the RI reads coding[0] whatever its system.
        var coding = codings.Find(c => TryReadString(c["system"], out var system) && system == DataAbsentReasonSystem);
        if (coding is null)
        {
            AddFatal(issues, $"{path}.coding.system", NullFlavourTerminologyRow, $"No coding is from {DataAbsentReasonSystem}.");
            return new(null, Fidelity.Unmapped, issues);
        }

        if (codings.Count > 1)
        {
            AddWarning(issues, $"{path}.coding", ledgerRow: null, "Only the data-absent-reason coding is carried; the other codings were not.");
        }

        ReportUnknownMembers(coding, $"{path}.coding", DarCodingMembers, issues);
        isoExtension |= ReadExtensions(coding, $"{path}.coding", IsoNullFlavourUrls, issues).Count > 0;
        var valid = TryReadOptionalString(coding, "code", $"{path}.coding.code", NullFlavourCodeRow, issues, out var code);
        valid &= TryReadOptionalString(coding, "display", $"{path}.coding.display", NullFlavourValueRow, issues, out var display);
        if (valid && code is null)
        {
            AddFatal(issues, $"{path}.coding[absent]", NullFlavourCodeRow, "The data-absent-reason coding has no code.");
        }

        if (HasFatal(issues))
        {
            return new(null, Fidelity.Unmapped, issues);
        }

        if (isoExtension)
        {
            AddIsoNullFlavourWarning(issues);
        }

        var flavour = NullFlavourOf(code!, $"{path}.coding.code", options, issues);
        var dv = NullFlavourText(text, flavour);
        if (IsDistinctDisplay(display, code!, text, dv.Value))
        {
            AddWarning(issues, $"{path}.coding.display", NullFlavourValueRow, "The data-absent-reason display is not the null flavour's rubric; it was not carried.");
        }

        return Converted<object>(dv, issues);
    }

    /// <summary>
    /// Whether a coding display is text of its own rather than the code, its standard data-absent-reason display,
    /// the FHIR text or the rubric that was written.
    /// </summary>
    private static bool IsDistinctDisplay(string? display, string code, string? text, string? rubric) =>
        !string.IsNullOrWhiteSpace(display)
        && !StandardDarDisplays.Contains(display.Trim())
        && !string.Equals(display.Trim(), code, StringComparison.OrdinalIgnoreCase)
        && !string.Equals(display.Trim(), text?.Trim(), StringComparison.OrdinalIgnoreCase)
        && !string.Equals(display.Trim(), rubric, StringComparison.OrdinalIgnoreCase);

    private static ConversionResult<object> ExtensionToNullFlavour(FhirValue source, ConversionOptions options)
    {
        List<ConversionIssue> issues = [];
        if (source.Value is not JsonObject json)
        {
            AddFatal(issues, FhirExtension, ledgerRow: null, $"FHIR Extension must be a JSON object but was {JsonKind(source)}.");
            return new(null, Fidelity.Unmapped, issues);
        }

        if (!TryReadString(json["url"], out var url) || url != DataAbsentReasonUrl)
        {
            AddFatal(issues, DarExtensionPath, NullFlavourExtensionRow, $"A null flavour is read from the {DataAbsentReasonUrl} extension only.");
            return new(null, Fidelity.Unmapped, issues);
        }

        if (!TryReadString(json["valueCode"], out var code))
        {
            AddFatal(issues, $"{DarExtensionPath}.valueCode", NullFlavourCodeRow, "The data-absent-reason extension needs a valueCode.");
            return new(null, Fidelity.Unmapped, issues);
        }

        ReportUnknownMembers(json, DarExtensionPath, DarExtensionMembers, issues);
        var flavour = NullFlavourOf(code, $"{DarExtensionPath}.valueCode", options, issues);
        return Converted<object>(NullFlavourText(text: null, flavour), issues);
    }

    /// <summary>
    /// The null flavour a data-absent-reason code becomes. Every code but the three with a direct counterpart
    /// conflates (several codes onto one flavour) and is reported; an unrecognised code is read as unknown, as
    /// the RI does.
    /// </summary>
    private static NullFlavourCode NullFlavourOf(string dar, string path, ConversionOptions options, List<ConversionIssue> issues)
    {
        var (flavour, direct) = dar switch
        {
            "unknown" => (NullFlavourCode.Unknown, true),
            "masked" => (NullFlavourCode.Masked, true),
            "not-applicable" => (NullFlavourCode.NotApplicable, true),
            "asked-declined" => (options.AskedDeclinedNullFlavour, false),
            "not-permitted" => (options.NotPermittedNullFlavour, false),
            "unsupported" => (NullFlavourCode.NotApplicable, false),
            "as-text" or "error" => (NullFlavourCode.NoInformation, false),
            _ => (NullFlavourCode.Unknown, false),
        };

        if (!direct)
        {
            AddWarning(issues, path, NullFlavourCodeRow, $"data-absent-reason '{dar}' has no exact null flavour; it was read as {(int)flavour}, which reads back as a different code.");
        }

        return flavour;
    }

    /// <summary>
    /// The null flavour as DV_CODED_TEXT. The rubric is the FHIR text when there is any; otherwise it is the
    /// fixed rubric of the assigned openEHR code (the terminology fixes all four), never a data-absent-reason
    /// display or code, which are not openEHR rubrics.
    /// </summary>
    private static DvCodedText NullFlavourText(string? text, NullFlavourCode flavour) => new()
    {
        Value = string.IsNullOrWhiteSpace(text) ? RubricOf(flavour) : text,
        DefiningCode = new CodePhrase
        {
            TerminologyId = new TerminologyId { Value = OpenEhrTerminology },
            CodeString = ((int)flavour).ToString(CultureInfo.InvariantCulture),
        },
    };

    private static string RubricOf(NullFlavourCode flavour) => flavour switch
    {
        NullFlavourCode.Unknown => "unknown",
        NullFlavourCode.NoInformation => "no information",
        NullFlavourCode.Masked => "masked",
        _ => "not applicable",
    };

    /// <summary>The openEHR rubric of the data-absent-reason code's direct counterpart; null when it has none.</summary>
    private static string? RubricOfDar(string? dar) => dar switch
    {
        "unknown" => RubricOf(NullFlavourCode.Unknown),
        "masked" => RubricOf(NullFlavourCode.Masked),
        "not-applicable" => RubricOf(NullFlavourCode.NotApplicable),
        _ => null,
    };

    private static void AddIsoNullFlavourWarning(List<ConversionIssue> issues) =>
        AddWarning(issues, "Element.extension[iso21090-nullFlavor]", NullFlavourIsoRow, "The ISO 21090 nullFlavor extension has no openEHR counterpart and was not read.");
}
