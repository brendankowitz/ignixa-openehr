// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The FHIR settings and the FHIR server's probe, against loopback stubs. The probe shares its transport and its
/// skip-or-fail classification with the openEHR probe (<see cref="E2EEnvironmentTests"/>), so these cover only what is
/// FHIR's own: its variables and defaults, the probed path under the base, and how the two gates combine. These need no
/// stack, so they are not E2E tests and run in CI.
/// </summary>
public sealed class E2EFhirEnvironmentTests
{
    private const string MetadataPath = "/tenant/1/metadata";

    [Fact]
    public void GivenFhirServerAnsweringMetadataUnderItsBasePath_WhenResolveFhir_ThenHealthyWithThatBase()
    {
        using var stub = StubHttpServer.AnsweringOkOnlyAt(MetadataPath);

        StackTarget target = E2EEnvironment.ResolveFhir(stub.Root + "tenant/1/");

        target.SkipReason.ShouldBeNull();
        target.FailureReason.ShouldBeNull();
        target.BaseUri.ShouldNotBeNull().AbsoluteUri.ShouldBe(stub.Root + "tenant/1");
    }

    [Fact]
    public void GivenFhirServerWithoutMetadataUnderTheConfiguredBase_WhenResolveFhir_ThenFailsWithStatusAndVariableAndDoesNotSkip()
    {
        using var stub = StubHttpServer.AnsweringOkOnlyAt(MetadataPath);

        StackTarget target = E2EEnvironment.ResolveFhir(stub.Root + "tenant/2");

        target.SkipReason.ShouldBeNull();
        target.FailureReason.ShouldNotBeNull().ShouldContain(stub.Root + "tenant/2");
        target.FailureReason.ShouldContain("/metadata");
        target.FailureReason.ShouldContain("status 404");
        target.FailureReason.ShouldContain(E2EEnvironment.FhirBaseUrlVariable);
    }

    [Fact]
    public void GivenFhirServerAnsweringServiceUnavailable_WhenResolveFhir_ThenFailsAndDoesNotSkip()
    {
        using var stub = new StubHttpServer(HttpStatusCode.ServiceUnavailable);

        StackTarget target = E2EEnvironment.ResolveFhir(stub.Root + "tenant/1");

        target.SkipReason.ShouldBeNull();
        target.FailureReason.ShouldNotBeNull().ShouldContain("status 503");
    }

    [Fact]
    public void GivenNothingListeningForFhir_WhenResolveFhir_ThenSkipsNamingTheFhirServerUrlAndVariable()
    {
        Uri closed = StubHttpServer.ClosedPort();

        StackTarget target = E2EEnvironment.ResolveFhir(closed + "tenant/1");

        target.FailureReason.ShouldBeNull();
        target.SkipReason.ShouldNotBeNull().ShouldContain(closed + "tenant/1");
        target.SkipReason.ShouldContain("FHIR server");
        target.SkipReason.ShouldContain(E2EEnvironment.FhirBaseUrlVariable);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a url")]
    [InlineData("ftp://localhost/tenant/1")]
    [InlineData("http://user:secret@localhost:18081/tenant/1")]
    public void GivenConfiguredButUnusableFhirBase_WhenResolveFhir_ThenFailsNamingTheFhirVariableWithoutEchoingIt(string configured)
    {
        StackTarget target = E2EEnvironment.ResolveFhir(configured);

        target.SkipReason.ShouldBeNull();
        target.BaseUri.ShouldBeNull();
        target.FailureReason.ShouldNotBeNull().ShouldContain(E2EEnvironment.FhirBaseUrlVariable);
        target.FailureReason.ShouldNotContain("secret");
    }

    [Fact]
    public void GivenAbsentFhirBaseVariable_WhenResolveFhir_ThenTheDefaultIsTheHostFacingTenantOneBase()
    {
        StackTarget target = E2EEnvironment.ResolveFhir(null);

        // Whatever the default address does on this machine (healthy, skipped or failing the probe), it is not a bad setting.
        target.FailureReason?.ShouldNotContain("is set but");
        target.BaseUri.ShouldNotBeNull().AbsoluteUri.ShouldBe("http://localhost:18081/tenant/1");
    }

    [Fact]
    public void GivenAbsentSourceBaseVariable_WhenResolveFhirSourceBase_ThenItIsTheBaseOpenEhrSeesTheSourceAt()
    {
        E2EEnvironment.ResolveFhirSourceBase(null).ShouldBe("http://localhost:8081/tenant/1");
    }

    [Fact]
    public void GivenSourceBaseWithAFinalSlash_WhenResolveFhirSourceBase_ThenTheSlashIsDropped()
    {
        E2EEnvironment.ResolveFhirSourceBase(" http://fhir.example:8081/r4/ ").ShouldBe("http://fhir.example:8081/r4");
    }

    [Theory]
    [InlineData("")]
    [InlineData("\t")]
    [InlineData("localhost:8081/tenant/1")]
    [InlineData("http://user:secret@localhost:8081/tenant/1")]
    [InlineData("http://localhost:8081/tenant/1?x=1")]
    public void GivenConfiguredButUnusableSourceBase_WhenResolveFhirSourceBase_ThenThrowsNamingTheVariableWithoutEchoingIt(string configured)
    {
        InvalidOperationException failure = Should.Throw<InvalidOperationException>(() => E2EEnvironment.ResolveFhirSourceBase(configured));

        failure.Message.ShouldContain(E2EEnvironment.FhirSourceBaseVariable);
        failure.Message.ShouldNotContain("secret");
    }

    [Fact]
    public void GivenHealthyOpenEhrAndUnreachableFhir_WhenFhirSkipReason_ThenSkipsWithTheFhirReason()
    {
        using var openEhr = new StubHttpServer(HttpStatusCode.OK);
        StackTarget fhir = E2EEnvironment.ResolveFhir(StubHttpServer.ClosedPort() + "tenant/1");

        string? reason = E2EEnvironment.FhirSkipReasonOf(E2EEnvironment.Resolve(openEhr.Root.ToString()), fhir);

        reason.ShouldBe(fhir.SkipReason);
    }

    [Fact]
    public void GivenUnreachableOpenEhrAndHealthyFhir_WhenFhirSkipReason_ThenSkipsWithTheOpenEhrReason()
    {
        using var fhirStub = StubHttpServer.AnsweringOkOnlyAt(MetadataPath);
        StackTarget openEhr = E2EEnvironment.Resolve(StubHttpServer.ClosedPort().ToString());

        string? reason = E2EEnvironment.FhirSkipReasonOf(openEhr, E2EEnvironment.ResolveFhir(fhirStub.Root + "tenant/1"));

        reason.ShouldBe(openEhr.SkipReason);
    }

    // A broken openEHR stack must fail the FHIR scenarios visibly, even when the FHIR server is missing too.
    [Fact]
    public void GivenFailingOpenEhrAndUnreachableFhir_WhenFhirSkipReason_ThenDoesNotSkip()
    {
        using var openEhr = new StubHttpServer(HttpStatusCode.InternalServerError);

        string? reason = E2EEnvironment.FhirSkipReasonOf(
            E2EEnvironment.Resolve(openEhr.Root.ToString()),
            E2EEnvironment.ResolveFhir(StubHttpServer.ClosedPort() + "tenant/1"));

        reason.ShouldBeNull();
    }

    [Fact]
    public void GivenHealthyOpenEhrAndFhir_WhenFhirSkipReason_ThenDoesNotSkip()
    {
        using var openEhr = new StubHttpServer(HttpStatusCode.OK);
        using var fhirStub = StubHttpServer.AnsweringOkOnlyAt(MetadataPath);

        string? reason = E2EEnvironment.FhirSkipReasonOf(
            E2EEnvironment.Resolve(openEhr.Root.ToString()),
            E2EEnvironment.ResolveFhir(fhirStub.Root + "tenant/1"));

        reason.ShouldBeNull();
    }
}
