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
/// Content (a COMPOSITION or EHR_STATUS body) that decodes but breaks an RM rule is <see cref="OpenEhrProblem.Unprocessable"/>
/// (422) on every write that carries it; a malformed request (audit input, uids, a missing version) stays
/// <see cref="OpenEhrProblem.Invalid"/> (400), and wins when a contribution has both kinds of error. Both are answered
/// while planning, before the checks that need the store (a contribution and the composition routes read nothing from
/// the store while planning; the EHR_STATUS route reads its EHR first, to check the content uid against its status). A
/// store-dependent request error (a stored predecessor of another kind, a delete of a tombstone) is not reached when the
/// plan has a content error: with no request error detected while planning, the answer is
/// <see cref="OpenEhrProblem.Unprocessable"/> alone.
/// </summary>
public sealed class UnprocessableContentTests
{
    private const string PrecisionPath = "/context/other_context/items[0]/value";
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenCompositionBreakingAnRmInvariant_WhenCreatingIt_ThenUnprocessableAtItsPathAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(Tenant, ehr.EhrId, WithQuantityPrecision(-2), AuditInput.Empty), CancellationToken.None);

        ShouldBeUnprocessable(result.Problem).ShouldHaveSingleItem().ShouldStartWith(PrecisionPath);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCompositionBreakingAnRmInvariant_WhenUpdatingIt_ThenUnprocessableAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(
                Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), first.Uid, WithQuantityPrecision(-2), AuditInput.Empty),
            CancellationToken.None);

        ShouldBeUnprocessable(result.Problem).ShouldHaveSingleItem().ShouldStartWith(PrecisionPath);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenContributionVersionBreakingAnRmInvariant_WhenCommitting_ThenUnprocessableForThatVersionAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            AuditInput.Empty,
            new ContributionVersionInput(OpenEhrTestRm.Composition(), null, ApplicationHarness.ChangeType("249")),
            new ContributionVersionInput(WithQuantityPrecision(-2), null, ApplicationHarness.ChangeType("249")));

        ShouldBeUnprocessable(result.Problem).ShouldHaveSingleItem().ShouldStartWith("versions[1]: " + PrecisionPath);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenEhrStatusMissingAMandatoryAttribute_WhenCreatingAnEhr_ThenUnprocessableAndNoEhrIsCreated()
    {
        EhrStatus status = OpenEhrTestRm.EhrStatus();
        status.Name = null;
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<EhrView> result = await _app.CreateEhr.HandleAsync(
            new CreateEhrCommand(Tenant, status, AuditInput.Empty), CancellationToken.None);

        ShouldBeUnprocessable(result.Problem).ShouldHaveSingleItem().ShouldStartWith("/name: ");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenEhrStatusWithAHalfSpecifiedSubjectReference_WhenUpdatingIt_ThenUnprocessable()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        EhrStatus status = OpenEhrTestRm.EhrStatus(new SubjectKey("patients", "p-1"));
        status.Subject!.ExternalRef!.Namespace = string.Empty;

        OpenEhrResult<VersionView> result = await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(Tenant, ehr.EhrId, ehr.EhrStatus.Uid, status, AuditInput.Empty), CancellationToken.None);

        ShouldBeUnprocessable(result.Problem).ShouldContain("EHR_STATUS.subject.external_ref needs both a namespace and an id value.");
    }

    [Fact]
    public async Task GivenValidContentAndAnInvalidAuditInput_WhenCreatingAComposition_ThenInvalidNotUnprocessable()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionView> result = await _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(Tenant, ehr.EhrId, OpenEhrTestRm.Composition(), ApplicationHarness.ChangeType("251")),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem().ShouldBe("change_type contradicts a create.");
    }

    [Fact]
    public async Task GivenInvalidContentAndAnInvalidAuditInput_WhenUpdatingAComposition_ThenInvalidListsBoth()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<VersionView> result = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(
                Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), first.Uid, WithQuantityPrecision(-2), ApplicationHarness.ChangeType("249")),
            CancellationToken.None);

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors;
        errors.Count.ShouldBe(2);
        errors.ShouldContain("change_type contradicts an update.");
        errors.ShouldContain(e => e.StartsWith(PrecisionPath, StringComparison.Ordinal));
    }

    [Fact]
    public async Task GivenOneVersionWithInvalidContentAndAnotherWithAnInvalidAudit_WhenCommittingAContribution_ThenInvalidListsBoth()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            AuditInput.Empty,
            new ContributionVersionInput(WithQuantityPrecision(-2), null, ApplicationHarness.ChangeType("249")),
            new ContributionVersionInput(
                OpenEhrTestRm.Composition(),
                null,
                new AuditInput(ChangeType: ApplicationHarness.OpenEhrCoded("249", "creation"), LifecycleState: ApplicationHarness.OpenEhrCoded("523", "deleted"))));

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors;
        errors.Count.ShouldBe(2);
        errors.ShouldContain(e => e.StartsWith("versions[0]: " + PrecisionPath, StringComparison.Ordinal));
        errors.ShouldContain(e => e.StartsWith("versions[1]: lifecycle_state", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GivenInvalidContentAndAnInvalidContributionAudit_WhenCommittingAContribution_ThenInvalid()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            new AuditInput(LifecycleState: ApplicationHarness.OpenEhrCoded("532", "complete")),
            new ContributionVersionInput(WithQuantityPrecision(-2), null, ApplicationHarness.ChangeType("249")));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task GivenTwoUpdatesOfOneCompositionAndOneBodyBreakingAnRmInvariant_WhenCommittingAContribution_ThenInvalidListsTheDuplicateTargetFirst(
        int invalidIndex)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        int commits = _app.UnitOfWork.Commits.Count;
        ContributionVersionInput[] versions =
        [
            .. Enumerable.Range(0, 2).Select(i => new ContributionVersionInput(
                i == invalidIndex ? WithQuantityPrecision(-2) : OpenEhrTestRm.Composition(), first.Uid, ApplicationHarness.ChangeType("251"))),
        ];

        OpenEhrResult<ContributionView> result = await CommitAsync(ehr.EhrId, AuditInput.Empty, versions);

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors;
        errors.Count.ShouldBe(2);
        errors[0].ShouldBe("versions[1]: its versioned object is already changed by versions[0]; a contribution holds one version per object.");
        errors[1].ShouldStartWith($"versions[{invalidIndex}]: {PrecisionPath}");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task GivenTwoUpdatesOfOneCompositionOneNamingABranchPredecessor_WhenCommittingAContribution_ThenInvalidReportsTheBranchAndTheDuplicateTargetBeforeContentErrors(
        int branchIndex)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        ObjectVersionId branch = ObjectVersionId.Parse($"{first.Uid.ObjectIdPart}::{first.Uid.CreatingSystemId}::{first.Uid.TrunkVersion}.1.1");
        int commits = _app.UnitOfWork.Commits.Count;
        int trunkIndex = 1 - branchIndex;
        ContributionVersionInput[] versions =
        [
            .. Enumerable.Range(0, 2).Select(i => i == branchIndex
                ? new ContributionVersionInput(OpenEhrTestRm.Composition(), branch, ApplicationHarness.ChangeType("251"))
                : new ContributionVersionInput(WithQuantityPrecision(-2), first.Uid, ApplicationHarness.ChangeType("251"))),
        ];

        OpenEhrResult<ContributionView> result = await CommitAsync(ehr.EhrId, AuditInput.Empty, versions);

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors;
        errors.Count.ShouldBe(3);
        errors[0].ShouldBe($"versions[{branchIndex}]: preceding_version_uid is a branch version; only trunk versions exist.");
        errors[1].ShouldBe("versions[1]: its versioned object is already changed by versions[0]; a contribution holds one version per object.");
        errors[2].ShouldStartWith($"versions[{trunkIndex}]: {PrecisionPath}");
        errors.ShouldAllBe(e => !e.Contains(first.Uid.ObjectIdPart, StringComparison.OrdinalIgnoreCase));
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenVersionsWithRequestAndContentErrors_WhenCommittingAContribution_ThenEveryRequestErrorPrecedesEveryContentError()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        var badLifecycle = new AuditInput(
            ChangeType: ApplicationHarness.OpenEhrCoded("249", "creation"), LifecycleState: ApplicationHarness.OpenEhrCoded("523", "deleted"));

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            AuditInput.Empty,
            new ContributionVersionInput(WithQuantityPrecision(-2), null, badLifecycle),
            new ContributionVersionInput(OpenEhrTestRm.Composition(), null, badLifecycle));

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors;
        errors.Count.ShouldBe(3);
        errors[0].ShouldStartWith("versions[0]: lifecycle_state");
        errors[1].ShouldStartWith("versions[1]: lifecycle_state");
        errors[2].ShouldStartWith("versions[0]: " + PrecisionPath);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenEhrStatusUidNotNamingTheStatusAndMissingAMandatoryAttribute_WhenUpdatingIt_ThenInvalidListsTheUidErrorFirst(
        bool withExtension)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        int commits = _app.UnitOfWork.Commits.Count;
        EhrStatus status = OpenEhrTestRm.EhrStatus();
        status.Name = null;
        status.Uid = withExtension
            ? HierObjectId.Parse($"{ehr.EhrStatus.Uid.ObjectIdPart}::some-extension")
            : HierObjectId.Parse("5d0c2a8e-2f61-4b55-9a1e-7f3b9c4d2e10");

        OpenEhrResult<VersionView> result = await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(Tenant, ehr.EhrId, ehr.EhrStatus.Uid, status, AuditInput.Empty), CancellationToken.None);

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors;
        errors.Count.ShouldBe(2);
        errors[0].ShouldStartWith("EHR_STATUS.uid");
        errors[1].ShouldStartWith("/name: ");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenEhrStatusUidNamingTheStatusAndMissingAMandatoryAttribute_WhenUpdatingIt_ThenUnprocessable()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        EhrStatus status = OpenEhrTestRm.EhrStatus();
        status.Name = null;
        status.Uid = HierObjectId.Parse(ehr.EhrStatus.Uid.ObjectIdPart);

        OpenEhrResult<VersionView> result = await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(Tenant, ehr.EhrId, ehr.EhrStatus.Uid, status, AuditInput.Empty), CancellationToken.None);

        ShouldBeUnprocessable(result.Problem).ShouldHaveSingleItem().ShouldStartWith("/name: ");
    }

    // Without the EHR the uid cannot be compared with its status, but a uid that names no object of this server is
    // malformed whatever the EHR, and a request error.
    [Fact]
    public async Task GivenUnknownEhrAndAnExtendedEhrStatusUidAndMissingAMandatoryAttribute_WhenUpdatingIt_ThenInvalidListsTheUidErrorFirst()
    {
        EhrStatus status = OpenEhrTestRm.EhrStatus();
        status.Name = null;
        var statusUid = Guid.NewGuid();
        status.Uid = HierObjectId.Parse($"{statusUid:D}::some-extension");

        OpenEhrResult<VersionView> result = await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(Tenant, Guid.NewGuid(), OpenEhrTestRm.VersionId(statusUid, 1), status, AuditInput.Empty),
            CancellationToken.None);

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors;
        errors.Count.ShouldBe(2);
        errors[0].ShouldStartWith("EHR_STATUS.uid");
        errors[1].ShouldStartWith("/name: ");
    }

    // The planning-time answer (Invalid, then Unprocessable) is complete before the store is consulted, so a request the
    // store would reject as Invalid (a stored kind that differs from the content's, a delete of a tombstone) next to a
    // content error is Unprocessable, with the content errors alone. These pin that order; they hold on any parent.
    [Fact]
    public async Task GivenEhrStatusContentOverACompositionPredecessorAndAnotherVersionWithInvalidContent_WhenCommittingAContribution_ThenUnprocessableListsOnlyTheContentError()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView composition = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        var kindMismatch = new ContributionVersionInput(OpenEhrTestRm.EhrStatus(), composition.Uid, ApplicationHarness.ChangeType("251"));
        var invalidContent = new ContributionVersionInput(WithQuantityPrecision(-2), null, ApplicationHarness.ChangeType("249"));
        int commits = _app.UnitOfWork.Commits.Count;

        // The kind mismatch is known only from the stored predecessor: alone, it is a request error found at commit.
        (await CommitAsync(ehr.EhrId, AuditInput.Empty, kindMismatch)).Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();

        OpenEhrResult<ContributionView> result = await CommitAsync(ehr.EhrId, AuditInput.Empty, kindMismatch, invalidContent);

        ShouldBeUnprocessable(result.Problem).ShouldHaveSingleItem().ShouldStartWith("versions[1]: " + PrecisionPath);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenInvalidCompositionContentOverAnEhrStatusPredecessor_WhenCommittingAContribution_ThenUnprocessableListsOnlyTheContentError()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            AuditInput.Empty,
            new ContributionVersionInput(WithQuantityPrecision(-2), ehr.EhrStatus.Uid, ApplicationHarness.ChangeType("251")));

        ShouldBeUnprocessable(result.Problem).ShouldHaveSingleItem().ShouldStartWith("versions[0]: " + PrecisionPath);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenDeleteOfATombstoneAndAnotherVersionWithInvalidContent_WhenCommittingAContribution_ThenUnprocessableListsOnlyTheContentError()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView composition = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        VersionView tombstone = await _app.DeleteCompositionAsync(Tenant, ehr.EhrId, composition.Uid);
        var deleteTombstone = new ContributionVersionInput(null, tombstone.Uid, ApplicationHarness.ChangeType("523"));
        var invalidContent = new ContributionVersionInput(WithQuantityPrecision(-2), null, ApplicationHarness.ChangeType("249"));
        int commits = _app.UnitOfWork.Commits.Count;

        // The latest version being a tombstone is known only from the store: alone, it is "already deleted" (Invalid).
        (await CommitAsync(ehr.EhrId, AuditInput.Empty, deleteTombstone)).Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();

        OpenEhrResult<ContributionView> result = await CommitAsync(ehr.EhrId, AuditInput.Empty, deleteTombstone, invalidContent);

        ShouldBeUnprocessable(result.Problem).ShouldHaveSingleItem().ShouldStartWith("versions[1]: " + PrecisionPath);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    private static IReadOnlyList<string> ShouldBeUnprocessable(OpenEhrProblem problem) =>
        problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors;

    // DV_QUANTITY.precision below -1 breaks an RM invariant; the composition is otherwise valid and serialisable.
    private static Composition WithQuantityPrecision(int precision)
    {
        Composition composition = OpenEhrTestRm.Composition();
        composition.Context = new EventContext
        {
            StartTime = new DvDateTime { Value = "2026-12-07T10:00:00Z" },
            Setting = ApplicationHarness.OpenEhrCoded("238", "other care"),
            OtherContext = new ItemTree
            {
                Name = new DvText { Value = "context" },
                ArchetypeNodeId = "at0001",
                Items =
                [
                    new Element
                    {
                        Name = new DvText { Value = "measure" },
                        ArchetypeNodeId = "at0002",
                        Value = new DvQuantity { Magnitude = 1, Units = "kg", Precision = precision },
                    },
                ],
            },
        };
        return composition;
    }

    private Task<OpenEhrResult<ContributionView>> CommitAsync(Guid ehrId, AuditInput audit, params ContributionVersionInput[] versions) =>
        _app.CommitContribution.HandleAsync(new CommitContributionCommand(Tenant, ehrId, versions, audit), CancellationToken.None);
}
