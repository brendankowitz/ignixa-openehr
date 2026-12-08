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

namespace Ignixa.OpenEhr.Application.Tests.Versioning;

/// <summary>
/// A new version is always committed strictly after the version it follows, and strictly after its EHR was created,
/// whatever the clock says, so version N+1 is the one current at its own commit time, version N is current until just
/// before it, and nothing of the EHR is current before the EHR existed.
/// </summary>
public sealed class CommitTimeTests
{
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private static readonly DateTimeOffset Noon = new(2026, 12, 7, 12, 0, 0, 250, TimeSpan.Zero);
    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenTheSameClockReading_WhenUpdating_ThenTheNewVersionIsOneMillisecondLaterAndAtTimeSelectsEach()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        _app.Time.Now = Noon;
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        VersionView second = await _app.UpdateCompositionAsync(Tenant, ehr.EhrId, first.Uid);

        first.TimeCommitted.ShouldBe(Noon);
        second.TimeCommitted.ShouldBe(Noon.AddMilliseconds(1));
        second.CommitAudit.TimeCommitted!.Value.ShouldBe("2026-12-07T12:00:00.251+00:00");
        (await AtAsync(ehr, first, first.TimeCommitted)).Uid.Value.ShouldBe(first.Uid.Value);
        (await AtAsync(ehr, first, second.TimeCommitted)).Uid.Value.ShouldBe(second.Uid.Value);
    }

    [Fact]
    public async Task GivenAClockThatWentBackwards_WhenUpdating_ThenTheNewVersionIsStillAfterTheOneItFollows()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        _app.Time.Now = Noon;
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        _app.Time.Now = Noon.AddHours(-1);

        VersionView second = await _app.UpdateCompositionAsync(Tenant, ehr.EhrId, first.Uid);
        VersionView third = await _app.DeleteCompositionAsync(Tenant, ehr.EhrId, second.Uid);

        second.TimeCommitted.ShouldBe(Noon.AddMilliseconds(1));
        third.TimeCommitted.ShouldBe(Noon.AddMilliseconds(2));
        (await AtAsync(ehr, first, Noon)).Uid.Value.ShouldBe(first.Uid.Value);
        (await AtAsync(ehr, first, Noon.AddMilliseconds(1))).Uid.Value.ShouldBe(second.Uid.Value);
        (await AtAsync(ehr, first, Noon.AddMilliseconds(2))).Uid.Value.ShouldBe(third.Uid.Value);
    }

    [Fact]
    public async Task GivenAClockAhead_WhenUpdating_ThenTheClockTimeIsUsed()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        _app.Time.Now = Noon;
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        _app.Time.Now = Noon.AddSeconds(5);

        VersionView second = await _app.UpdateCompositionAsync(Tenant, ehr.EhrId, first.Uid);

        second.TimeCommitted.ShouldBe(Noon.AddSeconds(5));
    }

    [Fact]
    public async Task GivenAContributionTouchingObjectsCommittedAtDifferentTimes_WhenTheClockWentBackwards_ThenOneTimeAfterAllOfThemIsUsed()
    {
        _app.Time.Now = Noon;
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        _app.Time.Now = Noon.AddMinutes(10);
        VersionView composition = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        _app.Time.Now = Noon.AddMinutes(1);

        ContributionView contribution = (await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehr.EhrId,
                [
                    new ContributionVersionInput(OpenEhrTestRm.EhrStatus(), ehr.EhrStatus.Uid, ApplicationHarness.ChangeType("251")),
                    new ContributionVersionInput(OpenEhrTestRm.Composition(), composition.Uid, ApplicationHarness.ChangeType("251")),
                    new ContributionVersionInput(OpenEhrTestRm.Composition(), null, ApplicationHarness.ChangeType("249")),
                ],
                AuditInput.Empty),
            CancellationToken.None)).Value;

        contribution.Audit.TimeCommitted!.Value.ShouldBe("2026-12-07T12:10:00.251+00:00");
        foreach (ContributionVersionRef version in contribution.Versions)
        {
            VersionView stored = (await _app.GetVersion.HandleAsync(
                new GetVersionQuery(Tenant, ehr.EhrId, version.Kind, Guid.Parse(version.Uid.ObjectIdPart), version.Uid, null),
                CancellationToken.None)).Value;
            stored.TimeCommitted.ShouldBe(Noon.AddMinutes(10).AddMilliseconds(1));
        }
    }

    [Fact]
    public async Task GivenSubMillisecondPrecedingTime_WhenTheClockIsBehind_ThenTheNewTimeIsAWholeMillisecondAfterIt()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        _app.Time.Now = Noon;
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        _app.Time.Now = Noon.AddTicks(4321);

        VersionView second = await _app.UpdateCompositionAsync(Tenant, ehr.EhrId, first.Uid);

        second.TimeCommitted.ShouldBe(Noon.AddMilliseconds(1));
        (second.TimeCommitted.Ticks % TimeSpan.TicksPerMillisecond).ShouldBe(0);
    }

    [Fact]
    public async Task GivenAClockRolledBackBeforeTheEhrWasCreated_WhenCreatingAComposition_ThenItIsCommittedAfterTheEhr()
    {
        _app.Time.Now = Noon;
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        _app.Time.Now = Noon.AddHours(-1);

        VersionView composition = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        composition.TimeCommitted.ShouldBe(Noon.AddMilliseconds(1));
        composition.TimeCommitted.ShouldBeGreaterThan(ehr.TimeCreated);
        (await _app.GetComposition.HandleAsync(
                new GetCompositionQuery(Tenant, ehr.EhrId, composition.Uid.ObjectIdPart, Noon.AddMinutes(-30)), CancellationToken.None))
            .Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }

    [Fact]
    public async Task GivenAClockRolledBackBeforeTheEhrWasCreated_WhenAContributionCreatesAComposition_ThenItIsCommittedAfterTheEhr()
    {
        _app.Time.Now = Noon;
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        _app.Time.Now = Noon.AddDays(-1);

        ContributionView contribution = (await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehr.EhrId,
                [new ContributionVersionInput(OpenEhrTestRm.Composition(), null, ApplicationHarness.ChangeType("249"))],
                AuditInput.Empty),
            CancellationToken.None)).Value;

        contribution.Audit.TimeCommitted!.Value.ShouldBe("2026-12-07T12:00:00.251+00:00");
    }

    private async Task<VersionView> AtAsync(EhrView ehr, VersionView any, DateTimeOffset time) =>
        (await _app.GetComposition.HandleAsync(
            new GetCompositionQuery(Tenant, ehr.EhrId, any.Uid.ObjectIdPart, time), CancellationToken.None)).Value;
}
