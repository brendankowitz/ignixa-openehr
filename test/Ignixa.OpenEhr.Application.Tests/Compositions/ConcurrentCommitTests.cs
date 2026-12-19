// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Application.Tests.Compositions;

/// <summary>
/// A concurrent writer commits after a handler has checked the preceding version but before it commits; the store's
/// own precondition check then rejects the write, and the handler reports the same typed problem.
/// </summary>
public sealed class ConcurrentCommitTests
{
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private readonly ApplicationHarness _app = new();
    private readonly InterleavingVersionedObjectStore _interleaving;

    public ConcurrentCommitTests()
    {
        _interleaving = new InterleavingVersionedObjectStore(_app.Store);
    }

    [Fact]
    public async Task GivenConcurrentUpdateAfterTheCheck_WhenUpdating_ThenVersionConflictCarriesTheConcurrentVersion()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        VersionView? concurrent = null;
        _interleaving.AfterNextLatestRead(
            Guid.Parse(first.Uid.ObjectIdPart),
            async () => concurrent = await _app.UpdateCompositionAsync(Tenant, ehr.EhrId, first.Uid, "Concurrent"));
        var handler = new UpdateCompositionHandler(_app.Store, _interleaving, _app.Store, _app.SystemIds, _app.Options, _app.Time, _app.Templates, _app.CodeMemberships);

        OpenEhrResult<VersionView> result = await handler.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), first.Uid, OpenEhrTestRm.Composition(), AuditInput.Empty),
            CancellationToken.None);

        concurrent.ShouldNotBeNull();
        result.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid.Value.ShouldBe(concurrent.Uid.Value);
    }

    [Fact]
    public async Task GivenConcurrentUpdateAfterTheCheck_WhenDeleting_ThenNotLatestCarriesTheConcurrentVersion()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        VersionView? concurrent = null;
        _interleaving.AfterNextLatestRead(
            Guid.Parse(first.Uid.ObjectIdPart),
            async () => concurrent = await _app.UpdateCompositionAsync(Tenant, ehr.EhrId, first.Uid, "Concurrent"));
        var handler = new DeleteCompositionHandler(_app.Store, _interleaving, _app.Store, _app.SystemIds, _app.Options, _app.Time);

        OpenEhrResult<VersionView> result = await handler.HandleAsync(
            new DeleteCompositionCommand(Tenant, ehr.EhrId, first.Uid, AuditInput.Empty), CancellationToken.None);

        concurrent.ShouldNotBeNull();
        result.Problem.ShouldBeOfType<OpenEhrProblem.NotLatest>().LatestVersionUid.Value.ShouldBe(concurrent.Uid.Value);
        (await _app.GetComposition.HandleAsync(new GetCompositionQuery(Tenant, ehr.EhrId, first.Uid.ObjectIdPart, null), CancellationToken.None))
            .Value.IsDeleted.ShouldBeFalse();
    }

    [Fact]
    public async Task GivenEhrMadeNotModifiableAfterTheCheck_WhenCreatingComposition_ThenNotModifiableAndNothingIsStored()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        LockAfterNextStatusRead(ehr);
        var handler = new CreateCompositionHandler(_app.Store, _interleaving, _app.UnitOfWork, _app.SystemIds, _app.Options, _app.Time, _app.Templates, _app.CodeMemberships);

        OpenEhrResult<VersionView> result = await handler.HandleAsync(
            new CreateCompositionCommand(Tenant, ehr.EhrId, OpenEhrTestRm.Composition(), AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.NotModifiable(ehr.EhrId));
        Guid attempted = _app.UnitOfWork.Commits[^1].Versions[0].VersionedObjectUid;
        (await _app.GetComposition.HandleAsync(new GetCompositionQuery(Tenant, ehr.EhrId, attempted.ToString("D"), null), CancellationToken.None))
            .Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }

    [Fact]
    public async Task GivenEhrMadeNotModifiableAfterTheCheck_WhenCommittingContributionWithAComposition_ThenNotModifiable()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        LockAfterNextStatusRead(ehr);
        var handler = new CommitContributionHandler(_app.Store, _interleaving, _app.Store, _app.UnitOfWork, _app.SystemIds, _app.Options, _app.Time, _app.Templates, _app.CodeMemberships, _app.DirectoryGuardrails);

        OpenEhrResult<ContributionView> result = await handler.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehr.EhrId,
                [new ContributionVersionInput(OpenEhrTestRm.Composition("Never"), first.Uid, ApplicationHarness.ChangeType("251"))],
                AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.NotModifiable(ehr.EhrId));
        (await _app.GetComposition.HandleAsync(new GetCompositionQuery(Tenant, ehr.EhrId, first.Uid.ObjectIdPart, null), CancellationToken.None))
            .Value.Uid.Value.ShouldBe(first.Uid.Value);
    }

    [Fact]
    public async Task GivenSecondVersionMadeStaleAfterTheCheck_WhenCommittingContribution_ThenVersionConflictAndNeitherTheNewObjectNorTheContributionExists()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView existing = await _app.CreateCompositionAsync(Tenant, ehr.EhrId, "Existing");
        VersionView? concurrent = null;
        _interleaving.AfterNextLatestRead(
            Guid.Parse(existing.Uid.ObjectIdPart),
            async () => concurrent = await _app.UpdateCompositionAsync(Tenant, ehr.EhrId, existing.Uid, "Concurrent"));
        var handler = new CommitContributionHandler(_app.Store, _interleaving, _app.Store, _app.UnitOfWork, _app.SystemIds, _app.Options, _app.Time, _app.Templates, _app.CodeMemberships, _app.DirectoryGuardrails);
        var contributionUid = Guid.Parse("3f2b8c1d-9e4a-4b7f-8d6c-5a1e2f3b4c5d");

        OpenEhrResult<ContributionView> result = await handler.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehr.EhrId,
                [
                    new ContributionVersionInput(OpenEhrTestRm.Composition("New"), null, ApplicationHarness.ChangeType("249")),
                    new ContributionVersionInput(OpenEhrTestRm.Composition("Never"), existing.Uid, ApplicationHarness.ChangeType("251")),
                ],
                AuditInput.Empty,
                contributionUid),
            CancellationToken.None);

        concurrent.ShouldNotBeNull();
        result.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid.Value.ShouldBe(concurrent.Uid.Value);
        ContributionWrite attempted = _app.UnitOfWork.Commits[^1];
        attempted.Uid.ShouldBe(contributionUid);
        Guid newObject = attempted.Versions[0].VersionedObjectUid;
        (await _app.GetComposition.HandleAsync(new GetCompositionQuery(Tenant, ehr.EhrId, newObject.ToString("D"), null), CancellationToken.None))
            .Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await _app.GetContribution.HandleAsync(new GetContributionQuery(Tenant, ehr.EhrId, contributionUid), CancellationToken.None))
            .Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await _app.GetComposition.HandleAsync(new GetCompositionQuery(Tenant, ehr.EhrId, existing.Uid.ObjectIdPart, null), CancellationToken.None))
            .Value.Uid.Value.ShouldBe(concurrent.Uid.Value);
    }

    // A store whose reads lag its writes (a replica) can let the handler's own check pass; the store's atomic check is
    // authoritative and its AlreadyDeleted is answered as the handler's check would answer it.
    [Fact]
    public async Task GivenTheStoreFindsTheLatestAlreadyDeleted_WhenDeleting_ThenInvalidAlreadyDeleted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        var unitOfWork = new AlreadyDeletedUnitOfWork();
        var handler = new DeleteCompositionHandler(_app.Store, _app.Store, unitOfWork, _app.SystemIds, _app.Options, _app.Time);

        OpenEhrResult<VersionView> result = await handler.HandleAsync(
            new DeleteCompositionCommand(Tenant, ehr.EhrId, first.Uid, AuditInput.Empty), CancellationToken.None);

        unitOfWork.Calls.ShouldBe(1);
        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem().ShouldContain("already deleted");
    }

    // A concurrent writer sets is_modifiable false right after the handler has read the status to check it.
    private void LockAfterNextStatusRead(EhrView ehr) =>
        _interleaving.AfterNextLatestRead(
            Guid.Parse(ehr.EhrStatus.Uid.ObjectIdPart),
            async () => (await _app.UpdateEhrStatus.HandleAsync(
                new UpdateEhrStatusCommand(Tenant, ehr.EhrId, ehr.EhrStatus.Uid, OpenEhrTestRm.EhrStatus(isModifiable: false), AuditInput.Empty),
                CancellationToken.None)).IsSuccess.ShouldBeTrue());

    // Answers every commit as a delete whose latest version the store found already deleted.
    private sealed class AlreadyDeletedUnitOfWork : IOpenEhrUnitOfWork
    {
        public int Calls { get; private set; }

        public Task<CommitResult> CommitAsync(
            TenantId tenantId, ContributionWrite contribution, IngestionWrite? ingestion, CancellationToken cancellationToken)
        {
            Calls++;
            VersionWrite write = contribution.Versions[0];
            return Task.FromResult<CommitResult>(new CommitResult.AlreadyDeleted(write.VersionedObjectUid, write.ExpectedPrecedingVersionUid!));
        }
    }
}