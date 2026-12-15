// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.FhirConnect;
using static Ignixa.OpenEhr.Application.Tests.FhirIntegration.FhirIntegrationHarness;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// <c>$commit</c> is unordered (<see cref="FhirSourceCommitter"/>'s remarks): each attempt reads the associated
/// composition's latest version after the subject checks, right before it plans, so an update a concurrent writer stores
/// while an attempt checks its subject is the version that attempt follows, not a stale one. Only the FHIR sync job's
/// ordered commits read it before the subject checks, to order the entry first. The conversion is the real engine over
/// the blood pressure slice and the store the in-memory one.
/// </summary>
public sealed class CommitFhirOrderingTests : IAsyncLifetime, IDisposable
{
    private readonly FhirIntegrationHarness _harness = new();

    public async Task InitializeAsync()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).Value.EngineRegistered.ShouldBeTrue();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task GivenAWriterUpdatingTheCompositionDuringEverySubjectLookup_WhenCommitting_ThenTheAttemptFollowsTheUpdateAndCommitsWithoutRetrying()
    {
        // The writer commits through the store directly, so its own subject lookups do not interleave.
        CommitFhirHandler writer = Handler(_harness.Store, _harness.Store);
        CommitFhirView first = (await HandleAsync(writer, "1")).Value;
        first.Outcome.ShouldBe(CommitFhirOutcome.Created);

        var subjectLinks = new InterleavingSubjectLinkStore(_harness.Store);
        int next = 10;
        int updates = 0;
        Func<Task> update = null!;
        update = async () =>
        {
            (await HandleAsync(writer, (next++).ToString(CultureInfo.InvariantCulture))).Value.Outcome.ShouldBe(CommitFhirOutcome.Updated);
            updates++;
            subjectLinks.AfterNextFind(update);
        };
        subjectLinks.AfterNextFind(update);
        var attempts = new RecordingUnitOfWork(_harness.Store);

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Handler(subjectLinks, attempts), "2");

        // Reading the latest version before the subject lookup would plan every attempt on the version the writer has just
        // superseded, so all three would be refused as stale and the commit would end as contended.
        CommitFhirView view = result.Value;
        view.Outcome.ShouldBe(CommitFhirOutcome.Updated);
        view.VersionUid.ObjectIdPart.ShouldBe(first.VersionUid.ObjectIdPart);
        view.VersionUid.TrunkVersion.ShouldBe(3);
        attempts.Commits.Count.ShouldBe(1);
        updates.ShouldBe(1);
    }

    private static Task<OpenEhrResult<CommitFhirView>> HandleAsync(CommitFhirHandler handler, string versionId) =>
        handler.HandleAsync(
            new CommitFhirCommand(Tenant, Utf8(BloodPressureObservationWith("bp", versionId, "Patient/p1")), FhirVersion.R4, BloodPressureTemplateId),
            CancellationToken.None);

    private CommitFhirHandler Handler(ISubjectLinkStore subjectLinks, IOpenEhrUnitOfWork unitOfWork)
    {
        var options = new OpenEhrApplicationOptions();
        return new CommitFhirHandler(
            _harness.Settings,
            _harness.Transformer,
            _harness.Time,
            subjectLinks,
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
}
