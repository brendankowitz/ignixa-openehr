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

namespace Ignixa.OpenEhr.Application.Tests.Versioning;

/// <summary>
/// The handlers commit copies of the caller's content: the server's uid never reaches the caller's
/// objects, and one object passed twice becomes two independent versions.
/// </summary>
public sealed class PayloadOwnershipTests
{
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenOneCompositionInstanceInTwoCreateVersions_WhenCommittingContribution_ThenEachStoredCompositionCarriesItsOwnVersionUid()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Composition shared = OpenEhrTestRm.Composition("Shared");

        ContributionView contribution = (await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehr.EhrId,
                [new ContributionVersionInput(shared, null, ApplicationHarness.ChangeType("249")), new ContributionVersionInput(shared, null, ApplicationHarness.ChangeType("249"))],
                AuditInput.Empty),
            CancellationToken.None)).Value;

        contribution.Versions.Count.ShouldBe(2);
        foreach (ContributionVersionRef version in contribution.Versions)
        {
            VersionView stored = (await _app.GetComposition.HandleAsync(
                new GetCompositionQuery(Tenant, ehr.EhrId, version.Uid.Value!, null), CancellationToken.None)).Value;
            stored.Data.ShouldBeOfType<Composition>().Uid!.Value.ShouldBe(version.Uid.Value);
        }

        shared.Uid.ShouldBeNull();
    }

    [Fact]
    public async Task GivenContributionRejectedByTheStore_WhenCommitting_ThenTheCallersPayloadsAreUnchanged()
    {
        var taken = new SubjectKey("patients", "taken");
        await _app.CreateEhrAsync(Tenant, OpenEhrTestRm.EhrStatus(taken));
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Composition composition = OpenEhrTestRm.Composition();
        EhrStatus status = OpenEhrTestRm.EhrStatus(taken);

        OpenEhrResult<ContributionView> result = await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehr.EhrId,
                [new ContributionVersionInput(composition, null, ApplicationHarness.ChangeType("249")), new ContributionVersionInput(status, ehr.EhrStatus.Uid, ApplicationHarness.ChangeType("251"))],
                AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>();
        composition.Uid.ShouldBeNull();
        status.Uid.ShouldBeNull();
    }

    [Fact]
    public async Task GivenEhrStatusWithoutUid_WhenAStaleUpdateIsRejected_ThenTheCallersStatusIsUnchanged()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView second = (await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(Tenant, ehr.EhrId, ehr.EhrStatus.Uid, OpenEhrTestRm.EhrStatus(), AuditInput.Empty),
            CancellationToken.None)).Value;
        EhrStatus status = OpenEhrTestRm.EhrStatus();
        PartySelf subject = status.Subject.ShouldBeOfType<PartySelf>();

        OpenEhrResult<VersionView> result = await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(Tenant, ehr.EhrId, ehr.EhrStatus.Uid, status, AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid.Value.ShouldBe(second.Uid.Value);
        status.Subject.ShouldBeSameAs(subject);
        status.Uid.ShouldBeNull();
    }

    [Fact]
    public async Task GivenCommittedComposition_WhenTheCallerChangesItsObjectAfterwards_ThenTheReturnedVersionIsUnaffected()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Composition composition = OpenEhrTestRm.Composition("Original");

        VersionView created = (await _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(Tenant, ehr.EhrId, composition, AuditInput.Empty), CancellationToken.None)).Value;
        composition.Name!.Value = "Changed by the caller";

        composition.Uid.ShouldBeNull();
        created.Data.ShouldBeOfType<Composition>().Name!.Value.ShouldBe("Original");
    }
}
