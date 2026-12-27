// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Text.Json;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using static Ignixa.OpenEhr.Web.Tests.ClientRoundTrip.SimplifiedFields;

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>
/// The simplified-format calls of the client against the real host: the Web Template, template examples, FLAT and STRUCTURED
/// compositions created, read and updated, a simplified contribution, and the server's warnings header. The C# snippets of the
/// "Simplified formats" section of <c>docs/site/src/content/docs/core-sdk/client.md</c> are verbatim excerpts of these tests;
/// change both together.
/// </summary>
public sealed class SimplifiedFormatRoundTripTests
{
    private const string TemplateId = ClientFixtures.EvaluationTemplateId;

    [Fact]
    public async Task GivenAnUploadedTemplate_WhenItsWebTemplateIsRead_ThenTheClientExposesTheServersJsonObject()
    {
        await using WebFactory factory = ClientHosts.SimplifiedFormats();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        const string templateId = TemplateId;
        await client.UploadTemplateAsync(ClientFixtures.EvaluationTemplate);

        OpenEhrResponse<JsonElement> webTemplate = await client.GetWebTemplateAsync(templateId);
        OpenEhrApiException unknown = await Should.ThrowAsync<OpenEhrApiException>(() => client.GetWebTemplateAsync(ClientFixtures.ObservationTemplateId));

        webTemplate.StatusCode.ShouldBe(HttpStatusCode.OK);
        webTemplate.MediaType.ShouldBe("application/openehr.wt+json");
        webTemplate.SdtWarnings.ShouldBeNull();
        webTemplate.Value.GetProperty("templateId").GetString().ShouldBe(templateId);
        webTemplate.Value.GetProperty("tree").GetProperty("rmType").GetString().ShouldBe("COMPOSITION");
        webTemplate.Value.GetProperty("tree").GetProperty("nodeId").GetString().ShouldBe("openEHR-EHR-COMPOSITION.minimal.v1");
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        unknown.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
    }

    [Theory]
    [InlineData(OpenEhrContentFormat.Json, "application/json")]
    [InlineData(OpenEhrContentFormat.Xml, "application/xml")]
    public async Task GivenAnUploadedTemplate_WhenItsCanonicalExampleIsRead_ThenItIsAnUnstoredCompositionOfTheTemplateInTheClientsFormat(
        OpenEhrContentFormat format, string mediaType)
    {
        await using WebFactory factory = ClientHosts.SimplifiedFormats();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = format == OpenEhrContentFormat.Json
            ? ClientHosts.Client(http, factory)
            : ClientHosts.XmlClient(http, factory, OpenEhrXmlNamespace.V2);
        await client.UploadTemplateAsync(ClientFixtures.EvaluationTemplate);

        OpenEhrResponse<Rm.Composition> example = await client.GetTemplateExampleAsync(TemplateId);

        example.StatusCode.ShouldBe(HttpStatusCode.OK);
        example.MediaType.ShouldBe(mediaType);
        example.Value.ArchetypeDetails.ShouldNotBeNull().TemplateId.ShouldNotBeNull().Value.ShouldBe(TemplateId);
        example.Value.ArchetypeNodeId.ShouldBe("openEHR-EHR-COMPOSITION.minimal.v1");
        example.Value.Category.ShouldNotBeNull().DefiningCode!.CodeString.ShouldBe("433");
        example.Value.Uid.ShouldBeNull();
    }

    [Theory]
    [InlineData(OpenEhrSimplifiedFormat.Flat, "application/openehr.wt.flat+json")]
    [InlineData(OpenEhrSimplifiedFormat.Structured, "application/openehr.wt.structured+json")]
    public async Task GivenAnUploadedTemplate_WhenItsSimplifiedExampleIsRead_ThenItIsInThatFormatAndNotStored(
        OpenEhrSimplifiedFormat format, string mediaType)
    {
        await using WebFactory factory = ClientHosts.SimplifiedFormats();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        await client.UploadTemplateAsync(ClientFixtures.EvaluationTemplate);

        OpenEhrResponse<OpenEhrSimplifiedComposition> example = await client.GetTemplateExampleAsync(TemplateId, format);

        example.StatusCode.ShouldBe(HttpStatusCode.OK);
        example.MediaType.ShouldBe(mediaType);
        example.SdtWarnings.ShouldBeNull();
        example.Value.Format.ShouldBe(format);
        ComposerName(example.Value).ShouldBe("Example composer");
        Uid(example.Value).ShouldBeNull();
    }

    [Theory]
    [InlineData(OpenEhrSimplifiedFormat.Flat, "application/openehr.wt.flat+json")]
    [InlineData(OpenEhrSimplifiedFormat.Structured, "application/openehr.wt.structured+json")]
    public async Task GivenTheTemplatesExample_WhenCreatedReadAndUpdatedInASimplifiedFormat_ThenEachAnswerIsInThatFormatAndFollowsTheVersions(
        OpenEhrSimplifiedFormat format, string mediaType)
    {
        await using WebFactory factory = ClientHosts.SimplifiedFormats();
        var recorder = new RecordingHandler();
        using HttpClient http = factory.CreateDefaultClient(recorder);
        OpenEhrClient client = ClientHosts.Client(http, factory);
        const string templateId = TemplateId;
        await client.UploadTemplateAsync(ClientFixtures.EvaluationTemplate);
        string ehrId = (await client.CreateEhrAsync()).ETag!;

        OpenEhrResponse<JsonElement> webTemplate = await client.GetWebTemplateAsync(templateId);
        OpenEhrSimplifiedComposition example = (await client.GetTemplateExampleAsync(templateId, format)).Value;
        OpenEhrWriteResponse<OpenEhrSimplifiedComposition> created = await client.CreateSimplifiedCompositionAsync(
            ehrId, templateId, example, returnPreference: OpenEhrReturn.Representation);
        string versionUid = created.ETag!;                                      // {object_id}::{system}::1
        string versionedObjectUid = versionUid[..versionUid.IndexOf("::", StringComparison.Ordinal)];

        OpenEhrResponse<OpenEhrSimplifiedComposition?> read = await client.GetSimplifiedCompositionAsync(ehrId, versionedObjectUid, format);
        string json = read.Value!.ToJsonString().Replace("Example composer", "Dr. Revised", StringComparison.Ordinal);
        OpenEhrSimplifiedComposition revised = OpenEhrSimplifiedComposition.FromJson(format, json);
        OpenEhrWriteResponse<OpenEhrSimplifiedComposition> updated = await client.UpdateSimplifiedCompositionAsync(
            ehrId, versionedObjectUid, read.ETag!, templateId, revised, returnPreference: OpenEhrReturn.Representation);

        OpenEhrWriteResponse<OpenEhrSimplifiedComposition> minimal = await client.CreateSimplifiedCompositionAsync(ehrId, templateId, example);
        string minimalObjectUid = ClientFixtures.ObjectIdOf(minimal.ETag!);
        OpenEhrWriteResponse<OpenEhrSimplifiedComposition> minimalUpdate = await client.UpdateSimplifiedCompositionAsync(
            ehrId, minimalObjectUid, minimal.ETag!, templateId, example);
        OpenEhrResponse<OpenEhrSimplifiedComposition?> firstVersion = await client.GetSimplifiedCompositionAsync(ehrId, versionUid, format);

        RecordingHandler.Written[] posts = [.. recorder.Writes.Where(write => write.Method == HttpMethod.Post && write.Uri.AbsolutePath.EndsWith("/composition", StringComparison.Ordinal))];
        posts.Length.ShouldBe(2);
        posts.ShouldAllBe(write => write.MediaType == mediaType && write.Body == example.ToJsonString());
        RecordingHandler.Written put = recorder.Single(HttpMethod.Put, $"/composition/{versionedObjectUid}");
        put.MediaType.ShouldBe(mediaType);
        put.Body.ShouldBe(revised.ToJsonString());

        webTemplate.Value.GetProperty("templateId").GetString().ShouldBe(templateId);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        created.MediaType.ShouldBe(mediaType);
        created.Location.ShouldNotBeNull();
        created.SdtWarnings.ShouldBeNull();
        created.Identifier.ShouldBeNull();
        OpenEhrSimplifiedComposition representation = created.Representation.ShouldNotBeNull();
        representation.Format.ShouldBe(format);
        Uid(representation).ShouldBe(versionUid);
        versionUid.ShouldEndWith("::1");
        ComposerName(representation).ShouldBe("Example composer");

        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        read.MediaType.ShouldBe(mediaType);
        read.ETag.ShouldBe(versionUid);
        Uid(read.Value.ShouldNotBeNull()).ShouldBe(versionUid);

        updated.StatusCode.ShouldBe(HttpStatusCode.OK);
        updated.MediaType.ShouldBe(mediaType);
        updated.ETag.ShouldBe(versionUid[..^1] + "2");
        Uid(updated.Representation.ShouldNotBeNull()).ShouldBe(updated.ETag);
        ComposerName(updated.Representation).ShouldBe("Dr. Revised");

        minimal.StatusCode.ShouldBe(HttpStatusCode.Created);
        minimal.MediaType.ShouldBeNull();
        minimal.Representation.ShouldBeNull();
        minimal.Identifier.ShouldBeNull();
        minimal.ETag.ShouldEndWith("::1");
        minimalUpdate.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        minimalUpdate.Representation.ShouldBeNull();
        minimalUpdate.ETag.ShouldBe(minimal.ETag![..^1] + "2");

        firstVersion.ETag.ShouldBe(versionUid);
        ComposerName(firstVersion.Value.ShouldNotBeNull()).ShouldBe("Example composer");
    }

    [Theory]
    [InlineData(OpenEhrSimplifiedFormat.Flat, "application/openehr.wt.flat+json")]
    [InlineData(OpenEhrSimplifiedFormat.Structured, "application/openehr.wt.structured+json")]
    public async Task GivenASimplifiedContributionThatCreatesUpdatesAndDeletes_WhenCommitted_ThenEachVersionIsStoredAndTheDeletedOneReadsAsNull(
        OpenEhrSimplifiedFormat format, string mediaType)
    {
        await using WebFactory factory = ClientHosts.SimplifiedFormats();
        var recorder = new RecordingHandler();
        using HttpClient http = factory.CreateDefaultClient(recorder);
        OpenEhrClient client = ClientHosts.Client(http, factory);
        const string templateId = TemplateId;
        await client.UploadTemplateAsync(ClientFixtures.EvaluationTemplate);
        string ehrId = (await client.CreateEhrAsync()).ETag!;
        OpenEhrSimplifiedComposition example = (await client.GetTemplateExampleAsync(templateId, format)).Value;
        string toUpdate = (await client.CreateSimplifiedCompositionAsync(ehrId, templateId, example)).ETag!;
        string toDelete = (await client.CreateSimplifiedCompositionAsync(ehrId, templateId, example)).ETag!;
        OpenEhrSimplifiedComposition revised = WithComposerName(example, "Dr. Revised");

        var contribution = new OpenEhrNewSimplifiedContribution(
            format,
            [
                new OpenEhrSimplifiedVersion(example, Code("complete", "532"), Audit("creation", "249")),
                new OpenEhrSimplifiedVersion(revised, Code("complete", "532"), Audit("modification", "251")) { PrecedingVersionUid = toUpdate },
                OpenEhrSimplifiedVersion.Delete(toDelete, Code("deleted", "523"), Audit("deleted", "523")),
            ],
            Audit("creation", "249"));
        OpenEhrWriteResponse<Contribution> committed = await client.CreateSimplifiedContributionAsync(
            ehrId, templateId, contribution, OpenEhrReturn.Representation);

        OpenEhrResponse<OpenEhrSimplifiedComposition?> deleted = await client.GetSimplifiedCompositionAsync(
            ehrId, ClientFixtures.ObjectIdOf(toDelete), format);
        OpenEhrResponse<OpenEhrSimplifiedComposition?> updated = await client.GetSimplifiedCompositionAsync(
            ehrId, ClientFixtures.ObjectIdOf(toUpdate), format);

        RecordingHandler.Written write = recorder.Single(HttpMethod.Post, "/contribution");
        write.MediaType.ShouldBe(mediaType);
        write.Body.ShouldContain("\"data\":" + example.ToJsonString());
        committed.StatusCode.ShouldBe(HttpStatusCode.Created);
        committed.MediaType.ShouldBe("application/json");
        string[] versions = [.. committed.Representation.ShouldNotBeNull().Versions.ShouldNotBeNull().Select(reference => reference.Id!.Value!)];
        versions.Length.ShouldBe(3);
        versions[0].ShouldEndWith("::1");
        versions[1].ShouldBe(toUpdate[..^1] + "2");
        versions[2].ShouldBe(toDelete[..^1] + "2");
        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        deleted.Value.ShouldBeNull();
        deleted.SdtWarnings.ShouldBeNull();
        updated.ETag.ShouldBe(versions[1]);
        ComposerName(updated.Value.ShouldNotBeNull()).ShouldBe("Dr. Revised");
        Uid((await client.GetSimplifiedCompositionAsync(ehrId, versions[0], format)).Value.ShouldNotBeNull()).ShouldBe(versions[0]);
    }

    [Fact]
    public async Task GivenAFlatCompositionWithoutAStartTime_WhenCreated_ThenTheDefaultedTimeWarningIsSurfaced()
    {
        await using WebFactory factory = ClientHosts.SimplifiedFormats();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        const string templateId = TemplateId;
        await client.UploadTemplateAsync(ClientFixtures.EvaluationTemplate);
        string ehrId = (await client.CreateEhrAsync()).ETag!;
        OpenEhrSimplifiedComposition example = (await client.GetTemplateExampleAsync(templateId, OpenEhrSimplifiedFormat.Flat)).Value;
        OpenEhrSimplifiedComposition withoutStartTime = WithoutFlatField(example, "context/start_time");

        OpenEhrWriteResponse<OpenEhrSimplifiedComposition> created = await client.CreateSimplifiedCompositionAsync(ehrId, templateId, withoutStartTime);
        long defaulted = created.SdtWarnings?.GetCount(OpenEhrSdtWarningCodes.DefaultedTime) ?? 0;   // 1: the server supplied the start time

        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        defaulted.ShouldBe(1);
        created.SdtWarnings.ShouldNotBeNull().Warnings.ShouldBe([new OpenEhrSdtWarning(OpenEhrSdtWarningCodes.DefaultedTime, 1)]);
    }

    [Fact]
    public async Task GivenATemplateWithADuplicateTermBinding_WhenACompositionIsReadAsFlatAndCanonically_ThenOnlyTheFlatReadReportsTheWarning()
    {
        const string duplicateBinding = """
            <term_bindings terminology="SNOMED-CT">
              <items code="at0000"><value><terminology_id><value>SNOMED-CT</value></terminology_id><code_string>12345</code_string></value></items>
              <items code="at0000"><value><terminology_id><value>SNOMED-CT</value></terminology_id><code_string>67890</code_string></value></items>
            </term_bindings>
            """;
        await using WebFactory factory = ClientHosts.SimplifiedFormats();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        await client.UploadTemplateAsync(
            ClientFixtures.EvaluationTemplate.Replace("</definition>", duplicateBinding + "</definition>", StringComparison.Ordinal));
        string ehrId = (await client.CreateEhrAsync()).ETag!;
        string uid = (await client.CreateCompositionAsync(ehrId, ClientFixtures.Evaluation)).ETag!;

        OpenEhrResponse<OpenEhrSimplifiedComposition?> flat = await client.GetSimplifiedCompositionAsync(ehrId, uid, OpenEhrSimplifiedFormat.Flat);
        OpenEhrResponse<Rm.Composition?> canonical = await client.GetCompositionAsync(ehrId, uid);

        flat.SdtWarnings.ShouldNotBeNull().Warnings.ShouldBe([new OpenEhrSdtWarning(OpenEhrSdtWarningCodes.DuplicateTermBinding, 1)]);
        canonical.SdtWarnings.ShouldBeNull();
    }

    private static OpenEhrUpdateAudit Audit(string changeType, string code) => new(Code(changeType, code), new PartySelf());

    private static DvCodedText Code(string value, string code) => new()
    {
        Value = value,
        DefiningCode = new CodePhrase { TerminologyId = new TerminologyId { Value = "openehr" }, CodeString = code },
    };
}
