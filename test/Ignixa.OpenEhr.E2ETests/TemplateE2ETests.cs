// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using System.Xml.Linq;
using Ignixa.OpenEhr.Client;

namespace Ignixa.OpenEhr.E2ETests;

[Trait("Category", "E2E")]
public sealed class TemplateE2ETests
{
    [E2EFact]
    public async Task GivenUploadedTemplate_WhenListTemplates_ThenListsItWithItsArchetype()
    {
        await E2EStack.EnsureTemplateAsync();

        OpenEhrResponse<IReadOnlyList<OpenEhrTemplateMetadata>> listed = await E2EStack.Client(E2EStack.TenantOne).ListTemplatesAsync();

        OpenEhrTemplateMetadata entry = listed.Value.Where(t => t.TemplateId == E2EData.TemplateId).ShouldHaveSingleItem();
        entry.ArchetypeId.ShouldBe(E2EData.CompositionArchetypeId);
    }

    [E2EFact]
    public async Task GivenUploadedTemplate_WhenGetTemplate_ThenReturnsWellFormedXmlForThatTemplate()
    {
        await E2EStack.EnsureTemplateAsync();

        OpenEhrResponse<string> fetched = await E2EStack.Client(E2EStack.TenantOne).GetTemplateAsync(E2EData.TemplateId);

        fetched.StatusCode.ShouldBe(HttpStatusCode.OK);
        XDocument document = XDocument.Parse(fetched.Value);
        XNamespace openEhr = "http://schemas.openehr.org/v1";
        document.Root.ShouldNotBeNull().Name.ShouldBe(openEhr + "template");
        document.Root.Element(openEhr + "template_id")!.Element(openEhr + "value")!.Value.ShouldBe(E2EData.TemplateId);
    }

    [E2EFact]
    public async Task GivenUploadedTemplate_WhenUploadedAgain_ThenConflict()
    {
        await E2EStack.EnsureTemplateAsync();

        OpenEhrApiException failure = await Should.ThrowAsync<OpenEhrApiException>(
            () => E2EStack.Client(E2EStack.TenantOne).UploadTemplateAsync(E2EData.TemplateXml()));

        failure.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [E2EFact]
    public async Task GivenUnknownTemplateId_WhenGetTemplate_ThenNotFound()
    {
        OpenEhrApiException failure = await Should.ThrowAsync<OpenEhrApiException>(
            () => E2EStack.Client(E2EStack.TenantOne).GetTemplateAsync("e2e-no-such-template-" + Guid.NewGuid().ToString("N")));

        failure.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
