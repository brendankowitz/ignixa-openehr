// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Text;
using System.Text.Json;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// <c>/definition/template/adl1.4</c> through the real Web composition on the InMemory store (ITS-REST 1.1.0 definition
/// API, specifications-ITS-REST commit 9d25ea783f790512e05f908ef743626b4f7e8d2c).
/// </summary>
public sealed class DefinitionEndpointsTests
{
    private const string Evaluation = "minimal_evaluation.opt";

    [Theory]
    [InlineData("/openehr/v1")]
    [InlineData("/tenant/1/openehr/v1")]
    public async Task GivenAnOpt_WhenUploadedWithoutPrefer_Then201WithTheLocationUnderTheRequestBaseAndNoBody(string basePath)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.UploadAsync(basePath, Templates.Bytes(Evaluation));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe($"{basePath}/definition/template/adl1.4/{Templates.MinimalEvaluationId}");
        (await response.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();
        response.Headers.Contains("Preference-Applied").ShouldBeFalse();
        response.Headers.ETag.ShouldBeNull();
    }

    [Fact]
    public async Task GivenAnOptWithATemplateIdThatNeedsEscaping_WhenUploaded_ThenTheLocationIsOneEncodedSegmentThatResolves()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        byte[] body = Encoding.UTF8.GetBytes(Templates.Text(Evaluation).Replace(Templates.MinimalEvaluationId, "Vital Signs?#v1", StringComparison.Ordinal));

        using HttpResponseMessage response = await client.UploadAsync("/openehr/v1", body);
        using HttpResponseMessage read = await client.GetAsync(response.Headers.Location);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe("/openehr/v1/definition/template/adl1.4/Vital%20Signs%3F%23v1");
        read.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GivenPreferMinimal_WhenUploaded_ThenNoBodyAndThePreferenceIsConfirmed()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.UploadAsync("/openehr/v1", Templates.Bytes(Evaluation), prefer: "return=minimal");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await response.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();
        response.Headers.GetValues("Preference-Applied").ShouldBe(["return=minimal"]);
    }

    [Fact]
    public async Task GivenPreferIdentifier_WhenUploaded_ThenTheBodyIsTheTemplateIdAsJson()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.UploadAsync("/openehr/v1", Templates.Bytes(Evaluation), prefer: "respond-async, return=identifier");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/json");
        (await response.Content.ReadAsStringAsync()).ShouldBe($$"""{"template_id":"{{Templates.MinimalEvaluationId}}"}""");
        response.Headers.GetValues("Preference-Applied").ShouldBe(["return=identifier"]);
        response.Headers.Location.ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenPreferRepresentation_WhenUploaded_ThenTheBodyIsTheOptAsUploaded()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.UploadAsync("/openehr/v1", Templates.Bytes(Evaluation), prefer: "return=representation");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/xml");
        response.Content.Headers.ContentType.CharSet.ShouldBe("utf-8");
        (await response.Content.ReadAsByteArrayAsync()).ShouldBe(Templates.Bytes(Evaluation));
        response.Headers.GetValues("Preference-Applied").ShouldBe(["return=representation"]);
    }

    [Theory]
    [InlineData("return=representation", "application/json")]
    [InlineData("return=identifier", "application/xml")]
    public async Task GivenAPreferredBodyTheAcceptHeaderRefuses_WhenUploaded_Then406AndNothingIsStored(string prefer, string accept)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.UploadAsync("/openehr/v1", Templates.Bytes(Evaluation), prefer: prefer, accept: accept);
        using HttpResponseMessage read = await client.GetTemplateAsync("/openehr/v1", Templates.MinimalEvaluationId);

        await response.ShouldBeOpenEhrErrorAsync(406);
        read.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<!-- revised -->")]
    public async Task GivenTheDefaultHost_WhenATakenTemplateIdIsUploadedAgain_Then409AndTheOriginalIsKept(string revision)
    {
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 17, 9, 30, 0, TimeSpan.Zero));
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithContainer(clock.Register);
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage first = await client.UploadAsync("/openehr/v1", Templates.Bytes(Evaluation));
        clock.Now = clock.Now.AddMinutes(5);
        byte[] again = revision.Length == 0 ? Templates.Bytes(Evaluation) : Encoding.UTF8.GetBytes(Templates.Text(Evaluation) + revision);

        using HttpResponseMessage second = await client.UploadAsync("/openehr/v1", again);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await second.ShouldBeOpenEhrErrorAsync(409)).ShouldBe("A template with this template id already exists in the tenant.");
        second.Headers.Location.ShouldBeNull();
        using HttpResponseMessage read = await client.GetTemplateAsync("/openehr/v1", Templates.MinimalEvaluationId);
        (await read.Content.ReadAsByteArrayAsync()).ShouldBe(Templates.Bytes(Evaluation));
        using HttpResponseMessage listed = await client.ListTemplatesAsync("/openehr/v1");
        using JsonDocument document = await listed.ReadJsonAsync();
        document.RootElement.EnumerateArray().ShouldHaveSingleItem().GetProperty("created_timestamp").GetString().ShouldBe("2026-12-17T09:30:00.000Z");
    }

    [Fact]
    public async Task GivenTheReplaceUnreferencedPolicy_WhenTheSameOptIsUploadedAgain_Then201AndTheStoredTemplateIsUnchanged()
    {
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 17, 9, 30, 0, TimeSpan.Zero));
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithSetting("OpenEhr:Application:TemplateUpload:Reupload", "ReplaceUnreferenced")
            .WithContainer(clock.Register);
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage first = await client.UploadAsync("/openehr/v1", Templates.Bytes(Evaluation));
        clock.Now = clock.Now.AddMinutes(5);

        using HttpResponseMessage second = await client.UploadAsync("/openehr/v1", Templates.Bytes(Evaluation));

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        second.StatusCode.ShouldBe(HttpStatusCode.Created);
        using HttpResponseMessage read = await client.GetTemplateAsync("/openehr/v1", Templates.MinimalEvaluationId);
        (await read.Content.ReadAsByteArrayAsync()).ShouldBe(Templates.Bytes(Evaluation));
        using HttpResponseMessage listed = await client.ListTemplatesAsync("/openehr/v1");
        using JsonDocument document = await listed.ReadJsonAsync();
        document.RootElement.EnumerateArray().ShouldHaveSingleItem().GetProperty("created_timestamp").GetString().ShouldBe("2026-12-17T09:30:00.000Z");
    }

    [Fact]
    public async Task GivenATemplateAStoredCompositionUses_WhenADifferentOptIsUploadedUnderItsId_Then409WithTheHandlersMessageAndItIsKept()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithSetting("OpenEhr:Application:TemplateUpload:Reupload", "ReplaceUnreferenced");
        using HttpClient client = factory.CreateClient();
        await client.UploadEvaluationTemplateAsync();
        string ehrId = await client.CreateEhrAsync();
        await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);
        byte[] different = Encoding.UTF8.GetBytes(Templates.Text(Evaluation) + "<!-- revised -->");

        using HttpResponseMessage response = await client.UploadAsync("/openehr/v1", different);

        (await response.ShouldBeOpenEhrErrorAsync(409)).ShouldBe(
            "A template with this template id already exists in the tenant and is used by stored compositions, so it cannot be replaced.");
        response.Headers.Location.ShouldBeNull();
        using HttpResponseMessage read = await client.GetTemplateAsync("/openehr/v1", Templates.MinimalEvaluationId);
        (await read.Content.ReadAsByteArrayAsync()).ShouldBe(Templates.Bytes(Evaluation));
    }

    [Theory]
    [InlineData("<template xmlns=\"http://schemas.openehr.org/v1\"><concept>x</concept></template>")]
    [InlineData("not xml at all")]
    [InlineData("")]
    public async Task GivenABodyThatIsNotAValidOpt_WhenUploaded_Then400WithTheErrorsAsItems(string body)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.UploadAsync("/openehr/v1", Encoding.UTF8.GetBytes(body));

        (string message, IReadOnlyList<string> items) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe("The request is not valid.");
        items.ShouldHaveSingleItem().ShouldStartWith("The template is not a valid OPT 1.4 document");
    }

    [Fact]
    public async Task GivenAnUnsupportedCharset_WhenUploaded_Then400WithAFixedMessage()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.UploadAsync("/openehr/v1", Templates.Bytes(Evaluation), contentType: "application/xml; charset=x-unknown");

        (_, IReadOnlyList<string> items) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        items.ShouldBe(["The template's character encoding is not supported; send UTF-8, UTF-16, UTF-32, US-ASCII or ISO-8859-1."]);
    }

    [Fact]
    public async Task GivenBytesThatAreNotValidUtf8_WhenUploaded_Then400WithAFixedMessage()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        byte[] body = [.. Templates.Bytes(Evaluation), 0xFF];

        using HttpResponseMessage response = await client.UploadAsync("/openehr/v1", body);

        (_, IReadOnlyList<string> items) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        items.ShouldBe(["The template's bytes are not valid in its character encoding."]);
    }

    [Theory]
    [InlineData("text/xml")]
    [InlineData("application/json")]
    public async Task GivenAContentTypeOtherThanApplicationXml_WhenUploaded_Then415(string contentType)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.UploadAsync("/openehr/v1", Templates.Bytes(Evaluation), contentType: contentType);

        await response.ShouldBeOpenEhrErrorAsync(415);
    }

    [Fact]
    public async Task GivenABodyOverTheUploadLimit_WhenUploaded_Then413WithAFixedMessage()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Api:MaxTemplateUploadBytes", "1000");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.UploadAsync("/openehr/v1", Templates.Bytes(Evaluation));

        (await response.ShouldBeOpenEhrErrorAsync(413)).ShouldBe("The template is larger than the 1000 bytes this server accepts.");
    }

    [Fact]
    public async Task GivenABodyExactlyAtTheUploadLimit_WhenUploaded_ThenItIsAccepted()
    {
        byte[] body = Templates.Bytes(Evaluation);
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithSetting("OpenEhr:Api:MaxTemplateUploadBytes", body.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.UploadAsync("/openehr/v1", body);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task GivenNoTemplates_WhenListed_ThenAnEmptyJsonArray()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.ListTemplatesAsync("/openehr/v1");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/json");
        (await response.Content.ReadAsStringAsync()).ShouldBe("[]");
    }

    [Fact]
    public async Task GivenUploadedTemplates_WhenListed_ThenEachItemHasTheSpecShapeInTemplateIdOrder()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage observation = await client.UploadAsync("/openehr/v1", Templates.Bytes("minimal_observation.opt"));
        using HttpResponseMessage evaluation = await client.UploadAsync("/openehr/v1", Templates.Bytes(Evaluation));

        using HttpResponseMessage response = await client.ListTemplatesAsync("/openehr/v1");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using JsonDocument document = await response.ReadJsonAsync();
        JsonElement[] items = [.. document.RootElement.EnumerateArray()];
        items.Select(item => item.GetProperty("template_id").GetString()).ShouldBe([Templates.MinimalEvaluationId, Templates.MinimalObservationId]);
        JsonElement first = items[0];
        first.EnumerateObject().Select(property => property.Name).ShouldBe(["template_id", "concept", "archetype_id", "created_timestamp"]);
        first.GetProperty("concept").GetString().ShouldBe("Minimal evaluation");
        first.GetProperty("archetype_id").GetString().ShouldBe("openEHR-EHR-COMPOSITION.minimal.v1");
        first.GetProperty("created_timestamp").GetString().ShouldNotBeNull().ShouldMatch(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$");
    }

    [Fact]
    public async Task GivenAListRequestThatOnlyAcceptsXml_WhenListed_Then406()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.ListTemplatesAsync("/openehr/v1", accept: "application/xml");

        await response.ShouldBeOpenEhrErrorAsync(406);
    }

    [Fact]
    public async Task GivenAnUploadedTemplate_WhenRead_ThenTheOptXmlAsUploaded()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage upload = await client.UploadAsync("/openehr/v1", Templates.Bytes(Evaluation));

        using HttpResponseMessage response = await client.GetTemplateAsync("/tenant/1/openehr/v1", Templates.MinimalEvaluationId);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/xml");
        response.Content.Headers.ContentType.CharSet.ShouldBe("utf-8");
        (await response.Content.ReadAsByteArrayAsync()).ShouldBe(Templates.Bytes(Evaluation));
        response.Headers.Location.ShouldBeNull();
        response.Headers.ETag.ShouldBeNull();
    }

    [Fact]
    public async Task GivenAnUnknownTemplateId_WhenRead_Then404WithTheHandlersMessage()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetTemplateAsync("/openehr/v1", "no such template");

        (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The tenant has no template with this template id.");
    }

    [Theory]
    [InlineData("application/openehr.wt+json", "application/openehr.wt+json")]
    [InlineData("application/xml;q=0.2, application/openehr.wt+json;q=0.8", "application/openehr.wt+json")]
    [InlineData("application/openehr.wt+json;q=0, */*", "application/xml")]
    public async Task GivenAWebTemplateAcceptRange_WhenRead_ThenThePreferredRepresentationIsReturned(string accept, string expected)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage upload = await client.UploadAsync("/openehr/v1", Templates.Bytes(Evaluation));

        upload.StatusCode.ShouldBe(HttpStatusCode.Created);
        using HttpResponseMessage response = await client.GetTemplateAsync("/openehr/v1", Templates.MinimalEvaluationId, accept: accept);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.ShouldBe(expected);
        response.Headers.Vary.ShouldContain("Accept");
    }
}
