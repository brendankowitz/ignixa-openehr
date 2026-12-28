// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using Ignixa.OpenEhr.Client;

namespace Ignixa.OpenEhr.E2ETests;

public sealed class E2EPurgeTransportTests
{
    private const string DummyToken = "test-token";

    [Theory]
    [InlineData("http://purge.example.invalid")]
    [InlineData("http://localhost.example.invalid")]
    [InlineData("http://192.0.2.1")]
    public void GivenNonLoopbackHttp_WhenCreatingClientWithBearer_ThenRejectsTheConfiguration(string url)
    {
        InvalidOperationException exception = Should.Throw<InvalidOperationException>(
            () => E2EPurgeStack.Client(new Uri(url), DummyToken));

        exception.Message.ShouldContain(E2EEnvironment.PurgeBaseUrlVariable);
        exception.Message.ShouldNotContain(DummyToken);
    }

    [Theory]
    [InlineData("http://localhost", DummyToken)]
    [InlineData("http://[::1]", DummyToken)]
    [InlineData("https://purge.example.invalid", DummyToken)]
    [InlineData("http://purge.example.invalid", null)]
    public void GivenAllowedTransport_WhenCreatingPurgeClient_ThenAcceptsTheConfiguration(string url, string? token)
    {
        E2EPurgeStack.Client(new Uri(url), token).ShouldNotBeNull();
    }

    [Theory]
    [InlineData("http://issuer.example.invalid")]
    [InlineData("http://localhost.example.invalid")]
    public async Task GivenNonLoopbackHttpIssuer_WhenRequestingToken_ThenRejectsBeforeSendingCredentials(string url)
    {
        using var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            ConnectCallback = (_, _) => throw new InvalidOperationException("Unexpected issuer connection."),
        };
        using var http = new HttpClient(handler, disposeHandler: false);

        InvalidOperationException failure = await Should.ThrowAsync<InvalidOperationException>(() =>
            E2EPurgeStack.TokenAsync(new Uri(url), http, CancellationToken.None));

        failure.Message.ShouldContain(E2EEnvironment.OidcBaseUrlVariable);
    }

    [Fact]
    public async Task GivenLoopbackHttpRedirect_WhenPurgingWithBearer_ThenTheRedirectIsNotFollowed()
    {
        using var target = new StubHttpServer(HttpStatusCode.NoContent);
        using var redirecting = StubHttpServer.Redirecting(target.Root);
        OpenEhrClient client = E2EPurgeStack.Client(redirecting.Root, DummyToken);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => client.PurgeEhrAsync("1a491b97-c7db-4bf7-8e34-dd7a44f84619"));

        exception.StatusCode.ShouldBe(HttpStatusCode.Found);
    }
}
