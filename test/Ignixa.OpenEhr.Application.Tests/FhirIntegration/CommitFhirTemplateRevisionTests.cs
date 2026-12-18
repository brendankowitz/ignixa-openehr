// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using static Ignixa.OpenEhr.Application.Tests.FhirIntegration.FhirIntegrationHarness;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// FHIR <c>$commit</c> and the template revision precondition: a template replaced or deleted between the template check
/// and the commit (a unit of work that changes the stored template just before it commits) is a concurrency outcome the
/// committer replans after, validating against the template as stored then, within its attempts.
/// </summary>
public sealed class CommitFhirTemplateRevisionTests : IAsyncLifetime, IDisposable
{
    private const string Contended = "Concurrent commits of the same FHIR resource or Patient kept conflicting with this one; retry the request.";
    private const string NotKnown = "/archetype_details/template_id: The composition's template is not known.";

    private readonly FhirIntegrationHarness _harness = new();

    public async Task InitializeAsync()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).Value.EngineRegistered.ShouldBeTrue();

        // The bootstrap protects the template its engine maps to, so nothing can replace or delete it while the engine is
        // installed. The committer must still handle a changed template (the precondition is the store's last line of
        // defence), so these tests release that protection to change the template under a commit.
        (await _harness.Store.ProtectAsync(Tenant, BootstrapFhirConnectHandler.ProtectionOwner, new Dictionary<string, TemplateRevision>(), CancellationToken.None))
            .IsSuccess.ShouldBeTrue();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task GivenTheTemplateReplacedByConformingTextBeforeTheCommit_WhenCommitting_ThenTheReplanValidatesTheNewTextAndCommits()
    {
        var recorded = new RecordingUnitOfWork(_harness.Store);
        string revised = BloodPressureOptText + "\n<!-- revised -->";
        CommitFhirHandler handler = Handler(new InterleavingUnitOfWork(recorded, Once(() => ReplaceAsync(revised))));

        CommitFhirView view = (await HandleAsync(handler, versionId: "2")).Value;

        view.Outcome.ShouldBe(CommitFhirOutcome.Created);
        recorded.Commits.Select(c => c.ExpectedTemplates![BloodPressureTemplateId])
            .ShouldBe([TemplateRevision.Of(BloodPressureOptText), TemplateRevision.Of(revised)]);
        (await _harness.Store.GetReceiptAsync(Tenant, Receipt("2"), CancellationToken.None)).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
    }

    [Fact]
    public async Task GivenTheTemplateDeletedBeforeTheCommit_WhenCommitting_ThenTheReplanFindsItUnknownAndNothingIsStored()
    {
        var recorded = new RecordingUnitOfWork(_harness.Store);
        CommitFhirHandler handler = Handler(new InterleavingUnitOfWork(recorded, Once(async () =>
            (await _harness.Store.DeleteAsync(Tenant, BloodPressureTemplateId, CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Deleted>())));

        OpenEhrResult<CommitFhirView> result = await HandleAsync(handler, versionId: "2");

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([NotKnown]);
        recorded.Commits.Count.ShouldBe(1);
        (await _harness.Store.GetReceiptAsync(Tenant, Receipt("2"), CancellationToken.None)).ShouldBeNull();
        (await _harness.Store.GetAssociationAsync(Tenant, Receipt("2").Resource, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenTheTemplateReplacedBeforeEveryCommit_WhenCommitting_ThenAfterEveryAttemptTheContendedConflictAndNothingIsStored()
    {
        var recorded = new RecordingUnitOfWork(_harness.Store);
        int revision = 0;
        CommitFhirHandler handler = Handler(new InterleavingUnitOfWork(recorded, () => ReplaceAsync($"{BloodPressureOptText}\n<!-- {++revision} -->")));

        OpenEhrResult<CommitFhirView> result = await HandleAsync(handler, versionId: "2");

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(Contended));
        recorded.Commits.Count.ShouldBe(CommitFhirHandler.MaxAttempts);
        (await _harness.Store.GetReceiptAsync(Tenant, Receipt("2"), CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAUnitOfWorkThatEnforcesTheSubjectLinkButNotTemplateRevisions_WhenCommitting_ThenItCommitsWithoutStatingRevisions()
    {
        var plain = new SubjectLinkOnlyUnitOfWork(_harness.Store);

        (await HandleAsync(Handler(plain), versionId: "2")).Value.Outcome.ShouldBe(CommitFhirOutcome.Created);

        plain.Commits.ShouldHaveSingleItem().ExpectedTemplates.ShouldBeNull();
    }

    private static SourceVersionKey Receipt(string versionId) => new(new SourceResourceKey(SourceBaseUrl, "Observation", "bp"), versionId);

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

    private async Task ReplaceAsync(string optXml) =>
        (await _harness.Store.ReplaceAsync(
            Tenant, new TemplateRecord(BloodPressureTemplateId, optXml, "Blood Pressure", null, _harness.Time.GetUtcNow()), CancellationToken.None))
        .ShouldBeOfType<TemplateChangeResult.Replaced>();

    private Task<OpenEhrResult<CommitFhirView>> HandleAsync(CommitFhirHandler handler, string versionId) =>
        handler.HandleAsync(
            new CommitFhirCommand(Tenant, Utf8(BloodPressureObservationWith("bp", versionId, "Patient/p1")), FhirVersion.R4, BloodPressureTemplateId),
            CancellationToken.None);

    private CommitFhirHandler Handler(IOpenEhrUnitOfWork unitOfWork)
    {
        var options = new OpenEhrApplicationOptions();
        return new CommitFhirHandler(
            _harness.Settings,
            _harness.Transformer,
            _harness.Time,
            _harness.Store,
            _harness.Store,
            _harness.Store,
            _harness.Store,
            _harness.Store,
            unitOfWork,
            new ConfiguredSystemIdProvider(options),
            options,
            new TemplateCatalog(_harness.Store, options),
            new TenantCodeMembershipRegistry());
    }

    /// <summary>A unit of work that records its commits and declares the whole-link precondition only.</summary>
    private sealed class SubjectLinkOnlyUnitOfWork(IOpenEhrUnitOfWork inner) : IEnforcesSubjectLinkIdentity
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
