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
    public async Task GivenUploadedTemplate_WhenGetTemplate_ThenReturnsTheUploadedDocument()
    {
        await E2EStack.EnsureTemplateAsync();

        OpenEhrResponse<string> fetched = await E2EStack.Client(E2EStack.TenantOne).GetTemplateAsync(E2EData.TemplateId);

        // Compared as parsed XML, ignoring the declaration: the server stores the text exactly but serves it in the
        // encoding its declaration names, so the bytes (and the declaration) may differ from what was sent.
        fetched.StatusCode.ShouldBe(HttpStatusCode.OK);
        XDocument returned = XDocument.Parse(fetched.Value);
        XDocument uploaded = XDocument.Parse(E2EData.TemplateXml());
        XNode.DeepEquals(returned, uploaded).ShouldBeTrue();
    }

    [E2EFact]
    public async Task GivenUploadedTemplateAndRejectPolicy_WhenSameTextUploadedAgain_ThenThrowsConflictAndListsOneEntry()
    {
        await E2EStack.EnsureTemplateAsync();
        OpenEhrClient client = E2EStack.Client(E2EStack.TenantOne);

        OpenEhrApiException failure = await Should.ThrowAsync<OpenEhrApiException>(
            () => client.UploadTemplateAsync(E2EData.TemplateXml()));

        failure.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        OpenEhrResponse<IReadOnlyList<OpenEhrTemplateMetadata>> listed = await client.ListTemplatesAsync();
        listed.Value.Where(t => t.TemplateId == E2EData.TemplateId).ShouldHaveSingleItem();
    }

    [E2EFact]
    public async Task GivenUnknownTemplateId_WhenGetTemplate_ThenNotFound()
    {
        OpenEhrApiException failure = await Should.ThrowAsync<OpenEhrApiException>(
            () => E2EStack.Client(E2EStack.TenantOne).GetTemplateAsync("e2e-no-such-template-" + Guid.NewGuid().ToString("N")));

        failure.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
