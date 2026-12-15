// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.E2ETests;

[Trait("Category", "E2E")]
public sealed class CompositionE2ETests
{
    private const string UpdatedName = "Nesting, updated";

    private static OpenEhrClient Client => E2EStack.Client(E2EStack.TenantOne);

    [E2EFact]
    public async Task GivenNewComposition_WhenCreateThenReadLatest_ThenReadsWhatWasCommitted()
    {
        string ehrId = await E2EStack.CreateEhrAsync();
        await E2EStack.EnsureTemplateAsync();

        OpenEhrWriteResponse<Composition> created = await Client.CreateCompositionAsync(ehrId, E2EData.NewComposition());

        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        string versionUid = created.ETag.ShouldNotBeNull();
        ObjectVersionId version = ObjectVersionId.Parse(versionUid);
        version.TrunkVersion.ShouldBe(1);
        OpenEhrResponse<Composition?> latest = await Client.GetCompositionAsync(ehrId, version.ObjectIdPart);
        latest.StatusCode.ShouldBe(HttpStatusCode.OK);
        latest.ETag.ShouldBe(versionUid);
        Composition read = latest.Value.ShouldNotBeNull();
        read.Name.ShouldNotBeNull().Value.ShouldBe(E2EData.CompositionName);
        read.Uid.ShouldNotBeNull().Value.ShouldBe(versionUid);
    }

    [E2EFact]
    public async Task GivenCommittedComposition_WhenUpdateWithIfMatch_ThenNewVersionIsLatestAndOldOneStaysReadable()
    {
        string ehrId = await E2EStack.CreateEhrAsync();
        string firstVersion = await E2EStack.CreateCompositionAsync(ehrId);
        string objectId = ObjectVersionId.Parse(firstVersion).ObjectIdPart;

        OpenEhrWriteResponse<Composition> updated = await Client.UpdateCompositionAsync(ehrId, objectId, firstVersion, E2EData.NewComposition(UpdatedName));

        string secondVersion = updated.ETag.ShouldNotBeNull();
        ObjectVersionId.Parse(secondVersion).TrunkVersion.ShouldBe(2);
        ObjectVersionId.Parse(secondVersion).ObjectIdPart.ShouldBe(objectId);
        (await Client.GetCompositionAsync(ehrId, objectId)).Value.ShouldNotBeNull().Name.ShouldNotBeNull().Value.ShouldBe(UpdatedName);
        (await Client.GetCompositionAsync(ehrId, secondVersion)).Value.ShouldNotBeNull().Name.ShouldNotBeNull().Value.ShouldBe(UpdatedName);
        (await Client.GetCompositionAsync(ehrId, firstVersion)).Value.ShouldNotBeNull().Name.ShouldNotBeNull().Value.ShouldBe(E2EData.CompositionName);
    }

    [E2EFact]
    public async Task GivenStaleVersion_WhenUpdateComposition_ThenPreconditionFailedCarriesCurrentVersion()
    {
        string ehrId = await E2EStack.CreateEhrAsync();
        string firstVersion = await E2EStack.CreateCompositionAsync(ehrId);
        string objectId = ObjectVersionId.Parse(firstVersion).ObjectIdPart;
        string secondVersion = (await Client.UpdateCompositionAsync(ehrId, objectId, firstVersion, E2EData.NewComposition(UpdatedName))).ETag.ShouldNotBeNull();

        OpenEhrApiException failure = await Should.ThrowAsync<OpenEhrApiException>(
            () => Client.UpdateCompositionAsync(ehrId, objectId, firstVersion, E2EData.NewComposition()));

        failure.StatusCode.ShouldBe(HttpStatusCode.PreconditionFailed);
        failure.ETag.ShouldBe(secondVersion);
    }

    [E2EFact]
    public async Task GivenCreatedUpdatedAndDeletedComposition_WhenRead_ThenLatestIsDeletedAndHistoryHasThreeVersions()
    {
        string ehrId = await E2EStack.CreateEhrAsync();
        string firstVersion = await E2EStack.CreateCompositionAsync(ehrId);
        string objectId = ObjectVersionId.Parse(firstVersion).ObjectIdPart;
        string secondVersion = (await Client.UpdateCompositionAsync(ehrId, objectId, firstVersion, E2EData.NewComposition(UpdatedName))).ETag.ShouldNotBeNull();

        OpenEhrResponse deleted = await Client.DeleteCompositionAsync(ehrId, secondVersion);

        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        ObjectVersionId deletionVersion = ObjectVersionId.Parse(deleted.ETag.ShouldNotBeNull());
        deletionVersion.ObjectIdPart.ShouldBe(objectId);
        deletionVersion.TrunkVersion.ShouldBe(3);

        // A deleted composition reads as 204 with no body, which the client reports as a null value.
        OpenEhrResponse<Composition?> latest = await Client.GetCompositionAsync(ehrId, objectId);
        latest.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        latest.Value.ShouldBeNull();

        // The versions before the deletion are still there.
        (await Client.GetCompositionAsync(ehrId, firstVersion)).Value.ShouldNotBeNull().Name.ShouldNotBeNull().Value.ShouldBe(E2EData.CompositionName);
        RevisionHistory history = (await Client.GetCompositionRevisionHistoryAsync(ehrId, objectId)).Value;
        history.Items.ShouldNotBeNull().Select(item => item.VersionId.ShouldNotBeNull().Value)
            .ShouldBe([firstVersion, secondVersion, deletionVersion.Value!]);
    }

    [E2EFact]
    public async Task GivenUnknownComposition_WhenGetComposition_ThenNotFound()
    {
        string ehrId = await E2EStack.CreateEhrAsync();

        OpenEhrApiException failure = await Should.ThrowAsync<OpenEhrApiException>(
            () => Client.GetCompositionAsync(ehrId, Guid.NewGuid().ToString()));

        failure.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
