// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.Tests.FhirSync;

/// <summary>
/// <see cref="HttpFhirSourceClient"/> against <see cref="LoopbackHttpServer"/>: the request on the wire, the refusals
/// (redirects, URIs outside the base, oversize bodies, timeouts) and the credentials, which reach the wire and nothing
/// else.
/// </summary>
public sealed class HttpFhirSourceClientTests
{
    private const int Tenant = 10;
    private const string Secret = FhirSyncOptionsValidatorTests.Marker;
    private const string BearerToken = "static-" + Secret;
    private const string HistoryPage = """{"resourceType":"Bundle","type":"history","entry":[]}""";

    private static readonly TenantId TenantId = new(Tenant);
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 4, 5, 6, TimeSpan.Zero);

    private readonly ManualTimeProvider _time = new(Now);

    public static TheoryData<string> UrisNotUnderTheBase => new()
    {
        "{origin}/other/_history",
        "{origin}/fhirx/_history",
        "{origin}/FHIR/_history",
        "{origin}/fhir/%2e%2e/admin",
        "{origin}/fhir/a%2Fb",
        "http://user:pw@127.0.0.1:{port}/fhir/_history",
        "https://127.0.0.1:{port}/fhir/_history",
        "http://127.0.0.2:{port}/fhir/_history",
        "http://localhost:{port}/fhir/_history",
        "http://127.0.0.1:{unused}/fhir/_history",
        "fhir/_history",
        "/fhir/_history",
    };

    [Fact]
    public async Task GivenAHistoryPage_WhenRead_ThenItsBytesAreReturnedAndFhirJsonWasAsked()
    {
        await using var server = new LoopbackHttpServer(_ => StubResponse.Json(200, HistoryPage));
        using HttpFhirSourceClient client = Client(server);

        FhirSourceRead read = await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/_history?_since=2026-01-01T00%3A00%3A00Z&_count=5"), CancellationToken.None);

        Encoding.UTF8.GetString(read.ShouldBeOfType<FhirSourceRead.Succeeded>().Body.Span).ShouldBe(HistoryPage);
        StubRequest request = server.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe("GET");
        request.Target.ShouldBe("/fhir/_history?_since=2026-01-01T00%3A00%3A00Z&_count=5");
        request.Headers["Accept"].ShouldBe("application/fhir+json");
        request.Authorization.ShouldBeNull();
    }

    [Theory]
    [InlineData("{origin}/fhir")]
    [InlineData("{origin}/fhir/")]
    [InlineData("{origin}/fhir/Patient/x/../p1")]
    public async Task GivenTheBaseOrAUriBelowItInCanonicalForm_WhenRead_ThenItIsSent(string pattern)
    {
        await using var server = new LoopbackHttpServer(_ => StubResponse.Json(200, "{}"));
        using HttpFhirSourceClient client = Client(server);

        FhirSourceRead read = await client.GetAsync(TenantId, Expand(pattern, server), CancellationToken.None);

        read.ShouldBeOfType<FhirSourceRead.Succeeded>();
        server.Requests.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task GivenAVersionedPatientRead_WhenRead_ThenItsHistoryPathIsTheRequestTargetAsBuilt()
    {
        // F196's hydration reads {base}/Patient/{id}/_history/{vid}: the request on the wire names exactly that version
        // under the base's path, not the current Patient or another path the URI could be rewritten to.
        const string patient = """{"resourceType":"Patient","id":"p1","meta":{"versionId":"1"}}""";
        await using var server = new LoopbackHttpServer(_ => StubResponse.Json(200, patient));
        using HttpFhirSourceClient client = Client(server);

        FhirSourceRead read = await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/Patient/p1/_history/1"), CancellationToken.None);

        Encoding.UTF8.GetString(read.ShouldBeOfType<FhirSourceRead.Succeeded>().Body.Span).ShouldBe(patient);
        StubRequest request = server.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe("GET");
        request.Target.ShouldBe("/fhir/Patient/p1/_history/1");
    }

    [Theory]
    [InlineData("{origin}/fhir/Patient/p1/_history/../../../../admin")]
    [InlineData("{origin}/fhir/Patient/p1/_history/1%2F..%2F..%2F..%2F..%2Fadmin")]
    [InlineData("{origin}/fhir/Patient/p1%2F_history%2F1")]
    [InlineData("{origin}/fhir/Patient/p1/_history/%2e%2e%2f%2e%2e")]
    public async Task GivenAVersionedPatientReadWithDotOrEncodedSegmentsTheBaseCheckRefuses_WhenRead_ThenNothingIsSent(string pattern)
    {
        await using var server = new LoopbackHttpServer(_ => StubResponse.Json(200, "{}"));
        using HttpFhirSourceClient client = Client(server);

        FhirSourceRead read = await client.GetAsync(TenantId, Expand(pattern, server), CancellationToken.None);

        read.ShouldBe(new FhirSourceRead.Failed(HttpFhirSourceClient.OutsideBase));
        server.Requests.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(UrisNotUnderTheBase))]
    public async Task GivenAUriNotUnderTheBase_WhenRead_ThenItIsRefusedWithoutBeingSent(string pattern)
    {
        await using var server = new LoopbackHttpServer(_ => StubResponse.Json(200, HistoryPage));
        using HttpFhirSourceClient client = Client(server);

        FhirSourceRead read = await client.GetAsync(TenantId, Expand(pattern, server), CancellationToken.None);

        read.ShouldBe(new FhirSourceRead.Failed(HttpFhirSourceClient.OutsideBase));
        server.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(301, "https://elsewhere.example.org/fhir/_history")]
    [InlineData(302, "{origin}/fhir/_history?page=2")]
    [InlineData(303, "/fhir/_history")]
    [InlineData(307, "{origin}/fhir/_history")]
    [InlineData(308, "http://127.0.0.2/fhir")]
    public async Task GivenARedirect_WhenRead_ThenItIsRefusedAndNotFollowed(int status, string location)
    {
        await using var server = new LoopbackHttpServer(r => r.Target.Contains("page=2", StringComparison.Ordinal)
            ? StubResponse.Json(200, HistoryPage)
            : StubResponse.Empty(status) with { Headers = [("Location", location.Replace("{origin}", "http://127.0.0.1", StringComparison.Ordinal))] });
        using HttpFhirSourceClient client = Client(server);

        FhirSourceRead read = await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/_history"), CancellationToken.None);

        read.ShouldBe(new FhirSourceRead.Failed("The FHIR source answered with a redirect, which the sync job does not follow."));
        server.Requests.ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData(404, typeof(FhirSourceRead.NotFound))]
    [InlineData(410, typeof(FhirSourceRead.Gone))]
    public async Task GivenNotFoundOrGone_WhenRead_ThenTheTypedOutcomeIsReturned(int status, Type expected)
    {
        await using var server = new LoopbackHttpServer(_ => StubResponse.Json(status, """{"resourceType":"OperationOutcome"}"""));
        using HttpFhirSourceClient client = Client(server);

        FhirSourceRead read = await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/Patient/p1"), CancellationToken.None);

        read.ShouldBeOfType(expected);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(403)]
    [InlineData(500)]
    [InlineData(503)]
    public async Task GivenAnotherStatus_WhenRead_ThenItFailsNamingTheStatusOnly(int status)
    {
        await using var server = new LoopbackHttpServer(_ => StubResponse.Json(status, $$"""{"secret":"{{Secret}}"}"""));
        using HttpFhirSourceClient client = Client(server);

        FhirSourceRead read = await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/_history"), CancellationToken.None);

        read.ShouldBe(new FhirSourceRead.Failed(
            string.Create(CultureInfo.InvariantCulture, $"The FHIR source answered with HTTP status {status}.")));
    }

    [Fact]
    public async Task GivenADeclaredLengthOverTheBound_WhenRead_ThenItIsTooLarge()
    {
        await using var server = new LoopbackHttpServer(_ => new StubResponse(200, new byte[1025]));
        using HttpFhirSourceClient client = Client(server, t => t.MaxResponseBytes = 1024);

        FhirSourceRead read = await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/_history"), CancellationToken.None);

        read.ShouldBe(new FhirSourceRead.TooLarge());
    }

    [Fact]
    public async Task GivenAStreamedBodyWithoutLengthOverTheBound_WhenRead_ThenItIsAbortedAsTooLarge()
    {
        await using var server = new LoopbackHttpServer(_ => new StubResponse(200, new byte[256 * 1024]) { OmitContentLength = true });
        using HttpFhirSourceClient client = Client(server, t => t.MaxResponseBytes = 1024);

        FhirSourceRead read = await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/_history"), CancellationToken.None);

        read.ShouldBe(new FhirSourceRead.TooLarge());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenABodyOfExactlyTheBound_WhenRead_ThenItIsReturned(bool omitContentLength)
    {
        byte[] body = Encoding.ASCII.GetBytes(new string('x', 1024));
        await using var server = new LoopbackHttpServer(_ => new StubResponse(200, body) { OmitContentLength = omitContentLength });
        using HttpFhirSourceClient client = Client(server, t => t.MaxResponseBytes = 1024);

        FhirSourceRead read = await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/_history"), CancellationToken.None);

        read.ShouldBeOfType<FhirSourceRead.Succeeded>().Body.ToArray().ShouldBe(body);
    }

    [Fact]
    public async Task GivenASourceThatDoesNotAnswerInTime_WhenRead_ThenItTimesOut()
    {
        await using var server = new LoopbackHttpServer(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return StubResponse.Empty(200);
        });
        using HttpFhirSourceClient client = Client(server, t => t.RequestTimeout = TimeSpan.FromMilliseconds(200));

        FhirSourceRead read = await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/_history"), CancellationToken.None);

        read.ShouldBe(new FhirSourceRead.Failed("The FHIR source did not answer within the request timeout."));
    }

    [Fact]
    public async Task GivenTheCallerCancels_WhenRead_ThenTheCancellationIsThrown()
    {
        using var stop = new CancellationTokenSource();
        await using var server = new LoopbackHttpServer(async (_, cancellationToken) =>
        {
            await stop.CancelAsync();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return StubResponse.Empty(200);
        });
        using HttpFhirSourceClient client = Client(server);

        await Should.ThrowAsync<OperationCanceledException>(
            () => client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/_history"), stop.Token));
    }

    [Fact]
    public async Task GivenAnUnreachableSource_WhenRead_ThenItFails()
    {
        int port = LoopbackHttpServer.UnusedPort();
        string origin = $"http://127.0.0.1:{port.ToString(CultureInfo.InvariantCulture)}";
        using var client = new HttpFhirSourceClient(Settings(origin), _time);

        FhirSourceRead read = await client.GetAsync(TenantId, new Uri($"{origin}/fhir/_history"), CancellationToken.None);

        read.ShouldBe(new FhirSourceRead.Failed("The FHIR source could not be reached, or broke off its response."));
    }

    [Fact]
    public async Task GivenATenantWithoutSync_WhenRead_ThenItThrows()
    {
        await using var server = new LoopbackHttpServer(_ => StubResponse.Json(200, HistoryPage));
        using HttpFhirSourceClient client = Client(server);

        await Should.ThrowAsync<ArgumentException>(
            () => client.GetAsync(new TenantId(FhirSyncTestSettings.HttpsTenant), new Uri($"{server.Origin}/fhir/_history"), CancellationToken.None));
        server.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenABearerToken_WhenRead_ThenItIsOnTheWireAndInNoResult()
    {
        await using var server = new LoopbackHttpServer(r => r.Target.EndsWith("/denied", StringComparison.Ordinal)
            ? StubResponse.Json(401, $$"""{"token":"{{BearerToken}}"}""")
            : StubResponse.Json(200, HistoryPage));
        using HttpFhirSourceClient client = Client(server, t =>
        {
            t.Auth.Mode = FhirSyncAuthMode.Bearer;
            t.Auth.BearerToken = BearerToken;
        });

        FhirSourceRead read = await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/_history"), CancellationToken.None);
        FhirSourceRead denied = await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/denied"), CancellationToken.None);

        read.ShouldBeOfType<FhirSourceRead.Succeeded>();
        denied.ShouldBe(new FhirSourceRead.Failed("The FHIR source refused the sync job's credentials."));
        server.Requests.Select(r => r.Authorization).ShouldBe([$"Bearer {BearerToken}", $"Bearer {BearerToken}"]);
        AssertNoSecret(read, denied);
    }

    [Fact]
    public async Task GivenClientCredentials_WhenReadingTwice_ThenOneTokenIsFetchedWithTheFormAndReused()
    {
        var tokens = new TokenEndpoint(("first", 3600));
        await using var server = new LoopbackHttpServer(tokens.Respond);
        using HttpFhirSourceClient client = Client(server, ClientCredentials(server));

        FhirSourceRead first = await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/_history"), CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(3539));
        FhirSourceRead second = await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/_history"), CancellationToken.None);

        first.ShouldBeOfType<FhirSourceRead.Succeeded>();
        second.ShouldBeOfType<FhirSourceRead.Succeeded>();
        StubRequest tokenRequest = server.Requests.Where(r => r.Target == "/token").ShouldHaveSingleItem();
        tokenRequest.Method.ShouldBe("POST");
        tokenRequest.Headers["Content-Type"].ShouldStartWith("application/x-www-form-urlencoded");
        Form(tokenRequest.Body).ShouldBe(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = "sync-client",
            ["client_secret"] = Secret,
            ["scope"] = "system/*.read",
        });
        server.Requests.Where(r => r.Target != "/token").Select(r => r.Authorization).ShouldBe(["Bearer first", "Bearer first"]);
        AssertNoSecret(first, second);
    }

    [Fact]
    public async Task GivenACachedTokenWithinAMinuteOfExpiry_WhenRead_ThenANewTokenIsFetched()
    {
        var tokens = new TokenEndpoint(("first", 3600), ("second", 3600));
        await using var server = new LoopbackHttpServer(tokens.Respond);
        using HttpFhirSourceClient client = Client(server, ClientCredentials(server));

        await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/_history"), CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(3540));
        FhirSourceRead read = await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/_history"), CancellationToken.None);

        read.ShouldBeOfType<FhirSourceRead.Succeeded>();
        server.Requests.Where(r => r.Target != "/token").Select(r => r.Authorization).ShouldBe(["Bearer first", "Bearer second"]);
    }

    [Fact]
    public async Task GivenATokenTheSourceRefuses_WhenRead_ThenTheTokenIsRefreshedOnceAndTheReadRetried()
    {
        var tokens = new TokenEndpoint(("revoked", 3600), ("fresh", 3600)) { Refused = "revoked" };
        await using var server = new LoopbackHttpServer(tokens.Respond);
        using HttpFhirSourceClient client = Client(server, ClientCredentials(server));

        FhirSourceRead read = await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/_history"), CancellationToken.None);
        FhirSourceRead again = await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/_history"), CancellationToken.None);

        read.ShouldBeOfType<FhirSourceRead.Succeeded>();
        again.ShouldBeOfType<FhirSourceRead.Succeeded>();
        server.Requests.Select(r => r.Target == "/token" ? "token" : r.Authorization)
            .ShouldBe(["token", "Bearer revoked", "token", "Bearer fresh", "Bearer fresh"]);
    }

    [Fact]
    public async Task GivenEveryTokenRefused_WhenRead_ThenItFailsAfterOneRefresh()
    {
        var tokens = new TokenEndpoint(("a", 3600), ("b", 3600), ("c", 3600)) { Refused = "*" };
        await using var server = new LoopbackHttpServer(tokens.Respond);
        using HttpFhirSourceClient client = Client(server, ClientCredentials(server));

        FhirSourceRead read = await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/_history"), CancellationToken.None);

        read.ShouldBe(new FhirSourceRead.Failed(HttpFhirSourceClient.Unauthorized));
        server.Requests.Count(r => r.Target == "/token").ShouldBe(2);
        AssertNoSecret(read);
    }

    [Fact]
    public async Task GivenAShortLivedToken_WhenReadingTwice_ThenItIsNotCached()
    {
        var tokens = new TokenEndpoint(("first", 60), ("second", null));
        await using var server = new LoopbackHttpServer(tokens.Respond);
        using HttpFhirSourceClient client = Client(server, ClientCredentials(server));

        await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/_history"), CancellationToken.None);
        await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/_history"), CancellationToken.None);

        server.Requests.Where(r => r.Target != "/token").Select(r => r.Authorization).ShouldBe(["Bearer first", "Bearer second"]);
    }

    [Theory]
    [InlineData(400, """{"error":"invalid_client","error_description":"Zq7Secret"}""")]
    [InlineData(200, "not json Zq7Secret")]
    [InlineData(200, """{"token_type":"Bearer","expires_in":3600}""")]
    [InlineData(200, """{"access_token":"","token_type":"Bearer"}""")]
    [InlineData(200, """{"access_token":"has space Zq7Secret","token_type":"Bearer"}""")]
    [InlineData(200, """{"access_token":"abc","token_type":"mac"}""")]
    [InlineData(200, """{"access_token":"abc"}""")]
    [InlineData(200, """{"access_token":"abc","token_type":"Bearer","expires_in":"soon"}""")]
    [InlineData(200, """["access_token"]""")]
    [InlineData(200, """{"access_token":"\ud800","token_type":"Bearer"}""")]
    [InlineData(200, """{"access_token":"abc","token_type":"\ud800"}""")]
    [InlineData(200, """{"access_token":"abc","token_type":"Bearer","expires_in":"\ud800"}""")]
    [InlineData(302, "")]
    public async Task GivenATokenEndpointThatIssuesNoUsableToken_WhenRead_ThenItFailsWithoutAskingTheSource(int status, string body)
    {
        await using var server = new LoopbackHttpServer(r => r.Target == "/token"
            ? new StubResponse(status, Encoding.UTF8.GetBytes(body)) { Headers = status == 302 ? [("Location", "/elsewhere")] : [] }
            : StubResponse.Json(200, HistoryPage));
        using HttpFhirSourceClient client = Client(server, ClientCredentials(server));

        FhirSourceRead read = await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/_history"), CancellationToken.None);

        read.ShouldBe(new FhirSourceRead.Failed("The token endpoint did not issue a usable access token."));
        server.Requests.ShouldAllBe(r => r.Target == "/token");
        AssertNoSecret(read);
    }

    [Fact]
    public async Task GivenATokenEndpointThatDoesNotAnswerInTime_WhenRead_ThenItFails()
    {
        await using var server = new LoopbackHttpServer(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return StubResponse.Empty(200);
        });
        using HttpFhirSourceClient client = Client(server, t =>
        {
            ClientCredentials(server)(t);
            t.RequestTimeout = TimeSpan.FromMilliseconds(200);
        });

        FhirSourceRead read = await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/_history"), CancellationToken.None);

        read.ShouldBe(new FhirSourceRead.Failed("The token endpoint did not answer within the request timeout."));
    }

    [Fact]
    public async Task GivenAnUnreachableTokenEndpoint_WhenRead_ThenItFails()
    {
        await using var server = new LoopbackHttpServer(_ => StubResponse.Json(200, HistoryPage));
        int port = LoopbackHttpServer.UnusedPort();
        using HttpFhirSourceClient client = Client(server, t =>
        {
            ClientCredentials(server)(t);
            t.Auth.TokenEndpoint = $"http://127.0.0.1:{port.ToString(CultureInfo.InvariantCulture)}/token";
        });

        FhirSourceRead read = await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/_history"), CancellationToken.None);

        read.ShouldBe(new FhirSourceRead.Failed("The token endpoint could not be reached, or broke off its response."));
        server.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenOneRecordingProxyOnBothHandlers_WhenALoopbackSourceIsReadWithClientCredentials_ThenNeitherTheTokenPostNorTheGetConsultsItWhileAnHttpsReadDoes()
    {
        // The client hands the proxy to its plaintext handler as well as its https one, so the plaintext path's silence is
        // its own UseProxy=false, not a proxy that never reached it; the https read shows the proxy did reach the client.
        await using var proxyServer = new LoopbackHttpServer(_ => StubResponse.Empty(502));
        var proxy = new RecordingProxy(new Uri(proxyServer.Origin));
        var tokens = new TokenEndpoint(("direct", 3600));
        await using var server = new LoopbackHttpServer(tokens.Respond);
        FhirSyncTenantOptions loopback = FhirSyncTestSettings.ValidTenant(Tenant);
        ClientCredentials(server)(loopback);
        FhirSyncTenantOptions https = FhirSyncTestSettings.ValidTenant();
        https.Auth.Mode = FhirSyncAuthMode.Bearer;
        https.Auth.BearerToken = BearerToken;
        using var client = new HttpFhirSourceClient(
            FhirSyncTestSettings.Settings(FhirSyncTestSettings.Integration((Tenant, server.Origin + "/fhir")), loopback, https), _time, proxy);

        FhirSourceRead read = await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/_history"), CancellationToken.None);

        proxy.Consulted.ShouldBeEmpty();
        proxyServer.Requests.ShouldBeEmpty();
        read.ShouldBeOfType<FhirSourceRead.Succeeded>();
        server.Requests.Select(r => $"{r.Method} {r.Target} {r.Authorization}").ShouldBe(["POST /token ", "GET /fhir/_history Bearer direct"]);

        FhirSourceRead tunnelled = await client.GetAsync(
            new TenantId(FhirSyncTestSettings.HttpsTenant), new Uri($"{FhirSyncTestSettings.HttpsSource}/_history"), CancellationToken.None);

        tunnelled.ShouldBe(new FhirSourceRead.Failed(HttpFhirSourceClient.Unreachable));
        proxy.Consulted.ShouldContain($"GetProxy {FhirSyncTestSettings.HttpsSource}/_history");
        proxy.Consulted.ShouldAllBe(consulted => consulted.EndsWith($" {FhirSyncTestSettings.HttpsSource}/_history", StringComparison.Ordinal));
        proxyServer.Requests.ShouldHaveSingleItem().Method.ShouldBe("CONNECT");
    }

    [Fact]
    public async Task GivenAProxyAndAnHttpsSource_WhenRead_ThenTheRequestIsTunnelledThroughTheProxyWithoutItsCredentials()
    {
        await using var proxyServer = new LoopbackHttpServer(_ => StubResponse.Empty(502));
        FhirSyncTenantOptions tenant = FhirSyncTestSettings.ValidTenant();
        tenant.Auth.Mode = FhirSyncAuthMode.Bearer;
        tenant.Auth.BearerToken = BearerToken;
        using var client = new HttpFhirSourceClient(
            FhirSyncTestSettings.Settings(null, tenant), _time, new RecordingProxy(new Uri(proxyServer.Origin)));

        FhirSourceRead read = await client.GetAsync(
            new TenantId(FhirSyncTestSettings.HttpsTenant), new Uri($"{FhirSyncTestSettings.HttpsSource}/_history"), CancellationToken.None);

        read.ShouldBe(new FhirSourceRead.Failed(HttpFhirSourceClient.Unreachable));
        StubRequest connect = proxyServer.Requests.ShouldHaveSingleItem();
        (connect.Method, connect.Target, connect.Authorization).ShouldBe(("CONNECT", "fhir.example.org:443", (string?)null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenEitherHandler_WhenCreated_ThenAnAbandonedResponseIsClosedRatherThanDrained(bool useProxy)
    {
        using SocketsHttpHandler handler = HttpFhirSourceClient.CreateHandler(useProxy, proxy: null);

        handler.MaxResponseDrainSize.ShouldBe(0);
        handler.ActivityHeadersPropagator.ShouldBeNull();
        handler.UseProxy.ShouldBe(useProxy);
    }

    [Fact]
    public async Task GivenTracingListenersAndAnAmbientActivity_WhenRead_ThenNoActivityOrDiagnosticEventCarriesTheRequestAndNoTraceHeaderIsSent()
    {
        string marker = "p" + Guid.NewGuid().ToString("N");
        ConcurrentQueue<string> traced = new();
        using var activities = new ActivityListener
        {
            ShouldListenTo = source => source.Name.Contains("System.Net", StringComparison.Ordinal),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => traced.Enqueue(
                string.Join(' ', [activity.OperationName, activity.DisplayName, .. activity.TagObjects.Select(t => $"{t.Key}={t.Value}")])),
        };
        ActivitySource.AddActivityListener(activities);

        // Each HttpHandlerDiagnosticListener subscription is disposed as well: disposing the AllListeners subscription
        // only stops discovery, so later requests from other tests would keep feeding this queue. Declared before it so
        // it is disposed after it, when no listener can be discovered any more.
        using var listenerSubscriptions = new Subscriptions();
        using IDisposable diagnostics = DiagnosticListener.AllListeners.Subscribe(new Observer<DiagnosticListener>(listener =>
        {
            if (listener.Name == "HttpHandlerDiagnosticListener")
            {
                listenerSubscriptions.Add(listener.Subscribe(new Observer<KeyValuePair<string, object?>>(e =>
                    traced.Enqueue($"{e.Key} {(e.Value?.GetType().GetProperty("Request")?.GetValue(e.Value) as HttpRequestMessage)?.RequestUri}"))));
            }
        }));
        await using var server = new LoopbackHttpServer(_ => StubResponse.Json(200, """{"resourceType":"Patient"}"""));
        using HttpFhirSourceClient client = Client(server, t =>
        {
            t.Auth.Mode = FhirSyncAuthMode.Bearer;
            t.Auth.BearerToken = BearerToken;
        });
        using var ambient = new Activity("sync-run");
        ambient.Start();

        FhirSourceRead read = await client.GetAsync(TenantId, new Uri($"{server.Origin}/fhir/Patient/{marker}"), CancellationToken.None);

        read.ShouldBeOfType<FhirSourceRead.Succeeded>();
        traced.Where(t => t.Contains(marker, StringComparison.Ordinal) || t.Contains(Secret, StringComparison.Ordinal)).ShouldBeEmpty();
        StubRequest request = server.Requests.ShouldHaveSingleItem();
        request.Headers.ContainsKey("traceparent").ShouldBeFalse();
        request.Headers.ContainsKey("Request-Id").ShouldBeFalse();
    }

    private static Action<FhirSyncTenantOptions> ClientCredentials(LoopbackHttpServer server) => t =>
    {
        t.Auth.Mode = FhirSyncAuthMode.ClientCredentials;
        t.Auth.TokenEndpoint = $"{server.Origin}/token";
        t.Auth.ClientId = "sync-client";
        t.Auth.ClientSecret = Secret;
        t.Auth.Scope = "system/*.read";
    };

    private static void AssertNoSecret(params FhirSourceRead[] reads)
    {
        foreach (FhirSourceRead read in reads)
        {
            string text = read is FhirSourceRead.Failed failed ? failed.Reason : read.ToString();
            text.ShouldNotContain(Secret, Case.Insensitive);
            text.ShouldNotContain("Bearer", Case.Sensitive);
        }
    }

    private static Dictionary<string, string> Form(string body) =>
        body.Split('&').Select(pair => pair.Split('=')).ToDictionary(
            pair => Uri.UnescapeDataString(pair[0].Replace('+', ' ')),
            pair => Uri.UnescapeDataString(pair[1].Replace('+', ' ')));

    private static Uri Expand(string pattern, LoopbackHttpServer server) => new(
        pattern
            .Replace("{origin}", server.Origin, StringComparison.Ordinal)
            .Replace("{port}", server.Port.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{unused}", LoopbackHttpServer.UnusedPort().ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal),
        UriKind.RelativeOrAbsolute);

    private static FhirSyncSettings Settings(string origin, Action<FhirSyncTenantOptions>? configure = null)
    {
        FhirSyncTenantOptions tenant = FhirSyncTestSettings.ValidTenant(Tenant);
        configure?.Invoke(tenant);
        return FhirSyncTestSettings.Settings(FhirSyncTestSettings.Integration((Tenant, origin + "/fhir")), tenant);
    }

    private HttpFhirSourceClient Client(LoopbackHttpServer server, Action<FhirSyncTenantOptions>? configure = null) =>
        new(Settings(server.Origin, configure), _time);

    /// <summary>
    /// A proxy for every destination, loopback included (the client, not the proxy, must decide to go direct), recording
    /// every time a handler consults it (<c>IsBypassed</c> or <c>GetProxy</c>, with the destination).
    /// </summary>
    private sealed class RecordingProxy(Uri address) : IWebProxy
    {
        private readonly ConcurrentQueue<string> _consulted = new();

        public ICredentials? Credentials { get; set; }

        public IReadOnlyList<string> Consulted => [.. _consulted];

        public Uri GetProxy(Uri destination)
        {
            _consulted.Enqueue($"GetProxy {destination.AbsoluteUri}");
            return address;
        }

        public bool IsBypassed(Uri host)
        {
            _consulted.Enqueue($"IsBypassed {host.AbsoluteUri}");
            return false;
        }
    }

    private sealed class Observer<T>(Action<T> onNext) : IObserver<T>
    {
        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void OnNext(T value) => onNext(value);
    }

    /// <summary>Subscriptions added from any thread, all disposed together.</summary>
    private sealed class Subscriptions : IDisposable
    {
        private readonly ConcurrentBag<IDisposable> _subscriptions = [];

        public void Add(IDisposable subscription) => _subscriptions.Add(subscription);

        public void Dispose()
        {
            while (_subscriptions.TryTake(out IDisposable? subscription))
            {
                subscription.Dispose();
            }
        }
    }

    /// <summary>
    /// A token endpoint at <c>/token</c> issuing the given tokens in order, and a source that answers 200 to a request
    /// bearing one of them, or 401 to the <see cref="Refused"/> token (<c>*</c>: every token).
    /// </summary>
    private sealed class TokenEndpoint(params (string Token, int? ExpiresIn)[] issued)
    {
        private int _next;

        public string? Refused { get; init; }

        public StubResponse Respond(StubRequest request)
        {
            if (request.Target == "/token")
            {
                (string token, int? expiresIn) = issued[Interlocked.Increment(ref _next) - 1];
                string expiry = expiresIn is { } seconds ? string.Create(CultureInfo.InvariantCulture, $",\"expires_in\":{seconds}") : string.Empty;
                return StubResponse.Json(200, $$"""{"access_token":"{{token}}","token_type":"Bearer"{{expiry}}}""");
            }

            bool refused = Refused == "*" || request.Authorization == $"Bearer {Refused}";
            return refused ? StubResponse.Json(401, "{}") : StubResponse.Json(200, HistoryPage);
        }
    }
}
