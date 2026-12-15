// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The skip-or-fail decision for the E2E tests, against loopback stubs. These need no stack, so they are not E2E tests
/// and run in CI.
/// </summary>
public sealed class E2EEnvironmentTests
{
    [Fact]
    public void GivenNothingListening_WhenResolve_ThenSkipsNamingTheUrlAndVariable()
    {
        Uri closed = StubHttpServer.ClosedPort();

        StackTarget target = E2EEnvironment.Resolve(closed.ToString());

        target.SkipReason.ShouldNotBeNull().ShouldContain(closed.ToString());
        target.SkipReason.ShouldContain(E2EEnvironment.BaseUrlVariable);
        target.UnhealthyReason.ShouldBeNull();
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.NotFound)]
    public void GivenStackAnsweringNonSuccess_WhenResolve_ThenDoesNotSkipAndFailsWithUrlAndStatus(HttpStatusCode status)
    {
        using var stub = new StubHttpServer(status);

        StackTarget target = E2EEnvironment.Resolve(stub.Root.ToString());

        target.SkipReason.ShouldBeNull();
        target.UnhealthyReason.ShouldNotBeNull().ShouldContain(stub.Root.ToString());
        target.UnhealthyReason.ShouldContain($"status {(int)status}");
    }

    [Fact]
    public void GivenStackSendingNonSuccessHeadersThenStallingTheBody_WhenResolve_ThenDoesNotSkipAndFailsWithUrlAndStatus()
    {
        using var stub = new StubHttpServer(HttpStatusCode.ServiceUnavailable, stallBody: true);

        StackTarget target = E2EEnvironment.Resolve(stub.Root.ToString());

        target.SkipReason.ShouldBeNull();
        target.UnhealthyReason.ShouldNotBeNull().ShouldContain(stub.Root.ToString());
        target.UnhealthyReason.ShouldContain("status 503");
    }

    [Fact]
    public void GivenStackAnsweringOk_WhenResolve_ThenNeitherSkipsNorFails()
    {
        using var stub = new StubHttpServer(HttpStatusCode.OK);

        StackTarget target = E2EEnvironment.Resolve(stub.Root.ToString());

        target.SkipReason.ShouldBeNull();
        target.UnhealthyReason.ShouldBeNull();
        target.BaseUri.ShouldNotBeNull().AbsoluteUri.ShouldBe(stub.Root.AbsoluteUri);
    }

    [Theory]
    [InlineData("localhost:18080")]
    [InlineData("ftp://localhost/")]
    [InlineData("http://user:secret@localhost:18080")]
    [InlineData("http://localhost:18080/?q=1")]
    public void GivenUnusableAddress_WhenResolve_ThenSkipsWithoutEchoingIt(string configured)
    {
        StackTarget target = E2EEnvironment.Resolve(configured);

        target.SkipReason.ShouldNotBeNull().ShouldContain(E2EEnvironment.BaseUrlVariable);
        target.SkipReason.ShouldNotContain("secret");
        target.UnhealthyReason.ShouldBeNull();
    }

    [Fact]
    public void GivenStackAnsweringNonSuccess_WhenRequireHealthy_ThenThrowsWithUrlAndStatus()
    {
        using var stub = new StubHttpServer(HttpStatusCode.InternalServerError);
        StackTarget target = E2EEnvironment.Resolve(stub.Root.ToString());

        InvalidOperationException failure = Should.Throw<InvalidOperationException>(() => E2EEnvironment.RequireHealthy(target));

        failure.Message.ShouldContain(stub.Root.ToString());
        failure.Message.ShouldContain("status 500");
    }

    [Fact]
    public void GivenHealthyStack_WhenRequireHealthy_ThenReturnsItsRoot()
    {
        using var stub = new StubHttpServer(HttpStatusCode.OK);

        Uri root = E2EEnvironment.RequireHealthy(E2EEnvironment.Resolve(stub.Root.ToString()));

        root.AbsoluteUri.ShouldBe(stub.Root.AbsoluteUri);
    }
}
