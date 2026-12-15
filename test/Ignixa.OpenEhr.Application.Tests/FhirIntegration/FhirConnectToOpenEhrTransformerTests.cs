// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.FhirConnect;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Application.Tests.FhirIntegration.FhirIntegrationHarness;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// Ruling 1: <see cref="FhirConnectToOpenEhrTransformer"/> runs the tenant's registered engine over the raw bytes, refuses
/// a template the engine does not map to before running it, and returns the engine's result with its source summary.
/// </summary>
public sealed class FhirConnectToOpenEhrTransformerTests : IDisposable
{
    private readonly FhirIntegrationHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task GivenATenantWithoutAnEngine_WhenTransforming_ThenNotConfigured()
    {
        FhirToOpenEhrOutcome outcome = await TransformAsync(BloodPressureObservation, BloodPressureTemplateId);

        outcome.ShouldBe(new FhirToOpenEhrOutcome.NotConfigured());
    }

    [Theory]
    [InlineData("Blood pressure")]
    [InlineData("Blood Pressure ")]
    [InlineData("Unknown")]
    public async Task GivenATemplateIdTheEngineDoesNotMapTo_WhenTransforming_ThenUnknownTemplate(string templateId)
    {
        await BootstrapBloodPressureAsync();

        FhirToOpenEhrOutcome outcome = await TransformAsync(BloodPressureObservation, templateId);

        outcome.ShouldBe(new FhirToOpenEhrOutcome.UnknownTemplate());
    }

    [Fact]
    public async Task GivenTheBloodPressureObservation_WhenTransformed_ThenTheEngineProducesItsCompositionAndSourceSummary()
    {
        await BootstrapBloodPressureAsync();

        FhirToOpenEhrOutcome outcome = await TransformAsync(BloodPressureObservation, BloodPressureTemplateId);

        var transformed = outcome.ShouldBeOfType<FhirToOpenEhrOutcome.Transformed>();
        transformed.Result.SourceAdmitted.ShouldBeTrue();
        transformed.Result.SourceRoot.ShouldBe(new FhirSourceRoot("Observation", "bp", "2"));
        transformed.Result.Subject.ShouldBe(new FhirSubjectIdentity("Patient", "p1", AbsoluteBase: null));
        Composition composition = transformed.Result.Value.ShouldNotBeNull();
        composition.ArchetypeDetails!.TemplateId!.Value.ShouldBe(BloodPressureTemplateId);
        composition.Content.ShouldNotBeNull().ShouldHaveSingleItem();
        transformed.Result.Issues.ShouldNotContain(issue => issue.Severity != FhirConnectIssueSeverity.Warning);
    }

    [Fact]
    public async Task GivenNoFhirVersion_WhenTransformed_ThenTheEngineGetsNoneAndRefusesTheSource()
    {
        await BootstrapBloodPressureAsync();

        FhirToOpenEhrOutcome outcome = await TransformAsync(BloodPressureObservation, BloodPressureTemplateId, fhirVersion: null);

        outcome.ShouldBeOfType<FhirToOpenEhrOutcome.Transformed>().Result.Issues
            .ShouldContain(issue => issue.Code == FhirConnectIssueCodes.UnsupportedFhirVersion);
    }

    [Fact]
    public async Task GivenACanceledToken_WhenTransforming_ThenCanceled()
    {
        await BootstrapBloodPressureAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => _harness.Transformer.TransformAsync(
            Tenant, Utf8(BloodPressureObservation), FhirVersion.R4, BloodPressureTemplateId, Context(BloodPressureTemplateId), new CancellationToken(canceled: true)));
    }

    private async Task BootstrapBloodPressureAsync()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).Value.EngineRegistered.ShouldBeTrue();
    }

    private Task<FhirToOpenEhrOutcome> TransformAsync(string json, string templateId, FhirVersion? fhirVersion = FhirVersion.R4) =>
        _harness.Transformer.TransformAsync(Tenant, Utf8(json), fhirVersion, templateId, Context(templateId), CancellationToken.None);
}
