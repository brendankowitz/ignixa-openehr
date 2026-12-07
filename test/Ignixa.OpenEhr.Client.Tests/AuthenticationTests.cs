// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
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
}
