// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

public sealed class TemplateCatalogTests
{
    private const string MinimalEvaluation = "valid_templates/minimal/minimal_evaluation.opt";
    private const string MinimalEvaluationId = "minimal_evaluation.en.v1";
    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenTemplateProvisionedInTenantA_WhenTenantsLookItUp_ThenOnlyTenantAFindsIt()
    {
        await UploadAsync(MinimalEvaluation);

        OperationalTemplate? inA = await _app.Templates.GetAsync(ApplicationHarness.TenantA, MinimalEvaluationId, CancellationToken.None);
        OperationalTemplate? inB = await _app.Templates.GetAsync(ApplicationHarness.TenantB, MinimalEvaluationId, CancellationToken.None);

        inA.ShouldNotBeNull().TemplateId.ShouldBe(MinimalEvaluationId);
        inB.ShouldBeNull();
    }

    [Fact]
    public async Task GivenTenantAUsedTheTemplateFirst_WhenTenantBLooksItUp_ThenTenantBStillDoesNotFindIt()
    {
        await UploadAsync(MinimalEvaluation);
        (await _app.Templates.GetAsync(ApplicationHarness.TenantA, MinimalEvaluationId, CancellationToken.None)).ShouldNotBeNull();

        (await _app.Templates.GetAsync(ApplicationHarness.TenantB, MinimalEvaluationId, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenTemplateLookedUpBeforeItWasProvisioned_WhenLookingItUpAgainAfterUpload_ThenItIsFound()
    {
        (await _app.Templates.GetAsync(ApplicationHarness.TenantA, MinimalEvaluationId, CancellationToken.None)).ShouldBeNull();
        await UploadAsync(MinimalEvaluation);

        OperationalTemplate? found = await _app.Templates.GetAsync(ApplicationHarness.TenantA, MinimalEvaluationId, CancellationToken.None);

        found.ShouldNotBeNull().Definition.ArchetypeId.ShouldBe("openEHR-EHR-COMPOSITION.minimal.v1");
    }

    [Fact]
    public async Task GivenTemplateIdDifferingOnlyInTrailingWhitespace_WhenLookingItUp_ThenItIsNotFound()
    {
        await UploadAsync(MinimalEvaluation);

        (await _app.Templates.GetAsync(ApplicationHarness.TenantA, MinimalEvaluationId + " ", CancellationToken.None)).ShouldBeNull();
    }

    // The stored text is decoded, so its declared encoding is ignored when the catalog parses it, as when it was uploaded.
    [Fact]
    public async Task GivenTemplateDeclaringUtf16_WhenLookingItUp_ThenItIsParsedFromTheStoredText()
    {
        string xml = OptText.ReplaceFirst(
            CnfFixtures.TemplateXml(MinimalEvaluation), "encoding=\"utf-8\"", "encoding=\"UTF-16\"");
        (await _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(ApplicationHarness.TenantA, xml), CancellationToken.None))
            .IsSuccess.ShouldBeTrue();

        OperationalTemplate? found = await _app.Templates.GetAsync(ApplicationHarness.TenantA, MinimalEvaluationId, CancellationToken.None);

        found.ShouldNotBeNull().Concept.ShouldBe("Minimal evaluation");
    }

    private async Task UploadAsync(string name)
    {
        OpenEhrResult<TemplateView> result = await _app.UploadTemplate.HandleAsync(
            new UploadTemplateCommand(ApplicationHarness.TenantA, CnfFixtures.TemplateXml(name)), CancellationToken.None);
        result.IsSuccess.ShouldBeTrue();
    }
}
