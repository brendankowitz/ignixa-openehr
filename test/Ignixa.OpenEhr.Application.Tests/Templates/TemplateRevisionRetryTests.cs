// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>
/// The template revision precondition on the composition and contribution routes: the writers state the revisions they
/// validated against, and a template replaced or deleted between the check and the commit (simulated by a unit of work that
/// changes the stored template just before it commits, without the catalog knowing) is checked again once.
/// </summary>
public sealed class TemplateRevisionRetryTests
{
    private const string TemplateId = "ignixa_race.en.v1";
    private const string TemplateChanged = "The composition's template changed while it was being committed; retry the request.";
    private const string NotKnown = "/archetype_details/template_id: The composition's template is not known.";

    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private static readonly string Original = OptText.TestTemplate(TemplateId, string.Empty);

    // The same template, still met by the test composition, as different text: a new revision, the same constraints.
    private static readonly string Conforming = Original + "\n<!-- revised -->";

    // A template the test composition breaks: its uid must be absent, and the commit assigns one.
    private static readonly string Breaking = OptText.TestTemplate(
        TemplateId,
        $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>uid</rm_attribute_name><existence>{OptText.Interval(0, 0)}</existence></attributes>");

    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenAUnitOfWorkThatEnforcesRevisions_WhenACompositionIsCreated_ThenTheCommitStatesTheRevisionOfTheTextItWasValidatedAgainst()
    {
        EhrView ehr = await ProvisionAsync();

        (await _app.CreateComposition.HandleAsync(Create(ehr), CancellationToken.None)).IsSuccess.ShouldBeTrue();

        _app.UnitOfWork.Commits[^1].ExpectedTemplates.ShouldNotBeNull()
            .ShouldBe([new KeyValuePair<string, TemplateRevision>(TemplateId, TemplateRevision.Of(Original))]);
    }

    [Fact]
    public async Task GivenAUnitOfWorkThatDoesNotDeclareTheMarker_WhenACompositionIsCreated_ThenNoRevisionIsStatedAndItCommits()
    {
        EhrView ehr = await ProvisionAsync();
        var plain = new PlainUnitOfWork(_app.Store);

        (await CreateHandler(plain).HandleAsync(Create(ehr), CancellationToken.None)).IsSuccess.ShouldBeTrue();

        plain.Commits.ShouldHaveSingleItem().ExpectedTemplates.ShouldBeNull();
    }

    [Fact]
    public async Task GivenTheTemplateReplacedByConformingTextBeforeTheCommit_WhenCreating_ThenTheRetryValidatesTheNewTextAndCommits()
    {
        EhrView ehr = await ProvisionAsync();
        var recorded = new RecordingUnitOfWork(_app.Store);
        IOpenEhrUnitOfWork racing = ReplacingOnce(recorded, Conforming);

        OpenEhrResult<VersionView> result = await CreateHandler(racing).HandleAsync(Create(ehr), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        recorded.Commits.Select(c => c.ExpectedTemplates![TemplateId]).ShouldBe([TemplateRevision.Of(Original), TemplateRevision.Of(Conforming)]);
        (await _app.Templates.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None)).ShouldNotBeNull()
            .Revision.ShouldBe(TemplateRevision.Of(Conforming));
    }

    [Fact]
    public async Task GivenTheTemplateReplacedByTextTheCompositionBreaksBeforeTheCommit_WhenCreating_ThenUnprocessableAndNothingIsStored()
    {
        EhrView ehr = await ProvisionAsync();
        var recorded = new RecordingUnitOfWork(_app.Store);

        OpenEhrResult<VersionView> result = await CreateHandler(ReplacingOnce(recorded, Breaking)).HandleAsync(Create(ehr), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem().ShouldEndWith("(existence)");
        recorded.Commits.Count.ShouldBe(1);
        await ShouldHaveStoredNothingAsync(recorded);
    }

    [Fact]
    public async Task GivenTheTemplateDeletedBeforeTheCommit_WhenCreating_ThenTheRetryFindsItUnknownAndNothingIsStored()
    {
        EhrView ehr = await ProvisionAsync();
        var recorded = new RecordingUnitOfWork(_app.Store);
        IOpenEhrUnitOfWork racing = new InterleavingUnitOfWork(recorded, Once(async () =>
            (await _app.Store.DeleteAsync(Tenant, TemplateId, CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Deleted>()));

        OpenEhrResult<VersionView> result = await CreateHandler(racing).HandleAsync(Create(ehr), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([NotKnown]);
        recorded.Commits.Count.ShouldBe(1);
        await ShouldHaveStoredNothingAsync(recorded);
    }

    [Fact]
    public async Task GivenTheTemplateReplacedBeforeEveryCommit_WhenCreating_ThenAfterOneRetryAConflictAndNothingIsStored()
    {
        EhrView ehr = await ProvisionAsync();
        var recorded = new RecordingUnitOfWork(_app.Store);
        int revision = 0;
        IOpenEhrUnitOfWork racing = new InterleavingUnitOfWork(recorded, () => ReplaceAsync($"{Original}\n<!-- {++revision} -->"));

        OpenEhrResult<VersionView> result = await CreateHandler(racing).HandleAsync(Create(ehr), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(TemplateChanged));
        recorded.Commits.Count.ShouldBe(TemplateCheckedCommit.MaxAttempts);
        await ShouldHaveStoredNothingAsync(recorded);

        // The entry was evicted on the last attempt too: the next request reads the stored template.
        (await _app.Templates.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None)).ShouldNotBeNull()
            .Revision.ShouldBe(TemplateRevision.Of($"{Original}\n<!-- 2 -->"));
    }

    [Fact]
    public async Task GivenTheTemplateReplacedByConformingTextBeforeTheCommit_WhenUpdating_ThenTheRetryCommitsTheNextVersion()
    {
        EhrView ehr = await ProvisionAsync();
        VersionView first = (await _app.CreateComposition.HandleAsync(Create(ehr), CancellationToken.None)).Value;

        // The template is now referenced, so the store refuses to replace it: deleting the reference is not possible, so the
        // race is staged on a second, unreferenced template the update moves the composition to.
        const string Moved = "ignixa_race_moved.en.v1";
        string moved = OptText.TestTemplate(Moved, string.Empty);
        (await _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(Tenant, moved), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        var recorded = new RecordingUnitOfWork(_app.Store);
        IOpenEhrUnitOfWork racing = new InterleavingUnitOfWork(recorded, Once(async () =>
            (await _app.Store.ReplaceAsync(Tenant, Record(Moved, moved + "\n<!-- revised -->"), CancellationToken.None))
                .ShouldBeOfType<TemplateChangeResult.Replaced>()));
        var handler = new UpdateCompositionHandler(_app.Store, _app.Store, racing, _app.SystemIds, _app.Options, _app.Time, _app.Templates, _app.CodeMemberships);

        OpenEhrResult<VersionView> result = await handler.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), first.Uid, OpenEhrTestRm.Composition(templateId: Moved), AuditInput.Empty),
            CancellationToken.None);

        result.Value.Uid.TrunkVersion.ShouldBe(2);
        recorded.Commits.Select(c => c.ExpectedTemplates![Moved])
            .ShouldBe([TemplateRevision.Of(moved), TemplateRevision.Of(moved + "\n<!-- revised -->")]);
    }

    [Fact]
    public async Task GivenTheTemplateReplacedByConformingTextBeforeTheCommit_WhenCommittingAContributionWithItsOwnUid_ThenTheRetryCommitsIt()
    {
        EhrView ehr = await ProvisionAsync();
        var recorded = new RecordingUnitOfWork(_app.Store);
        var contributionUid = Guid.NewGuid();

        OpenEhrResult<ContributionView> result = await ContributionHandler(ReplacingOnce(recorded, Conforming)).HandleAsync(
            Contribution(ehr, contributionUid), CancellationToken.None);

        result.Value.Uid.ShouldBe(contributionUid);
        recorded.Commits.Select(c => c.Uid).ShouldBe([contributionUid, contributionUid]);
        recorded.Commits[^1].ExpectedTemplates![TemplateId].ShouldBe(TemplateRevision.Of(Conforming));
    }

    [Fact]
    public async Task GivenTheTemplateReplacedByTextAVersionBreaksBeforeTheCommit_WhenCommittingAContribution_ThenUnprocessableWithTheVersionLabel()
    {
        EhrView ehr = await ProvisionAsync();
        var recorded = new RecordingUnitOfWork(_app.Store);

        OpenEhrResult<ContributionView> result = await ContributionHandler(ReplacingOnce(recorded, Breaking))
            .HandleAsync(Contribution(ehr, null), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem().ShouldStartWith("versions[0]: ");
        await ShouldHaveStoredNothingAsync(recorded);
    }

    [Fact]
    public async Task GivenTheTemplateReplacedBeforeEveryCommit_WhenCommittingAContribution_ThenAConflictAndNothingIsStored()
    {
        EhrView ehr = await ProvisionAsync();
        var recorded = new RecordingUnitOfWork(_app.Store);
        int revision = 0;
        IOpenEhrUnitOfWork racing = new InterleavingUnitOfWork(recorded, () => ReplaceAsync($"{Original}\n<!-- {++revision} -->"));

        OpenEhrResult<ContributionView> result = await ContributionHandler(racing).HandleAsync(Contribution(ehr, null), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(TemplateChanged));
        recorded.Commits.Count.ShouldBe(TemplateCheckedCommit.MaxAttempts);
        await ShouldHaveStoredNothingAsync(recorded);
    }

    [Fact]
    public async Task GivenTheTemplateReplacedBeforeEveryCommitAndTheContributionUidUsedMeanwhile_WhenCommitting_ThenTheReplayAnswerWins()
    {
        EhrView ehr = await ProvisionAsync();
        var contributionUid = Guid.NewGuid();
        EhrView other = await _app.CreateEhrAsync(Tenant);
        int revision = 0;
        bool used = false;
        IOpenEhrUnitOfWork racing = new InterleavingUnitOfWork(
            _app.Store,
            () => ReplaceAsync($"{Original}\n<!-- {++revision} -->"),
            async () =>
            {
                // After the last refused attempt, another request commits a contribution with the same uid.
                if (revision == TemplateCheckedCommit.MaxAttempts && !used)
                {
                    used = true;
                    (await _app.CommitContribution.HandleAsync(
                        Contribution(other, contributionUid, OpenEhrTestRm.TemplateId), CancellationToken.None))
                        .IsSuccess.ShouldBeTrue();
                }
            });

        OpenEhrResult<ContributionView> result = await ContributionHandler(racing).HandleAsync(Contribution(ehr, contributionUid), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(ContributionCommitter.ContributionUidInUse));
    }

    [Fact]
    public async Task GivenTheTemplateReplacedBeforeTheFirstCommitAndTheContributionUidUsedMeanwhile_WhenCommitting_ThenTheReplayAnswerWinsAndTheStaleEntryIsEvicted()
    {
        EhrView ehr = await ProvisionAsync();
        var contributionUid = Guid.NewGuid();
        EhrView other = await _app.CreateEhrAsync(Tenant);
        var recorded = new RecordingUnitOfWork(_app.Store);
        IOpenEhrUnitOfWork racing = new InterleavingUnitOfWork(
            recorded,
            Once(() => ReplaceAsync(Conforming)),
            Once(async () =>
                (await _app.CommitContribution.HandleAsync(
                    Contribution(other, contributionUid, OpenEhrTestRm.TemplateId), CancellationToken.None))
                    .IsSuccess.ShouldBeTrue()));

        OpenEhrResult<ContributionView> result = await ContributionHandler(racing).HandleAsync(Contribution(ehr, contributionUid), CancellationToken.None);

        // Answered as the replay at once (no retry), but the catalog no longer holds the text the store refused.
        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(ContributionCommitter.ContributionUidInUse));
        recorded.Commits.Count.ShouldBe(1);
        (await _app.Templates.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None)).ShouldNotBeNull()
            .Revision.ShouldBe(TemplateRevision.Of(Conforming));
    }

    [Fact]
    public async Task GivenAContributionUidAlreadyUsed_WhenCommittingWithIt_ThenAlreadyExistsAfterOneLookupAndNoCommitAttempt()
    {
        EhrView ehr = await ProvisionAsync();
        var contributionUid = Guid.NewGuid();
        (await _app.CommitContribution.HandleAsync(Contribution(ehr, contributionUid), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        using var cancellation = new CancellationTokenSource();

        // A second lookup would cancel the command: the replay the first one confirmed must be the answer without it.
        var contributions = new CancelingSecondLookupContributionStore(_app.Store, cancellation);
        var recorded = new RecordingUnitOfWork(_app.Store);
        var handler = new CommitContributionHandler(
            _app.Store, _app.Store, contributions, recorded, _app.SystemIds, _app.Options, _app.Time, _app.Templates, _app.CodeMemberships, _app.DirectoryGuardrails);

        OpenEhrResult<ContributionView> result = await handler.HandleAsync(Contribution(ehr, contributionUid), cancellation.Token);

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(ContributionCommitter.ContributionUidInUse));
        contributions.Lookups.ShouldBe(1);
        recorded.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenTheTemplateReplacedBeforeTheCommitAndTheReplayLookupCanceled_WhenCommitting_ThenTheStaleEntryIsStillEvicted()
    {
        EhrView ehr = await ProvisionAsync();
        using var cancellation = new CancellationTokenSource();
        var contributions = new CancelingSecondLookupContributionStore(_app.Store, cancellation);
        var handler = new CommitContributionHandler(
            _app.Store, _app.Store, contributions, ReplacingOnce(_app.UnitOfWork, Conforming), _app.SystemIds, _app.Options, _app.Time, _app.Templates, _app.CodeMemberships, _app.DirectoryGuardrails);

        await Should.ThrowAsync<OperationCanceledException>(() => handler.HandleAsync(Contribution(ehr, Guid.NewGuid()), cancellation.Token));

        // The lookup after the refused commit was canceled, but the entry the store refused was evicted before it.
        contributions.Lookups.ShouldBe(2);
        (await _app.Templates.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None)).ShouldNotBeNull()
            .Revision.ShouldBe(TemplateRevision.Of(Conforming));
    }

    [Fact]
    public async Task GivenTheTemplateReplacedInTheOtherTenant_WhenCreatingInThisTenant_ThenTheCommitIsNotRetried()
    {
        EhrView ehr = await ProvisionAsync();
        (await _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(ApplicationHarness.TenantB, Original), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        var recorded = new RecordingUnitOfWork(_app.Store);
        IOpenEhrUnitOfWork racing = new InterleavingUnitOfWork(recorded, Once(async () =>
            (await _app.Store.ReplaceAsync(ApplicationHarness.TenantB, Record(TemplateId, Conforming), CancellationToken.None))
                .ShouldBeOfType<TemplateChangeResult.Replaced>()));

        (await CreateHandler(racing).HandleAsync(Create(ehr), CancellationToken.None)).IsSuccess.ShouldBeTrue();

        recorded.Commits.Count.ShouldBe(1);
    }

    private static Func<Task> Once(Func<Task> action)
    {
        bool done = false;
        return async () =>
        {
            if (!done)
            {
                done = true;
                await action();
            }
        };
    }

    private static TemplateRecord Record(string templateId, string optXml) =>
        new(templateId, optXml, "Test", OpenEhrTestRm.CompositionArchetypeId, new DateTimeOffset(2026, 12, 7, 11, 0, 0, TimeSpan.Zero));

    private static CreateCompositionCommand Create(EhrView ehr) =>
        new(Tenant, ehr.EhrId, OpenEhrTestRm.Composition(templateId: TemplateId), AuditInput.Empty);

    private static CommitContributionCommand Contribution(EhrView ehr, Guid? contributionUid, string templateId = TemplateId) =>
        new(
            Tenant,
            ehr.EhrId,
            [new ContributionVersionInput(OpenEhrTestRm.Composition(templateId: templateId), null, ApplicationHarness.ChangeType(OpenEhrTerms.Creation))],
            AuditInput.Empty,
            contributionUid);

    private async Task<EhrView> ProvisionAsync()
    {
        (await _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(Tenant, Original), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        return await _app.CreateEhrAsync(Tenant);
    }

    private async Task ReplaceAsync(string optXml) =>
        (await _app.Store.ReplaceAsync(Tenant, Record(TemplateId, optXml), CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Replaced>();

    private InterleavingUnitOfWork ReplacingOnce(IOpenEhrUnitOfWork inner, string optXml) => new(inner, Once(() => ReplaceAsync(optXml)));

    private CreateCompositionHandler CreateHandler(IOpenEhrUnitOfWork unitOfWork) =>
        new(_app.Store, _app.Store, unitOfWork, _app.SystemIds, _app.Options, _app.Time, _app.Templates, _app.CodeMemberships);

    private CommitContributionHandler ContributionHandler(IOpenEhrUnitOfWork unitOfWork) =>
        new(_app.Store, _app.Store, _app.Store, unitOfWork, _app.SystemIds, _app.Options, _app.Time, _app.Templates, _app.CodeMemberships, _app.DirectoryGuardrails);

    // Every contribution the handler submitted, and every versioned object it would have created, is absent.
    private async Task ShouldHaveStoredNothingAsync(RecordingUnitOfWork attempts)
    {
        attempts.Commits.ShouldNotBeEmpty();
        foreach (ContributionWrite attempted in attempts.Commits)
        {
            (await _app.Store.ExistsAsync(Tenant, attempted.Uid, CancellationToken.None)).ShouldBeFalse();
            foreach (VersionWrite version in attempted.Versions)
            {
                (await _app.Store.GetVersionedObjectAsync(Tenant, attempted.EhrId, version.VersionedObjectUid, CancellationToken.None)).ShouldBeNull();
            }
        }
    }

    /// <summary>
    /// Delegates to another contribution store; its second uid lookup (the one after the commit's answer) cancels the
    /// command's token and is canceled with it, as a client abandoning the request at that moment.
    /// </summary>
    private sealed class CancelingSecondLookupContributionStore(IContributionStore inner, CancellationTokenSource cancellation) : IContributionStore
    {
        private int _lookups;

        public int Lookups => _lookups;

        public Task<ContributionRecord?> GetAsync(TenantId tenantId, Guid ehrId, Guid contributionUid, CancellationToken cancellationToken) =>
            inner.GetAsync(tenantId, ehrId, contributionUid, cancellationToken);

        public async Task<bool> ExistsAsync(TenantId tenantId, Guid contributionUid, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _lookups) == 2)
            {
                await cancellation.CancelAsync();
                cancellationToken.ThrowIfCancellationRequested();
            }

            return await inner.ExistsAsync(tenantId, contributionUid, cancellationToken);
        }
    }

    /// <summary>A unit of work that records its commits and declares no capability, as a store without the precondition.</summary>
    private sealed class PlainUnitOfWork(IOpenEhrUnitOfWork inner) : IOpenEhrUnitOfWork
    {
        private readonly List<ContributionWrite> _commits = [];

        public IReadOnlyList<ContributionWrite> Commits => _commits;

        public Task<CommitResult> CommitAsync(
            TenantId tenantId, ContributionWrite contribution, IngestionWrite? ingestion, CancellationToken cancellationToken)
        {
            _commits.Add(contribution);
            return inner.CommitAsync(tenantId, contribution, ingestion, cancellationToken);
        }
    }
}
