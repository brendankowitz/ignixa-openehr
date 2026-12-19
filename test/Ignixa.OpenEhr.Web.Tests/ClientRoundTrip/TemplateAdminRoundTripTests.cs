// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Client;

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>
/// Tenant-admin template replace and delete through the client against the real multi-tenant host, with a JWT whose
/// principal is an administrator of tenant 1.
/// </summary>
public sealed class TemplateAdminRoundTripTests
{
    [Fact]
    public async Task GivenAnUnreferencedTemplate_WhenAnAdminReplacesThenDeletesIt_ThenEachCallAnswersItsMetadataAndTheReadsFollow()
    {
        await using WebFactory factory = ClientHosts.MultiTenantJwt();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.TenantAdminClient(http, factory, tenantId: 1);
        await client.UploadTemplateAsync(ClientFixtures.ObservationTemplate);
        string replacement = ClientFixtures.ObservationTemplate + "\n";

        OpenEhrResponse<OpenEhrTemplateMetadata> replaced = await client.ReplaceTemplateAsync(ClientFixtures.ObservationTemplateId, replacement);
        OpenEhrResponse<string> stored = await client.GetTemplateAsync(ClientFixtures.ObservationTemplateId);
        OpenEhrResponse<OpenEhrTemplateMetadata> deleted = await client.DeleteTemplateAsync(ClientFixtures.ObservationTemplateId);
        OpenEhrApiException gone = await Should.ThrowAsync<OpenEhrApiException>(() => client.GetTemplateAsync(ClientFixtures.ObservationTemplateId));
        OpenEhrResponse<IReadOnlyList<OpenEhrTemplateMetadata>> remaining = await client.ListTemplatesAsync();

        replaced.StatusCode.ShouldBe(HttpStatusCode.OK);
        replaced.MediaType.ShouldBe("application/json");
        (replaced.Value.TemplateId, replaced.Value.Concept, replaced.Value.ArchetypeId)
            .ShouldBe((ClientFixtures.ObservationTemplateId, "Minimal observation", "openEHR-EHR-COMPOSITION.minimal.v1"));
        stored.Value.ShouldBe(replacement);
        deleted.StatusCode.ShouldBe(HttpStatusCode.OK);
        deleted.Value.TemplateId.ShouldBe(ClientFixtures.ObservationTemplateId);
        gone.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        remaining.Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenATemplateStoredCompositionsUse_WhenAnAdminReplacesOrDeletesIt_Then409SurfacesAsAnApiExceptionAndTheTemplateStays()
    {
        await using WebFactory factory = ClientHosts.MultiTenantJwt();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.TenantAdminClient(http, factory, tenantId: 1);
        await client.UploadTemplateAsync(ClientFixtures.EvaluationTemplate);
        string ehrId = (await client.CreateEhrAsync()).ETag!;
        await client.CreateCompositionAsync(ehrId, ClientFixtures.Evaluation);

        OpenEhrApiException replace = await Should.ThrowAsync<OpenEhrApiException>(
            () => client.ReplaceTemplateAsync(ClientFixtures.EvaluationTemplateId, ClientFixtures.EvaluationTemplate + "\n"));
        OpenEhrApiException delete = await Should.ThrowAsync<OpenEhrApiException>(
            () => client.DeleteTemplateAsync(ClientFixtures.EvaluationTemplateId));
        OpenEhrResponse<OpenEhrTemplateMetadata> identical = await client.ReplaceTemplateAsync(
            ClientFixtures.EvaluationTemplateId, ClientFixtures.EvaluationTemplate);
        OpenEhrResponse<string> stored = await client.GetTemplateAsync(ClientFixtures.EvaluationTemplateId);

        replace.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        replace.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
        replace.ServerMessage.ShouldBe("The template is used by stored compositions, so it cannot be replaced.");
        delete.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        delete.ServerMessage.ShouldBe("The template is used by stored compositions, so it cannot be deleted.");
        identical.StatusCode.ShouldBe(HttpStatusCode.OK);
        stored.Value.ShouldBe(ClientFixtures.EvaluationTemplate);
    }
}
