// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using NSubstitute;

namespace Ignixa.OpenEhr.Application.Tests.FhirSync;

public sealed class ListFailedFhirReceiptsHandlerTests
{
    private const string Failure = "The FHIR source version could not be converted.";
    private const string NotSupportedByStorage = "This server's storage cannot list FHIR ingestion receipts.";
    private const string NotConfigured = "FHIR Connect is not configured for this tenant.";
    private const string BadLimit = "The limit must be from 1 to 1000.";

    private static readonly TenantId Tenant = new(FhirSyncTestSettings.HttpsTenant);

    private readonly InMemoryOpenEhrStore _store = new();

    [Fact]
    public async Task GivenFailedPendingAndOtherSourceReceipts_WhenListed_ThenOnlyTheFailedReceiptsOfTheTenantsSourceAreListedInKeyOrder()
    {
        SourceVersionKey second = await FailAsync("obs-b", "1", maxAttempts: 1);
        SourceVersionKey first = await FailAsync("obs-a", "2", maxAttempts: 1);
        await FailAsync("obs-pending", "1", maxAttempts: 2);
        await _store.RecordFailureAsync(Tenant, Key("https://other.example.org/fhir", "obs-c", "1"), Failure, 1, CancellationToken.None);
        await _store.RecordFailureAsync(new TenantId(FhirSyncTestSettings.LocalhostTenant), Key(FhirSyncTestSettings.HttpsSource, "obs-d", "1"), Failure, 1, CancellationToken.None);

        FailedFhirReceiptsView view = (await HandleAsync(new ListFailedFhirReceiptsQuery(Tenant, 10, After: null))).Value;

        view.Receipts.ShouldBe([new FailedFhirReceiptView(first, 1, Failure), new FailedFhirReceiptView(second, 1, Failure)]);
        view.Next.ShouldBeNull();
    }

    [Fact]
    public async Task GivenMoreFailedReceiptsThanTheLimit_WhenPagedWithNext_ThenEachPageContinuesAfterThePrevious()
    {
        SourceVersionKey a = await FailAsync("a", "1", maxAttempts: 1);
        SourceVersionKey b = await FailAsync("b", "1", maxAttempts: 1);
        SourceVersionKey c = await FailAsync("c", "1", maxAttempts: 1);

        FailedFhirReceiptsView first = (await HandleAsync(new ListFailedFhirReceiptsQuery(Tenant, 2, After: null))).Value;
        FailedFhirReceiptsView second = (await HandleAsync(new ListFailedFhirReceiptsQuery(Tenant, 2, first.Next))).Value;

        first.Receipts.Select(r => r.Key).ShouldBe([a, b]);
        first.Next.ShouldBe(b);
        second.Receipts.Select(r => r.Key).ShouldBe([c]);
        second.Next.ShouldBeNull();
    }

    [Fact]
    public async Task GivenAStoreWithoutTheReceiptQueryPort_WhenListed_ThenNotSupportedWithAFixedMessage()
    {
        var handler = new ListFailedFhirReceiptsHandler(FhirSyncTestSettings.Integration(), Substitute.For<IIngestionStore>());

        OpenEhrResult<FailedFhirReceiptsView> result = await handler.HandleAsync(new ListFailedFhirReceiptsQuery(Tenant, 10, After: null), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.NotSupported(NotSupportedByStorage));
    }

    [Fact]
    public async Task GivenATenantTheIntegrationDoesNotServe_WhenListed_ThenNotSupported()
    {
        OpenEhrResult<FailedFhirReceiptsView> result = await HandleAsync(
            new ListFailedFhirReceiptsQuery(new TenantId(FhirSyncTestSettings.NotIntegratedTenant), 10, After: null));

        result.Problem.ShouldBe(new OpenEhrProblem.NotSupported(NotConfigured));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(1001)]
    public async Task GivenALimitOutsideTheBounds_WhenListed_ThenInvalidWithAFixedMessage(int limit)
    {
        OpenEhrResult<FailedFhirReceiptsView> result = await HandleAsync(new ListFailedFhirReceiptsQuery(Tenant, limit, After: null));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([BadLimit]);
    }

    private static SourceVersionKey Key(string endpoint, string id, string version) =>
        new(new SourceResourceKey(endpoint, "Observation", id), version);

    private async Task<SourceVersionKey> FailAsync(string id, string version, int maxAttempts)
    {
        SourceVersionKey key = Key(FhirSyncTestSettings.HttpsSource, id, version);
        await _store.RecordFailureAsync(Tenant, key, Failure, maxAttempts, CancellationToken.None);
        return key;
    }

    private Task<OpenEhrResult<FailedFhirReceiptsView>> HandleAsync(ListFailedFhirReceiptsQuery query) =>
        new ListFailedFhirReceiptsHandler(FhirSyncTestSettings.Integration(), _store).HandleAsync(query, CancellationToken.None);
}
