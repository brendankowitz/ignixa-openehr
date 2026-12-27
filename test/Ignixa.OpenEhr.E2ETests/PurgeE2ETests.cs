// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// Physical delete. The stack's LocalDemo server must refuse it; the purge overlay's server, with a JwtBearer identity
/// and a configured purge key ring, must carry it out. Every purged EHR is created by the test that purges it, on the
/// purge server's own database.
/// </summary>
[Trait("Category", "E2E")]
public sealed class PurgeE2ETests
{
    [E2EFact]
    public async Task GivenLocalDemoStack_WhenPurgeEhr_ThenIsForbiddenAndTheEhrRemains()
    {
        string ehrId = await E2EStack.CreateEhrAsync();
        OpenEhrClient client = E2EStack.Client(E2EStack.TenantOne);

        OpenEhrApiException refused = await Should.ThrowAsync<OpenEhrApiException>(() => client.PurgeEhrAsync(ehrId));

        // LocalDemo's identity has no oid or sub to attribute the purge to.
        refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await client.GetEhrAsync(ehrId)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [E2EPurgeFact]
    public async Task GivenPurgeServer_WhenProbeReadiness_ThenIsReady()
    {
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();

        using HttpResponseMessage ready = await E2EPurgeStack.GetRawAsync("health/ready", timeout.Token);

        // Ready only once the schema is at the server's latest version and the template authority is held.
        ready.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [E2EPurgeFact]
    public async Task GivenOwnedEhrWithComposition_WhenPurgeEhr_ThenTheEhrAndItsCompositionAreGoneAndARepeatIsAlso204()
    {
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();
        OpenEhrClient client = E2EPurgeStack.Client(await E2EPurgeStack.TokenAsync(timeout.Token));
        await E2EPurgeStack.EnsureTemplateAsync();
        string ehrId = (await client.CreateEhrAsync(cancellationToken: timeout.Token)).ETag.ShouldNotBeNull();
        string versionUid = (await client.CreateCompositionAsync(ehrId, E2EData.NewComposition(), cancellationToken: timeout.Token)).ETag.ShouldNotBeNull();

        OpenEhrResponse purged = await client.PurgeEhrAsync(ehrId, OpenEhrPurgeReason.GdprErasure, timeout.Token);
        OpenEhrApiException ehrAfter = await Should.ThrowAsync<OpenEhrApiException>(() => client.GetEhrAsync(ehrId, timeout.Token));
        OpenEhrApiException compositionAfter = await Should.ThrowAsync<OpenEhrApiException>(() => client.GetCompositionAsync(ehrId, versionUid, cancellationToken: timeout.Token));
        OpenEhrResponse repeated = await client.PurgeEhrAsync(ehrId, OpenEhrPurgeReason.GdprErasure, timeout.Token);

        purged.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        ehrAfter.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        compositionAfter.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        repeated.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [E2EPurgeFact]
    public async Task GivenOwnedEhrWithTwoCompositions_WhenPurgeOneComposition_ThenOnlyThatOneIsGone()
    {
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();
        OpenEhrClient client = E2EPurgeStack.Client(await E2EPurgeStack.TokenAsync(timeout.Token));
        await E2EPurgeStack.EnsureTemplateAsync();
        string ehrId = (await client.CreateEhrAsync(cancellationToken: timeout.Token)).ETag.ShouldNotBeNull();
        string purgedUid = (await client.CreateCompositionAsync(ehrId, E2EData.NewComposition(), cancellationToken: timeout.Token)).ETag.ShouldNotBeNull();
        string keptUid = (await client.CreateCompositionAsync(ehrId, E2EData.NewComposition(), cancellationToken: timeout.Token)).ETag.ShouldNotBeNull();

        OpenEhrResponse purged = await client.PurgeCompositionAsync(ehrId, VersionedObjectUid(purgedUid), OpenEhrPurgeReason.AdministrativeCorrection, timeout.Token);
        OpenEhrApiException purgedAfter = await Should.ThrowAsync<OpenEhrApiException>(() => client.GetCompositionAsync(ehrId, purgedUid, cancellationToken: timeout.Token));
        OpenEhrResponse<Composition?> kept = await client.GetCompositionAsync(ehrId, keptUid, cancellationToken: timeout.Token);

        purged.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        purgedAfter.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        kept.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetEhrAsync(ehrId, timeout.Token)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await client.PurgeEhrAsync(ehrId, cancellationToken: timeout.Token);
    }

    [E2EPurgeFact]
    public async Task GivenNoToken_WhenPurgeEhr_ThenIsUnauthorized()
    {
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();

        OpenEhrApiException refused = await Should.ThrowAsync<OpenEhrApiException>(
            () => E2EPurgeStack.Client(token: null).PurgeEhrAsync(Guid.NewGuid().ToString(), cancellationToken: timeout.Token));

        refused.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    // A version uid is {versioned object uid}::{system}::{version}; the purge route takes the versioned object's UUID.
    private static string VersionedObjectUid(string versionUid) => versionUid[..versionUid.IndexOf("::", StringComparison.Ordinal)];
}
