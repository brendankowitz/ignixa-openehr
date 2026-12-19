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
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.Contributions;

/// <summary>A client may name its contribution; the uid is unique per tenant and the nil UUID is not a uid.</summary>
public sealed class ClientContributionUidTests
{
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private static readonly Guid ClientUid = Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7");
    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenClientContributionUid_WhenCommitting_ThenTheContributionHasThatUidAndTheTenantSystemId()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        ContributionView committed = (await CommitAsync(ehr.EhrId, ClientUid)).Value;

        committed.Uid.ShouldBe(ClientUid);
        committed.Audit.SystemId.ShouldBe(ApplicationHarness.SystemIdA);
        (await _app.GetContribution.HandleAsync(new GetContributionQuery(Tenant, ehr.EhrId, ClientUid), CancellationToken.None))
            .Value.Uid.ShouldBe(ClientUid);
    }

    [Fact]
    public async Task GivenCommittedContribution_WhenTheSameCommandIsReplayed_ThenAlreadyExistsAndNothingNewIsStored()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView composition = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        var command = new CommitContributionCommand(
            Tenant,
            ehr.EhrId,
            [NewComposition(), new ContributionVersionInput(OpenEhrTestRm.Composition("Updated"), composition.Uid, ApplicationHarness.ChangeType("251"))],
            AuditInput.Empty,
            ClientUid);
        ContributionView committed = (await _app.CommitContribution.HandleAsync(command, CancellationToken.None)).Value;
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> replay = await _app.CommitContribution.HandleAsync(command, CancellationToken.None);

        replay.Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>().Message.ShouldBe("The contribution uid is already used in the tenant.");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
        (await GetCompositionAsync(ehr.EhrId, Guid.Parse(composition.Uid.ObjectIdPart))).Value.Uid.Value
            .ShouldBe(committed.Versions[1].Uid.Value);
    }

    [Fact]
    public async Task GivenContributionUidUsedForAnotherEhrOfTheTenant_WhenReused_ThenAlreadyExistsAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        EhrView other = await _app.CreateEhrAsync(Tenant);
        (await CommitAsync(ehr.EhrId, ClientUid)).IsSuccess.ShouldBeTrue();
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> otherEhr = await CommitAsync(other.EhrId, ClientUid);

        otherEhr.Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>().Message.ShouldBe("The contribution uid is already used in the tenant.");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenContributionUidUsedForAnotherEhrOfTheTenant_WhenReusedWithAStaleVersion_ThenAlreadyExistsRatherThanAConflict()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        EhrView other = await _app.CreateEhrAsync(Tenant);
        (await CommitAsync(ehr.EhrId, ClientUid)).IsSuccess.ShouldBeTrue();
        VersionView first = await _app.CreateCompositionAsync(Tenant, other.EhrId);
        VersionView latest = await _app.UpdateCompositionAsync(Tenant, other.EhrId, first.Uid);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(Tenant, other.EhrId, [Update(first.Uid)], AuditInput.Empty, ClientUid), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>().Message.ShouldBe("The contribution uid is already used in the tenant.");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
        (await GetCompositionAsync(other.EhrId, Guid.Parse(first.Uid.ObjectIdPart))).Value.Uid.Value.ShouldBe(latest.Uid.Value);
    }

    [Fact]
    public async Task GivenTheSameCommandCommittedAfterTheUidLookup_WhenItsPrecedingVersionIsThenStale_ThenAlreadyExistsRatherThanAConflict()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView composition = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        var command = new CommitContributionCommand(Tenant, ehr.EhrId, [Update(composition.Uid)], AuditInput.Empty, ClientUid);
        var contributions = new InterleavingContributionStore(_app.Store);
        OpenEhrResult<ContributionView>? concurrent = null;
        contributions.AfterNextExistsCheck(async () => concurrent = await _app.CommitContribution.HandleAsync(command, CancellationToken.None));
        var handler = new CommitContributionHandler(_app.Store, _app.Store, contributions, _app.UnitOfWork, _app.SystemIds, _app.Options, _app.Time, _app.Templates, _app.CodeMemberships, _app.DirectoryGuardrails);

        OpenEhrResult<ContributionView> replay = await handler.HandleAsync(command, CancellationToken.None);

        concurrent.ShouldNotBeNull().Value.Uid.ShouldBe(ClientUid);
        replay.Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>().Message.ShouldBe("The contribution uid is already used in the tenant.");
    }

    [Fact]
    public async Task GivenTheSameDeleteCommittedAfterTheUidLookup_WhenItsPrecedingVersionIsThenNotTheLatest_ThenAlreadyExists()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView composition = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        var command = new CommitContributionCommand(
            Tenant,
            ehr.EhrId,
            [new ContributionVersionInput(null, composition.Uid, ApplicationHarness.ChangeType("523"))],
            AuditInput.Empty,
            ClientUid);
        var contributions = new InterleavingContributionStore(_app.Store);
        contributions.AfterNextExistsCheck(async () => (await _app.CommitContribution.HandleAsync(command, CancellationToken.None)).IsSuccess.ShouldBeTrue());
        var handler = new CommitContributionHandler(_app.Store, _app.Store, contributions, _app.UnitOfWork, _app.SystemIds, _app.Options, _app.Time, _app.Templates, _app.CodeMemberships, _app.DirectoryGuardrails);

        OpenEhrResult<ContributionView> replay = await handler.HandleAsync(command, CancellationToken.None);

        replay.Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>().Message.ShouldBe("The contribution uid is already used in the tenant.");
    }

    [Fact]
    public async Task GivenTheSameCommandCommittedAfterTheUidLookup_WhenItLockedTheEhrItWritesCompositionsTo_ThenAlreadyExistsRatherThanNotModifiable()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        var command = new CommitContributionCommand(
            Tenant,
            ehr.EhrId,
            [NewComposition(), new ContributionVersionInput(OpenEhrTestRm.EhrStatus(isModifiable: false), ehr.EhrStatus.Uid, ApplicationHarness.ChangeType("251"))],
            AuditInput.Empty,
            ClientUid);
        var contributions = new InterleavingContributionStore(_app.Store);
        contributions.AfterNextExistsCheck(async () => (await _app.CommitContribution.HandleAsync(command, CancellationToken.None)).IsSuccess.ShouldBeTrue());
        var handler = new CommitContributionHandler(_app.Store, _app.Store, contributions, _app.UnitOfWork, _app.SystemIds, _app.Options, _app.Time, _app.Templates, _app.CodeMemberships, _app.DirectoryGuardrails);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> replay = await handler.HandleAsync(command, CancellationToken.None);

        replay.Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>().Message.ShouldBe("The contribution uid is already used in the tenant.");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits + 1);
        ((EhrStatus)(await _app.GetEhrStatus.HandleAsync(new GetEhrStatusQuery(Tenant, ehr.EhrId, null, null), CancellationToken.None)).Value.Data!)
            .IsModifiable.ShouldBeFalse();
    }

    [Fact]
    public async Task GivenTheUidCommittedElsewhereAfterTheUidLookup_WhenTheTargetDoesNotExist_ThenAlreadyExistsRatherThanNotFound()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        EhrView other = await _app.CreateEhrAsync(Tenant);
        var contributions = new InterleavingContributionStore(_app.Store);
        contributions.AfterNextExistsCheck(async () => (await CommitAsync(other.EhrId, ClientUid)).IsSuccess.ShouldBeTrue());
        var handler = new CommitContributionHandler(_app.Store, _app.Store, contributions, _app.UnitOfWork, _app.SystemIds, _app.Options, _app.Time, _app.Templates, _app.CodeMemberships, _app.DirectoryGuardrails);

        OpenEhrResult<ContributionView> result = await handler.HandleAsync(
            new CommitContributionCommand(
                Tenant, ehr.EhrId, [Update(OpenEhrTestRm.VersionId(Guid.NewGuid(), 1, ApplicationHarness.SystemIdA))], AuditInput.Empty, ClientUid),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>().Message.ShouldBe("The contribution uid is already used in the tenant.");
    }

    [Fact]
    public async Task GivenTheSameUidCommittedAfterTheUidLookup_WhenNoVersionPreconditionFails_ThenTheStoreReportsAlreadyExistsAndNothingIsStored()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        EhrView other = await _app.CreateEhrAsync(Tenant);
        var contributions = new InterleavingContributionStore(_app.Store);
        contributions.AfterNextExistsCheck(async () => (await CommitAsync(ehr.EhrId, ClientUid)).IsSuccess.ShouldBeTrue());
        var handler = new CommitContributionHandler(_app.Store, _app.Store, contributions, _app.UnitOfWork, _app.SystemIds, _app.Options, _app.Time, _app.Templates, _app.CodeMemberships, _app.DirectoryGuardrails);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await handler.HandleAsync(
            new CommitContributionCommand(Tenant, other.EhrId, [NewComposition()], AuditInput.Empty, ClientUid), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>().Message.ShouldBe("The contribution uid is already used in the tenant.");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits + 2);
        Guid attempted = _app.UnitOfWork.Commits[^1].Versions[0].VersionedObjectUid;
        (await GetCompositionAsync(other.EhrId, attempted)).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }

    [Fact]
    public async Task GivenContributionUidUsedInAnotherTenant_WhenCommitting_ThenItIsAccepted()
    {
        EhrView ehrA = await _app.CreateEhrAsync(ApplicationHarness.TenantA);
        EhrView ehrB = await _app.CreateEhrAsync(ApplicationHarness.TenantB);
        (await CommitAsync(ehrA.EhrId, ClientUid)).IsSuccess.ShouldBeTrue();

        OpenEhrResult<ContributionView> result = await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(ApplicationHarness.TenantB, ehrB.EhrId, [NewComposition()], AuditInput.Empty, ClientUid),
            CancellationToken.None);

        result.Value.Uid.ShouldBe(ClientUid);
    }

    [Fact]
    public async Task GivenNilContributionUid_WhenCommitting_ThenInvalidAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await CommitAsync(ehr.EhrId, Guid.Empty);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    private static ContributionVersionInput NewComposition() =>
        new(OpenEhrTestRm.Composition(), null, ApplicationHarness.ChangeType("249"));

    private static ContributionVersionInput Update(ObjectVersionId preceding) =>
        new(OpenEhrTestRm.Composition("Updated"), preceding, ApplicationHarness.ChangeType("251"));

    private Task<OpenEhrResult<ContributionView>> CommitAsync(Guid ehrId, Guid contributionUid) =>
        _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(Tenant, ehrId, [NewComposition()], AuditInput.Empty, contributionUid), CancellationToken.None);

    private Task<OpenEhrResult<VersionView>> GetCompositionAsync(Guid ehrId, Guid compositionUid) =>
        _app.GetComposition.HandleAsync(new GetCompositionQuery(Tenant, ehrId, compositionUid.ToString("D"), null), CancellationToken.None);
}
