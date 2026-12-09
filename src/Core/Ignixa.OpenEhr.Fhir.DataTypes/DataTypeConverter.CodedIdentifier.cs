// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// DV_CODED_TEXT and plain DV_TEXT against the FHIR <c>Identifier</c>, for a template that models an identifier
/// (an accession or order number, say) as coded or free text rather than as DV_IDENTIFIER.
/// </summary>
/// <remarks>
/// <para>
/// The IG has no row for these pairs: they are a local addition, so their issues cite no ledger row (the raw-code
/// rubric reuses the existing DV_CODED_TEXT.value row, as the Coding mapping does). DV_IDENTIFIER ↔ Identifier is
/// the IG mapping and is separate.
/// </para>
/// <para>
/// Outbound from DV_CODED_TEXT, <c>Identifier.system</c> is the coding system of terminology_id, exactly as a
/// Coding's system is, and <c>Identifier.value</c> is the actual code_string; no terminology is invented, so
/// without both there is no result. A distinct value, the preferred term, a terminology version, the mappings
/// and the DV_TEXT attributes are each their own warning. Outbound from DV_TEXT, the text is
/// <c>Identifier.value</c> with no system, which is always reported because the identifier is then unscoped.
/// </para>
/// <para>
/// Inbound, only DV_CODED_TEXT is a target. <c>Identifier.system</c> and <c>Identifier.value</c> are both
/// required and are used verbatim; no placeholder is written, whatever
/// <see cref="ConversionOptions.AbsentCodingSystem"/> says. A system that would be split by the configured
/// terminology version format is rejected. DV_CODED_TEXT.value comes from
/// <see cref="ConversionOptions.PrimitiveCodeText"/>, else the raw code with a warning. Every other Identifier
/// member is reported as not carried. Identifier → DV_TEXT is not mapped: it would drop the system with no
/// way to say so in the RM, and no IG row asks for it.
/// </para>
/// </remarks>
public sealed partial class DataTypeConverter
{
    private static readonly string[] CodedIdentifierMembers = ["system", "value"];

    private static ConversionResult<FhirValue> CodedTextToIdentifier(DvCodedText source, ConversionOptions options)
    {
        const string path = "DV_CODED_TEXT";
        const string definingPath = $"{path}.defining_code";
        List<ConversionIssue> issues = [];
        if (source.DefiningCode is not { } defining)
        {
            return Fatal<FhirValue>(definingPath, ledgerRow: null, "defining_code is required.");
        }

        var code = defining.CodeString;
        if (string.IsNullOrWhiteSpace(code))
        {
            AddFatal(issues, $"{definingPath}.code_string", ledgerRow: null, "code_string is required; it is the Identifier.value.");
        }

        var (system, version) = SplitTerminologyId(defining.TerminologyId?.Value ?? string.Empty, options.TerminologyIdVersionFormat);
        if (string.IsNullOrWhiteSpace(system))
        {
            AddFatal(issues, $"{definingPath}.terminology_id", ledgerRow: null, "terminology_id must supply a non-blank Identifier.system after version splitting.");
        }

        if (HasFatal(issues))
        {
            return new(null, Fidelity.Unmapped, issues);
        }

        if (version is not null)
        {
            AddWarning(issues, $"{definingPath}.terminology_id[version]", ledgerRow: null, $"An Identifier has no version; terminology version '{version}' was not carried.");
        }

        // A value equal to the code comes back from Identifier.value, so only a distinct one is lost.
        if (!string.IsNullOrEmpty(source.Value) && source.Value != code)
        {
            AddWarning(issues, $"{path}.value", ledgerRow: null, "An Identifier carries no text; the DV_CODED_TEXT.value was not carried.");
        }

        if (!string.IsNullOrEmpty(defining.PreferredTerm))
        {
            AddWarning(issues, $"{definingPath}.preferred_term", ledgerRow: null, "An Identifier carries no display; the preferred_term was not carried.");
        }

        if (source.Mappings is { Count: > 0 })
        {
            AddWarning(issues, $"{path}.mappings", ledgerRow: null, "An Identifier holds one value; the mappings were not carried.");
        }

        ReportUncarriedTextAttributes(source, path, issues);
        return FhirOutcome(FhirIdentifier, options, issues, () => new JsonObject { ["system"] = system, ["value"] = code });
    }

    private static ConversionResult<FhirValue> TextToIdentifier(DvText source, ConversionOptions options)
    {
        const string path = RmDvText;
        if (string.IsNullOrWhiteSpace(source.Value))
        {
            return Fatal<FhirValue>($"{path}.value", ledgerRow: null, "value is required; it is the Identifier.value.");
        }

        List<ConversionIssue> issues = [];
        AddWarning(issues, $"{path}[system-absent]", ledgerRow: null, "Plain text names no identifier namespace, so Identifier.system was left absent and the value is not scoped.");
        if (source.Mappings is { Count: > 0 })
        {
            AddWarning(issues, $"{path}.mappings", ledgerRow: null, "An Identifier holds one value; the mappings were not carried.");
        }

        ReportUncarriedTextAttributes(source, path, issues);
        return FhirOutcome(FhirIdentifier, options, issues, () => new JsonObject { ["value"] = source.Value });
    }

    private static ConversionResult<object> IdentifierToCodedText(FhirValue source, ConversionOptions options)
    {
        if (source.Value is not JsonObject json)
        {
            return Fatal<object>(FhirIdentifier, ledgerRow: null, $"FHIR Identifier must be a JSON object but was {JsonKind(source)}.");
        }

        List<ConversionIssue> issues = [];
        ReportUnknownMembers(json, FhirIdentifier, CodedIdentifierMembers, issues);
        var system = ReadRequiredIdentifierString(json, "system", "the terminology_id, which is never a placeholder", issues);
        var value = ReadRequiredIdentifierString(json, "value", "the code_string", issues);

        var text = options.PrimitiveCodeText;
        if (system is not null && SplitTerminologyId(system, options.TerminologyIdVersionFormat).Version is not null)
        {
            AddFatal(issues, $"{FhirIdentifier}.system", ledgerRow: null, "Identifier.system would be split into a system and version by the configured terminology version format.");
        }
        else if (system is not null && value is not null && string.IsNullOrEmpty(text))
        {
            AddRawCodeRubric(issues, $"{FhirIdentifier}.text[absent]");
        }

        return Outcome<object>(issues, () => new DvCodedText
        {
            Value = string.IsNullOrEmpty(text) ? value! : text,
            DefiningCode = new CodePhrase { TerminologyId = new TerminologyId { Value = system! }, CodeString = value },
        });
    }

    /// <summary>The non-blank string member <paramref name="name"/>; null, with the reason reported, otherwise.</summary>
    private static string? ReadRequiredIdentifierString(JsonObject json, string name, string role, List<ConversionIssue> issues)
    {
        var path = $"{FhirIdentifier}.{name}";
        if (!TryReadOptionalString(json, name, path, ledgerRow: null, issues, out var text))
        {
            return null;
        }

        if (text is null)
        {
            AddFatal(issues, $"{path}[absent]", ledgerRow: null, $"{path} is required; it is {role}.");
            return null;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            AddFatal(issues, path, ledgerRow: null, $"{path} is blank; it is {role}.");
            return null;
        }

        return text;
    }
}
