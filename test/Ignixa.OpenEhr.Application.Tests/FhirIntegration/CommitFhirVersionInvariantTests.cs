// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Application.Tests.FhirIntegration.FhirIntegrationHarness;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// The VERSIONED_COMPOSITION invariants on FHIR <c>$commit</c> (<see cref="CommitFhirHandler"/>): an update of the
/// associated composition whose conversion has another archetype than the latest version with content is
/// <see cref="OpenEhrProblem.Unprocessable"/> (422), nothing written; a committed receipt is replayed before anything is
/// planned, so an otherwise valid replay bypasses the invariants. The associated composition's archetype is changed straight in the store, as a
/// mapping change would change the conversion's.
/// </summary>
public sealed class CommitFhirVersionInvariantTests : IAsyncLifetime, IDisposable
{
    private const string ArchetypeChanged =
        "The composition's archetype differs from that of its latest version with content: an update keeps the archetype.";

    private const string OtherArchetypeId = "openEHR-EHR-COMPOSITION.other.v1";

    private static readonly SourceResourceKey ResourceKey = new(SourceBaseUrl, "Observation", "bp");

    private readonly FhirIntegrationHarness _harness = new();

    public async Task InitializeAsync()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).Value.EngineRegistered.ShouldBeTrue();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task GivenAnAssociatedCompositionOfAnotherArchetype_WhenANewSourceVersionIsCommitted_ThenUnprocessableAndNothingIsWritten()
    {
        CommitFhirView created = (await CommitAsync("2")).Value;
        ObjectVersionId drifted = await DriftAsync(created);

        OpenEhrResult<CommitFhirView> result = await CommitAsync("3");

        result.IsSuccess.ShouldBeFalse("the update was committed");
        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([ArchetypeChanged]);
        (await LatestAsync(created)).Uid.Value.ShouldBe(drifted.Value);
        (await _harness.Store.GetReceiptAsync(Tenant, new SourceVersionKey(ResourceKey, "3"), CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenACommittedSourceVersionWhoseCompositionDriftedSince_WhenTheSameVersionIsCommittedAgain_ThenItIsReplayedNotRefused()
    {
        CommitFhirView created = (await CommitAsync("2")).Value;
        ObjectVersionId drifted = await DriftAsync(created);

        OpenEhrResult<CommitFhirView> result = await CommitAsync("2");

        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : result.Problem.ToString());
        result.Value.Outcome.ShouldBe(CommitFhirOutcome.Replayed);
        result.Value.VersionUid.Value.ShouldBe(created.VersionUid.Value);
        (await LatestAsync(created)).Uid.Value.ShouldBe(drifted.Value);
    }

    private Task<ObjectVersionId> DriftAsync(CommitFhirView created) =>
        SeededCompositionVersions.AppendAsync(
            _harness.Store,
            Tenant,
            created.EhrId,
            Guid.Parse(created.VersionUid.ObjectIdPart),
            composition =>
            {
                composition.ArchetypeNodeId = OtherArchetypeId;
                composition.ArchetypeDetails!.ArchetypeId = new ArchetypeId { Value = OtherArchetypeId };
            });

    private async Task<VersionRecord> LatestAsync(CommitFhirView created) =>
        (await _harness.Store.GetLatestVersionAsync(Tenant, created.EhrId, Guid.Parse(created.VersionUid.ObjectIdPart), CancellationToken.None))
            .ShouldNotBeNull();

    private Task<OpenEhrResult<CommitFhirView>> CommitAsync(string versionId)
    {
        var options = new OpenEhrApplicationOptions();
        var handler = new CommitFhirHandler(
            _harness.Settings,
            _harness.Transformer,
            _harness.Time,
            _harness.Store,
            _harness.Store,
            _harness.Store,
            _harness.Store,
            _harness.Store,
            _harness.Store,
            new ConfiguredSystemIdProvider(options),
            options,
            new TemplateCatalog(_harness.Store, options),
            new TenantCodeMembershipRegistry());
        return handler.HandleAsync(
            new CommitFhirCommand(Tenant, Utf8(BloodPressureObservationWith("bp", versionId)), FhirVersion.R4, BloodPressureTemplateId),
            CancellationToken.None);
    }
}
