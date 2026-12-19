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
            _app.Templates,
            _app.CodeMemberships);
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

    // The template gate skips an update whose preceding version is the last version number, since it can never commit, so
    // the store answers it; a COMPOSITION naming no template (422 anywhere else) does not change that answer.
    [Fact]
    public async Task GivenCompositionAtVersionOne_WhenUpdatingItFromTheLastVersionNumberWithNoTemplateId_ThenVersionConflictNotUnprocessable()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await UpdateAsync(
            ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), LastVersionOf(first.Uid.ObjectIdPart), WithoutTemplateId());

        result.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid.Value.ShouldBe(first.Uid.Value);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenNoComposition_WhenUpdatingItFromTheLastVersionNumberWithNoTemplateId_ThenNotFoundNotUnprocessable()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        var missing = Guid.NewGuid();
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await UpdateAsync(ehr.EhrId, missing, LastVersionOf(missing.ToString("D")), WithoutTemplateId());

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCompositionWhoseLatestIsTheLastVersionNumber_WhenUpdatingItWithNoTemplateId_ThenInvalidNotUnprocessableAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        var objectUid = Guid.Parse(first.Uid.ObjectIdPart);
        ObjectVersionId last = LastVersionOf(first.Uid.ObjectIdPart);
        var handler = new UpdateCompositionHandler(
            _app.Store,
            LatestIsLastVersion(objectUid, last),
            _app.UnitOfWork,
            _app.SystemIds,
            _app.Options,
            _app.Time,
            _app.Templates,
            _app.CodeMemberships);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await handler.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehr.EhrId, objectUid, last, WithoutTemplateId(), AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([LastVersionMessage]);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCompositionAtVersionOne_WhenAContributionUpdatesItFromTheLastVersionNumberWithNoTemplateId_ThenVersionConflictNotUnprocessable()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await CommitUpdateAsync(
            _app.CommitContribution, ehr.EhrId, LastVersionOf(first.Uid.ObjectIdPart), WithoutTemplateId());

        result.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid.Value.ShouldBe(first.Uid.Value);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenNoComposition_WhenAContributionUpdatesItFromTheLastVersionNumberWithNoTemplateId_ThenNotFoundNotUnprocessable()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await CommitUpdateAsync(
            _app.CommitContribution, ehr.EhrId, LastVersionOf(Guid.NewGuid().ToString("D")), WithoutTemplateId());

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCompositionWhoseLatestIsTheLastVersionNumber_WhenAContributionUpdatesItWithNoTemplateId_ThenInvalidNotUnprocessableAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        ObjectVersionId last = LastVersionOf(first.Uid.ObjectIdPart);
        var handler = new CommitContributionHandler(
            _app.Store,
            LatestIsLastVersion(Guid.Parse(first.Uid.ObjectIdPart), last),
            _app.Store,
            _app.UnitOfWork,
            _app.SystemIds,
            _app.Options,
            _app.Time,
            _app.Templates,
            _app.CodeMemberships,
            _app.DirectoryGuardrails);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await CommitUpdateAsync(handler, ehr.EhrId, last, WithoutTemplateId());

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([LastVersionMessage]);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    private const string LastVersionMessage = "The preceding version is the last version a versioned object can have; no version can follow it.";

    private static Composition WithoutTemplateId()
    {
        Composition composition = OpenEhrTestRm.Composition("Updated");
        composition.ArchetypeDetails!.TemplateId = null;
        return composition;
    }

    private RewritingVersionedObjectStore LatestIsLastVersion(Guid objectUid, ObjectVersionId last) =>
        new(_app.Store, objectUid, latest => latest with { Uid = last, Version = int.MaxValue });

    private static ObjectVersionId LastVersionOf(string objectId) =>
        ObjectVersionId.Parse(string.Create(CultureInfo.InvariantCulture, $"{objectId}::{ApplicationHarness.SystemIdA}::{int.MaxValue}"));

    private Task<OpenEhrResult<VersionView>> UpdateAsync(Guid ehrId, Guid objectUid, ObjectVersionId preceding) =>
        UpdateAsync(ehrId, objectUid, preceding, OpenEhrTestRm.Composition("Updated"));

    private Task<OpenEhrResult<VersionView>> UpdateAsync(Guid ehrId, Guid objectUid, ObjectVersionId preceding, Composition composition) =>
        _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehrId, objectUid, preceding, composition, AuditInput.Empty),
            CancellationToken.None);

    private Task<OpenEhrResult<ContributionView>> CommitUpdateAsync(Guid ehrId, ObjectVersionId preceding) =>
        CommitUpdateAsync(_app.CommitContribution, ehrId, preceding, OpenEhrTestRm.Composition("Updated"));

    private static Task<OpenEhrResult<ContributionView>> CommitUpdateAsync(
        CommitContributionHandler handler, Guid ehrId, ObjectVersionId preceding, Composition composition) =>
        handler.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehrId,
                [new ContributionVersionInput(composition, preceding, ApplicationHarness.ChangeType("251"))],
                AuditInput.Empty),
            CancellationToken.None);
}
