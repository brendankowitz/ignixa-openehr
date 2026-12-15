// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// Rulings 5 and 6: <see cref="FhirConnectParametersJson"/> writes a <see cref="ToOpenEhrView"/> as the IG's Parameters,
/// one OperationOutcome issue per engine issue with its severity, category, engine code (when it is one) and the fixed
/// text of its category, never the engine's message or paths, then one per server warning.
/// </summary>
public sealed class FhirConnectParametersJsonTests
{
    private const string CategoryExtension = "{'url':'http://ignixa.org/fhir/StructureDefinition/fhir-connect-issue-category','valueCode':";
    private const string IssueSystem = "{'system':'http://ignixa.org/fhir/CodeSystem/fhir-connect-issue','code':";

    [Fact]
    public void GivenACompositionIssuesOfEveryKindAndNoAdmission_WhenWritten_ThenItIsTheParametersJson()
    {
        var composition = new Composition { ArchetypeNodeId = "openEHR-EHR-COMPOSITION.encounter.v1", Name = new DvText { Value = "Encounter" } };
        var view = new ToOpenEhrView(
            composition,
            Fidelity.Lossy,
            [
                Issue(FhirConnectIssueSeverity.Fatal, FhirConnectIssueCategory.Configuration, "template-not-found", "no root context maps the template", fhirPath: null, pointer: string.Empty),
                Issue(FhirConnectIssueSeverity.Error, FhirConnectIssueCategory.Limit, "input-limit", "the source is too large", fhirPath: "Bundle.entry", pointer: string.Empty),
                Issue(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.SourceData, "unmapped-source", "not mapped", fhirPath: "Observation.status", pointer: string.Empty),
                Issue(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.Unclassified, "ambiguous-template", "several root contexts", fhirPath: null, pointer: "/mappings/3/link"),
                Issue(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.Unclassified, "not-an-engine-code", "mapping 'm'", fhirPath: "x", pointer: "/y"),
            ],
            ["The source's Patient belongs to another FHIR server, so the entries are not linked to it."],
            SourceAdmitted: false);

        string written = Write(view);

        written.ShouldBe(Json(
            "{'resourceType':'Parameters','parameter':["
            + "{'name':'composition','valueString':" + JsonSerializer.Serialize(OpenEhrJson.Serialize(composition)).Replace('"', '\'') + "},"
            + "{'name':'fidelity','valueCode':'lossy'},"
            + "{'name':'outcome','resource':{'resourceType':'OperationOutcome','issue':["
            + "{'extension':[" + CategoryExtension + "'configuration'}],'severity':'fatal','code':'not-supported',"
            + "'details':{'coding':[" + IssueSystem + "'template-not-found'}],'text':'The FHIR Connect configuration reported an issue.'}},"
            + "{'extension':[" + CategoryExtension + "'limit'}],'severity':'error','code':'too-costly',"
            + "'details':{'coding':[" + IssueSystem + "'input-limit'}],'text':'A processing limit was reached.'}},"
            + "{'extension':[" + CategoryExtension + "'source-data'}],'severity':'warning','code':'invalid',"
            + "'details':{'coding':[" + IssueSystem + "'unmapped-source'}],'text':'The source data could not be fully mapped.'}},"
            + "{'extension':[" + CategoryExtension + "'unclassified'}],'severity':'warning','code':'processing',"
            + "'details':{'coding':[" + IssueSystem + "'ambiguous-template'}],'text':'The conversion reported an issue.'}},"
            + "{'extension':[" + CategoryExtension + "'unclassified'}],'severity':'warning','code':'processing',"
            + "'details':{'text':'The conversion reported an issue.'}},"
            + "{'severity':'warning','code':'informational',"
            + "'details':{'text':'The source\\u0027s Patient belongs to another FHIR server, so the entries are not linked to it.'}}"
            + "]}},"
            + "{'name':'sourceAdmitted','valueBoolean':false}]}"));
    }

    [Fact]
    public void GivenNoCompositionNoIssuesAndNoAdmission_WhenWritten_ThenOnlyTheFidelityAndAdmissionAreWritten()
    {
        string written = Write(new ToOpenEhrView(null, Fidelity.Unmapped, [], [], SourceAdmitted: false));

        written.ShouldBe(Json("{'resourceType':'Parameters','parameter':[{'name':'fidelity','valueCode':'unmapped'},{'name':'sourceAdmitted','valueBoolean':false}]}"));
    }

    [Fact]
    public void GivenACompositionWithoutIssues_WhenWritten_ThenItIsLosslessWithoutAnOutcome()
    {
        var composition = new Composition { ArchetypeNodeId = "x", Name = new DvText { Value = "y" } };

        string written = Write(new ToOpenEhrView(composition, Fidelity.Lossless, [], [], SourceAdmitted: true));

        written.ShouldBe(Json(
            "{'resourceType':'Parameters','parameter':["
            + "{'name':'composition','valueString':" + JsonSerializer.Serialize(OpenEhrJson.Serialize(composition)).Replace('"', '\'') + "},"
            + "{'name':'fidelity','valueCode':'lossless'},"
            + "{'name':'sourceAdmitted','valueBoolean':true}]}"));
    }

    private static FhirConnectIssue Issue(
        FhirConnectIssueSeverity severity, FhirConnectIssueCategory category, string code, string message, string? fhirPath, string pointer) =>
        new(severity, code, message, string.Empty, 0, 0, pointer, FhirPath: fhirPath) { Category = category };

    private static string Write(ToOpenEhrView view)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            FhirConnectParametersJson.Write(writer, view);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static string Json(string singleQuoted) => singleQuoted.Replace('\'', '"');
}
