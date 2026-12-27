// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Text;
using System.Text.Json;
using Autofac;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.OpenEhrRequests;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

public sealed class SdtLimitEndpointsTests
{
    private const string Flat = "application/openehr.wt.flat+json";
    private const string WebTemplate = "application/openehr.wt+json";
    private const string CannotGenerate = "The template cannot be expressed as a web template.";

    [Fact]
    public async Task GivenAnOverlongRmType_WhenTheOptIsUploaded_Then400WithoutEchoingTheType()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        string type = new('Z', 257);
        string xml = Templates.Text(OpenEhrRequests.Evaluation).Replace(">EVALUATION<", $">{type}<", StringComparison.Ordinal);
        xml.ShouldContain(type);

        using HttpResponseMessage response = await client.UploadAsync(SingleTenantBase, Encoding.UTF8.GetBytes(xml));

        (_, IReadOnlyList<string> items) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        items.ShouldHaveSingleItem().ShouldStartWith("The template is not a valid OPT 1.4 document");
        (await response.Content.ReadAsStringAsync()).ShouldNotContain(type);
    }

    [Fact]
    public async Task GivenAnOverlongGeneratedKey_WhenReadingSimplifiedFormats_ThenOnlyTheWebTemplateCanReturnIt()
    {
        const string row = "OpenEhr:Application:Sdt:TerminologyRows:0:";
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithSetting("OpenEhr:Application:TemplateIdMaxUtf8Bytes", "1024")
            .WithSetting(row + "Group", "composition category")
            .WithSetting(row + "Language", "en")
            .WithSetting(row + "Code", "433")
            .WithSetting(row + "Display", "Test event category");
        using HttpClient client = factory.CreateClient();
        string templateId = new('z', 257);
        string xml = Templates.Text(OpenEhrRequests.Evaluation).Replace(Templates.MinimalEvaluationId, templateId, StringComparison.Ordinal);
        using HttpResponseMessage upload = await client.UploadAsync(SingleTenantBase, Encoding.UTF8.GetBytes(xml));
        upload.EnsureSuccessStatusCode();
        string ehrId = await client.CreateEhrAsync();
        string uid = await client.CreateCompositionAsync(
            ehrId, Compositions.Evaluation.Replace(Templates.MinimalEvaluationId, templateId, StringComparison.Ordinal));
        string path = $"{SingleTenantBase}/definition/template/adl1.4/{templateId}";

        using HttpResponseMessage webTemplate = await client.SendJsonAsync(HttpMethod.Get, path, null, Header("Accept", WebTemplate));
        using HttpResponseMessage example = await client.GetAsync($"{path}/example");
        using HttpResponseMessage read = await client.SendJsonAsync(
            HttpMethod.Get, $"{SingleTenantBase}/ehr/{ehrId}/composition/{uid}", null, Header("Accept", Flat));

        webTemplate.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var document = await webTemplate.ReadJsonAsync();
        document.RootElement.GetProperty("tree").GetProperty("id").GetString().ShouldBe(templateId);
        (_, IReadOnlyList<string> items) = await example.ShouldBeOpenEhrErrorWithItemsAsync(400);
        items.ShouldBe(["The template's example cannot be constructed."]);
        (await read.ShouldBeOpenEhrErrorAsync(406)).ShouldBe("The requested media type is not supported.");
    }

    [Theory]
    [InlineData("web-template", 422, CannotGenerate)]
    [InlineData("example", 400, "The template's example cannot be constructed.")]
    [InlineData("read", 406, null)]
    [InlineData("create", 422, CannotGenerate)]
    [InlineData("update", 422, CannotGenerate)]
    [InlineData("contribution", 400, "versions[0]: " + CannotGenerate)]
    public async Task GivenTheSdtDeadlineExpiresDuringGeneration_WhenTheEndpointRuns_ThenItUsesTheExistingWorkRefusal(
        string operation, int status, string? error)
    {
        var clock = new DeadlineClock();
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithContainer(builder => builder.RegisterInstance(clock).As<TimeProvider>());
        using HttpClient client = factory.CreateClient();
        await client.UploadEvaluationTemplateAsync();
        string ehrId = await client.CreateEhrAsync();
        string uid = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);
        using HttpResponseMessage source = await client.SendJsonAsync(
            HttpMethod.Get, $"{SingleTenantBase}/ehr/{ehrId}/composition/{uid}", null, Header("Accept", Flat));
        source.EnsureSuccessStatusCode();
        string payload = await source.Content.ReadAsStringAsync();
        using HttpRequestMessage request = BuildRequest(operation, ehrId, uid, payload);

        clock.Expiring = true;
        using HttpResponseMessage response = await client.SendAsync(request);

        if (error is null)
        {
            (await response.ShouldBeOpenEhrErrorAsync(status)).ShouldBe("The requested media type is not supported.");
        }
        else
        {
            (_, IReadOnlyList<string> items) = await response.ShouldBeOpenEhrErrorWithItemsAsync(status);
            items.ShouldBe([error]);
        }
    }

    [Theory]
    [InlineData("create", 422, "")]
    [InlineData("update", 422, "")]
    [InlineData("contribution", 400, "versions[0]: ")]
    public async Task GivenAnOverlongFlatKeyPart_WhenWriting_ThenTheFixedRefusalDoesNotEchoTheKey(
        string operation, int status, string prefix)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        await client.UploadEvaluationTemplateAsync();
        string ehrId = await client.CreateEhrAsync();
        string uid = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);
        string key = new('Z', 257);
        using HttpRequestMessage request = BuildRequest(operation, ehrId, uid, $$"""{"{{key}}":"x"}""");

        using HttpResponseMessage response = await client.SendAsync(request);

        (_, IReadOnlyList<string> items) = await response.ShouldBeOpenEhrErrorWithItemsAsync(status);
        items.ShouldBe([$"{prefix}The body exceeds a limit of the simplified format. (key-length-limit)"]);
        (await response.Content.ReadAsStringAsync()).ShouldNotContain(key);
    }

    [Theory]
    [InlineData("create", 422, "")]
    [InlineData("update", 422, "")]
    [InlineData("contribution", 400, "versions[0]: ")]
    public async Task GivenTheFlatDecoderRunsOutOfWork_WhenWriting_ThenItReturnsTheFixedWorkLimitDetail(
        string operation, int status, string prefix)
    {
        var codec = new FlatProbe { ReadWorkLimit = 1 };
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithContainer(builder => builder.RegisterInstance(codec).As<IFlatFormat>());
        using HttpClient client = factory.CreateClient();
        await client.UploadEvaluationTemplateAsync();
        string ehrId = await client.CreateEhrAsync();
        string uid = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);
        using HttpResponseMessage source = await client.SendJsonAsync(
            HttpMethod.Get, $"{SingleTenantBase}/ehr/{ehrId}/composition/{uid}", null, Header("Accept", Flat));
        source.EnsureSuccessStatusCode();
        using HttpRequestMessage request = BuildRequest(operation, ehrId, uid, await source.Content.ReadAsStringAsync());

        using HttpResponseMessage response = await client.SendAsync(request);

        (_, IReadOnlyList<string> items) = await response.ShouldBeOpenEhrErrorWithItemsAsync(status);
        items.ShouldBe([$"{prefix}The body exceeds a limit of the simplified format. (work-limit)"]);
    }

    [Theory]
    [InlineData("create")]
    [InlineData("update")]
    public async Task GivenTheDeadlineExpiresDuringRendering_WhenWriting_Then406AndTheProposedVersionDoesNotExist(string operation)
    {
        var clock = new DeadlineClock();
        var codec = new FlatProbe();
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithContainer(builder =>
            {
                builder.RegisterInstance(clock).As<TimeProvider>();
                builder.RegisterInstance(codec).As<IFlatFormat>();
            });
        using HttpClient client = factory.CreateClient();
        await client.UploadEvaluationTemplateAsync();
        string ehrId = await client.CreateEhrAsync();
        string uid = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);
        string path = $"{SingleTenantBase}/ehr/{ehrId}/composition";
        using HttpResponseMessage source = await client.SendJsonAsync(HttpMethod.Get, $"{path}/{uid}", null, Header("Accept", Flat));
        source.EnsureSuccessStatusCode();
        using HttpRequestMessage request = BuildRequest(operation, ehrId, uid, await source.Content.ReadAsStringAsync());
        request.Headers.Add("Prefer", "return=representation");
        string? proposedUid = null;
        codec.BeforeWrite = composition =>
        {
            proposedUid = composition.Uid?.Value;
            clock.Expiring = true;
        };

        using HttpResponseMessage response = await client.SendAsync(request);
        clock.Expiring = false;

        (await response.ShouldBeOpenEhrErrorAsync(406)).ShouldBe("The requested media type is not supported.");
        proposedUid.ShouldNotBeNullOrEmpty();
        proposedUid.ShouldNotBe(uid);
        using HttpResponseMessage missing = await client.GetAsync($"{path}/{proposedUid}");
        await missing.ShouldBeOpenEhrErrorAsync(404);
    }

    [Fact]
    public async Task GivenContributionIdentifierIsNotAcceptable_WhenPosted_Then406DoesNotConsumeItsUid()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        await client.UploadEvaluationTemplateAsync();
        string ehrId = await client.CreateEhrAsync();
        const string contributionUid = "27a6484a-3cde-47a8-af92-c27f45655f90";
        string path = $"{SingleTenantBase}/ehr/{ehrId}/contribution";
        string body = Contributions.Body([Contributions.Create(Compositions.Evaluation)], uid: contributionUid);

        using HttpResponseMessage refused = await client.SendJsonAsync(
            HttpMethod.Post, path, body, Header("Prefer", "return=identifier"), Header("Accept", "application/xml"));
        using HttpResponseMessage missing = await client.GetAsync($"{path}/{contributionUid}");
        using HttpResponseMessage accepted = await client.SendJsonAsync(HttpMethod.Post, path, body);

        await refused.ShouldBeOpenEhrErrorAsync(406);
        await missing.ShouldBeOpenEhrErrorAsync(404);
        accepted.StatusCode.ShouldBe(HttpStatusCode.Created, await accepted.Content.ReadAsStringAsync());
    }

    private static HttpRequestMessage BuildRequest(string operation, string ehrId, string uid, string payload)
    {
        string template = $"{SingleTenantBase}/definition/template/adl1.4/{Templates.MinimalEvaluationId}";
        string ehr = $"{SingleTenantBase}/ehr/{ehrId}";
        var request = operation switch
        {
            "web-template" => new HttpRequestMessage(HttpMethod.Get, template),
            "example" => new HttpRequestMessage(HttpMethod.Get, $"{template}/example"),
            "read" => new HttpRequestMessage(HttpMethod.Get, $"{ehr}/composition/{uid}"),
            "create" => new HttpRequestMessage(HttpMethod.Post, $"{ehr}/composition"),
            "update" => new HttpRequestMessage(HttpMethod.Put, $"{ehr}/composition/{ObjectIdOf(uid)}"),
            "contribution" => new HttpRequestMessage(HttpMethod.Post, $"{ehr}/contribution"),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };

        request.Headers.Add("Accept", operation == "web-template" ? WebTemplate : Flat);
        if (request.Method == HttpMethod.Put)
        {
            request.Headers.Add("If-Match", $"\"{uid}\"");
        }

        if (request.Method != HttpMethod.Get)
        {
            request.Headers.Add("openehr-template-id", Templates.MinimalEvaluationId);
            string body = operation == "contribution" ? Contributions.Body([Contributions.Create(payload)]) : payload;
            request.Content = new StringContent(body, Encoding.UTF8, Flat);
        }

        return request;
    }

    private sealed class DeadlineClock : TimeProvider
    {
        private long _timestamp;

        public bool Expiring { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Expiring
            ? Interlocked.Add(ref _timestamp, TimeSpan.TicksPerMinute)
            : Interlocked.Read(ref _timestamp);
    }

    private sealed class FlatProbe : IFlatFormat
    {
        private readonly FlatFormat _inner = new();

        public int? ReadWorkLimit { get; init; }

        public Action<Composition>? BeforeWrite { get; set; }

        public SdtReadResult Read(JsonElement input, WebTemplate webTemplate, SdtFormatOptions? options = null) =>
            _inner.Read(input, webTemplate, ReadWorkLimit is { } limit
                ? (options ?? new SdtFormatOptions()) with { MaxWorkUnits = limit }
                : options);

        public JsonElement Write(Composition composition, WebTemplate webTemplate, SdtFormatOptions? options = null)
        {
            BeforeWrite?.Invoke(composition);
            return _inner.Write(composition, webTemplate, options);
        }
    }
}
