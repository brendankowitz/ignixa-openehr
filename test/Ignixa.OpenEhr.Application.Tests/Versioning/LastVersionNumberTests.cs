// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.Versioning;

/// <summary>
/// A preceding version uid may name trunk version <see cref="int.MaxValue"/>, the last one an OBJECT_VERSION_ID can
/// carry, after which no version can follow. Naming it is valid input: the commit answers it like any other preceding
/// version, from the store's state, with a typed problem rather than an exception.
/// </summary>
public sealed class LastVersionNumberTests
{
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenCompositionAtVersionOne_WhenUpdatingItFromTheLastVersionNumber_ThenVersionConflictNamingTheLatest()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await UpdateAsync(ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), LastVersionOf(first.Uid.ObjectIdPart));

        result.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid.Value.ShouldBe(first.Uid.Value);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenNoComposition_WhenUpdatingItFromTheLastVersionNumber_ThenNotFound()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        var missing = Guid.NewGuid();

        OpenEhrResult<VersionView> result = await UpdateAsync(ehr.EhrId, missing, LastVersionOf(missing.ToString("D")));

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }

    // No store reaches version 2147483647 in a test, so the store reports the composition's latest version as that one.
    [Fact]
    public async Task GivenCompositionWhoseLatestIsTheLastVersionNumber_WhenUpdatingIt_ThenInvalidAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        var objectUid = Guid.Parse(first.Uid.ObjectIdPart);
        ObjectVersionId last = LastVersionOf(first.Uid.ObjectIdPart);
        var handler = new UpdateCompositionHandler(
            _app.Store,
            new RewritingVersionedObjectStore(_app.Store, objectUid, latest => latest with { Uid = last, Version = int.MaxValue }),
            _app.UnitOfWork,
            _app.SystemIds,
            _app.Options,
            _app.Time,
            _app.Templates);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await handler.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehr.EhrId, objectUid, last, OpenEhrTestRm.Composition("Updated"), AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe(["The preceding version is the last version a versioned object can have; no version can follow it."]);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCompositionAtVersionOne_WhenAContributionUpdatesItFromTheLastVersionNumber_ThenVersionConflict()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<ContributionView> result = await CommitUpdateAsync(ehr.EhrId, LastVersionOf(first.Uid.ObjectIdPart));

        result.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid.Value.ShouldBe(first.Uid.Value);
    }

    [Fact]
    public async Task GivenNoComposition_WhenAContributionUpdatesItFromTheLastVersionNumber_ThenNotFound()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<ContributionView> result = await CommitUpdateAsync(ehr.EhrId, LastVersionOf(Guid.NewGuid().ToString("D")));

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }

    private static ObjectVersionId LastVersionOf(string objectId) =>
        ObjectVersionId.Parse(string.Create(CultureInfo.InvariantCulture, $"{objectId}::{ApplicationHarness.SystemIdA}::{int.MaxValue}"));

    private Task<OpenEhrResult<VersionView>> UpdateAsync(Guid ehrId, Guid objectUid, ObjectVersionId preceding) =>
        _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehrId, objectUid, preceding, OpenEhrTestRm.Composition("Updated"), AuditInput.Empty),
            CancellationToken.None);

    private Task<OpenEhrResult<ContributionView>> CommitUpdateAsync(Guid ehrId, ObjectVersionId preceding) =>
        _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehrId,
                [new ContributionVersionInput(OpenEhrTestRm.Composition("Updated"), preceding, ApplicationHarness.ChangeType("251"))],
                AuditInput.Empty),
            CancellationToken.None);
}
