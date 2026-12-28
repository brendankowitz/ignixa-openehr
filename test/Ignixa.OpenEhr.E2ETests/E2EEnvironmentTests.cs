// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using System.Net.Sockets;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The skip-or-fail decision for the E2E tests, against loopback stubs. Only a stack that cannot be reached skips; every
/// other outcome (a bad status, a redirect, a broken response, a TLS failure, a bad address) fails the tests visibly.
/// These need no stack, so they are not E2E tests and run in CI.
/// </summary>
public sealed class E2EEnvironmentTests
{
    [Fact]
    public void GivenNothingListening_WhenResolve_ThenSkipsNamingTheUrlAndVariable()
    {
        var closed = new Uri("http://stack.invalid:18080");

        StackTarget target = E2EEnvironment.Resolve(closed.ToString(), StubHttpServer.RefuseConnection);

        target.SkipReason.ShouldNotBeNull().ShouldContain(closed.ToString());
        target.SkipReason.ShouldContain(E2EEnvironment.BaseUrlVariable);
        target.FailureReason.ShouldBeNull();
    }

    // The failures below are injected at the connection step, as the network would raise them, so these do not depend on
    // DNS, a proxy or how this machine answers a closed port.
    [Theory]
    [InlineData(SocketError.HostNotFound)]
    [InlineData(SocketError.NoData)]
    [InlineData(SocketError.ConnectionRefused)]
    [InlineData(SocketError.NetworkUnreachable)]
    [InlineData(SocketError.HostUnreachable)]
    public void GivenSocketFailureWhileConnecting_WhenResolve_ThenSkips(SocketError error)
    {
        StackTarget target = E2EEnvironment.Resolve("http://stack.example:18080", handler => handler.ConnectCallback = (_, _) => throw new SocketException((int)error));

        target.SkipReason.ShouldNotBeNull().ShouldContain("http://stack.example:18080/");
        target.SkipReason.ShouldContain(E2EEnvironment.BaseUrlVariable);
        target.FailureReason.ShouldBeNull();
    }

    [Fact]
    public void GivenNameResolutionFailureWhileConnecting_WhenResolve_ThenSkips()
    {
        StackTarget target = E2EEnvironment.Resolve(
            "http://stack.example:18080",
            handler => handler.ConnectCallback = (_, _) => throw new HttpRequestException(HttpRequestError.NameResolutionError, "name resolution failed"));

        target.SkipReason.ShouldNotBeNull().ShouldContain(E2EEnvironment.BaseUrlVariable);
        target.FailureReason.ShouldBeNull();
    }

    [Fact]
    public void GivenStackThatNeverAnswers_WhenResolve_ThenSkipsAfterTheProbeTimeout()
    {
        using var stub = StubHttpServer.Silent();

        StackTarget target = E2EEnvironment.Resolve(stub.Root.ToString());

        target.SkipReason.ShouldNotBeNull().ShouldContain("2 s");
        target.FailureReason.ShouldBeNull();
    }

    // Any byte from the server is an answer: a response that starts and then stalls, before or after its status line, is
    // a broken server, never a missing one.
    [Theory]
    [InlineData("HTTP/1.1 503 Service Unavailable\r\n")]
    [InlineData("HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\n")]
    [InlineData("HTTP/1.1 5")]
    public void GivenStackThatStartsAResponseAndStalls_WhenResolve_ThenFailsAsStalledAndDoesNotSkip(string partialResponse)
    {
        using var stub = StubHttpServer.SendingThenStalling(partialResponse);

        StackTarget target = E2EEnvironment.Resolve(stub.Root.ToString());

        AssertFails(target, stub.Root, "stalled");
        target.FailureReason.ShouldNotBeNull().ShouldContain("2 s");
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.NotFound)]
    public void GivenStackAnsweringNonSuccess_WhenResolve_ThenDoesNotSkipAndFailsWithUrlAndStatus(HttpStatusCode status)
    {
        using var stub = new StubHttpServer(status);

        StackTarget target = E2EEnvironment.Resolve(stub.Root.ToString());

        AssertFails(target, stub.Root, $"status {(int)status}");
    }

    [Fact]
    public void GivenStackSendingNonSuccessHeadersThenStallingTheBody_WhenResolve_ThenDoesNotSkipAndFailsWithUrlAndStatus()
    {
        using var stub = new StubHttpServer(HttpStatusCode.ServiceUnavailable, stallBody: true);

        StackTarget target = E2EEnvironment.Resolve(stub.Root.ToString());

        AssertFails(target, stub.Root, "status 503");
    }

    [Fact]
    public void GivenRedirectToAnUnhealthyEndpoint_WhenResolve_ThenFailsWithTheRedirectStatusAndDoesNotSkip()
    {
        using var unhealthy = new StubHttpServer(HttpStatusCode.ServiceUnavailable);
        using var stub = StubHttpServer.Redirecting(unhealthy.Root);

        StackTarget target = E2EEnvironment.Resolve(stub.Root.ToString());

        AssertFails(target, stub.Root, "status 302");
    }

    [Fact]
    public void GivenRedirectToAHealthyEndpoint_WhenResolve_ThenFailsAndIsNotHealthy()
    {
        using var healthy = new StubHttpServer(HttpStatusCode.OK);
        using var stub = StubHttpServer.Redirecting(new Uri(healthy.Root, "/health/live"));

        StackTarget target = E2EEnvironment.Resolve(stub.Root.ToString());

        AssertFails(target, stub.Root, "status 302");
    }

    [Fact]
    public void GivenMalformedStatusLine_WhenResolve_ThenFailsAsInvalidResponse()
    {
        using var stub = StubHttpServer.SendingRaw("THIS IS NOT HTTP\r\n\r\n");

        StackTarget target = E2EEnvironment.Resolve(stub.Root.ToString());

        AssertFails(target, stub.Root, nameof(HttpRequestError.InvalidResponse));
    }

    [Fact]
    public void GivenConnectionClosedBeforeAnyResponseByte_WhenResolve_ThenFailsAsAbortedResponse()
    {
        using var stub = StubHttpServer.ClosingAfterRequest();

        StackTarget target = E2EEnvironment.Resolve(stub.Root.ToString());

        AssertFails(target, stub.Root, nameof(HttpRequestError.ResponseEnded));
    }

    [Fact]
    public void GivenHttpsUrlAgainstAPlainHttpStub_WhenResolve_ThenFailsAsSecureConnectionError()
    {
        using var stub = StubHttpServer.SendingRaw("HTTP/1.1 200 OK\r\nContent-Length: 0\r\n\r\n");
        var https = new UriBuilder(stub.Root) { Scheme = Uri.UriSchemeHttps, Port = stub.Root.Port }.Uri;

        StackTarget target = E2EEnvironment.Resolve(https.ToString());

        AssertFails(target, https, nameof(HttpRequestError.SecureConnectionError));
    }

    [Theory]
    [InlineData("localhost:18080")]
    [InlineData("ftp://localhost/")]
    [InlineData("not a url")]
    [InlineData("http://user:secret@localhost:18080")]
    [InlineData("http://localhost:18080/?q=1")]
    [InlineData("http://localhost:18080/#fragment")]
    public void GivenConfiguredButInvalidAddress_WhenResolve_ThenFailsWithoutEchoingItAndDoesNotSkip(string configured)
    {
        StackTarget target = E2EEnvironment.Resolve(configured);

        target.SkipReason.ShouldBeNull();
        target.FailureReason.ShouldNotBeNull().ShouldContain(E2EEnvironment.BaseUrlVariable);
        target.FailureReason.ShouldNotContain("secret");
        target.FailureReason.ShouldNotContain(configured);
        target.BaseUri.ShouldBeNull();
    }

    // A variable that is set but empty or whitespace-only is a configuration mistake, not "unset": it must not quietly
    // fall back to the default address (and then skip). Only an absent variable (null) means the default.
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t")]
    public void GivenConfiguredButBlankAddress_WhenResolve_ThenFailsAndDoesNotSkip(string configured)
    {
        StackTarget target = E2EEnvironment.Resolve(configured);

        target.SkipReason.ShouldBeNull();
        target.FailureReason.ShouldNotBeNull().ShouldContain(E2EEnvironment.BaseUrlVariable);
        target.BaseUri.ShouldBeNull();
    }

    [Fact]
    public void GivenAbsentVariable_WhenResolve_ThenItIsNotAConfigurationError()
    {
        StackTarget target = E2EEnvironment.Resolve(null);

        // Whatever the default address does on this machine (healthy, skipped or failing the probe), it is not a bad setting.
        target.FailureReason?.ShouldNotContain("is set but");
        target.BaseUri?.Port.ShouldBe(18080);
    }

    [Fact]
    public void GivenStackAnsweringOk_WhenResolve_ThenNeitherSkipsNorFails()
    {
        using var stub = new StubHttpServer(HttpStatusCode.OK);

        StackTarget target = E2EEnvironment.Resolve(stub.Root.ToString());

        target.SkipReason.ShouldBeNull();
        target.FailureReason.ShouldBeNull();
        target.BaseUri.ShouldNotBeNull().AbsoluteUri.ShouldBe(stub.Root.AbsoluteUri);
    }

    [Fact]
    public void GivenFailingTarget_WhenRequireHealthy_ThenThrowsWithUrlAndStatus()
    {
        using var stub = new StubHttpServer(HttpStatusCode.InternalServerError);
        StackTarget target = E2EEnvironment.Resolve(stub.Root.ToString());

        InvalidOperationException failure = Should.Throw<InvalidOperationException>(() => E2EEnvironment.RequireHealthy(target));

        failure.Message.ShouldContain(stub.Root.ToString());
        failure.Message.ShouldContain("status 500");
    }

    [Fact]
    public void GivenInvalidAddress_WhenRequireHealthy_ThenThrowsNamingTheVariable()
    {
        StackTarget target = E2EEnvironment.Resolve("ftp://localhost/");

        Should.Throw<InvalidOperationException>(() => E2EEnvironment.RequireHealthy(target)).Message.ShouldContain(E2EEnvironment.BaseUrlVariable);
    }

    [Fact]
    public void GivenHealthyStack_WhenRequireHealthy_ThenReturnsItsRoot()
    {
        using var stub = new StubHttpServer(HttpStatusCode.OK);

        Uri root = E2EEnvironment.RequireHealthy(E2EEnvironment.Resolve(stub.Root.ToString()));

        root.AbsoluteUri.ShouldBe(stub.Root.AbsoluteUri);
    }

    private static void AssertFails(StackTarget target, Uri root, string expectedDetail)
    {
        target.SkipReason.ShouldBeNull();
        target.FailureReason.ShouldNotBeNull().ShouldContain(root.ToString());
        target.FailureReason.ShouldContain(expectedDetail);
    }
}
