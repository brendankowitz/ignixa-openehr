// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using Ignixa.OpenEhr.Serialization;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.OpenEhrRequests;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// <c>OpenEhr:Api:MaxJsonBodyBytes</c> bounds every canonical JSON or canonical XML request body, whatever the server's
/// own body limit says (none, off, or raised for template uploads), and independently of <c>MaxTemplateUploadBytes</c>.
/// </summary>
public sealed class JsonBodyLimitTests
{
    private const long JsonLimit = 2000;
    private const long RaisedServerLimit = 100L * 1024 * 1024;
    private const string PayloadTooLarge = "Payload Too Large";
    private const string EhrId = "4f2a6c4e-6a43-4c7b-a1c4-0b3f2a1d9e10";
    private const string VersionedObjectUid = "5b1e9a3d-2c4f-4e8a-9b7d-6f0c1e2d3a4b";

    // Every endpoint that reads a JSON body. Route ids and If-Match are well-formed, so the body is the first thing read.
    public static TheoryData<string, string, string?> JsonEndpoints => new()
    {
        { "POST", $"{SingleTenantBase}/ehr", null },
        { "PUT", $"{SingleTenantBase}/ehr/{EhrId}", null },
        { "PUT", $"{SingleTenantBase}/ehr/{EhrId}/ehr_status", $"\"{EhrId}::ignixa-openehr::1\"" },
        { "POST", $"{SingleTenantBase}/ehr/{EhrId}/composition", null },
        { "PUT", $"{SingleTenantBase}/ehr/{EhrId}/composition/{VersionedObjectUid}", $"\"{VersionedObjectUid}::ignixa-openehr::1\"" },
        { "POST", $"{SingleTenantBase}/ehr/{EhrId}/contribution", null },
    };

    [Theory]
    [MemberData(nameof(JsonEndpoints))]
    public async Task GivenAServerLimitRaisedAboveTheJsonLimit_WhenAJsonBodyOverTheJsonLimitIsSent_Then413AndNothingIsSent(
        string method, string uri, string? ifMatch)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Factory(requests).WithServerBodyLimit(RaisedServerLimit);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await SendAsync(client, method, uri, Padded(JsonLimit + 1), ifMatch);

        (await response.ShouldBeOpenEhrErrorAsync(413)).ShouldBe(PayloadTooLarge);
        requests.ShouldBeEmpty();
    }

    // Every endpoint that reads a canonical XML body.
    public static TheoryData<string, string, string?> XmlEndpoints => new()
    {
        { "POST", $"{SingleTenantBase}/ehr", null },
        { "PUT", $"{SingleTenantBase}/ehr/{EhrId}", null },
        { "PUT", $"{SingleTenantBase}/ehr/{EhrId}/ehr_status", $"\"{EhrId}::ignixa-openehr::1\"" },
        { "POST", $"{SingleTenantBase}/ehr/{EhrId}/composition", null },
        { "PUT", $"{SingleTenantBase}/ehr/{EhrId}/composition/{VersionedObjectUid}", $"\"{VersionedObjectUid}::ignixa-openehr::1\"" },
        { "POST", $"{SingleTenantBase}/ehr/{EhrId}/contribution", null },
    };

    [Theory]
    [MemberData(nameof(XmlEndpoints))]
    public async Task GivenAServerLimitRaisedAboveTheJsonLimit_WhenAnXmlBodyOverTheJsonLimitIsSent_Then413AndNothingIsSent(
        string method, string uri, string? ifMatch)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Factory(requests).WithServerBodyLimit(RaisedServerLimit);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await SendXmlAsync(client, method, uri, PaddedXml(JsonLimit + 1), ifMatch);

        (await response.ShouldBeOpenEhrErrorAsync(413)).ShouldBe(PayloadTooLarge);
        requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAnXmlBodyOfExactlyTheJsonLimit_WhenSent_ThenItIsRead()
    {
        await using OpenEhrFactory factory = Factory(new()).WithServerBodyLimit(RaisedServerLimit);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await SendXmlAsync(client, "POST", $"{SingleTenantBase}/ehr", PaddedXml(JsonLimit), ifMatch: null);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
    }
    // The 413 replaces a response the negotiation filter had already marked: every route here produces JSON or XML by
    // Accept, so the error, like its other answers, varies by Accept. Only Vary survives the reset, not the headers the
    // handler may have set for the response it never wrote.
    [Theory]
    [MemberData(nameof(JsonEndpoints))]
    public async Task GivenANegotiatedRoute_WhenAJsonBodyOverTheLimitIsSent_Then413StillVariesByAccept(string method, string uri, string? ifMatch)
    {
        await using OpenEhrFactory factory = Factory(new()).WithServerBodyLimit(RaisedServerLimit);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await SendAsync(client, method, uri, Padded(JsonLimit + 1), ifMatch);

        response.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        response.Headers.Vary.ShouldBe(["Accept"]);
        response.Headers.Contains("ETag").ShouldBeFalse();
        response.Headers.Contains("Location").ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(XmlEndpoints))]
    public async Task GivenANegotiatedRoute_WhenAnXmlBodyOverTheLimitIsSent_Then413StillVariesByAccept(string method, string uri, string? ifMatch)
    {
        await using OpenEhrFactory factory = Factory(new()).WithServerBodyLimit(RaisedServerLimit);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await SendXmlAsync(client, method, uri, PaddedXml(JsonLimit + 1), ifMatch);

        response.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        response.Headers.Vary.ShouldBe(["Accept"]);
        response.Headers.Contains("ETag").ShouldBeFalse();
        response.Headers.Contains("Location").ShouldBeFalse();
    }

    // Without a declared Content-Length the body is read up to the limit plus one byte, and refused there.
    [Fact]
    public async Task GivenAServerLimitRaisedAboveTheJsonLimit_WhenAnUndeclaredLengthBodyOverTheJsonLimitIsSent_Then413AndNothingIsSent()
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Factory(requests).WithServerBodyLimit(RaisedServerLimit);
        using HttpClient client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{SingleTenantBase}/ehr/{EhrId}/composition");
        request.Content = new StreamContent(new UnknownLengthStream(Encoding.UTF8.GetBytes(Padded(JsonLimit * 10))));
        request.Content.Headers.ContentType = new("application/json");
        request.Content.Headers.ContentLength.ShouldBeNull();

        using HttpResponseMessage response = await client.SendAsync(request);

        (await response.ShouldBeOpenEhrErrorAsync(413)).ShouldBe(PayloadTooLarge);
        requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAServerLimitRaisedAboveTheJsonLimit_WhenATemplateOverTheJsonLimitIsUploaded_ThenItIsAcceptedWithinTheTemplateLimit()
    {
        await using OpenEhrFactory factory = Factory(new()).WithServerBodyLimit(RaisedServerLimit);
        using HttpClient client = factory.CreateClient();
        byte[] template = Templates.Bytes(Evaluation);

        using HttpResponseMessage response = await client.UploadAsync(SingleTenantBase, template);

        template.Length.ShouldBeGreaterThan((int)JsonLimit);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task GivenNoServerBodyLimitFeature_WhenAJsonBodyOverTheJsonLimitIsSent_Then413AndNothingIsSent()
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Factory(requests).WithoutServerBodyLimitFeature();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await SendAsync(client, "POST", $"{SingleTenantBase}/ehr", Padded(JsonLimit + 1), ifMatch: null);

        (await response.ShouldBeOpenEhrErrorAsync(413)).ShouldBe(PayloadTooLarge);
        requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAServerBodyLimitThatIsOff_WhenAJsonBodyOverTheJsonLimitIsSent_Then413AndNothingIsSent()
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Factory(requests).WithServerBodyLimit(null);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await SendAsync(client, "POST", $"{SingleTenantBase}/ehr", Padded(JsonLimit + 1), ifMatch: null);

        (await response.ShouldBeOpenEhrErrorAsync(413)).ShouldBe(PayloadTooLarge);
        requests.ShouldBeEmpty();
    }

    // The server's limit still applies when it is the lower one.
    [Fact]
    public async Task GivenAServerLimitBelowTheJsonLimit_WhenAJsonBodyOverTheServerLimitIsSent_Then413AndNothingIsSent()
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Factory(requests).WithServerBodyLimit(JsonLimit / 2);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await SendAsync(client, "POST", $"{SingleTenantBase}/ehr", Padded((JsonLimit / 2) + 1), ifMatch: null);

        (await response.ShouldBeOpenEhrErrorAsync(413)).ShouldBe(PayloadTooLarge);
        requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAJsonBodyOfExactlyTheJsonLimit_WhenSent_ThenItIsRead()
    {
        await using OpenEhrFactory factory = Factory(new()).WithServerBodyLimit(RaisedServerLimit);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await SendAsync(client, "POST", $"{SingleTenantBase}/ehr", Padded(JsonLimit), ifMatch: null);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
    }

    private static OpenEhrFactory Factory(ConcurrentQueue<object> requests) => OpenEhrFactory.LocalDemo()
        .WithSetting("OpenEhr:Api:MaxJsonBodyBytes", JsonLimit.ToString(CultureInfo.InvariantCulture))
        .WithContainer(builder => RecordingMediator.Register(builder, requests));

    // A canonical EHR_STATUS (a valid create body) padded with trailing JSON whitespace to exactly the given UTF-8 length.
    private static string Padded(long bytes)
    {
        string status = EhrStatuses.Anonymous();

        return status + new string(' ', (int)bytes - Encoding.UTF8.GetByteCount(status));
    }

    // The same EHR_STATUS as canonical XML, padded with trailing XML whitespace to exactly the given UTF-8 length.
    private static string PaddedXml(long bytes)
    {
        string status = OpenEhrXml.Serialize(OpenEhrJson.Deserialize<Rm.EhrStatus>(EhrStatuses.Anonymous()));

        return status + new string(' ', (int)bytes - Encoding.UTF8.GetByteCount(status));
    }

    private static async Task<HttpResponseMessage> SendXmlAsync(HttpClient client, string method, string uri, string body, string? ifMatch)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), uri) { Content = new StringContent(body, Encoding.UTF8, "application/xml") };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch).ShouldBeTrue();
        }

        return await client.SendAsync(request);
    }
    private static Task<HttpResponseMessage> SendAsync(HttpClient client, string method, string uri, string body, string? ifMatch) =>
        ifMatch is null
            ? client.SendJsonAsync(new HttpMethod(method), uri, body)
            : client.SendJsonAsync(new HttpMethod(method), uri, body, Header("If-Match", ifMatch));

    // A stream whose length is unknown, so the client sends no Content-Length.
    private sealed class UnknownLengthStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;

        public override long Length => throw new NotSupportedException();
    }
}
