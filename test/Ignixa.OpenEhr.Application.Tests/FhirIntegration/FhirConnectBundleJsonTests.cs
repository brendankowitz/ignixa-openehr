// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// Ruling 9: <see cref="FhirConnectBundleJson"/> writes a <see cref="ToFhirView"/> as the engine's Bundle, unchanged but
/// for one more entry when there are issues: an OperationOutcome with the fidelity extension and the issues rendered as
/// for <c>$toopenehr</c>; and as a collection Bundle with that entry alone when the engine produced no Bundle.
/// </summary>
public sealed class FhirConnectBundleJsonTests
{
    private const string FidelityExtension = "{'url':'http://ignixa.org/fhir/StructureDefinition/fhir-connect-fidelity','valueCode':";
    private const string CategoryExtension = "{'url':'http://ignixa.org/fhir/StructureDefinition/fhir-connect-issue-category','valueCode':";
    private const string IssueSystem = "{'system':'http://ignixa.org/fhir/CodeSystem/fhir-connect-issue','code':";

    private const string UnmappedIssue =
        "{'extension':[" + CategoryExtension + "'source-data'}],'severity':'warning','code':'invalid',"
        + "'details':{'coding':[" + IssueSystem + "'unmapped-source'}],'text':'The source data could not be fully mapped.'}}";

    private static readonly FhirConnectIssue Unmapped = new(
        FhirConnectIssueSeverity.Warning, "unmapped-source", "a value is not mapped", string.Empty, 0, 0, string.Empty, FhirPath: "Observation.value")
    {
        Category = FhirConnectIssueCategory.SourceData,
    };

    [Fact]
    public void GivenABundleWithEntriesAndIssues_WhenWritten_ThenTheOutcomeIsAppendedAsTheLastEntryAndTheBundleIsUnchanged()
    {
        JsonObject bundle = Parse(
            "{'resourceType':'Bundle','type':'collection','entry':[{'fullUrl':'urn:uuid:1','resource':{'resourceType':'Observation','id':'a','valueString':null}}]}");
        string before = bundle.ToJsonString();

        string written = Write(new ToFhirView(bundle, Fidelity.Lossy, [Unmapped]));

        written.ShouldBe(Json(
            "{'resourceType':'Bundle','type':'collection','entry':["
            + "{'fullUrl':'urn:uuid:1','resource':{'resourceType':'Observation','id':'a','valueString':null}},"
            + "{'resource':{'resourceType':'OperationOutcome','extension':[" + FidelityExtension + "'lossy'}],'issue':[" + UnmappedIssue + "]}}]}"));
        bundle.ToJsonString().ShouldBe(before);
    }

    [Fact]
    public void GivenABundleWithoutEntriesAndAnIssue_WhenWritten_ThenAnEntryArrayWithTheOutcomeIsAdded()
    {
        JsonObject bundle = Parse("{'resourceType':'Bundle','type':'collection'}");

        string written = Write(new ToFhirView(bundle, Fidelity.Unmapped, [Unmapped]));

        written.ShouldBe(Json(
            "{'resourceType':'Bundle','type':'collection','entry':["
            + "{'resource':{'resourceType':'OperationOutcome','extension':[" + FidelityExtension + "'unmapped'}],'issue':[" + UnmappedIssue + "]}}]}"));
    }

    [Fact]
    public void GivenALosslessBundleWithoutIssues_WhenWritten_ThenItIsWrittenAsTheEngineMadeIt()
    {
        const string Bundle = "{'resourceType':'Bundle','type':'collection','entry':[{'resource':{'resourceType':'Patient'}}]}";

        string written = Write(new ToFhirView(Parse(Bundle), Fidelity.Lossless, []));

        written.ShouldBe(Json(Bundle));
    }

    [Fact]
    public void GivenNoBundleAndAFatalIssue_WhenWritten_ThenItIsACollectionBundleWithTheOutcomeAlone()
    {
        var fatal = new FhirConnectIssue(
            FhirConnectIssueSeverity.Fatal, "template-not-found", "no root context maps the template", string.Empty, 0, 0, string.Empty)
        {
            Category = FhirConnectIssueCategory.Configuration,
        };

        string written = Write(new ToFhirView(null, Fidelity.Unmapped, [fatal]));

        written.ShouldBe(Json(
            "{'resourceType':'Bundle','type':'collection','entry':["
            + "{'resource':{'resourceType':'OperationOutcome','extension':[" + FidelityExtension + "'unmapped'}],'issue':["
            + "{'extension':[" + CategoryExtension + "'configuration'}],'severity':'fatal','code':'not-supported',"
            + "'details':{'coding':[" + IssueSystem + "'template-not-found'}],'text':'The FHIR Connect configuration reported an issue.'}}"
            + "]}}]}"));
    }

    internal static string Write(ToFhirView view)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            FhirConnectBundleJson.Write(writer, view);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static JsonObject Parse(string singleQuoted) => JsonNode.Parse(Json(singleQuoted))!.AsObject();

    private static string Json(string singleQuoted) => singleQuoted.Replace('\'', '"');
}
