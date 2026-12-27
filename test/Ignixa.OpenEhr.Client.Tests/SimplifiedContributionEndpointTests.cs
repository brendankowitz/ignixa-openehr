// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Client.Tests.TestSupport;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Client.Tests;

public sealed class SimplifiedContributionEndpointTests
{
    private const string EhrPath = "https://ehr.example.org/openehr/v1/ehr/7d44b88c-4199-4bad-97dc-d78268e01398";

    private const string TemplateId = "Vital Signs.v1";

    private const string ContributionUid = "0f9b1c6e-1d3a-4c55-9b2f-3a1f0c2d4e5f";

    private const string Complete =
        """{"_type":"DV_CODED_TEXT","value":"complete","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"532"}}""";

    private const string Creation =
        """{"_type":"DV_CODED_TEXT","value":"creation","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"249"}}""";

    private const string Modification =
        """{"_type":"DV_CODED_TEXT","value":"modification","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"251"}}""";

    private const string Deleted =
        """{"_type":"DV_CODED_TEXT","value":"deleted","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"523"}}""";

    private const string ContributionJson =
        """{"_type":"CONTRIBUTION","uid":{"_type":"HIER_OBJECT_ID","value":"0f9b1c6e-1d3a-4c55-9b2f-3a1f0c2d4e5f"},"versions":[{"_type":"OBJECT_REF","namespace":"local","type":"COMPOSITION","id":{"_type":"OBJECT_VERSION_ID","value":"8849182c-82ad-4088-a07f-48ead4180515::openEHRSys.example.com::1"}}],"audit":{"_type":"AUDIT_DETAILS","system_id":"openEHRSys.example.com","time_committed":{"_type":"DV_DATE_TIME","value":"2024-01-15T10:30:00Z"},"change_type":"""
        + Creation + ""","committer":{"_type":"PARTY_SELF"}}}""";

    // The simplified data is embedded as the caller's JSON text, byte for byte, not as a string.
    private const string FlatData = "{ \"vitals/language|code\" : \"en\" }";

    private const string ExpectedFlatContribution =
        """{"versions":[{"lifecycle_state":""" + Complete + ""","data":""" + FlatData
        + ""","commit_audit":{"_type":"UPDATE_AUDIT","change_type":""" + Creation + ""","committer":{"_type":"PARTY_IDENTIFIED","name":"Dr Example"}}},"""
        + """{"preceding_version_uid":{"_type":"OBJECT_VERSION_ID","value":"8849182c-82ad-4088-a07f-48ead4180515::openEHRSys.example.com::1"},"lifecycle_state":""" + Complete
        + ""","data":""" + SimplifiedCompositionEndpointTests.FlatJson
        + ""","commit_audit":{"_type":"UPDATE_AUDIT","system_id":"client.example","change_type":""" + Modification
        + ""","description":{"_type":"DV_TEXT","value":"Amend"},"committer":{"_type":"PARTY_SELF"}}},"""
        + """{"preceding_version_uid":{"_type":"OBJECT_VERSION_ID","value":"8849182c-82ad-4088-a07f-48ead4180515::openEHRSys.example.com::2"},"lifecycle_state":""" + Deleted
        + ""","commit_audit":{"_type":"UPDATE_AUDIT","change_type":""" + Deleted + ""","committer":{"_type":"PARTY_SELF"}}}],"audit":{"_type":"UPDATE_AUDIT","change_type":"""
        + Creation + ""","committer":{"_type":"PARTY_SELF"}}}""";

    [Fact]
    public async Task GivenCreateUpdateAndDelete_WhenCreateSimplifiedContribution_ThenPostsTheEnvelopeWithTheDataEmbeddedAsJson()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, configure: r =>
        {
            r.Headers.Location = new Uri($"{EhrPath}/contribution/{ContributionUid}");
            r.Headers.TryAddWithoutValidation("ETag", "\"" + ContributionUid + "\"");
            r.Headers.TryAddWithoutValidation("OpenEhr-Sdt-Warnings", "context-overridden=1");
        });

        OpenEhrWriteResponse<Contribution> response = await TestClient.Create(handler).CreateSimplifiedContributionAsync(Fixtures.EhrId, TemplateId, FlatContribution());

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("POST");
        request.Uri.ShouldBe($"{EhrPath}/contribution");
        request.Header("Content-Type").ShouldBe(SimplifiedCompositionEndpointTests.FlatType);
        request.Header("Accept").ShouldBe("application/json");
        request.Header("Prefer").ShouldBe("return=minimal");
        request.Header("openehr-template-id").ShouldBe(TemplateId);
        request.Header("openEHR-TEMPLATE_ID").ShouldBeNull();
        request.Body.ShouldBe(ExpectedFlatContribution);
        response.ETag.ShouldBe(ContributionUid);
        response.Location.ShouldBe(new Uri($"{EhrPath}/contribution/{ContributionUid}"));
        response.SdtWarnings.ShouldNotBeNull().GetCount("context-overridden").ShouldBe(1);
    }

    [Fact]
    public async Task GivenStructuredData_WhenCreateSimplifiedContribution_ThenTheContentTypeIsStructured()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created);
        var contribution = new OpenEhrNewSimplifiedContribution(
            OpenEhrSimplifiedFormat.Structured,
            [new OpenEhrSimplifiedVersion(Structured(), Coded("complete", "532"), Audit("creation", "249"))],
            Audit("creation", "249"));

        await TestClient.Create(handler).CreateSimplifiedContributionAsync(Fixtures.EhrId, TemplateId, contribution);

        handler.SingleRequest.Header("Content-Type").ShouldBe(SimplifiedCompositionEndpointTests.StructuredType);
        handler.SingleRequest.Body.ShouldNotBeNull().ShouldContain("\"data\":" + SimplifiedCompositionEndpointTests.StructuredJson + ",", Case.Sensitive);
    }

    [Fact]
    public async Task GivenRepresentation_WhenCreateSimplifiedContribution_ThenReadsTheVersionReferences()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, ContributionJson);

        OpenEhrWriteResponse<Contribution> response = await TestClient.Create(handler).CreateSimplifiedContributionAsync(
            Fixtures.EhrId, TemplateId, FlatContribution(), OpenEhrReturn.Representation);

        handler.SingleRequest.Header("Accept").ShouldBe("application/json");
        handler.SingleRequest.Header("Prefer").ShouldBe("return=representation");
        response.Representation.ShouldNotBeNull().Versions.ShouldNotBeNull().ShouldHaveSingleItem().Type.ShouldBe("COMPOSITION");
    }

    [Fact]
    public async Task GivenXmlFormatAndRepresentation_WhenCreateSimplifiedContribution_ThenTheContributionFollowsTheFormat()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, ContributionJson);

        OpenEhrWriteResponse<Contribution> response = await TestClient.CreateXml(handler).CreateSimplifiedContributionAsync(
            Fixtures.EhrId, TemplateId, FlatContribution(), OpenEhrReturn.Representation);

        handler.SingleRequest.Header("Accept").ShouldBe("application/xml, application/json;q=0.1");
        handler.SingleRequest.Header("Content-Type").ShouldBe(SimplifiedCompositionEndpointTests.FlatType);
        response.Representation.ShouldNotBeNull().Uid.ShouldNotBeNull().Value.ShouldBe(ContributionUid);
    }

    [Fact]
    public async Task GivenIdentifier_WhenCreateSimplifiedContribution_ThenReadsTheUid()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, $$"""{"uid":"{{ContributionUid}}"}""");

        OpenEhrWriteResponse<Contribution> response = await TestClient.Create(handler).CreateSimplifiedContributionAsync(
            Fixtures.EhrId, TemplateId, FlatContribution(), OpenEhrReturn.Identifier);

        response.Identifier.ShouldBe(ContributionUid);
    }

    [Theory]
    [MemberData(nameof(SimplifiedCompositionEndpointTests.RefusedTemplateIds), MemberType = typeof(SimplifiedCompositionEndpointTests))]
    [InlineData("caf\u00e9")]
    public async Task GivenATemplateIdTheHeaderCannotCarry_WhenCreateSimplifiedContribution_ThenRefusesWithoutSending(string templateId)
    {
        var handler = new FakeHttpMessageHandler();

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(
            () => TestClient.Create(handler).CreateSimplifiedContributionAsync(Fixtures.EhrId, templateId, FlatContribution()));

        exception.ParamName.ShouldBe("templateId");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAnUnprocessableVersion_WhenCreateSimplifiedContribution_ThenRejectedAs400WithItsErrors()
    {
        var handler = new FakeHttpMessageHandler().Respond(
            HttpStatusCode.BadRequest,
            """{"message":"The request content is not acceptable openEHR content.","code":400,"errors":[{"_type":"DV_CODED_TEXT","value":"versions[0]: A field the template requires is missing. (missing-required)","defining_code":{"terminology_id":{"value":"local"},"code_string":"400"}}]}""",
            "application/json; charset=utf-8");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).CreateSimplifiedContributionAsync(Fixtures.EhrId, TemplateId, FlatContribution()));

        exception.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
        exception.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        exception.ServerMessage.ShouldBe("The request content is not acceptable openEHR content.");
        exception.Code.ShouldBe(400);
        exception.Errors.ShouldBe([new OpenEhrErrorDetail("versions[0]: A field the template requires is missing. (missing-required)", "400")]);
        exception.Message.ShouldNotContain("vitals");
    }

    [Fact]
    public void GivenDataInAnotherFormat_WhenCreatingASimplifiedContribution_ThenRefusesSoNothingCanBeSent()
    {
        ArgumentException exception = Should.Throw<ArgumentException>(() => new OpenEhrNewSimplifiedContribution(
            OpenEhrSimplifiedFormat.Flat,
            [
                new OpenEhrSimplifiedVersion(Flat(SimplifiedCompositionEndpointTests.FlatJson), Coded("complete", "532"), Audit("creation", "249")),
                new OpenEhrSimplifiedVersion(Structured(), Coded("complete", "532"), Audit("creation", "249")),
            ],
            Audit("creation", "249")));

        exception.ParamName.ShouldBe("versions");
        exception.Message.ShouldStartWith("Every version's data must be in the contribution's format.");
        exception.Message.ShouldNotContain("vitals");
    }

    [Fact]
    public void GivenNoVersionsOrANullVersion_WhenCreatingASimplifiedContribution_ThenThrowsForVersions()
    {
        Should.Throw<ArgumentException>(() => new OpenEhrNewSimplifiedContribution(OpenEhrSimplifiedFormat.Flat, [], Audit("creation", "249")))
            .ParamName.ShouldBe("versions");
        Should.Throw<ArgumentException>(() => new OpenEhrNewSimplifiedContribution(OpenEhrSimplifiedFormat.Flat, [null!], Audit("creation", "249")))
            .ParamName.ShouldBe("versions");
    }

    [Fact]
    public void GivenAnUndefinedFormat_WhenCreatingASimplifiedContribution_ThenThrowsForFormat()
    {
        ArgumentOutOfRangeException exception = Should.Throw<ArgumentOutOfRangeException>(() => new OpenEhrNewSimplifiedContribution(
            (OpenEhrSimplifiedFormat)5,
            [new OpenEhrSimplifiedVersion(Flat(SimplifiedCompositionEndpointTests.FlatJson), Coded("complete", "532"), Audit("creation", "249"))],
            Audit("creation", "249")));

        exception.ParamName.ShouldBe("format");
    }

    [Fact]
    public void GivenOnlyDeletes_WhenCreatingASimplifiedContribution_ThenAnyFormatIsAccepted()
    {
        var contribution = new OpenEhrNewSimplifiedContribution(
            OpenEhrSimplifiedFormat.Structured,
            [OpenEhrSimplifiedVersion.Delete(Fixtures.CompositionVersionUid, Coded("deleted", "523"), Audit("deleted", "523"))],
            Audit("deleted", "523"));

        contribution.Format.ShouldBe(OpenEhrSimplifiedFormat.Structured);
        contribution.Versions.ShouldHaveSingleItem().Data.ShouldBeNull();
    }

    [Fact]
    public async Task GivenTheCallersArrayChangedAfterConstruction_WhenCreateSimplifiedContribution_ThenOnlyTheCheckedVersionsAreWritten()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created);
        OpenEhrSimplifiedVersion[] callers =
        [
            new OpenEhrSimplifiedVersion(Flat(FlatData), Coded("complete", "532"), Audit("creation", "249")),
        ];
        var contribution = new OpenEhrNewSimplifiedContribution(OpenEhrSimplifiedFormat.Flat, callers, Audit("creation", "249"));

        callers[0] = new OpenEhrSimplifiedVersion(Structured(), Coded("complete", "532"), Audit("creation", "249"));
        await TestClient.Create(handler).CreateSimplifiedContributionAsync(Fixtures.EhrId, TemplateId, contribution);

        handler.SingleRequest.Body.ShouldNotBeNull().ShouldContain("\"data\":" + FlatData + ",", Case.Sensitive);
        (contribution.Versions as OpenEhrSimplifiedVersion[]).ShouldBeNull();
        Should.Throw<NotSupportedException>(() => ((IList<OpenEhrSimplifiedVersion>)contribution.Versions)[0] = callers[0]);
    }

    [Fact]
    public void GivenAVersion_WhenMade_ThenItKeepsItsParts()
    {
        OpenEhrSimplifiedComposition data = Flat(FlatData);
        DvCodedText lifecycle = Coded("complete", "532");
        OpenEhrUpdateAudit audit = Audit("modification", "251");

        var version = new OpenEhrSimplifiedVersion(data, lifecycle, audit) { PrecedingVersionUid = Fixtures.CompositionVersionUid };

        version.Data.ShouldBeSameAs(data);
        version.LifecycleState.ShouldBeSameAs(lifecycle);
        version.CommitAudit.ShouldBeSameAs(audit);
        version.PrecedingVersionUid.ShouldBe(Fixtures.CompositionVersionUid);
    }

    [Fact]
    public void GivenAMalformedPrecedingVersionUid_WhenMakingAVersion_ThenThrows()
    {
        Should.Throw<ArgumentException>(() => new OpenEhrSimplifiedVersion(Flat(FlatData), Coded("complete", "532"), Audit("modification", "251"))
        {
            PrecedingVersionUid = "not-a-version",
        }).ParamName.ShouldBe("value");
        Should.Throw<ArgumentException>(() => OpenEhrSimplifiedVersion.Delete("not-a-version", Coded("deleted", "523"), Audit("deleted", "523")))
            .ParamName.ShouldBe("precedingVersionUid");
    }

    [Fact]
    public void GivenNullData_WhenMakingAVersion_ThenThrows()
    {
        Should.Throw<ArgumentNullException>(() => new OpenEhrSimplifiedVersion(null!, Coded("complete", "532"), Audit("creation", "249")))
            .ParamName.ShouldBe("data");
    }

    [Theory]
    [InlineData("changeType", "251", "openehr")]
    [InlineData("changeType", "523", "local")]
    [InlineData("lifecycle", "532", "openehr")]
    [InlineData("lifecycle", "523", "openEHR")]
    public void GivenADeleteNotCodedOpenEhr523_WhenMakingADelete_ThenThrowsForThatCode(string which, string code, string terminology)
    {
        DvCodedText lifecycle = Coded("deleted", "523");
        DvCodedText changeType = Coded("deleted", "523");
        CodePhrase changed = (which == "changeType" ? changeType : lifecycle).DefiningCode!;
        changed.CodeString = code;
        changed.TerminologyId = new TerminologyId { Value = terminology };

        ArgumentException exception = Should.Throw<ArgumentException>(
            () => OpenEhrSimplifiedVersion.Delete(Fixtures.CompositionVersionUid, lifecycle, new OpenEhrUpdateAudit(changeType, new PartySelf())));

        exception.ParamName.ShouldBe(which == "changeType" ? "commitAudit" : "lifecycleState");
        exception.Message.ShouldStartWith(which == "changeType"
            ? "A delete's commit audit must have change type 523 (deleted) in the openehr terminology."
            : "A delete's lifecycle state must be 523 (deleted) in the openehr terminology.");
    }

    [Theory]
    [InlineData("changeType", "code")]
    [InlineData("changeType", "terminology")]
    [InlineData("lifecycle", "code")]
    [InlineData("lifecycle", "terminology")]
    public async Task GivenADeleteChangedAfterConstruction_WhenCreateSimplifiedContribution_ThenRefusesWithoutSending(string which, string part)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created);
        DvCodedText lifecycle = Coded("deleted", "523");
        OpenEhrUpdateAudit audit = Audit("deleted", "523");
        var contribution = new OpenEhrNewSimplifiedContribution(
            OpenEhrSimplifiedFormat.Flat, [OpenEhrSimplifiedVersion.Delete(Fixtures.CompositionVersionUid, lifecycle, audit)], Audit("deleted", "523"));

        CodePhrase changed = (which == "changeType" ? audit.ChangeType : lifecycle).DefiningCode!;
        if (part == "code")
        {
            changed.CodeString = "249";
        }
        else
        {
            changed.TerminologyId!.Value = "local";
        }

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(
            () => TestClient.Create(handler).CreateSimplifiedContributionAsync(Fixtures.EhrId, TemplateId, contribution));

        exception.ParamName.ShouldBe("contribution");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public void GivenANullContribution_WhenCreateSimplifiedContribution_ThenThrowsWithoutSending()
    {
        var handler = new FakeHttpMessageHandler();

        Should.Throw<ArgumentNullException>(() => TestClient.Create(handler).CreateSimplifiedContributionAsync(Fixtures.EhrId, TemplateId, null!))
            .ParamName.ShouldBe("contribution");
        handler.Requests.ShouldBeEmpty();
    }

    private static OpenEhrNewSimplifiedContribution FlatContribution() => new(
        OpenEhrSimplifiedFormat.Flat,
        [
            new OpenEhrSimplifiedVersion(Flat(FlatData), Coded("complete", "532"), new OpenEhrUpdateAudit(Coded("creation", "249"), new PartyIdentified { Name = "Dr Example" })),
            new OpenEhrSimplifiedVersion(
                Flat(SimplifiedCompositionEndpointTests.FlatJson),
                Coded("complete", "532"),
                new OpenEhrUpdateAudit(Coded("modification", "251"), new PartySelf()) { SystemId = "client.example", Description = new DvText { Value = "Amend" } })
            {
                PrecedingVersionUid = Fixtures.CompositionVersionUid,
            },
            OpenEhrSimplifiedVersion.Delete(Fixtures.NextCompositionVersionUid, Coded("deleted", "523"), Audit("deleted", "523")),
        ],
        Audit("creation", "249"));

    private static OpenEhrSimplifiedComposition Flat(string json) => OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Flat, json);

    private static OpenEhrSimplifiedComposition Structured()
        => OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Structured, SimplifiedCompositionEndpointTests.StructuredJson);

    private static OpenEhrUpdateAudit Audit(string value, string code) => new(Coded(value, code), new PartySelf());

    private static DvCodedText Coded(string value, string code) => new() { Value = value, DefiningCode = Fixtures.Code("openehr", code) };
}
