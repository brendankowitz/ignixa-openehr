// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The combined gate of the purge scenarios, which need the purge overlay's openEHR server and its token issuer. As with
/// the FHIR gate, a failure of either fails the scenarios and they are skipped only when one cannot be reached. These need
/// no stack, so they are not E2E tests and run in CI.
/// </summary>
public sealed class E2EPurgeScenarioGateTests
{
    [Fact]
    public void GivenBothUnreachable_WhenResolvePurgeScenario_ThenSkipsNamingBoth()
    {
        StackTarget purge = E2EEnvironment.ResolvePurge(StubHttpServer.ClosedPort().ToString());
        StackTarget oidc = E2EEnvironment.ResolveOidc(StubHttpServer.ClosedPort().ToString());

        StackTarget gate = E2EEnvironment.ResolvePurgeScenario(purge, oidc);

        gate.FailureReason.ShouldBeNull();
        gate.SkipReason.ShouldNotBeNull().ShouldContain(purge.SkipReason.ShouldNotBeNull());
        gate.SkipReason.ShouldContain(oidc.SkipReason.ShouldNotBeNull());
    }

    [Fact]
    public void GivenPurgeServerAnswering503AndUnreachableIssuer_WhenResolvePurgeScenario_ThenFailsWithThePurgeStatusAndDoesNotSkip()
    {
        using var purge = new StubHttpServer(HttpStatusCode.ServiceUnavailable);

        StackTarget gate = E2EEnvironment.ResolvePurgeScenario(
            E2EEnvironment.ResolvePurge(purge.Root.ToString()), E2EEnvironment.ResolveOidc(StubHttpServer.ClosedPort().ToString()));

        gate.SkipReason.ShouldBeNull();
        gate.FailureReason.ShouldNotBeNull().ShouldContain("status 503");
    }

    [Fact]
    public void GivenUnreachablePurgeServerAndInvalidIssuerUrl_WhenResolvePurgeScenario_ThenFailsNamingTheIssuerVariableAndDoesNotSkip()
    {
        StackTarget gate = E2EEnvironment.ResolvePurgeScenario(
            E2EEnvironment.ResolvePurge(StubHttpServer.ClosedPort().ToString()), E2EEnvironment.ResolveOidc("not a url"));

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
}
