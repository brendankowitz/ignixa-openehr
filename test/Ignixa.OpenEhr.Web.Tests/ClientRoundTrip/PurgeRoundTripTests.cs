// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Autofac;
using Ignixa.OpenEhr.Application.Admin;
using Ignixa.OpenEhr.Client;

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>
/// Tenant-admin physical delete through the client against the real multi-tenant host: a JWT whose principal is an attributable
/// administrator of tenant 1, and a configured purge key, without which the server answers 501.
/// </summary>
public sealed class PurgeRoundTripTests
{
    [Fact]
    public async Task GivenAnEhr_WhenAnAdminPurgesItAndRepeats_Then204TheEhrIsGoneAndTheRepeatIsStill204()
    {
        await using WebFactory factory = ClientHosts.MultiTenantJwtWithPurgeKey();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient admin = AttributableAdmin(http, factory);
        string ehrId = (await admin.CreateEhrAsync()).ETag!;
        string other = (await admin.CreateEhrAsync()).ETag!;

        OpenEhrResponse purged = await admin.PurgeEhrAsync(ehrId);
        OpenEhrApiException gone = await Should.ThrowAsync<OpenEhrApiException>(() => admin.GetEhrAsync(ehrId));
        OpenEhrResponse repeated = await admin.PurgeEhrAsync(ehrId);
        OpenEhrResponse correction = await admin.PurgeEhrAsync(other, OpenEhrPurgeReason.AdministrativeCorrection);
        OpenEhrApiException otherGone = await Should.ThrowAsync<OpenEhrApiException>(() => admin.GetEhrAsync(other));

        purged.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        purged.MediaType.ShouldBeNull();
        gone.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        repeated.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        correction.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        otherGone.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GivenAComposition_WhenAnAdminPurgesItAndRepeats_Then204TheCompositionIsGoneTheEhrStaysAndTheRepeatIsStill204()
    {
        await using WebFactory factory = ClientHosts.MultiTenantJwtWithPurgeKey();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient admin = AttributableAdmin(http, factory);
        await admin.UploadTemplateAsync(ClientFixtures.EvaluationTemplate);
        string ehrId = (await admin.CreateEhrAsync()).ETag!;
        string objectUid = ClientFixtures.ObjectIdOf((await admin.CreateCompositionAsync(ehrId, ClientFixtures.Evaluation)).ETag!);

        OpenEhrResponse purged = await admin.PurgeCompositionAsync(ehrId, objectUid, OpenEhrPurgeReason.AdministrativeCorrection);
        OpenEhrApiException gone = await Should.ThrowAsync<OpenEhrApiException>(() => admin.GetCompositionAsync(ehrId, objectUid));
        OpenEhrResponse<Rm.Ehr> ehr = await admin.GetEhrAsync(ehrId);
        OpenEhrResponse repeated = await admin.PurgeCompositionAsync(ehrId, objectUid);

        purged.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        gone.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        ehr.Value.EhrId!.Value.ShouldBe(ehrId);
        repeated.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task GivenAnAdminTokenWithNeitherOidNorSub_WhenPurging_Then403SurfacesAndNothingIsDeleted()
    {
        await using WebFactory factory = ClientHosts.MultiTenantJwtWithPurgeKey();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient admin = AttributableAdmin(http, factory);
        OpenEhrClient unattributable = ClientHosts.TenantAdminClient(http, factory, tenantId: 1);
        await admin.UploadTemplateAsync(ClientFixtures.EvaluationTemplate);
        string ehrId = (await admin.CreateEhrAsync()).ETag!;
        string objectUid = ClientFixtures.ObjectIdOf((await admin.CreateCompositionAsync(ehrId, ClientFixtures.Evaluation)).ETag!);

        OpenEhrApiException ehr = await Should.ThrowAsync<OpenEhrApiException>(() => unattributable.PurgeEhrAsync(ehrId));
        OpenEhrApiException composition = await Should.ThrowAsync<OpenEhrApiException>(() => unattributable.PurgeCompositionAsync(ehrId, objectUid));
        OpenEhrResponse<Rm.Composition?> stillThere = await admin.GetCompositionAsync(ehrId, objectUid);

        ehr.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        ehr.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
        composition.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        stillThere.Value.ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenAnUnknownEhr_WhenPurged_Then404SurfacesAsAnApiException()
    {
        await using WebFactory factory = ClientHosts.MultiTenantJwtWithPurgeKey();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient admin = AttributableAdmin(http, factory);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => admin.PurgeEhrAsync(Guid.NewGuid().ToString("D")));

        exception.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        exception.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
    }

    [Fact]
    public async Task GivenAPurgeAboveTheSynchronousLimit_WhenPurged_Then409SurfacesAndTheEhrStays()
    {
        await using WebFactory factory = ClientHosts.MultiTenantJwtWithPurgeKey()
            .WithContainer(builder => builder.RegisterInstance(new PhysicalDeleteOptions { MaxRowsPerPurge = 1 }));
        using HttpClient http = factory.CreateClient();
        OpenEhrClient admin = AttributableAdmin(http, factory);
        string ehrId = (await admin.CreateEhrAsync()).ETag!;

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => admin.PurgeEhrAsync(ehrId));
        OpenEhrResponse<Rm.Ehr> ehr = await admin.GetEhrAsync(ehrId);

        exception.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        ehr.Value.EhrId!.Value.ShouldBe(ehrId);
    }

    [Fact]
    public async Task GivenAHostWithoutAPurgeKey_WhenPurging_Then501SurfacesAsAnApiException()
    {
        await using WebFactory factory = ClientHosts.MultiTenantJwt();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient admin = AttributableAdmin(http, factory);
        string ehrId = (await admin.CreateEhrAsync()).ETag!;

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => admin.PurgeEhrAsync(ehrId));

        exception.StatusCode.ShouldBe(HttpStatusCode.NotImplemented);
        (await admin.GetEhrAsync(ehrId)).Value.EhrId!.Value.ShouldBe(ehrId);
    }

    private static OpenEhrClient AttributableAdmin(HttpClient http, WebFactory factory) =>
        ClientHosts.TenantClient(http, factory, tenantId: 1, ClientTokens.AttributableTenantAdmin(1));
}
