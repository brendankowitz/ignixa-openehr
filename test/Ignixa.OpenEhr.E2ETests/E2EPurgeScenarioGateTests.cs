// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using System.Net.Sockets;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The combined gate of the purge scenarios: a broken or partial overlay fails; only a wholly unreachable overlay
/// skips. These tests use HTTP stubs and run in CI without the stack.
/// </summary>
public sealed class E2EPurgeScenarioGateTests
{
    [Fact]
    public void GivenBothUnreachable_WhenResolvePurgeScenario_ThenSkipsNamingBoth()
    {
        StackTarget purge = UnreachablePurge();
        StackTarget oidc = UnreachableOidc();

        StackTarget gate = E2EEnvironment.ResolvePurgeScenario(purge, oidc);

        gate.FailureReason.ShouldBeNull();
        gate.SkipReason.ShouldNotBeNull().ShouldContain(purge.SkipReason.ShouldNotBeNull());
        gate.SkipReason.ShouldContain(oidc.SkipReason.ShouldNotBeNull());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenExactlyOneEndpointReachable_WhenResolvePurgeScenario_ThenFailsNamingTheUnreachableEndpoint(bool purgeReachable)
    {
        using var healthy = new StubHttpServer(HttpStatusCode.OK);
        StackTarget purge = purgeReachable ? E2EEnvironment.ResolvePurge(healthy.Root.ToString()) : UnreachablePurge();
        StackTarget oidc = purgeReachable ? UnreachableOidc() : E2EEnvironment.ResolveOidc(healthy.Root.ToString());
        string unavailable = (purgeReachable ? oidc : purge).SkipReason.ShouldNotBeNull();

        StackTarget gate = E2EEnvironment.ResolvePurgeScenario(purge, oidc);

        gate.SkipReason.ShouldBeNull();
        gate.FailureReason.ShouldNotBeNull().ShouldContain(unavailable);
        Should.Throw<InvalidOperationException>(() => E2EEnvironment.RequireHealthy(gate)).Message.ShouldContain(unavailable);
    }

    [Fact]
    public void GivenPurgeServerAnswering503AndUnreachableIssuer_WhenResolvePurgeScenario_ThenFailsWithThePurgeStatusAndDoesNotSkip()
    {
        using var purge = new StubHttpServer(HttpStatusCode.ServiceUnavailable);

        StackTarget gate = E2EEnvironment.ResolvePurgeScenario(
            E2EEnvironment.ResolvePurge(purge.Root.ToString()), UnreachableOidc());

        gate.SkipReason.ShouldBeNull();
        gate.FailureReason.ShouldNotBeNull().ShouldContain("status 503");
    }

    [Fact]
    public void GivenUnreachablePurgeServerAndInvalidIssuerUrl_WhenResolvePurgeScenario_ThenFailsNamingTheIssuerVariableAndDoesNotSkip()
    {
        StackTarget gate = E2EEnvironment.ResolvePurgeScenario(
            UnreachablePurge(), E2EEnvironment.ResolveOidc("not a url"));

        gate.SkipReason.ShouldBeNull();
        gate.FailureReason.ShouldNotBeNull().ShouldContain(E2EEnvironment.OidcBaseUrlVariable);
    }

    [Fact]
    public void GivenBothHealthy_WhenResolvePurgeScenario_ThenRunsAgainstThePurgeServer()
    {
        using var purge = new StubHttpServer(HttpStatusCode.OK);
        using var oidc = new StubHttpServer(HttpStatusCode.OK);

        StackTarget gate = E2EEnvironment.ResolvePurgeScenario(E2EEnvironment.ResolvePurge(purge.Root.ToString()), E2EEnvironment.ResolveOidc(oidc.Root.ToString()));

        gate.SkipReason.ShouldBeNull();
        gate.FailureReason.ShouldBeNull();
        E2EEnvironment.RequireHealthy(gate).ShouldBe(purge.Root);
    }

    private static StackTarget UnreachablePurge() => E2EEnvironment.ResolvePurge(configured: null, RefuseConnection);

    private static StackTarget UnreachableOidc() => E2EEnvironment.ResolveOidc(configured: null, RefuseConnection);

    private static void RefuseConnection(SocketsHttpHandler handler)
        => handler.ConnectCallback = (_, _) => throw new SocketException((int)SocketError.ConnectionRefused);
}
