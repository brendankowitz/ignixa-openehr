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

        replay.Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>().Message.ShouldContain(ClientUid.ToString("D"));
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
        (await GetCompositionAsync(ehr.EhrId, Guid.Parse(composition.Uid.ObjectIdPart))).Value.Uid.Value
            .ShouldBe(committed.Versions[1].Uid.Value);
    }

    [Fact]
    public async Task GivenContributionUidUsedForAnotherEhrOfTheTenant_WhenReused_ThenTheStoreReportsAlreadyExistsAndNothingIsStored()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        EhrView other = await _app.CreateEhrAsync(Tenant);
        (await CommitAsync(ehr.EhrId, ClientUid)).IsSuccess.ShouldBeTrue();
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> otherEhr = await CommitAsync(other.EhrId, ClientUid);

        otherEhr.Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>().Message.ShouldContain(ClientUid.ToString("D"));
        _app.UnitOfWork.Commits.Count.ShouldBe(commits + 1);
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

    private Task<OpenEhrResult<ContributionView>> CommitAsync(Guid ehrId, Guid contributionUid) =>
        _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(Tenant, ehrId, [NewComposition()], AuditInput.Empty, contributionUid), CancellationToken.None);

    private Task<OpenEhrResult<VersionView>> GetCompositionAsync(Guid ehrId, Guid compositionUid) =>
        _app.GetComposition.HandleAsync(new GetCompositionQuery(Tenant, ehrId, compositionUid.ToString("D"), null), CancellationToken.None);
}
