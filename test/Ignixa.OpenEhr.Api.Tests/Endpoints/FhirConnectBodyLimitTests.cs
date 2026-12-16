// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.FhirConnect;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// <c>OpenEhr:Api:MaxFhirConnectBodyBytes</c> caps every FHIR Connect body at the transport, chunked bodies included,
/// whatever the server's own limit; <c>$tofhir</c> is also bounded by <c>MaxJsonBodyBytes</c>.
/// </summary>
public sealed class FhirConnectBodyLimitTests : IDisposable
{
    private const long Cap = 4000;
    private const long RaisedServerLimit = 100L * 1024 * 1024;
    private const string PayloadTooLarge = "Payload Too Large";

    private readonly FhirConnect _fhirConnect = new();

    public static TheoryData<string> Operations => new() { "toopenehr", "commit", "tofhir" };

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task GivenADeclaredLengthOverTheCap_WhenPosted_Then413AndNothingIsSent(string operation)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Factory(requests).WithServerBodyLimit(RaisedServerLimit);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PostAsync(client, Uri(operation), Padded(Cap + 1));

        (await response.ShouldBeOpenEhrErrorAsync(413)).ShouldBe(PayloadTooLarge);
        Sent(requests).ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task GivenAChunkedBodyOverTheCap_WhenPostedToTheTestServer_Then413AndNothingIsSent(string operation)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Factory(requests).WithServerBodyLimit(RaisedServerLimit);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await SendChunkedAsync(client, Uri(operation), Padded(Cap * 10));

        (await response.ShouldBeOpenEhrErrorAsync(413)).ShouldBe(PayloadTooLarge);
        Sent(requests).ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task GivenABodyOfExactlyTheCap_WhenPosted_ThenItReachesTheApplication(string operation)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Factory(requests).WithServerBodyLimit(RaisedServerLimit);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PostAsync(client, Uri(operation), Padded(Cap));

        response.StatusCode.ShouldNotBe(HttpStatusCode.RequestEntityTooLarge, await response.Content.ReadAsStringAsync());
        Sent(requests).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task GivenAJsonLimitBelowTheCap_WhenParametersOverTheJsonLimitArePostedToToFhir_Then413()
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Factory(requests)
            .WithServerBodyLimit(RaisedServerLimit)
            .WithSetting("OpenEhr:Api:MaxJsonBodyBytes", (Cap / 2).ToString(CultureInfo.InvariantCulture));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PostAsync(client, ToFhir(), Padded((Cap / 2) + 1));

        (await response.ShouldBeOpenEhrErrorAsync(413)).ShouldBe(PayloadTooLarge);
        Sent(requests).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAServerLimitBelowTheCap_WhenABodyOverTheServerLimitIsPosted_Then413()
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Factory(requests).WithServerBodyLimit(Cap / 2);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PostAsync(client, ToOpenEhr(), Padded((Cap / 2) + 1));

        (await response.ShouldBeOpenEhrErrorAsync(413)).ShouldBe(PayloadTooLarge);
        Sent(requests).ShouldBeEmpty();
    }

    // Real Kestrel with its default 30,000,000-byte limit: the request's server limit is lowered to the cap before the body
    // is read, so Kestrel itself stops a chunked body past it (the bounded read would refuse it too, which is why the
    // limit Kestrel was left with is recorded and checked), and the answer is the same fixed 413.
    [Theory]
    [MemberData(nameof(Operations))]
    public async Task GivenAChunkedBodyOverTheCap_WhenPostedToKestrel_Then413AndKestrelsLimitIsTheCap(string operation)
    {
        ConcurrentQueue<object> requests = new();
        ConcurrentQueue<long?> serverLimits = new();
        await using OpenEhrFactory factory = Factory(requests)
            .WithServices(services => services.AddSingleton<IStartupFilter>(new ServerLimitRecorder(serverLimits)));
        factory.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        factory.StartServer();
        string address = factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        using var client = new HttpClient { BaseAddress = new Uri(address) };

        using HttpResponseMessage response = await SendChunkedAsync(client, Uri(operation), Padded(Cap * 10));

        (await response.ShouldBeOpenEhrErrorAsync(413)).ShouldBe(PayloadTooLarge);
        Sent(requests).ShouldBeEmpty();
        serverLimits.ShouldBe([Cap]);
    }

    public void Dispose() => _fhirConnect.Dispose();

    private static string Uri(string operation) => operation switch
    {
        "commit" => Commit(),
        "tofhir" => ToFhir(),
        _ => ToOpenEhr(),
    };

    // A Parameters resource (a valid $tofhir body, and JSON for the other two) padded with trailing JSON whitespace to
    // exactly the given UTF-8 length.
    private static byte[] Padded(long bytes)
    {
        const string Body = "{\"resourceType\":\"Parameters\"}";

        return Encoding.UTF8.GetBytes(Body + new string(' ', (int)bytes - Body.Length));
    }

    private static async Task<HttpResponseMessage> SendChunkedAsync(HttpClient client, string uri, byte[] body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = new StreamContent(new UnknownLengthStream(body)) };
        request.Content.Headers.TryAddWithoutValidation("Content-Type", FhirJson).ShouldBeTrue();
        request.Headers.TransferEncodingChunked = true;
        request.Content.Headers.ContentLength.ShouldBeNull();

        return await client.SendAsync(request);
    }

    private OpenEhrFactory Factory(ConcurrentQueue<object> requests) => _fhirConnect.Configure(OpenEhrFactory.LocalDemo(), 1)
        .WithSetting("OpenEhr:Api:MaxFhirConnectBodyBytes", Cap.ToString(CultureInfo.InvariantCulture))
        .WithContainer(builder => RecordingMediator.Register(builder, requests));

    // Ahead of the whole pipeline: records, once a FHIR Connect request has been answered, the request body limit the
    // server holds for it (IHttpMaxRequestBodySizeFeature), which only the FHIR Connect reader lowers.
    private sealed class ServerLimitRecorder(ConcurrentQueue<long?> limits) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                await nextMiddleware(context);
                if (context.Request.Path.Value?.Contains("/fhir-connect/", StringComparison.Ordinal) == true)
                {
                    limits.Enqueue(context.Features.Get<IHttpMaxRequestBodySizeFeature>()?.MaxRequestBodySize);
                }
            });
            next(app);
        };
    }

    // A stream whose length is unknown, so the client sends no Content-Length.
    private sealed class UnknownLengthStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;

        public override long Length => throw new NotSupportedException();
    }
}
