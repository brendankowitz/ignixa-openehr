// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>
/// Contract of the optional <see cref="IIngestionReceiptQuery"/> port: receipts of one state, optionally of one source
/// endpoint, in ordinal key order, keyset-paged, tenant-scoped. A DataLayer subscribes (subclasses this suite) once its
/// ingestion store implements the port, and every test then fails if it does not (<see cref="OpenEhrStoreSet.ReceiptQuery"/>
/// is null). A DataLayer whose store does not implement it yet does not subclass it (xUnit 2 has no runtime skip). The
/// SQL Server store (from schema v4, migration 0004) and the in-memory store both subscribe.
/// </summary>
public abstract class IngestionReceiptQueryContractTests : OpenEhrStoreContractTestBase
{
    private const string EndpointA = "https://a.example.org/fhir";
    private const string EndpointB = "https://b.example.org/fhir";
    private const string Failure = "A fixed failure.";

    [Fact]
    public async Task GivenAStoreThatSubscribes_WhenItsIngestionStoreIsInspected_ThenItImplementsThePort()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();

        stores.ReceiptQuery.ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenFailedReceiptsRecordedOutOfOrder_WhenListed_ThenTheyAreInOrdinalKeyOrder()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        SourceVersionKey[] ordered =
        [
            Key(EndpointA, "Observation", "B", "1"),
            Key(EndpointA, "Observation", "a", "1"),
            Key(EndpointA, "Observation", "a", "10"),
            Key(EndpointA, "Observation", "a", "9"),
            Key(EndpointA, "Patient", "a", "1"),
            Key(EndpointB, "Condition", "a", "1"),
        ];
        foreach (SourceVersionKey key in Enumerable.Reverse(ordered))
        {
            await FailAsync(stores, Tenant1, key);
        }

        IReadOnlyList<SourceReceipt> listed = await ListAsync(stores, Tenant1, ReceiptState.Failed);

        listed.Select(r => r.Key).ShouldBe(ordered);
    }

    [Fact]
    public async Task GivenAFailedReceipt_WhenListed_ThenItCarriesItsAttemptsAndLastError()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        SourceVersionKey key = Key(EndpointA, "Observation", "a", "1");
        await stores.Ingestion.RecordFailureAsync(Tenant1, key, "The first failure.", 2, CancellationToken.None);
        await stores.Ingestion.RecordFailureAsync(Tenant1, key, "The second failure.", 2, CancellationToken.None);

        IReadOnlyList<SourceReceipt> listed = await ListAsync(stores, Tenant1, ReceiptState.Failed);

        listed.ShouldBe([new SourceReceipt(key, ReceiptState.Failed, 2, "The second failure.", null)]);
    }

    [Fact]
    public async Task GivenMoreReceiptsThanTheLimit_WhenPagedAfterTheLastKeyOfEachPage_ThenEveryReceiptIsListedOnceInOrder()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        SourceVersionKey[] keys = [.. Enumerable.Range(0, 5).Select(i => Key(EndpointA, "Observation", $"o{i}", "1"))];
        foreach (SourceVersionKey key in keys)
        {
            await FailAsync(stores, Tenant1, key);
        }

        IReadOnlyList<SourceReceipt> first = await ListAsync(stores, Tenant1, ReceiptState.Failed, limit: 2);
        IReadOnlyList<SourceReceipt> second = await ListAsync(stores, Tenant1, ReceiptState.Failed, limit: 2, after: first[^1].Key);
        IReadOnlyList<SourceReceipt> third = await ListAsync(stores, Tenant1, ReceiptState.Failed, limit: 2, after: second[^1].Key);
        IReadOnlyList<SourceReceipt> past = await ListAsync(stores, Tenant1, ReceiptState.Failed, limit: 2, after: third[^1].Key);

        first.Select(r => r.Key).ShouldBe(keys[..2]);
        second.Select(r => r.Key).ShouldBe(keys[2..4]);
        third.Select(r => r.Key).ShouldBe(keys[4..]);
        past.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAnAfterKeyThatIsNotStored_WhenListed_ThenThePageStartsAtTheNextStoredKey()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await FailAsync(stores, Tenant1, Key(EndpointA, "Observation", "a", "1"));
        await FailAsync(stores, Tenant1, Key(EndpointA, "Observation", "c", "1"));

        IReadOnlyList<SourceReceipt> listed = await ListAsync(stores, Tenant1, ReceiptState.Failed, after: Key(EndpointA, "Observation", "b", "1"));

        listed.Select(r => r.Key).ShouldBe([Key(EndpointA, "Observation", "c", "1")]);
    }

    [Fact]
    public async Task GivenReceiptsInEveryState_WhenEachStateIsListed_ThenOnlyReceiptsInThatStateAreListed()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        SourceVersionKey pending = TestWrites.SourceVersion(logicalId: "pending");
        SourceVersionKey failed = TestWrites.SourceVersion(logicalId: "failed");
        SourceVersionKey committed = TestWrites.SourceVersion(logicalId: "committed");
        await stores.Ingestion.RecordFailureAsync(Tenant1, pending, Failure, 3, CancellationToken.None);
        await FailAsync(stores, Tenant1, failed);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(1)), TestWrites.Ingestion(committed));

        (await ListAsync(stores, Tenant1, ReceiptState.Pending)).Select(r => r.Key).ShouldBe([pending]);
        (await ListAsync(stores, Tenant1, ReceiptState.Failed)).Select(r => r.Key).ShouldBe([failed]);
        (await ListAsync(stores, Tenant1, ReceiptState.Committed)).Select(r => r.Key).ShouldBe([committed]);
    }

    [Fact]
    public async Task GivenFailedReceiptsOfTwoEndpoints_WhenListedForOne_ThenOnlyItsReceiptsAreListed()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await FailAsync(stores, Tenant1, Key(EndpointA, "Observation", "a", "1"));
        await FailAsync(stores, Tenant1, Key(EndpointB, "Observation", "a", "1"));
        await FailAsync(stores, Tenant1, Key(EndpointA + "/", "Observation", "a", "1"));

        IReadOnlyList<SourceReceipt> listed = await ListAsync(stores, Tenant1, ReceiptState.Failed, EndpointB);

        listed.Select(r => r.Key).ShouldBe([Key(EndpointB, "Observation", "a", "1")]);
    }

    [Fact]
    public async Task GivenFailedReceiptsInOneTenant_WhenTheOtherTenantIsListed_ThenNoneIsListed()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await FailAsync(stores, Tenant1, Key(EndpointA, "Observation", "a", "1"));

        (await ListAsync(stores, Tenant2, ReceiptState.Failed)).ShouldBeEmpty();
        (await ListAsync(stores, Tenant1, ReceiptState.Failed)).Count.ShouldBe(1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(IIngestionReceiptQuery.MaxLimit)]
    public async Task GivenALimitWithinTheBounds_WhenListed_ThenAtMostThatManyAreListed(int limit)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await FailAsync(stores, Tenant1, Key(EndpointA, "Observation", "a", "1"));
        await FailAsync(stores, Tenant1, Key(EndpointA, "Observation", "b", "1"));

        IReadOnlyList<SourceReceipt> listed = await ListAsync(stores, Tenant1, ReceiptState.Failed, limit: limit);

        listed.Count.ShouldBe(Math.Min(limit, 2));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(IIngestionReceiptQuery.MaxLimit + 1)]
    public async Task GivenALimitOutsideTheBounds_WhenListed_ThenArgumentOutOfRangeException(int limit)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();

        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => ListAsync(stores, Tenant1, ReceiptState.Failed, limit: limit));
    }

    [Fact]
    public async Task GivenTheDefaultTenant_WhenListed_ThenArgumentException()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();

        await Should.ThrowAsync<ArgumentException>(() => ListAsync(stores, default, ReceiptState.Failed));
    }

    private static SourceVersionKey Key(string endpoint, string type, string id, string version) =>
        new(new SourceResourceKey(endpoint, type, id), version);

    private static Task FailAsync(OpenEhrStoreSet stores, TenantId tenantId, SourceVersionKey key) =>
        stores.Ingestion.RecordFailureAsync(tenantId, key, Failure, 1, CancellationToken.None);

    private static Task<IReadOnlyList<SourceReceipt>> ListAsync(
        OpenEhrStoreSet stores,
        TenantId tenantId,
        ReceiptState state,
        string? sourceEndpoint = null,
        int limit = IIngestionReceiptQuery.MaxLimit,
        SourceVersionKey? after = null) =>
        stores.ReceiptQuery.ShouldNotBeNull().ListReceiptsAsync(tenantId, state, sourceEndpoint, limit, after, CancellationToken.None);
}
