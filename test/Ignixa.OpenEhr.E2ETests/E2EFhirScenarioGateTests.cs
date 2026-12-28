// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The combined gate of the FHIR scenarios, which need the openEHR stack, the FHIR server and the source-base setting.
/// Every part is evaluated; a configuration error comes first, then a failed probe of either server, and the scenarios
/// are skipped only when nothing fails and a server cannot be reached. These need no stack, so they are not E2E tests
/// and run in CI.
/// </summary>
public sealed class E2EFhirScenarioGateTests
{
    private const string MetadataPath = "/tenant/1/metadata";

    [Fact]
    public void GivenUnreachableOpenEhrAndFhirAnswering503_WhenResolveFhirScenario_ThenFailsWithTheFhirStatusAndDoesNotSkip()
    {
        using var fhir = new StubHttpServer(HttpStatusCode.ServiceUnavailable);

        StackTarget gate = E2EEnvironment.ResolveFhirScenario(Unreachable(), E2EEnvironment.ResolveFhir(fhir.Root + "tenant/1"), configuredSourceBase: null);

        gate.SkipReason.ShouldBeNull();
        gate.FailureReason.ShouldNotBeNull().ShouldContain(fhir.Root + "tenant/1");
        gate.FailureReason.ShouldContain("status 503");
    }

    [Fact]
    public void GivenUnreachableOpenEhrAndInvalidFhirUrl_WhenResolveFhirScenario_ThenFailsNamingTheFhirVariableAndDoesNotSkip()
    {
        StackTarget gate = E2EEnvironment.ResolveFhirScenario(Unreachable(), E2EEnvironment.ResolveFhir("not a url"), configuredSourceBase: null);

        gate.SkipReason.ShouldBeNull();
        gate.FailureReason.ShouldNotBeNull().ShouldContain(E2EEnvironment.FhirBaseUrlVariable);
    }

    [Theory]
    [InlineData("")]
    [InlineData("localhost:8081/tenant/1")]
    public void GivenUnreachableOpenEhrAndInvalidSourceBase_WhenResolveFhirScenario_ThenFailsNamingTheSourceBaseVariableAndDoesNotSkip(string sourceBase)
    {
        using var fhir = StubHttpServer.AnsweringOkOnlyAt(MetadataPath);

        StackTarget gate = E2EEnvironment.ResolveFhirScenario(Unreachable(), E2EEnvironment.ResolveFhir(fhir.Root + "tenant/1"), sourceBase);

        gate.SkipReason.ShouldBeNull();
        gate.FailureReason.ShouldNotBeNull().ShouldContain(E2EEnvironment.FhirSourceBaseVariable);
    }

    [Fact]
    public void GivenBothServersUnreachableAndInvalidSourceBase_WhenResolveFhirScenario_ThenFailsAndDoesNotSkip()
    {
        StackTarget gate = E2EEnvironment.ResolveFhirScenario(Unreachable(), UnreachableFhir(), configuredSourceBase: " ");

        gate.SkipReason.ShouldBeNull();
        gate.FailureReason.ShouldNotBeNull().ShouldContain(E2EEnvironment.FhirSourceBaseVariable);
    }

    [Fact]
    public void GivenOpenEhrAnswering500AndUnreachableFhir_WhenResolveFhirScenario_ThenFailsWithTheOpenEhrStatusAndDoesNotSkip()
    {
        using var openEhr = new StubHttpServer(HttpStatusCode.InternalServerError);

        StackTarget gate = E2EEnvironment.ResolveFhirScenario(E2EEnvironment.Resolve(openEhr.Root.ToString()), UnreachableFhir(), configuredSourceBase: null);

        gate.SkipReason.ShouldBeNull();
        gate.FailureReason.ShouldNotBeNull().ShouldContain(openEhr.Root.ToString());
        gate.FailureReason.ShouldContain("status 500");
    }

    [Fact]
    public void GivenOpenEhrAnswering500AndInvalidFhirUrlAndSourceBase_WhenResolveFhirScenario_ThenTheConfigurationErrorsComeBeforeTheProbeFailure()
    {
        using var openEhr = new StubHttpServer(HttpStatusCode.InternalServerError);

        StackTarget gate = E2EEnvironment.ResolveFhirScenario(E2EEnvironment.Resolve(openEhr.Root.ToString()), E2EEnvironment.ResolveFhir(""), configuredSourceBase: "");

        string failure = gate.FailureReason.ShouldNotBeNull();
        gate.SkipReason.ShouldBeNull();
        failure.IndexOf(E2EEnvironment.FhirBaseUrlVariable, StringComparison.Ordinal).ShouldBeInRange(0, failure.IndexOf("status 500", StringComparison.Ordinal));
        failure.IndexOf(E2EEnvironment.FhirSourceBaseVariable, StringComparison.Ordinal).ShouldBeInRange(0, failure.IndexOf("status 500", StringComparison.Ordinal));
    }

    [Fact]
    public void GivenBothServersUnreachable_WhenResolveFhirScenario_ThenSkipsNamingBoth()
    {
        StackTarget openEhr = Unreachable();
        StackTarget fhir = UnreachableFhir();

        StackTarget gate = E2EEnvironment.ResolveFhirScenario(openEhr, fhir, configuredSourceBase: null);

        gate.FailureReason.ShouldBeNull();
        gate.SkipReason.ShouldNotBeNull().ShouldContain(openEhr.SkipReason.ShouldNotBeNull());
        gate.SkipReason.ShouldContain(fhir.SkipReason.ShouldNotBeNull());
    }

    [Fact]
    public void GivenHealthyOpenEhrAndUnreachableFhir_WhenResolveFhirScenario_ThenSkipsWithTheFhirReason()
    {
        using var openEhr = new StubHttpServer(HttpStatusCode.OK);
        StackTarget fhir = UnreachableFhir();

        StackTarget gate = E2EEnvironment.ResolveFhirScenario(E2EEnvironment.Resolve(openEhr.Root.ToString()), fhir, configuredSourceBase: null);

        gate.FailureReason.ShouldBeNull();
        gate.SkipReason.ShouldBe(fhir.SkipReason);
    }

    [Fact]
    public void GivenUnreachableOpenEhrAndHealthyFhir_WhenResolveFhirScenario_ThenSkipsWithTheOpenEhrReason()
    {
        using var fhir = StubHttpServer.AnsweringOkOnlyAt(MetadataPath);
        StackTarget openEhr = Unreachable();

        StackTarget gate = E2EEnvironment.ResolveFhirScenario(openEhr, E2EEnvironment.ResolveFhir(fhir.Root + "tenant/1"), configuredSourceBase: null);

        gate.FailureReason.ShouldBeNull();
        gate.SkipReason.ShouldBe(openEhr.SkipReason);
    }

    [Fact]
    public void GivenBothServersHealthyAndValidSourceBase_WhenResolveFhirScenario_ThenRunsAgainstTheFhirBase()
    {
        using var openEhr = new StubHttpServer(HttpStatusCode.OK);
        using var fhir = StubHttpServer.AnsweringOkOnlyAt(MetadataPath);

        StackTarget gate = E2EEnvironment.ResolveFhirScenario(
            E2EEnvironment.Resolve(openEhr.Root.ToString()), E2EEnvironment.ResolveFhir(fhir.Root + "tenant/1"), "http://localhost:8081/tenant/1");

        gate.SkipReason.ShouldBeNull();
        gate.FailureReason.ShouldBeNull();
        E2EEnvironment.RequireHealthy(gate).AbsoluteUri.ShouldBe(fhir.Root + "tenant/1");
    }

    [Fact]
    public void GivenFailingGate_WhenRequireHealthy_ThenThrowsWithTheFailure()
    {
        using var fhir = new StubHttpServer(HttpStatusCode.ServiceUnavailable);
        StackTarget gate = E2EEnvironment.ResolveFhirScenario(Unreachable(), E2EEnvironment.ResolveFhir(fhir.Root + "tenant/1"), configuredSourceBase: null);

        Should.Throw<InvalidOperationException>(() => E2EEnvironment.RequireHealthy(gate)).Message.ShouldContain("status 503");
    }

    private static StackTarget Unreachable() => E2EEnvironment.Resolve("http://stack.invalid:18080", StubHttpServer.RefuseConnection);

    private static StackTarget UnreachableFhir() => E2EEnvironment.ResolveFhir("http://fhir.invalid:18081/tenant/1", StubHttpServer.RefuseConnection);
}
