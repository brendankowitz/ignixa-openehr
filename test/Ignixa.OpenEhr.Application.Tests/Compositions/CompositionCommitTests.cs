// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.Compositions;

public sealed class CompositionCommitTests
{
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenEhr_WhenCreatingUpdatingAndDeleting_ThenVersionsChainOneTwoThree()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        VersionView second = await _app.UpdateCompositionAsync(Tenant, ehr.EhrId, first.Uid);
        VersionView third = await _app.DeleteCompositionAsync(Tenant, ehr.EhrId, second.Uid);

        string objectId = first.Uid.ObjectIdPart;
        Guid.TryParse(objectId, out _).ShouldBeTrue();
        first.Uid.Value.ShouldBe($"{objectId}::ignixa-openehr::1");
        second.Uid.Value.ShouldBe($"{objectId}::ignixa-openehr::2");
        third.Uid.Value.ShouldBe($"{objectId}::ignixa-openehr::3");
        first.PrecedingVersionUid.ShouldBeNull();
        second.PrecedingVersionUid!.Value.ShouldBe(first.Uid.Value);
        third.PrecedingVersionUid!.Value.ShouldBe(second.Uid.Value);
        first.Data.ShouldBeOfType<Composition>().Uid.ShouldBeOfType<ObjectVersionId>().Value.ShouldBe(first.Uid.Value);
        second.Data.ShouldBeOfType<Composition>().Uid!.Value.ShouldBe(second.Uid.Value);
        third.Data.ShouldBeNull();
        third.IsDeleted.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenStoredComposition_WhenReadingVersions_ThenStoredCompositionUidCopiesTheVersionUid()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        VersionView second = await _app.UpdateCompositionAsync(Tenant, ehr.EhrId, first.Uid);

        VersionView readFirst = (await GetAsync(ehr.EhrId, first.Uid.ToString())).Value;
        VersionView readSecond = (await GetAsync(ehr.EhrId, first.Uid.ObjectIdPart)).Value;

        readFirst.Data.ShouldBeOfType<Composition>().Uid.ShouldBeOfType<ObjectVersionId>().Value.ShouldBe(first.Uid.Value);
        readSecond.Data.ShouldBeOfType<Composition>().Uid!.Value.ShouldBe(second.Uid.Value);
    }

    [Fact]
    public async Task GivenDefaultAudits_WhenCommittingChain_ThenChangeTypesAre249Then251Then523()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        VersionView second = await _app.UpdateCompositionAsync(Tenant, ehr.EhrId, first.Uid);
        VersionView third = await _app.DeleteCompositionAsync(Tenant, ehr.EhrId, second.Uid);

        VersionViewAssertions.ShouldHaveAudit(first, "Ignixa openEHR", null, "249", "creation");
        VersionViewAssertions.ShouldHaveAudit(second, "Ignixa openEHR", null, "251", "modification");
        VersionViewAssertions.ShouldHaveAudit(third, "Ignixa openEHR", null, "523", "deleted");
        first.LifecycleState.ShouldBe("532");
        second.LifecycleState.ShouldBe("532");
        third.LifecycleState.ShouldBe("523");
        first.CommitAudit.SystemId.ShouldBe("ignixa-openehr");
    }

    [Fact]
    public async Task GivenSubMillisecondClock_WhenCommitting_ThenTimeCommittedIsTheMillisecondInTheAudit()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        _app.Time.Now = new DateTimeOffset(2026, 12, 7, 11, 30, 15, 456, TimeSpan.Zero).AddTicks(7891);

        VersionView version = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        version.CommitAudit.TimeCommitted!.Value.ShouldBe("2026-12-07T11:30:15.456+00:00");
        version.TimeCommitted.ShouldBe(new DateTimeOffset(2026, 12, 7, 11, 30, 15, 456, TimeSpan.Zero));
        (await GetAsync(ehr.EhrId, version.Uid.ObjectIdPart, version.TimeCommitted)).Value.Uid.Value.ShouldBe(version.Uid.Value);
    }

    [Fact]
    public async Task GivenAuditOverrides_WhenUpdating_ThenAmendmentChangeTypeAndIncompleteLifecycleAreKept()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        var audit = new AuditInput(
            Committer: new PartyIdentified { Name = "Dr Who" },
            Description: new DvText { Value = "corrected dose" },
            ChangeType: ApplicationHarness.OpenEhrCoded("250", "whatever"),
            LifecycleState: ApplicationHarness.OpenEhrCoded("553", "whatever"));

        OpenEhrResult<VersionView> result = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), first.Uid, OpenEhrTestRm.Composition(), audit),
            CancellationToken.None);

        VersionViewAssertions.ShouldHaveAudit(result.Value, "Dr Who", "corrected dose", "250", "amendment");
        result.Value.LifecycleState.ShouldBe("553");
    }

    [Theory]
    [InlineData("251")]
    [InlineData("523")]
    [InlineData("666")]
    public async Task GivenChangeTypeContradictingCreate_WhenCreatingComposition_ThenInvalidAndNothingStored(string code)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionView> result = await _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(Tenant, ehr.EhrId, OpenEhrTestRm.Composition(), ApplicationHarness.ChangeType(code)),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldContain($"change_type {code} contradicts a create.");
    }

    [Theory]
    [InlineData("249")]
    [InlineData("523")]
    [InlineData("253")]
    public async Task GivenChangeTypeContradictingUpdate_WhenUpdatingComposition_ThenInvalidAndLatestUnchanged(string code)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<VersionView> result = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(
                Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), first.Uid, OpenEhrTestRm.Composition(), ApplicationHarness.ChangeType(code)),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldContain($"change_type {code} contradicts an update.");
        (await GetAsync(ehr.EhrId, first.Uid.ObjectIdPart)).Value.Uid.Value.ShouldBe(first.Uid.Value);
    }

    [Theory]
    [InlineData("249")]
    [InlineData("251")]
    public async Task GivenChangeTypeContradictingDelete_WhenDeletingComposition_ThenInvalidAndNotDeleted(string code)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<VersionView> result = await _app.DeleteComposition.HandleAsync(
            new DeleteCompositionCommand(Tenant, ehr.EhrId, first.Uid, ApplicationHarness.ChangeType(code)), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldContain($"change_type {code} contradicts a delete.");
        (await GetAsync(ehr.EhrId, first.Uid.ObjectIdPart)).Value.IsDeleted.ShouldBeFalse();
    }

    [Fact]
    public async Task GivenLifecycleOtherThanDeleted_WhenDeletingComposition_ThenInvalid()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<VersionView> result = await _app.DeleteComposition.HandleAsync(
            new DeleteCompositionCommand(Tenant, ehr.EhrId, first.Uid, new AuditInput(LifecycleState: ApplicationHarness.OpenEhrCoded("532", "complete"))),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
    }

    [Fact]
    public async Task GivenExplicitDeletedChangeTypeAndLifecycle_WhenDeletingComposition_ThenDeleted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        var audit = new AuditInput(
            ChangeType: ApplicationHarness.OpenEhrCoded("523", "deleted"),
            LifecycleState: ApplicationHarness.OpenEhrCoded("523", "deleted"));

        OpenEhrResult<VersionView> result = await _app.DeleteComposition.HandleAsync(
            new DeleteCompositionCommand(Tenant, ehr.EhrId, first.Uid, audit), CancellationToken.None);

        result.Value.IsDeleted.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenStalePrecedingVersion_WhenUpdating_ThenVersionConflictCarriesLatest()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        VersionView second = await _app.UpdateCompositionAsync(Tenant, ehr.EhrId, first.Uid);

        OpenEhrResult<VersionView> result = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), first.Uid, OpenEhrTestRm.Composition(), AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid!.Value.ShouldBe(second.Uid.Value);
        (await GetAsync(ehr.EhrId, first.Uid.ObjectIdPart)).Value.Uid.Value.ShouldBe(second.Uid.Value);
    }

    [Fact]
    public async Task GivenUpperCaseObjectIdInPrecedingVersion_WhenUpdating_ThenTheNextVersionFollowsTheLatest()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<VersionView> result = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(
                Tenant,
                ehr.EhrId,
                Guid.Parse(first.Uid.ObjectIdPart),
                ApplicationHarness.WithUpperCaseObjectId(first.Uid),
                OpenEhrTestRm.Composition(),
                AuditInput.Empty),
            CancellationToken.None);

        result.Value.Uid.Value.ShouldBe($"{first.Uid.ObjectIdPart}::ignixa-openehr::2");
        result.Value.PrecedingVersionUid!.Value.ShouldBe(first.Uid.Value);
    }

    [Fact]
    public async Task GivenUpperCaseObjectIdInPrecedingVersion_WhenDeleting_ThenDeleted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<VersionView> result = await _app.DeleteComposition.HandleAsync(
            new DeleteCompositionCommand(Tenant, ehr.EhrId, ApplicationHarness.WithUpperCaseObjectId(first.Uid), AuditInput.Empty),
            CancellationToken.None);

        result.Value.IsDeleted.ShouldBeTrue();
        result.Value.PrecedingVersionUid!.Value.ShouldBe(first.Uid.Value);
    }

    [Fact]
    public async Task GivenPrecedingVersionWithUpperCaseSystemId_WhenUpdating_ThenVersionConflict()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        ObjectVersionId otherCase = ObjectVersionId.Parse($"{first.Uid.ObjectIdPart}::IGNIXA-OPENEHR::1");

        OpenEhrResult<VersionView> result = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), otherCase, OpenEhrTestRm.Composition(), AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid!.Value.ShouldBe(first.Uid.Value);
    }

    [Fact]
    public async Task GivenPrecedingVersionWithAnotherSystemId_WhenUpdating_ThenVersionConflict()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        ObjectVersionId foreign = ObjectVersionId.Parse($"{first.Uid.ObjectIdPart}::elsewhere::1");

        OpenEhrResult<VersionView> result = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), foreign, OpenEhrTestRm.Composition(), AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid!.Value.ShouldBe(first.Uid.Value);
    }

    [Fact]
    public async Task GivenNonLatestPrecedingVersion_WhenDeleting_ThenNotLatestCarriesLatest()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        VersionView second = await _app.UpdateCompositionAsync(Tenant, ehr.EhrId, first.Uid);

        OpenEhrResult<VersionView> result = await _app.DeleteComposition.HandleAsync(
            new DeleteCompositionCommand(Tenant, ehr.EhrId, first.Uid, AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotLatest>().LatestVersionUid.Value.ShouldBe(second.Uid.Value);
        (await GetAsync(ehr.EhrId, first.Uid.ObjectIdPart)).Value.IsDeleted.ShouldBeFalse();
    }

    [Fact]
    public async Task GivenDeletedComposition_WhenDeletingItsLatestVersionAgain_ThenInvalidBecauseItIsAlreadyDeleted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        VersionView deleted = await _app.DeleteCompositionAsync(Tenant, ehr.EhrId, first.Uid);

        OpenEhrResult<VersionView> result = await _app.DeleteComposition.HandleAsync(
            new DeleteCompositionCommand(Tenant, ehr.EhrId, deleted.Uid, AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem().ShouldContain("already deleted");
        (await _app.GetVersionedObject.HandleAsync(
                new GetVersionedObjectQuery(Tenant, ehr.EhrId, VersionedObjectKind.Composition, Guid.Parse(first.Uid.ObjectIdPart)),
                CancellationToken.None))
            .IsSuccess.ShouldBeTrue();
        (await GetAsync(ehr.EhrId, first.Uid.ObjectIdPart)).Value.Uid.Value.ShouldBe(deleted.Uid.Value);
    }

    [Fact]
    public async Task GivenDeletedComposition_WhenDeletingWithAnOlderPrecedingVersion_ThenNotLatestCarriesTheDeletedVersion()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        VersionView deleted = await _app.DeleteCompositionAsync(Tenant, ehr.EhrId, first.Uid);

        OpenEhrResult<VersionView> result = await _app.DeleteComposition.HandleAsync(
            new DeleteCompositionCommand(Tenant, ehr.EhrId, first.Uid, AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotLatest>().LatestVersionUid.Value.ShouldBe(deleted.Uid.Value);
    }

    [Fact]
    public async Task GivenDeletedComposition_WhenUpdatingIt_ThenItIsRestored()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        VersionView deleted = await _app.DeleteCompositionAsync(Tenant, ehr.EhrId, first.Uid);

        VersionView restored = await _app.UpdateCompositionAsync(Tenant, ehr.EhrId, deleted.Uid, "Restored");

        restored.Uid.TrunkVersion.ShouldBe(3);
        (await GetAsync(ehr.EhrId, first.Uid.ObjectIdPart)).Value.Data.ShouldBeOfType<Composition>().Name!.Value.ShouldBe("Restored");
    }

    [Fact]
    public async Task GivenUnknownComposition_WhenUpdatingOrDeleting_ThenNotFound()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        var unknown = Guid.Parse("a3c2f4e1-5b7d-4f6a-8e9c-0d1b2a3c4e5f");
        ObjectVersionId preceding = OpenEhrTestRm.VersionId(unknown, 1, "ignixa-openehr");

        OpenEhrResult<VersionView> update = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehr.EhrId, unknown, preceding, OpenEhrTestRm.Composition(), AuditInput.Empty),
            CancellationToken.None);
        OpenEhrResult<VersionView> delete = await _app.DeleteComposition.HandleAsync(
            new DeleteCompositionCommand(Tenant, ehr.EhrId, preceding, AuditInput.Empty), CancellationToken.None);

        update.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        delete.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }

    [Fact]
    public async Task GivenTheEhrStatusObject_WhenUpdatingOrDeletingItAsAComposition_ThenNotFound()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionView> update = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(
                Tenant, ehr.EhrId, Guid.Parse(ehr.EhrStatus.Uid.ObjectIdPart), ehr.EhrStatus.Uid, OpenEhrTestRm.Composition(), AuditInput.Empty),
            CancellationToken.None);
        OpenEhrResult<VersionView> delete = await _app.DeleteComposition.HandleAsync(
            new DeleteCompositionCommand(Tenant, ehr.EhrId, ehr.EhrStatus.Uid, AuditInput.Empty), CancellationToken.None);

        update.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        delete.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }

    [Fact]
    public async Task GivenUnknownEhr_WhenCreatingComposition_ThenEhrNotFound()
    {
        var ehrId = Guid.Parse("0f8a3a43-60c7-4a25-9b4b-2a6b6b1bd4f9");

        OpenEhrResult<VersionView> result = await _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(Tenant, ehrId, OpenEhrTestRm.Composition(), AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(ehrId));
    }

    [Fact]
    public async Task GivenNotModifiableEhr_WhenCommittingCompositions_ThenNotModifiable()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        OpenEhrResult<VersionView> lockResult = await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(Tenant, ehr.EhrId, ehr.EhrStatus.Uid, OpenEhrTestRm.EhrStatus(isModifiable: false), AuditInput.Empty),
            CancellationToken.None);
        lockResult.IsSuccess.ShouldBeTrue();

        OpenEhrResult<VersionView> create = await _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(Tenant, ehr.EhrId, OpenEhrTestRm.Composition(), AuditInput.Empty), CancellationToken.None);
        OpenEhrResult<VersionView> update = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), first.Uid, OpenEhrTestRm.Composition(), AuditInput.Empty),
            CancellationToken.None);
        OpenEhrResult<VersionView> delete = await _app.DeleteComposition.HandleAsync(
            new DeleteCompositionCommand(Tenant, ehr.EhrId, first.Uid, AuditInput.Empty), CancellationToken.None);

        create.Problem.ShouldBe(new OpenEhrProblem.NotModifiable(ehr.EhrId));
        update.Problem.ShouldBe(new OpenEhrProblem.NotModifiable(ehr.EhrId));
        delete.Problem.ShouldBe(new OpenEhrProblem.NotModifiable(ehr.EhrId));
        (await GetAsync(ehr.EhrId, first.Uid.ObjectIdPart)).Value.Uid.Value.ShouldBe(first.Uid.Value);
    }

    [Fact]
    public async Task GivenCompositionOfEhrA_WhenUpdatingOrDeletingItThroughEhrB_ThenNotFoundAndUnchanged()
    {
        EhrView ehrA = await _app.CreateEhrAsync(Tenant);
        EhrView ehrB = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehrA.EhrId);

        OpenEhrResult<VersionView> update = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehrB.EhrId, Guid.Parse(first.Uid.ObjectIdPart), first.Uid, OpenEhrTestRm.Composition(), AuditInput.Empty),
            CancellationToken.None);
        OpenEhrResult<VersionView> delete = await _app.DeleteComposition.HandleAsync(
            new DeleteCompositionCommand(Tenant, ehrB.EhrId, first.Uid, AuditInput.Empty), CancellationToken.None);

        update.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        delete.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await GetAsync(ehrA.EhrId, first.Uid.ObjectIdPart)).Value.Uid.Value.ShouldBe(first.Uid.Value);
    }

    private Task<OpenEhrResult<VersionView>> GetAsync(Guid ehrId, string uidBasedId, DateTimeOffset? atTime = null) =>
        _app.GetComposition.HandleAsync(new GetCompositionQuery(Tenant, ehrId, uidBasedId, atTime), CancellationToken.None);
}