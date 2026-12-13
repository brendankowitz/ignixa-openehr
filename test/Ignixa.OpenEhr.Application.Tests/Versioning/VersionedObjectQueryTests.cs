// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.Versioning;

public sealed class VersionedObjectQueryTests
{
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenComposition_WhenGettingVersionedObject_ThenUidEhrAndCreationTimeAreReturned()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        _app.Time.Advance(TimeSpan.FromMinutes(5));
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        _app.Time.Advance(TimeSpan.FromMinutes(5));
        await _app.UpdateCompositionAsync(Tenant, ehr.EhrId, first.Uid);
        Guid uid = Guid.Parse(first.Uid.ObjectIdPart);

        OpenEhrResult<VersionedObjectView> result = await _app.GetVersionedObject.HandleAsync(
            new GetVersionedObjectQuery(Tenant, ehr.EhrId, VersionedObjectKind.Composition, uid), CancellationToken.None);

        result.Value.ShouldBe(new VersionedObjectView(uid, ehr.EhrId, first.TimeCommitted));
    }

    [Fact]
    public async Task GivenEhr_WhenGettingVersionedEhrStatusWithoutUid_ThenTheStatusObjectIsReturned()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Guid statusUid = Guid.Parse(ehr.EhrStatus.Uid.ObjectIdPart);

        OpenEhrResult<VersionedObjectView> withoutUid = await _app.GetVersionedObject.HandleAsync(
            new GetVersionedObjectQuery(Tenant, ehr.EhrId, VersionedObjectKind.EhrStatus, null), CancellationToken.None);
        OpenEhrResult<VersionedObjectView> withUid = await _app.GetVersionedObject.HandleAsync(
            new GetVersionedObjectQuery(Tenant, ehr.EhrId, VersionedObjectKind.EhrStatus, statusUid), CancellationToken.None);

        withoutUid.Value.ShouldBe(new VersionedObjectView(statusUid, ehr.EhrId, ehr.TimeCreated));
        withUid.Value.ShouldBe(withoutUid.Value);
    }

    [Fact]
    public async Task GivenWrongKindOrMissingUid_WhenGettingVersionedObject_ThenNotFoundOrInvalid()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView composition = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        Guid statusUid = Guid.Parse(ehr.EhrStatus.Uid.ObjectIdPart);
        Guid compositionUid = Guid.Parse(composition.Uid.ObjectIdPart);

        (await GetObjectAsync(ehr.EhrId, VersionedObjectKind.Composition, statusUid)).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await GetObjectAsync(ehr.EhrId, VersionedObjectKind.EhrStatus, compositionUid)).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await GetObjectAsync(ehr.EhrId, VersionedObjectKind.Composition, null)).Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
    }

    [Fact]
    public async Task GivenThreeVersions_WhenGettingRevisionHistory_ThenOneItemPerVersionAscendingWithItsAudit()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        VersionView second = await _app.UpdateCompositionAsync(Tenant, ehr.EhrId, first.Uid);
        VersionView third = await _app.DeleteCompositionAsync(Tenant, ehr.EhrId, second.Uid);

        OpenEhrResult<RevisionHistory> result = await _app.GetRevisionHistory.HandleAsync(
            new GetRevisionHistoryQuery(Tenant, ehr.EhrId, VersionedObjectKind.Composition, Guid.Parse(first.Uid.ObjectIdPart)),
            CancellationToken.None);

        List<RevisionHistoryItem> items = result.Value.Items.ShouldNotBeNull();
        items.Select(i => i.VersionId!.Value).ShouldBe([first.Uid.Value, second.Uid.Value, third.Uid.Value]);
        items.Select(i => i.Audits.ShouldHaveSingleItem().ChangeType!.DefiningCode!.CodeString).ShouldBe(["249", "251", "523"]);
    }

    [Fact]
    public async Task GivenEhr_WhenGettingEhrStatusRevisionHistory_ThenStatusVersionsAreListed()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView second = (await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(Tenant, ehr.EhrId, ehr.EhrStatus.Uid, OpenEhrTestRm.EhrStatus(), AuditInput.Empty),
            CancellationToken.None)).Value;

        OpenEhrResult<RevisionHistory> result = await _app.GetRevisionHistory.HandleAsync(
            new GetRevisionHistoryQuery(Tenant, ehr.EhrId, VersionedObjectKind.EhrStatus, null), CancellationToken.None);

        result.Value.Items!.Select(i => i.VersionId!.Value).ShouldBe([ehr.EhrStatus.Uid.Value, second.Uid.Value]);
    }

    [Fact]
    public async Task GivenUnknownComposition_WhenGettingRevisionHistory_ThenNotFound()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<RevisionHistory> result = await _app.GetRevisionHistory.HandleAsync(
            new GetRevisionHistoryQuery(Tenant, ehr.EhrId, VersionedObjectKind.Composition, Guid.Parse("a3c2f4e1-5b7d-4f6a-8e9c-0d1b2a3c4e5f")),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }

    [Fact]
    public async Task GivenTwoVersions_WhenGettingVersion_ThenLatestByUidAndAtTimeAreSelected()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        _app.Time.Advance(TimeSpan.FromMinutes(1));
        VersionView second = await _app.UpdateCompositionAsync(Tenant, ehr.EhrId, first.Uid);
        Guid uid = Guid.Parse(first.Uid.ObjectIdPart);

        (await GetVersionAsync(ehr.EhrId, uid, null, null)).Value.Uid.Value.ShouldBe(second.Uid.Value);
        (await GetVersionAsync(ehr.EhrId, uid, first.Uid, null)).Value.Uid.Value.ShouldBe(first.Uid.Value);
        (await GetVersionAsync(ehr.EhrId, uid, null, first.TimeCommitted)).Value.Uid.Value.ShouldBe(first.Uid.Value);
        (await GetVersionAsync(ehr.EhrId, uid, null, first.TimeCommitted.AddMilliseconds(-1))).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await GetVersionAsync(ehr.EhrId, uid, first.Uid, first.TimeCommitted)).Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
    }

    [Fact]
    public async Task GivenUpperCaseObjectIdInVersionUid_WhenGettingVersion_ThenThatVersionIsReturned()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        await _app.UpdateCompositionAsync(Tenant, ehr.EhrId, first.Uid);

        OpenEhrResult<VersionView> result = await GetVersionAsync(
            ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), ApplicationHarness.WithUpperCaseObjectId(first.Uid), null);

        result.Value.Uid.Value.ShouldBe(first.Uid.Value);
    }

    [Fact]
    public async Task GivenVersionUidOfAnotherObject_WhenGettingVersion_ThenNotFound()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView a = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        VersionView b = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<VersionView> result = await GetVersionAsync(ehr.EhrId, Guid.Parse(a.Uid.ObjectIdPart), b.Uid, null);

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }

    [Fact]
    public async Task GivenEhr_WhenGettingEhrStatusVersionWithoutUid_ThenLatestStatusVersionIsReturned()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionView> result = await _app.GetVersion.HandleAsync(
            new GetVersionQuery(Tenant, ehr.EhrId, VersionedObjectKind.EhrStatus, null, null, null), CancellationToken.None);

        result.Value.Uid.Value.ShouldBe(ehr.EhrStatus.Uid.Value);
    }

    private Task<OpenEhrResult<VersionedObjectView>> GetObjectAsync(Guid ehrId, VersionedObjectKind kind, Guid? uid) =>
        _app.GetVersionedObject.HandleAsync(new GetVersionedObjectQuery(Tenant, ehrId, kind, uid), CancellationToken.None);

    private Task<OpenEhrResult<VersionView>> GetVersionAsync(Guid ehrId, Guid uid, ObjectVersionId? versionUid, DateTimeOffset? atTime) =>
        _app.GetVersion.HandleAsync(
            new GetVersionQuery(Tenant, ehrId, VersionedObjectKind.Composition, uid, versionUid, atTime), CancellationToken.None);
}