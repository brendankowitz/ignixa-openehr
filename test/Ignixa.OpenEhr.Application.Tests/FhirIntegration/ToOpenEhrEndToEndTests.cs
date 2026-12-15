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
/// converts the engine tests' blood pressure Observation, and an input past the raw-ingress limit is answered with the
/// engine's limit issue rather than an exception.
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
        composition.Content.ShouldNotBeNull().ShouldHaveSingleItem().ShouldBeOfType<Observation>().Subject.ShouldBeOfType<PartySelf>().ExternalRef.ShouldBeNull();
        view.Issues.ShouldNotContain(issue => issue.Severity != FhirConnectIssueSeverity.Warning);
        view.SourceAdmitted.ShouldBeNull();

        using JsonDocument written = JsonDocument.Parse(Write(view));
        JsonElement[] parameters = [.. written.RootElement.GetProperty("parameter").EnumerateArray()];
        parameters.Select(p => p.GetProperty("name").GetString()).ShouldBe(["composition", "fidelity", "outcome"]);
        OpenEhrJson.Deserialize<Composition>(parameters[0].GetProperty("valueString").GetString()!)
            .ArchetypeDetails!.TemplateId!.Value.ShouldBe(BloodPressureTemplateId);
        parameters[2].GetProperty("resource").GetProperty("issue").GetArrayLength().ShouldBe(view.Issues.Count);
        (await _harness.Store.ListAsync(Tenant, CancellationToken.None)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task GivenAnInputPastTheRawIngressLimit_WhenConverting_ThenTheEngineLimitIssueIsAnsweredAsALimit()
    {
        await BootstrapBloodPressureAsync();
        byte[] body = Utf8("""{"resourceType":"Observation","id":"bp",""" + new string(' ', 9 * 1024 * 1024) + "\"status\":\"final\"}");

        ToOpenEhrView view = (await HandleAsync(body)).Value;

        FhirConnectIssue limit = view.Issues.ShouldHaveSingleItem();
        (limit.Code, limit.Category, limit.Severity).ShouldBe((FhirConnectIssueCodes.InputLimit, FhirConnectIssueCategory.Limit, FhirConnectIssueSeverity.Error));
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
