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
/// Ruling 4: <see cref="FhirConnectParametersJson"/> writes a <see cref="CommitFhirView"/> as the <c>$commit</c>
/// Parameters: the EHR id, the composition version uid, the outcome, whether a receipt is recorded, the persisted
/// composition, the fidelity, the engine issues followed by the server's warnings in one OperationOutcome, and the
/// source's admission (always true for a commit).
/// </summary>
public sealed class CommitFhirParametersJsonTests
{
    private const string EhrId = "7d44b88c-4199-4bad-97dc-d78268e01398";
    private const string VersionUid = "8849182c-82ad-4088-a07f-48ead4180515::ignixa-openehr::1";

    private static readonly Composition Persisted = new()
    {
        ArchetypeNodeId = "openEHR-EHR-COMPOSITION.encounter.v1",
        Name = new DvText { Value = "Encounter" },
        Uid = ObjectVersionId.Parse(VersionUid),
    };

    private static readonly string CompositionParameter =
        "{'name':'composition','valueString':" + JsonSerializer.Serialize(OpenEhrJson.Serialize(Persisted)).Replace('"', '\'') + "},";

    [Fact]
    public void GivenACreatedCommitWithAnIssueAndAWarning_WhenWritten_ThenItIsTheParametersJson()
    {
        var view = new CommitFhirView(
            Guid.Parse(EhrId),
            ObjectVersionId.Parse(VersionUid),
            Persisted,
            CommitFhirOutcome.Created,
            ReceiptRecorded: false,
            Fidelity.Lossy,
            [new FhirConnectIssue(FhirConnectIssueSeverity.Warning, "unmapped-source", "not mapped", string.Empty, 0, 0, string.Empty, FhirPath: "Observation.status")
            {
                Category = FhirConnectIssueCategory.SourceData,
            }],
            ["The source has no logical id and version id, so this commit is not idempotent and no receipt was recorded."]);

        string written = Write(view);

        written.ShouldBe(Json(
            "{'resourceType':'Parameters','parameter':["
            + "{'name':'ehr_id','valueString':'" + EhrId + "'},"
            + "{'name':'composition_uid','valueString':'" + VersionUid + "'},"
            + "{'name':'status','valueCode':'created'},"
            + "{'name':'receiptRecorded','valueBoolean':false},"
            + CompositionParameter
            + "{'name':'fidelity','valueCode':'lossy'},"
            + "{'name':'outcome','resource':{'resourceType':'OperationOutcome','issue':["
            + "{'extension':[{'url':'http://ignixa.org/fhir/StructureDefinition/fhir-connect-issue-category','valueCode':'source-data'}],"
            + "'severity':'warning','code':'invalid',"
            + "'details':{'coding':[{'system':'http://ignixa.org/fhir/CodeSystem/fhir-connect-issue','code':'unmapped-source'}],'text':'not mapped'},"
            + "'expression':['Observation.status']},"
            + "{'severity':'warning','code':'informational',"
            + "'details':{'text':'The source has no logical id and version id, so this commit is not idempotent and no receipt was recorded.'}}"
            + "]}},"
            + "{'name':'sourceAdmitted','valueBoolean':true}]}"));
    }

    [Theory]
    [InlineData(CommitFhirOutcome.Updated, "updated")]
    [InlineData(CommitFhirOutcome.Replayed, "replayed")]
    public void GivenACommitWithoutIssuesOrWarnings_WhenWritten_ThenThereIsNoOutcome(CommitFhirOutcome outcome, string code)
    {
        var view = new CommitFhirView(Guid.Parse(EhrId), ObjectVersionId.Parse(VersionUid), Persisted, outcome, ReceiptRecorded: true, Fidelity.Lossless, [], []);

        string written = Write(view);

        written.ShouldBe(Json(
            "{'resourceType':'Parameters','parameter':["
            + "{'name':'ehr_id','valueString':'" + EhrId + "'},"
            + "{'name':'composition_uid','valueString':'" + VersionUid + "'},"
            + "{'name':'status','valueCode':'" + code + "'},"
            + "{'name':'receiptRecorded','valueBoolean':true},"
            + CompositionParameter
            + "{'name':'fidelity','valueCode':'lossless'},"
            + "{'name':'sourceAdmitted','valueBoolean':true}]}"));
    }

    [Fact]
    public void GivenAnUndefinedOutcome_WhenWritten_ThenItThrows()
    {
        var view = new CommitFhirView(Guid.Parse(EhrId), ObjectVersionId.Parse(VersionUid), Persisted, (CommitFhirOutcome)0, ReceiptRecorded: true, Fidelity.Lossless, [], []);

        Should.Throw<ArgumentOutOfRangeException>(() => Write(view));
    }

    private static string Write(CommitFhirView view)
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
