// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Net;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// Round trips through the repository's own openEHR REST client (<c>Ignixa.OpenEhr.Client</c>, unchanged) against the real
/// Web composition: what the server writes, an independent spec reading parses back into RM objects.
/// </summary>
public sealed class ClientRoundTripTests
{
    private readonly ManualClock _clock = new(DateTimeOffset.Parse("2026-03-01T10:00:00.000+00:00", CultureInfo.InvariantCulture));

    [Fact]
    public async Task GivenTheClient_WhenAnEhrAndItsStatusGoThroughTheirLifecycle_ThenEveryAnswerReadsBackAsRm()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithContainer(_clock.Register);
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = Client(http, factory);

        OpenEhrWriteResponse<Ehr> created = await client.CreateEhrAsync(
            OpenEhrJson.Deserialize<EhrStatus>(EhrStatuses.WithSubject("ins01")), OpenEhrReturn.Representation);
        string ehrId = created.ETag.ShouldNotBeNull();
        OpenEhrResponse<Ehr> bySubject = await client.GetEhrBySubjectAsync("ins01", "examples");
        OpenEhrResponse<EhrStatus> status = await client.GetEhrStatusAsync(ehrId);
        _clock.Now = _clock.Now.AddDays(1);
        EhrStatus locked = status.Value;
        locked.IsModifiable = false;
        OpenEhrWriteResponse<EhrStatus> updated = await client.UpdateEhrStatusAsync(
            ehrId, status.ETag!, locked, new OpenEhrCommitMetadata { CommitterName = "Registrar" }, OpenEhrReturn.Representation);
        OpenEhrResponse<Version<EhrStatus>> atFirst = await client.GetEhrStatusVersionAsync(ehrId, _clock.Now.AddHours(-12));
        OpenEhrResponse<Version<EhrStatus>> latest = await client.GetEhrStatusVersionByIdAsync(ehrId, updated.ETag!);
        OpenEhrResponse<VersionedEhrStatus> versioned = await client.GetVersionedEhrStatusAsync(ehrId);
        OpenEhrResponse<RevisionHistory> history = await client.GetEhrStatusRevisionHistoryAsync(ehrId);

        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        created.Representation.ShouldNotBeNull().EhrId!.Value.ShouldBe(ehrId);
        created.Representation.EhrStatus!.Id!.Value.ShouldBe(status.ETag);
        bySubject.Value.EhrId!.Value.ShouldBe(ehrId);
        updated.StatusCode.ShouldBe(HttpStatusCode.OK);
        updated.Representation.ShouldNotBeNull().IsModifiable.ShouldBe(false);
        updated.LastModified.ShouldBe(_clock.Now);
        atFirst.ETag.ShouldBe(status.ETag);
        OriginalVersion<EhrStatus> version = latest.Value.ShouldBeOfType<OriginalVersion<EhrStatus>>();
        version.PrecedingVersionUid!.Value.ShouldBe(status.ETag);
        version.CommitAudit!.Committer.ShouldBeOfType<PartyIdentified>().Name.ShouldBe("Registrar");
        version.Data!.IsModifiable.ShouldBe(false);
        versioned.Value.OwnerId!.Id!.Value.ShouldBe(ehrId);
        history.Value.Items!.Select(item => item.VersionId!.Value).ShouldBe([status.ETag, updated.ETag]);
    }

    [Fact]
    public async Task GivenTheClient_WhenACompositionGoesThroughItsLifecycle_ThenEveryAnswerReadsBackAsRm()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithContainer(_clock.Register);
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = Client(http, factory);
        await client.UploadTemplateAsync(Templates.Text(OpenEhrRequests.Evaluation));
        string ehrId = (await client.CreateEhrAsync()).ETag!;
        _clock.Now = _clock.Now.AddMinutes(1);

        OpenEhrWriteResponse<Composition> created = await client.CreateCompositionAsync(
            ehrId, OpenEhrJson.Deserialize<Composition>(Compositions.Evaluation), new OpenEhrCommitMetadata { CommitterName = "Dr. House" });
        string first = created.ETag!;
        string objectUid = OpenEhrRequests.ObjectIdOf(first);
        OpenEhrResponse<Composition?> read = await client.GetCompositionAsync(ehrId, objectUid);
        OpenEhrWriteResponse<Composition> updated = await client.UpdateCompositionAsync(
            ehrId, objectUid, first, OpenEhrJson.Deserialize<Composition>(Compositions.EvaluationRevised), returnPreference: OpenEhrReturn.Identifier);
        OpenEhrApiException stale = await Should.ThrowAsync<OpenEhrApiException>(
            () => client.UpdateCompositionAsync(ehrId, objectUid, first, OpenEhrJson.Deserialize<Composition>(Compositions.Evaluation)));
        OpenEhrResponse deleted = await client.DeleteCompositionAsync(ehrId, updated.ETag!, new OpenEhrCommitMetadata { Description = "Entered in error" });
        OpenEhrResponse<Composition?> afterDelete = await client.GetCompositionAsync(ehrId, objectUid);
        OpenEhrResponse<Version<Composition>> deletion = await client.GetCompositionVersionAsync(ehrId, objectUid);
        OpenEhrResponse<Version<Composition>> firstVersion = await client.GetCompositionVersionByIdAsync(ehrId, objectUid, first);
        OpenEhrResponse<VersionedComposition> versioned = await client.GetVersionedCompositionAsync(ehrId, objectUid);
        OpenEhrResponse<RevisionHistory> history = await client.GetCompositionRevisionHistoryAsync(ehrId, objectUid);

        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        created.Location.ShouldNotBeNull().AbsolutePath.ShouldBe($"/openehr/v1/ehr/{ehrId}/composition/{first}");
        read.Value.ShouldNotBeNull().Uid!.Value.ShouldBe(first);
        updated.Identifier.ShouldBe(updated.ETag);
        stale.StatusCode.ShouldBe(HttpStatusCode.PreconditionFailed);
        stale.ETag.ShouldBe(updated.ETag);
        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        afterDelete.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        afterDelete.Value.ShouldBeNull();
        OriginalVersion<Composition> deletedVersion = deletion.Value.ShouldBeOfType<OriginalVersion<Composition>>();
        deletedVersion.Uid!.Value.ShouldBe(deleted.ETag);
        deletedVersion.LifecycleState!.DefiningCode!.CodeString.ShouldBe("523");
        deletedVersion.CommitAudit!.Description!.Value.ShouldBe("Entered in error");
        deletedVersion.Data.ShouldBeNull();
        firstVersion.Value.CommitAudit!.Committer.ShouldBeOfType<PartyIdentified>().Name.ShouldBe("Dr. House");
        versioned.Value.Uid!.Value.ShouldBe(objectUid);
        history.Value.Items!.Select(item => item.VersionId!.Value).ShouldBe([first, updated.ETag, deleted.ETag]);
    }

    private static OpenEhrClient Client(HttpClient http, OpenEhrFactory factory) =>
        new(http, OpenEhrServiceAddress.SingleTenant(factory.Server.BaseAddress));
}
