// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Client.Tests.TestSupport;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Client.Tests;

public sealed class ContributionEndpointTests
{
    private const string EhrPath = "https://ehr.example.org/openehr/v1/ehr/7d44b88c-4199-4bad-97dc-d78268e01398";

    private const string ContributionUid = "0f9b1c6e-1d3a-4c55-9b2f-3a1f0c2d4e5f";

    private const string Complete =
        """{"_type":"DV_CODED_TEXT","value":"complete","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"532"}}""";

    private const string Creation =
        """{"_type":"DV_CODED_TEXT","value":"creation","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"249"}}""";

    private const string Modification =
        """{"_type":"DV_CODED_TEXT","value":"modification","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"251"}}""";

    private const string ExpectedNewContributionJson =
        """{"versions":[{"lifecycle_state":""" + Complete + ""","data":""" + Fixtures.CompositionJson
        + ""","commit_audit":{"_type":"UPDATE_AUDIT","change_type":""" + Creation + ""","committer":{"_type":"PARTY_IDENTIFIED","name":"Dr Example"}}},"""
        + """{"preceding_version_uid":{"_type":"OBJECT_VERSION_ID","value":"6cb19121-4307-4648-9da0-d62e4d51f19b::openEHRSys.example.com::1"},"lifecycle_state":""" + Complete
        + ""","data":""" + Fixtures.EhrStatusJson
        + ""","commit_audit":{"_type":"UPDATE_AUDIT","system_id":"client.example","change_type":""" + Modification
        + ""","description":{"_type":"DV_TEXT","value":"Mark queryable"},"committer":{"_type":"PARTY_SELF"}}}],"audit":{"_type":"UPDATE_AUDIT","change_type":"""
        + Creation + ""","committer":{"_type":"PARTY_SELF"}}}""";

    private const string ContributionJson =
        """{"_type":"CONTRIBUTION","uid":{"_type":"HIER_OBJECT_ID","value":"0f9b1c6e-1d3a-4c55-9b2f-3a1f0c2d4e5f"},"versions":[{"_type":"OBJECT_REF","namespace":"local","type":"VERSIONED_COMPOSITION","id":{"_type":"OBJECT_VERSION_ID","value":"8849182c-82ad-4088-a07f-48ead4180515::openEHRSys.example.com::1"}}],"audit":{"_type":"AUDIT_DETAILS","system_id":"openEHRSys.example.com","time_committed":{"_type":"DV_DATE_TIME","value":"2024-01-15T10:30:00Z"},"change_type":"""
        + Creation + ""","committer":{"_type":"PARTY_SELF"}}}""";

    private const string CodedXml = "<terminology_id><value>openehr</value></terminology_id>";

    private const string Deleted =
        """{"_type":"DV_CODED_TEXT","value":"deleted","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"523"}}""";

    private const string CompositionVersion =
        """{"lifecycle_state":""" + Complete + ""","data":""" + Fixtures.CompositionJson
        + ""","commit_audit":{"_type":"UPDATE_AUDIT","change_type":""" + Creation + ""","committer":{"_type":"PARTY_SELF"}}}""";

    private const string ContributionXml =
        """<?xml version="1.0" encoding="utf-8"?><contribution xmlns="http://schemas.openehr.org/v1" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xsi:type="CONTRIBUTION"><uid><value>0f9b1c6e-1d3a-4c55-9b2f-3a1f0c2d4e5f</value></uid><versions><id xsi:type="OBJECT_VERSION_ID"><value>8849182c-82ad-4088-a07f-48ead4180515::openEHRSys.example.com::1</value></id><namespace>local</namespace><type>VERSIONED_COMPOSITION</type></versions><audit><system_id>openEHRSys.example.com</system_id><time_committed><value>2024-01-15T10:30:00Z</value></time_committed><change_type><value>creation</value><defining_code>"""
        + CodedXml + """<code_string>249</code_string></defining_code></change_type><committer xsi:type="PARTY_SELF"/></audit></contribution>""";

    [Fact]
    public async Task GivenTwoVersions_WhenCreateContribution_ThenPostsNewContributionInSchemaOrder()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, configure: r =>
            r.Headers.Location = new Uri($"{EhrPath}/contribution/{ContributionUid}"));

        OpenEhrWriteResponse<Contribution> response = await TestClient.Create(handler).CreateContributionAsync(Fixtures.EhrId, NewContribution());

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("POST");
        request.Uri.ShouldBe($"{EhrPath}/contribution");
        request.Header("Content-Type").ShouldBe("application/json");
        request.Header("Accept").ShouldBe("application/json");
        request.Header("Prefer").ShouldBe("return=minimal");
        request.Body.ShouldBe(ExpectedNewContributionJson);
        response.Location.ShouldBe(new Uri($"{EhrPath}/contribution/{ContributionUid}"));
    }

    [Fact]
    public async Task GivenPreferRepresentation_WhenCreateContribution_ThenParsesContribution()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, ContributionJson);

        OpenEhrWriteResponse<Contribution> response = await TestClient.Create(handler).CreateContributionAsync(
            Fixtures.EhrId, NewContribution(), OpenEhrReturn.Representation);

        handler.SingleRequest.Header("Prefer").ShouldBe("return=representation");
        response.Representation.ShouldNotBeNull().Uid.ShouldNotBeNull().Value.ShouldBe(ContributionUid);
    }

    [Fact]
    public async Task GivenContributionUid_WhenGetContribution_ThenParsesContribution()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, ContributionJson);

        OpenEhrResponse<Contribution> response = await TestClient.Create(handler).GetContributionAsync(Fixtures.EhrId, ContributionUid);

        handler.SingleRequest.Method.ShouldBe("GET");
        handler.SingleRequest.Uri.ShouldBe($"{EhrPath}/contribution/{ContributionUid}");
        handler.SingleRequest.Header("Accept").ShouldBe("application/json");
        Contribution contribution = response.Value;
        contribution.Versions.ShouldNotBeNull().ShouldHaveSingleItem().Type.ShouldBe("VERSIONED_COMPOSITION");
        contribution.Audit.ShouldNotBeNull().ChangeType.ShouldNotBeNull().DefiningCode.ShouldNotBeNull().CodeString.ShouldBe("249");
    }

    [Fact]
    public async Task GivenXmlFormatAndRepresentation_WhenCreateContribution_ThenBodyStaysJsonAndAcceptPrefersXml()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, ContributionJson);

        OpenEhrWriteResponse<Contribution> response = await TestClient.CreateXml(handler).CreateContributionAsync(
            Fixtures.EhrId, NewContribution(), OpenEhrReturn.Representation);

        RecordedRequest request = handler.SingleRequest;
        request.Header("Content-Type").ShouldBe("application/json");
        request.Header("Accept").ShouldBe("application/xml, application/json;q=0.1");
        request.Body.ShouldBe(ExpectedNewContributionJson);
        response.MediaType.ShouldBe("application/json");
        response.Representation.ShouldNotBeNull().Uid.ShouldNotBeNull().Value.ShouldBe(ContributionUid);
    }

    [Fact]
    public async Task GivenXmlFormat_WhenGetContributionAnsweredWithXml_ThenParsesContribution()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, ContributionXml, "application/xml");

        OpenEhrResponse<Contribution> response = await TestClient.CreateXml(handler).GetContributionAsync(Fixtures.EhrId, ContributionUid);

        response.MediaType.ShouldBe("application/xml");
        OpenEhrJson.Serialize(response.Value).ShouldBe(ContributionJson);
    }

    [Fact]
    public void GivenNoVersions_WhenCreatingNewContribution_ThenThrows()
    {
        ArgumentException exception = Should.Throw<ArgumentException>(
            () => new OpenEhrNewContribution([], new OpenEhrUpdateAudit(Coded("creation", "249"), new PartySelf())));

        exception.ParamName.ShouldBe("versions");
    }

    [Fact]
    public void GivenDataThatIsNotAVersionableRoot_WhenCreatingUpdateVersion_ThenThrows()
    {
        ArgumentException exception = Should.Throw<ArgumentException>(
            () => new OpenEhrUpdateVersion(new Section(), Coded("complete", "532"), new OpenEhrUpdateAudit(Coded("creation", "249"), new PartySelf())));

        exception.ParamName.ShouldBe("data");
    }

    [Fact]
    public void GivenMalformedPrecedingVersionUid_WhenCreatingUpdateVersion_ThenThrows()
    {
        ArgumentException exception = Should.Throw<ArgumentException>(
            () => new OpenEhrUpdateVersion(Fixtures.EhrStatus(), Coded("complete", "532"), new OpenEhrUpdateAudit(Coded("modification", "251"), new PartySelf()))
            {
                PrecedingVersionUid = "not-a-version",
            });

        exception.ParamName.ShouldBe("value");
    }

    [Fact]
    public async Task GivenFolderCreateAndComposition_WhenCreateContribution_ThenBothVersionsAreWrittenInOrder()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created);
        var contribution = new OpenEhrNewContribution(
            [
                new OpenEhrUpdateVersion(Fixtures.Folder(), Coded("complete", "532"), new OpenEhrUpdateAudit(Coded("creation", "249"), new PartySelf())),
                new OpenEhrUpdateVersion(Fixtures.Composition(), Coded("complete", "532"), new OpenEhrUpdateAudit(Coded("creation", "249"), new PartySelf())),
            ],
            new OpenEhrUpdateAudit(Coded("creation", "249"), new PartySelf()));

        await TestClient.Create(handler).CreateContributionAsync(Fixtures.EhrId, contribution);

        handler.SingleRequest.Body.ShouldBe(SingleVersionJson(FolderVersion(Creation, precedingVersionUid: null) + "," + CompositionVersion));
    }

    [Fact]
    public async Task GivenFolderUpdate_WhenCreateContribution_ThenWritesPrecedingVersionAndFolder()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created);
        var version = new OpenEhrUpdateVersion(Fixtures.Folder(), Coded("complete", "532"), new OpenEhrUpdateAudit(Coded("modification", "251"), new PartySelf()))
        {
            PrecedingVersionUid = Fixtures.DirectoryVersionUid,
        };

        await TestClient.Create(handler).CreateContributionAsync(Fixtures.EhrId, SingleVersion(version));

        handler.SingleRequest.Body.ShouldBe(SingleVersionJson(FolderVersion(Modification, Fixtures.DirectoryVersionUid)));
    }

    [Fact]
    public async Task GivenDeleteCarryingFolder_WhenCreateContribution_ThenWritesTheFolderAsData()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created);
        var version = new OpenEhrUpdateVersion(Fixtures.Folder(), Coded("deleted", "523"), new OpenEhrUpdateAudit(Coded("deleted", "523"), new PartySelf()))
        {
            PrecedingVersionUid = Fixtures.DirectoryVersionUid,
        };

        await TestClient.Create(handler).CreateContributionAsync(Fixtures.EhrId, SingleVersion(version));

        handler.SingleRequest.Body.ShouldBe(SingleVersionJson(
            """{"preceding_version_uid":{"_type":"OBJECT_VERSION_ID","value":"5a1ef2b4-0d5c-4b8e-9a54-3d6f0b7a9c21::openEHRSys.example.com::1"},"lifecycle_state":"""
            + Deleted + ""","data":""" + Fixtures.FolderJson + ""","commit_audit":{"_type":"UPDATE_AUDIT","change_type":""" + Deleted + ""","committer":{"_type":"PARTY_SELF"}}}"""));
    }

    [Fact]
    public async Task GivenDeleteWithoutData_WhenCreateContribution_ThenWritesNoDataProperty()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created);
        OpenEhrUpdateVersion version = OpenEhrUpdateVersion.Delete(
            Fixtures.DirectoryVersionUid, Coded("deleted", "523"), new OpenEhrUpdateAudit(Coded("deleted", "523"), new PartySelf()));

        await TestClient.Create(handler).CreateContributionAsync(Fixtures.EhrId, SingleVersion(version));

        version.Data.ShouldBeNull();
        handler.SingleRequest.Body.ShouldBe(SingleVersionJson(
            """{"preceding_version_uid":{"_type":"OBJECT_VERSION_ID","value":"5a1ef2b4-0d5c-4b8e-9a54-3d6f0b7a9c21::openEHRSys.example.com::1"},"lifecycle_state":"""
            + Deleted + ""","commit_audit":{"_type":"UPDATE_AUDIT","change_type":""" + Deleted + ""","committer":{"_type":"PARTY_SELF"}}}"""));
    }

    [Fact]
    public void GivenTwoFolderVersions_WhenCreatingNewContribution_ThenRefusesSoNothingCanBeSent()
    {
        ArgumentException exception = Should.Throw<ArgumentException>(() => new OpenEhrNewContribution(
            [
                new OpenEhrUpdateVersion(Fixtures.Folder(), Coded("complete", "532"), new OpenEhrUpdateAudit(Coded("creation", "249"), new PartySelf())),
                new OpenEhrUpdateVersion(Fixtures.Composition(), Coded("complete", "532"), new OpenEhrUpdateAudit(Coded("creation", "249"), new PartySelf())),
                new OpenEhrUpdateVersion(Fixtures.Folder(), Coded("deleted", "523"), new OpenEhrUpdateAudit(Coded("deleted", "523"), new PartySelf()))
                {
                    PrecedingVersionUid = Fixtures.DirectoryVersionUid,
                },
            ],
            new OpenEhrUpdateAudit(Coded("creation", "249"), new PartySelf())));

        exception.ParamName.ShouldBe("versions");
        exception.Message.ShouldStartWith("versions: a contribution can change the EHR's directory only once.");
    }

    [Fact]
    public async Task GivenOneFolderAndADeleteWithoutData_WhenCreateContribution_ThenItIsSentAndTheServerDecides()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.BadRequest);
        var audit = new OpenEhrUpdateAudit(Coded("creation", "249"), new PartySelf());
        var contribution = new OpenEhrNewContribution(
            [
                new OpenEhrUpdateVersion(Fixtures.Folder(), Coded("complete", "532"), audit),
                OpenEhrUpdateVersion.Delete(Fixtures.CompositionVersionUid, Coded("deleted", "523"), new OpenEhrUpdateAudit(Coded("deleted", "523"), new PartySelf())),
            ],
            audit);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).CreateContributionAsync(Fixtures.EhrId, contribution));

        exception.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        handler.SingleRequest.Method.ShouldBe("POST");
    }

    [Fact]
    public void GivenMalformedPrecedingVersionUid_WhenCreatingDeleteWithoutData_ThenThrows()
    {
        ArgumentException exception = Should.Throw<ArgumentException>(
            () => OpenEhrUpdateVersion.Delete("not-a-version", Coded("deleted", "523"), new OpenEhrUpdateAudit(Coded("deleted", "523"), new PartySelf())));

        exception.ParamName.ShouldBe("precedingVersionUid");
    }

    [Theory]
    [InlineData("251")]
    [InlineData("249")]
    public void GivenCommitAuditWithoutChangeType523_WhenCreatingDeleteWithoutData_ThenThrowsForCommitAudit(string changeType)
    {
        ArgumentException exception = Should.Throw<ArgumentException>(
            () => OpenEhrUpdateVersion.Delete(Fixtures.DirectoryVersionUid, Coded("deleted", "523"), new OpenEhrUpdateAudit(Coded("modification", changeType), new PartySelf())));

        exception.ParamName.ShouldBe("commitAudit");
        exception.Message.ShouldStartWith("A delete's commit audit must have change type 523 (deleted) in the openehr terminology.");
    }

    [Fact]
    public void GivenLifecycleStateOtherThan523_WhenCreatingDeleteWithoutData_ThenThrowsForLifecycleState()
    {
        ArgumentException exception = Should.Throw<ArgumentException>(
            () => OpenEhrUpdateVersion.Delete(Fixtures.DirectoryVersionUid, Coded("complete", "532"), new OpenEhrUpdateAudit(Coded("deleted", "523"), new PartySelf())));

        exception.ParamName.ShouldBe("lifecycleState");
        exception.Message.ShouldStartWith("A delete's lifecycle state must be 523 (deleted) in the openehr terminology.");
    }

    [Fact]
    public void GivenChangeTypeAndLifecycleState523_WhenCreatingDeleteWithoutData_ThenItCarriesNoData()
    {
        OpenEhrUpdateVersion version = OpenEhrUpdateVersion.Delete(
            Fixtures.DirectoryVersionUid, Coded("deleted", "523"), new OpenEhrUpdateAudit(Coded("deleted", "523"), new PartySelf()));

        version.Data.ShouldBeNull();
        version.PrecedingVersionUid.ShouldBe(Fixtures.DirectoryVersionUid);
    }

    [Fact]
    public async Task GivenCallersArrayChangedAfterConstruction_WhenCreateContribution_ThenOnlyTheCheckedVersionsAreWritten()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created);
        var audit = new OpenEhrUpdateAudit(Coded("creation", "249"), new PartySelf());
        OpenEhrUpdateVersion[] callersVersions =
        [
            new OpenEhrUpdateVersion(Fixtures.Folder(), Coded("complete", "532"), audit),
            new OpenEhrUpdateVersion(Fixtures.Composition(), Coded("complete", "532"), audit),
        ];
        var contribution = new OpenEhrNewContribution(callersVersions, audit);

        callersVersions[1] = new OpenEhrUpdateVersion(Fixtures.Folder(), Coded("complete", "532"), audit);
        await TestClient.Create(handler).CreateContributionAsync(Fixtures.EhrId, contribution);

        handler.SingleRequest.Body.ShouldBe(SingleVersionJson(FolderVersion(Creation, precedingVersionUid: null) + "," + CompositionVersion));
    }

    [Fact]
    public void GivenAContribution_WhenMutatingItsVersions_ThenTheyAreReadOnly()
    {
        var audit = new OpenEhrUpdateAudit(Coded("creation", "249"), new PartySelf());
        var contribution = new OpenEhrNewContribution([new OpenEhrUpdateVersion(Fixtures.Composition(), Coded("complete", "532"), audit)], audit);

        (contribution.Versions as OpenEhrUpdateVersion[]).ShouldBeNull();
        var asList = (IList<OpenEhrUpdateVersion>)contribution.Versions;
        Should.Throw<NotSupportedException>(() => asList[0] = new OpenEhrUpdateVersion(Fixtures.Folder(), Coded("complete", "532"), audit));
        contribution.Versions.Single().Data.ShouldBeOfType<Composition>();
    }

    [Theory]
    [InlineData("changeType")]
    [InlineData("lifecycle")]
    public async Task GivenDeleteWhoseCodeIsChangedAfterConstruction_WhenCreateContribution_ThenRefusesWithoutSending(string code)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created);
        DvCodedText lifecycle = Coded("deleted", "523");
        var audit = new OpenEhrUpdateAudit(Coded("deleted", "523"), new PartySelf());
        OpenEhrNewContribution contribution = SingleVersion(OpenEhrUpdateVersion.Delete(Fixtures.DirectoryVersionUid, lifecycle, audit));

        if (code == "changeType")
        {
            audit.ChangeType.DefiningCode!.CodeString = "249";
        }
        else
        {
            lifecycle.DefiningCode!.CodeString = "532";
        }

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(
            () => TestClient.Create(handler).CreateContributionAsync(Fixtures.EhrId, contribution));

        exception.Message.ShouldStartWith(code == "changeType"
            ? "A delete's commit audit must have change type 523 (deleted) in the openehr terminology."
            : "A delete's lifecycle state must be 523 (deleted) in the openehr terminology.");
        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("changeType", "local")]
    [InlineData("changeType", null)]
    [InlineData("lifecycle", "OPENEHR")]
    [InlineData("lifecycle", null)]
    public void GivenDeleteCodedOutsideTheOpenEhrTerminology_WhenCreatingDeleteWithoutData_ThenThrowsForThatCode(string code, string? terminology)
    {
        DvCodedText lifecycle = Coded("deleted", "523");
        DvCodedText changeType = Coded("deleted", "523");
        DvCodedText moved = code == "changeType" ? changeType : lifecycle;
        moved.DefiningCode!.TerminologyId = terminology is null ? null : new TerminologyId { Value = terminology };

        ArgumentException exception = Should.Throw<ArgumentException>(
            () => OpenEhrUpdateVersion.Delete(Fixtures.DirectoryVersionUid, lifecycle, new OpenEhrUpdateAudit(changeType, new PartySelf())));

        exception.ParamName.ShouldBe(code == "changeType" ? "commitAudit" : "lifecycleState");
        exception.Message.ShouldStartWith(code == "changeType"
            ? "A delete's commit audit must have change type 523 (deleted) in the openehr terminology."
            : "A delete's lifecycle state must be 523 (deleted) in the openehr terminology.");
    }

    [Theory]
    [InlineData("changeType")]
    [InlineData("lifecycle")]
    public async Task GivenDeleteWhoseTerminologyIsChangedAfterConstruction_WhenCreateContribution_ThenRefusesWithoutSending(string code)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created);
        DvCodedText lifecycle = Coded("deleted", "523");
        var audit = new OpenEhrUpdateAudit(Coded("deleted", "523"), new PartySelf());
        OpenEhrNewContribution contribution = SingleVersion(OpenEhrUpdateVersion.Delete(Fixtures.DirectoryVersionUid, lifecycle, audit));

        (code == "changeType" ? audit.ChangeType : lifecycle).DefiningCode!.TerminologyId!.Value = "local";

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(
            () => TestClient.Create(handler).CreateContributionAsync(Fixtures.EhrId, contribution));

        exception.ParamName.ShouldBe("contribution");
        handler.Requests.ShouldBeEmpty();
    }

    private static string FolderVersion(string changeType, string? precedingVersionUid) =>
        "{"
        + (precedingVersionUid is null ? string.Empty : "\"preceding_version_uid\":{\"_type\":\"OBJECT_VERSION_ID\",\"value\":\"" + precedingVersionUid + "\"},")
        + "\"lifecycle_state\":" + Complete + ",\"data\":" + Fixtures.FolderJson
        + ",\"commit_audit\":{\"_type\":\"UPDATE_AUDIT\",\"change_type\":" + changeType + ",\"committer\":{\"_type\":\"PARTY_SELF\"}}}";

    private static OpenEhrNewContribution SingleVersion(OpenEhrUpdateVersion version)
        => new([version], new OpenEhrUpdateAudit(Coded("creation", "249"), new PartySelf()));

    private static string SingleVersionJson(string version) =>
        """{"versions":[""" + version + """],"audit":{"_type":"UPDATE_AUDIT","change_type":""" + Creation + ""","committer":{"_type":"PARTY_SELF"}}}""";

    private static OpenEhrNewContribution NewContribution() => new(
        [
            new OpenEhrUpdateVersion(
                Fixtures.Composition(),
                Coded("complete", "532"),
                new OpenEhrUpdateAudit(Coded("creation", "249"), new PartyIdentified { Name = "Dr Example" })),
            new OpenEhrUpdateVersion(
                Fixtures.EhrStatus(),
                Coded("complete", "532"),
                new OpenEhrUpdateAudit(Coded("modification", "251"), new PartySelf())
                {
                    SystemId = "client.example",
                    Description = new DvText { Value = "Mark queryable" },
                })
            {
                PrecedingVersionUid = Fixtures.EhrStatusVersionUid,
            },
        ],
        new OpenEhrUpdateAudit(Coded("creation", "249"), new PartySelf()));

    private static DvCodedText Coded(string value, string code) => new() { Value = value, DefiningCode = Fixtures.Code("openehr", code) };
}
