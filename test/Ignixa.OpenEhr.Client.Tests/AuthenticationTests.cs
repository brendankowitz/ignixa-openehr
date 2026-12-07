// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Net.Http.Headers;
using Ignixa.OpenEhr.Client.Tests.TestSupport;

namespace Ignixa.OpenEhr.Client.Tests;

public sealed class AuthenticationTests
{
    [Fact]
    public async Task GivenTokenProvider_WhenSendingTwoRequests_ThenEachCarriesTheCurrentBearerToken()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrJson).Respond(HttpStatusCode.OK, Fixtures.EhrJson);
        int calls = 0;
        OpenEhrClient client = TestClient.Create(handler, _ => ValueTask.FromResult<string?>($"token-{++calls}"));

        await client.GetEhrAsync(Fixtures.EhrId);
        await client.GetEhrAsync(Fixtures.EhrId);

        handler.Requests.Select(r => r.Header("Authorization")).ShouldBe(["Bearer token-1", "Bearer token-2"]);
    }

    [Fact]
    public async Task GivenTokenProvider_WhenSending_ThenProviderReceivesCallerCancellationToken()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrJson);
        using var cts = new CancellationTokenSource();
        CancellationToken observed = default;
        OpenEhrClient client = TestClient.Create(handler, ct =>
        {
            observed = ct;
            return ValueTask.FromResult<string?>("t");
        });

        await client.GetEhrAsync(Fixtures.EhrId, cts.Token);

        observed.ShouldBe(cts.Token);
    }

    [Fact]
    public async Task GivenProviderReturnsNull_WhenSending_ThenNoAuthorizationHeader()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrJson);

        await TestClient.Create(handler, _ => ValueTask.FromResult<string?>(null)).GetEhrAsync(Fixtures.EhrId);

        handler.SingleRequest.Header("Authorization").ShouldBeNull();
    }

    [Fact]
    public async Task GivenNoProvider_WhenSending_ThenNoAuthorizationHeader()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrJson);

        await TestClient.Create(handler).GetEhrAsync(Fixtures.EhrId);

        handler.SingleRequest.Header("Authorization").ShouldBeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc def")]
    [InlineData("abc\r\nX-Injected: secret")]
    [InlineData("caf\u00e9")]
    public async Task GivenInvalidToken_WhenSending_ThenThrowsWithoutSendingOrEchoingToken(string token)
    {
        var handler = new FakeHttpMessageHandler();

        InvalidOperationException exception = await Should.ThrowAsync<InvalidOperationException>(
            () => TestClient.Create(handler, _ => ValueTask.FromResult<string?>(token)).GetEhrAsync(Fixtures.EhrId));

        exception.Message.ShouldBe("The access token provider returned a value that is not a valid bearer token.");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenHttpServerRootAndToken_WhenSendingWithDefaults_ThenRefusesBeforeSendingWithoutEchoingTokenOrUri()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrJson);
        var client = new OpenEhrClient(new HttpClient(handler), HttpRoot, _ => ValueTask.FromResult<string?>(SecretToken));

        InvalidOperationException exception = await Should.ThrowAsync<InvalidOperationException>(() => client.GetEhrAsync(Fixtures.EhrId));

        exception.Message.ShouldBe(InsecureTransportMessage);
        exception.ToString().ShouldNotContain(SecretToken);
        exception.ToString().ShouldNotContain("insecure-ehr.example.org");
        exception.InnerException.ShouldBeNull();
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenHttpServerRootTokenAndExplicitDefault_WhenSending_ThenRefusesBeforeSending()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrJson);
        var client = new OpenEhrClient(new HttpClient(handler), HttpRoot, _ => ValueTask.FromResult<string?>(SecretToken), allowInsecureCredentialTransport: false);

        InvalidOperationException exception = await Should.ThrowAsync<InvalidOperationException>(() => client.GetEhrAsync(Fixtures.EhrId));

        exception.Message.ShouldBe(InsecureTransportMessage);
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenHttpsServerRootAndToken_WhenInsecureTransportNotAllowed_ThenSendsBearer()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrJson);
        var client = new OpenEhrClient(
            new HttpClient(handler),
            OpenEhrServiceAddress.SingleTenant(new Uri("https://ehr.example.org")),
            _ => ValueTask.FromResult<string?>(SecretToken),
            allowInsecureCredentialTransport: false);

        await client.GetEhrAsync(Fixtures.EhrId);

        handler.SingleRequest.Uri.ShouldStartWith("https://");
        handler.SingleRequest.Header("Authorization").ShouldBe($"Bearer {SecretToken}");
    }

    [Fact]
    public async Task GivenHttpServerRootAndProviderReturnsNull_WhenInsecureTransportNotAllowed_ThenSendsWithoutAuthorization()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrJson);
        var client = new OpenEhrClient(new HttpClient(handler), HttpRoot, _ => ValueTask.FromResult<string?>(null), allowInsecureCredentialTransport: false);

        await client.GetEhrAsync(Fixtures.EhrId);

        handler.SingleRequest.Uri.ShouldStartWith("http://");
        handler.SingleRequest.Header("Authorization").ShouldBeNull();
    }

    [Fact]
    public async Task GivenHttpServerRootAndNoProvider_WhenInsecureTransportNotAllowed_ThenSendsWithoutAuthorization()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrJson);
        var client = new OpenEhrClient(new HttpClient(handler), HttpRoot, accessTokenProvider: null, allowInsecureCredentialTransport: false);

        await client.GetEhrAsync(Fixtures.EhrId);

        handler.SingleRequest.Header("Authorization").ShouldBeNull();
    }

    [Fact]
    public async Task GivenHttpServerRootTokenAndInsecureTransportAllowed_WhenSending_ThenSendsBearer()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrJson);
        var client = new OpenEhrClient(new HttpClient(handler), HttpRoot, _ => ValueTask.FromResult<string?>(SecretToken), allowInsecureCredentialTransport: true);

        await client.GetEhrAsync(Fixtures.EhrId);

        handler.SingleRequest.Uri.ShouldStartWith("http://");
        handler.SingleRequest.Header("Authorization").ShouldBe($"Bearer {SecretToken}");
    }

    [Fact]
    public async Task GivenHttpServerRootAndCallerDefaultAuthorization_WhenInsecureTransportNotAllowed_ThenCallerHeaderIsNotInspected()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrJson);
        var httpClient = new HttpClient(handler);
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "caller-owned");
        var client = new OpenEhrClient(httpClient, HttpRoot, accessTokenProvider: null, allowInsecureCredentialTransport: false);

        await client.GetEhrAsync(Fixtures.EhrId);

        handler.SingleRequest.Header("Authorization").ShouldBe("Bearer caller-owned");
    }
    private const string SecretToken = "secret-token-value";

    private const string InsecureTransportMessage =
        "The access token was not sent because the request is not HTTPS. Use an https server root, or allow insecure credential transport for development only.";

    private static readonly OpenEhrServiceAddress HttpRoot = OpenEhrServiceAddress.SingleTenant(new Uri("http://insecure-ehr.example.org"));
}