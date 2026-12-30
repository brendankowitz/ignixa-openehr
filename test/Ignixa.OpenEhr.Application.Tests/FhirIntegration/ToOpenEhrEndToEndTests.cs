// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.Json;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.FhirConnect;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using static Ignixa.OpenEhr.Application.Tests.FhirIntegration.FhirIntegrationHarness;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// <c>$toopenehr</c> end to end over the real engine: a tenant bootstrapped from the vendored blood pressure slice
/// converts the engine tests' blood pressure Observation and links its entries to the Patient the engine names, unless
/// that Patient is on another FHIR server; and an input past the raw-ingress limit is answered with the engine's limit
/// issue rather than an exception.
/// </summary>
public sealed class ToOpenEhrEndToEndTests : IDisposable
{
    private readonly FhirIntegrationHarness _harness = new();
    private readonly ToOpenEhrHandler _handler;

    public ToOpenEhrEndToEndTests()
    {
        _handler = new ToOpenEhrHandler(_harness.Settings, _harness.Transformer, _harness.Time);
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task GivenABootstrappedTenant_WhenConvertingTheBloodPressureObservation_ThenTheParametersCarryItsComposition()
    {
        await BootstrapBloodPressureAsync();

        ToOpenEhrView view = (await HandleAsync(Utf8(BloodPressureObservation))).Value;

        Composition composition = view.Composition.ShouldNotBeNull();
        composition.ArchetypeDetails!.TemplateId!.Value.ShouldBe(BloodPressureTemplateId);
        composition.Composer.ShouldBeOfType<PartyIdentified>().Name.ShouldBe("Integration composer");
        LinkedPatient(composition).ShouldBe("p1");
        view.Issues.ShouldNotContain(issue => issue.Severity != FhirConnectIssueSeverity.Warning);
        view.Warnings.ShouldBeEmpty();
        view.SourceAdmitted.ShouldBeTrue();

        using JsonDocument written = JsonDocument.Parse(Write(view));
        JsonElement[] parameters = [.. written.RootElement.GetProperty("parameter").EnumerateArray()];
        parameters.Select(p => p.GetProperty("name").GetString()).ShouldBe(["composition", "fidelity", "outcome", "sourceAdmitted"]);
        OpenEhrJson.Deserialize<Composition>(parameters[0].GetProperty("valueString").GetString()!)
            .ArchetypeDetails!.TemplateId!.Value.ShouldBe(BloodPressureTemplateId);
        parameters[2].GetProperty("resource").GetProperty("issue").GetArrayLength().ShouldBe(view.Issues.Count);
        parameters[3].GetProperty("valueBoolean").GetBoolean().ShouldBeTrue();
        (await _harness.Store.ListSummariesAsync(Tenant, CancellationToken.None)).ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData("https://fhir.example.org/r4/Patient/p1")]
    [InlineData("https://fhir.example.org:443/r4/Patient/p1")]
    public async Task GivenAnAbsolutePatientReferenceToTheSourceServer_WhenConverting_ThenTheEntriesAreLinkedInTheConfiguredNamespace(string reference)
    {
        await BootstrapBloodPressureAsync();

        ToOpenEhrView view = (await HandleAsync(Utf8(BloodPressureObservationWith(subjectReference: reference)))).Value;

        LinkedPatient(view.Composition.ShouldNotBeNull()).ShouldBe("p1");
        Observation entry = (Observation)view.Composition!.Content![0];
        ((PartySelf)entry.Subject!).ExternalRef!.Namespace.ShouldBe(SourceBaseUrl);
        view.Warnings.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("https://other.example.org/fhir/Patient/p1")]
    [InlineData("https://fhir.example.org/r4b/Patient/p1")]
    [InlineData("http://fhir.example.org/r4/Patient/p1")]
    public async Task GivenAnAbsolutePatientReferenceToAnotherFhirServer_WhenConverting_ThenTheEntriesAreNotLinkedAndAWarningSaysWhy(string reference)
    {
        await BootstrapBloodPressureAsync();

        ToOpenEhrView view = (await HandleAsync(Utf8(BloodPressureObservationWith(subjectReference: reference)))).Value;

        view.SourceAdmitted.ShouldBeTrue();
        LinkedPatient(view.Composition.ShouldNotBeNull()).ShouldBeNull();
        view.Warnings.ShouldBe(["The source's Patient belongs to another FHIR server, so the entries are not linked to it."]);
    }

    [Theory]
    [InlineData("Group/g")]
    [InlineData(null)]
    public async Task GivenAnAdmittedSourceWithoutAPatientSubject_WhenConverting_ThenTheEntriesAreNotLinkedWithoutAWarning(string? reference)
    {
        await BootstrapBloodPressureAsync();

        ToOpenEhrView view = (await HandleAsync(Utf8(BloodPressureObservationWith(subjectReference: reference)))).Value;

        view.SourceAdmitted.ShouldBeTrue();
        LinkedPatient(view.Composition.ShouldNotBeNull()).ShouldBeNull();
        view.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAnInputPastTheRawIngressLimit_WhenConverting_ThenTheEngineLimitIssueIsAnsweredAsALimit()
    {
        await BootstrapBloodPressureAsync();
        byte[] body = Utf8("""{"resourceType":"Observation","id":"bp",""" + new string(' ', 9 * 1024 * 1024) + "\"status\":\"final\"}");

        ToOpenEhrView view = (await HandleAsync(body)).Value;

        FhirConnectIssue limit = view.Issues.ShouldHaveSingleItem();
        (limit.Code, limit.Category, limit.Severity).ShouldBe((FhirConnectIssueCodes.InputLimit, FhirConnectIssueCategory.Limit, FhirConnectIssueSeverity.Error));
        view.SourceAdmitted.ShouldBeFalse();
        string written = Write(view);
        written.ShouldContain("\"severity\":\"error\",\"code\":\"too-costly\"");
        written.ShouldContain("\"valueCode\":\"limit\"");
    }

    [Fact]
    public async Task GivenATenantLanguageTheTemplateDoesNotHave_WhenConverting_ThenTheBuilderRefusesTheCompositionAsAFatalIssueNotAProblem()
    {
        using var harness = new FhirIntegrationHarness(language: "de");
        harness.CopyBloodPressure(Tenant);
        (await harness.BootstrapAsync(Tenant)).Value.EngineRegistered.ShouldBeTrue();
        var handler = new ToOpenEhrHandler(harness.Settings, harness.Transformer, harness.Time);

        ToOpenEhrView view = (await handler.HandleAsync(
            new ToOpenEhrCommand(Tenant, Utf8(BloodPressureObservation), FhirVersion.R4, BloodPressureTemplateId), CancellationToken.None)).Value;

        view.Composition.ShouldBeNull();
        view.Issues.ShouldContain(issue => issue.Severity == FhirConnectIssueSeverity.Fatal
            && issue.Code == FhirConnectIssueCodes.TemplateConstraint && issue.OpenEhrPath == "/name");
    }

    [Fact]
    public async Task GivenAMappingNamedWithAPrivateMarker_WhenItsIssueIsWritten_ThenTheMarkerIsNotInTheParameters()
    {
        const string Marker = "zz-private-marker-5f1c";
        await _harness.CopyBloodPressureWithPrivateMarkerAsync(Tenant, Marker);
        (await _harness.BootstrapAsync(Tenant)).Value.EngineRegistered.ShouldBeTrue();

        ToOpenEhrView view = (await HandleAsync(Utf8(BloodPressureObservation))).Value;

        view.Issues.ShouldContain(issue => issue.MappingName == Marker && issue.Code == FhirConnectIssueCodes.UnresolvedPath);
        Write(view).ShouldNotContain(Marker);
    }

    [Fact]
    public async Task GivenAnUnknownTemplate_WhenConvertingWithTheRealEngine_ThenInvalid()
    {
        await BootstrapBloodPressureAsync();

        OpenEhrResult<ToOpenEhrView> result = await _handler.HandleAsync(
            new ToOpenEhrCommand(Tenant, Utf8(BloodPressureObservation), FhirVersion.R4, "blood pressure"), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
    }

    private async Task BootstrapBloodPressureAsync()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).Value.EngineRegistered.ShouldBeTrue();
    }

    // The Patient id the composition's single entry is linked to, or null when its subject has no reference.
    private static string? LinkedPatient(Composition composition) =>
        composition.Content.ShouldNotBeNull().ShouldHaveSingleItem().ShouldBeOfType<Observation>().Subject.ShouldBeOfType<PartySelf>().ExternalRef?.Id?.Value;

    private Task<OpenEhrResult<ToOpenEhrView>> HandleAsync(byte[] body) =>
        _handler.HandleAsync(new ToOpenEhrCommand(Tenant, body, FhirVersion.R4, BloodPressureTemplateId), CancellationToken.None);

    private static string Write(ToOpenEhrView view)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            FhirConnectParametersJson.Write(writer, view);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
