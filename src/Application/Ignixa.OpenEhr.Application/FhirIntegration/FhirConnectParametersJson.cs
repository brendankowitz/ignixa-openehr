// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// Writes a <see cref="ToOpenEhrView"/> as the FHIR R4 <c>Parameters</c> resource the <c>$toopenehr</c> operation
/// returns, and a <see cref="CommitFhirView"/> as the one <c>$commit</c> returns. The <c>$toopenehr</c> Parameters are
/// <c>composition</c> (<c>valueString</c>, the COMPOSITION as canonical openEHR JSON) when there is one;
/// <c>fidelity</c> (<c>valueCode</c> <c>lossless</c>, <c>lossy</c> or <c>unmapped</c>), always, since every conversion
/// reports its fidelity; <c>outcome</c> (an <c>OperationOutcome</c> resource) when there are issues; and
/// <c>sourceAdmitted</c> (<c>valueBoolean</c>) when admission is known. String escaping follows the writer's options.
/// </summary>
/// <remarks>
/// <para>Each engine issue is one OperationOutcome issue, in the engine's order:</para>
/// <list type="bullet">
/// <item><c>extension</c>: <see cref="CategoryExtensionUrl"/> with the category as <c>valueCode</c>
/// (<c>configuration</c>, <c>source-data</c>, <c>limit</c> or <c>unclassified</c>).</item>
/// <item><c>severity</c>: <c>fatal</c>, <c>error</c> or <c>warning</c>, as the engine's.</item>
/// <item><c>code</c>: the FHIR issue type of the category: Configuration <c>not-supported</c> (the mappings or template
/// cannot do it), SourceData <c>invalid</c> (the content was not carried), Limit <c>too-costly</c> (a per-call bound
/// stopped the work), Unclassified <c>processing</c>.</item>
/// <item><c>details</c>: the engine's issue code as a coding of <see cref="IssueCodeSystem"/>, and the engine's message
/// (fixed text, never a source value) as <c>text</c>.</item>
/// <item><c>expression</c>: the issue's FHIR path, when it has one; it is a FHIRPath from the resource root, which is
/// what <c>expression</c> holds.</item>
/// <item><c>location</c>: the issue's JSON pointer into a mapping file, when it has one (a JSON pointer is no FHIRPath,
/// so it is not an <c>expression</c>).</item>
/// </list>
/// </remarks>
public static class FhirConnectParametersJson
{
    /// <summary>The URL of the extension that carries an issue's category.</summary>
    public const string CategoryExtensionUrl = "http://ignixa.org/fhir/StructureDefinition/fhir-connect-issue-category";

    /// <summary>The code system of the engine's issue codes.</summary>
    public const string IssueCodeSystem = "http://ignixa.org/fhir/CodeSystem/fhir-connect-issue";

    /// <summary>Writes <paramref name="view"/> as one <c>Parameters</c> JSON object.</summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The view holds a fidelity, severity or category the engine does not define. The writer then holds a partial
    /// document, which the caller must discard.
    /// </exception>
    public static void Write(Utf8JsonWriter writer, ToOpenEhrView view)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(view);
        writer.WriteStartObject();
        writer.WriteString("resourceType", "Parameters");
        writer.WriteStartArray("parameter");
        if (view.Composition is { } composition)
        {
            writer.WriteStartObject();
            writer.WriteString("name", "composition");
            writer.WriteString("valueString", OpenEhrJson.Serialize(composition));
            writer.WriteEndObject();
        }

        writer.WriteStartObject();
        writer.WriteString("name", "fidelity");
        writer.WriteString("valueCode", FidelityCode(view.Fidelity));
        writer.WriteEndObject();
        if (view.Issues.Count > 0)
        {
            writer.WriteStartObject();
            writer.WriteString("name", "outcome");
            writer.WritePropertyName("resource");
            WriteOutcome(writer, view.Issues);
            writer.WriteEndObject();
        }

        if (view.SourceAdmitted is { } admitted)
        {
            writer.WriteStartObject();
            writer.WriteString("name", "sourceAdmitted");
            writer.WriteBoolean("valueBoolean", admitted);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <summary>
    /// Writes <paramref name="view"/> as the one <c>Parameters</c> JSON object of <c>$commit</c>: <c>ehr_id</c>
    /// (<c>valueString</c>, the EHR id), <c>composition_uid</c> (<c>valueString</c>, the composition's version uid),
    /// <c>status</c> (<c>valueCode</c> <c>created</c>, <c>updated</c> or <c>replayed</c>), <c>receiptRecorded</c>
    /// (<c>valueBoolean</c>), then the <c>$toopenehr</c> parameters: <c>composition</c> (<c>valueString</c>, the persisted
    /// version as canonical openEHR JSON), <c>fidelity</c>, <c>outcome</c> (an <c>OperationOutcome</c>) when there are
    /// issues or warnings: each engine issue as for <c>$toopenehr</c>, then each warning as an issue of severity
    /// <c>warning</c>, code <c>informational</c> and the warning as <c>details.text</c>; and <c>sourceAdmitted</c>
    /// (<c>valueBoolean</c>), always true, since only an admitted source is committed.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The view holds an outcome, fidelity, severity or category that is not defined. The writer then holds a partial
    /// document, which the caller must discard.
    /// </exception>
    public static void Write(Utf8JsonWriter writer, CommitFhirView view)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(view);
        writer.WriteStartObject();
        writer.WriteString("resourceType", "Parameters");
        writer.WriteStartArray("parameter");
        WriteParameter(writer, "ehr_id", "valueString", view.EhrId.ToString("D"));
        WriteParameter(writer, "composition_uid", "valueString", view.VersionUid.ToString());
        WriteParameter(writer, "status", "valueCode", OutcomeCode(view.Outcome));
        writer.WriteStartObject();
        writer.WriteString("name", "receiptRecorded");
        writer.WriteBoolean("valueBoolean", view.ReceiptRecorded);
        writer.WriteEndObject();
        WriteParameter(writer, "composition", "valueString", OpenEhrJson.Serialize(view.Composition));
        WriteParameter(writer, "fidelity", "valueCode", FidelityCode(view.Fidelity));
        if (view.Issues.Count + view.Warnings.Count > 0)
        {
            writer.WriteStartObject();
            writer.WriteString("name", "outcome");
            writer.WritePropertyName("resource");
            writer.WriteStartObject();
            writer.WriteString("resourceType", "OperationOutcome");
            writer.WriteStartArray("issue");
            foreach (FhirConnectIssue issue in view.Issues)
            {
                WriteIssue(writer, issue);
            }

            foreach (string warning in view.Warnings)
            {
                writer.WriteStartObject();
                writer.WriteString("severity", "warning");
                writer.WriteString("code", "informational");
                writer.WriteStartObject("details");
                writer.WriteString("text", warning);
                writer.WriteEndObject();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        writer.WriteStartObject();
        writer.WriteString("name", "sourceAdmitted");
        writer.WriteBoolean("valueBoolean", true);
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteParameter(Utf8JsonWriter writer, string name, string valueProperty, string value)
    {
        writer.WriteStartObject();
        writer.WriteString("name", name);
        writer.WriteString(valueProperty, value);
        writer.WriteEndObject();
    }

    private static string OutcomeCode(CommitFhirOutcome outcome) => outcome switch
    {
        CommitFhirOutcome.Created => "created",
        CommitFhirOutcome.Updated => "updated",
        CommitFhirOutcome.Replayed => "replayed",
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "Unknown commit outcome."),
    };

    private static void WriteOutcome(Utf8JsonWriter writer, IReadOnlyList<FhirConnectIssue> issues)
    {
        writer.WriteStartObject();
        writer.WriteString("resourceType", "OperationOutcome");
        writer.WriteStartArray("issue");
        foreach (FhirConnectIssue issue in issues)
        {
            WriteIssue(writer, issue);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <summary>
    /// Writes <paramref name="issue"/> as one OperationOutcome <c>issue</c> (see the remarks); <see cref="FhirConnectBundleJson"/>
    /// renders its issues the same way.
    /// </summary>
    internal static void WriteIssue(Utf8JsonWriter writer, FhirConnectIssue issue)
    {
        writer.WriteStartObject();
        writer.WriteStartArray("extension");
        writer.WriteStartObject();
        writer.WriteString("url", CategoryExtensionUrl);
        writer.WriteString("valueCode", CategoryCode(issue.Category));
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteString("severity", SeverityCode(issue.Severity));
        writer.WriteString("code", IssueType(issue.Category));
        writer.WriteStartObject("details");
        writer.WriteStartArray("coding");
        writer.WriteStartObject();
        writer.WriteString("system", IssueCodeSystem);
        writer.WriteString("code", issue.Code);
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteString("text", issue.Message);
        writer.WriteEndObject();
        if (!string.IsNullOrEmpty(issue.FhirPath))
        {
            writer.WriteStartArray("expression");
            writer.WriteStringValue(issue.FhirPath);
            writer.WriteEndArray();
        }

        if (!string.IsNullOrEmpty(issue.Pointer))
        {
            writer.WriteStartArray("location");
            writer.WriteStringValue(issue.Pointer);
            writer.WriteEndArray();
        }

        writer.WriteEndObject();
    }

    internal static string FidelityCode(Fidelity fidelity) => fidelity switch
    {
        Fidelity.Lossless => "lossless",
        Fidelity.Lossy => "lossy",
        Fidelity.Unmapped => "unmapped",
        _ => throw new ArgumentOutOfRangeException(nameof(fidelity), fidelity, "Unknown fidelity."),
    };

    private static string SeverityCode(FhirConnectIssueSeverity severity) => severity switch
    {
        FhirConnectIssueSeverity.Fatal => "fatal",
        FhirConnectIssueSeverity.Error => "error",
        FhirConnectIssueSeverity.Warning => "warning",
        _ => throw new ArgumentOutOfRangeException(nameof(severity), severity, "Unknown issue severity."),
    };

    internal static string CategoryCode(FhirConnectIssueCategory category) => category switch
    {
        FhirConnectIssueCategory.Configuration => "configuration",
        FhirConnectIssueCategory.SourceData => "source-data",
        FhirConnectIssueCategory.Limit => "limit",
        FhirConnectIssueCategory.Unclassified => "unclassified",
        _ => throw new ArgumentOutOfRangeException(nameof(category), category, "Unknown issue category."),
    };

    private static string IssueType(FhirConnectIssueCategory category) => category switch
    {
        FhirConnectIssueCategory.Configuration => "not-supported",
        FhirConnectIssueCategory.SourceData => "invalid",
        FhirConnectIssueCategory.Limit => "too-costly",
        FhirConnectIssueCategory.Unclassified => "processing",
        _ => throw new ArgumentOutOfRangeException(nameof(category), category, "Unknown issue category."),
    };
}
