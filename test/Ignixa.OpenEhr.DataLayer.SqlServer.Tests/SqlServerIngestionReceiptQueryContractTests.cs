// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain.Ingestion;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

[Collection(SqlServerContractSuites.Name)]
[Trait("Category", "Integration")]
public sealed class SqlServerIngestionReceiptQueryContractTests(SqlServerContractDatabase database)
    : IngestionReceiptQueryContractTests
{
    protected override Task<OpenEhrStoreSet> AllocateStoresAsync() => database.AllocateStoresAsync();

    [Fact]
    public async Task GivenSqlPaddingAndUtf16EdgeKeys_WhenPagingOneAtATime_ThenEachKeyAppearsOnceInOrdinalOrder()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        SourceVersionKey[] keys =
        [
            Key("endpoint", "Observation", "a", "1"),
            Key("endpoint", "Observation", "a", "1\0"),
            Key("endpoint", "Observation", "a", "1\u0001"),
            Key("endpoint", "Observation", "a", "1 "),
            Key("endpoint", "Observation", "a ", "1"),
            Key("endpoint", "Observation", "\U00010000", "1"),
            Key("endpoint", "Observation", "\uE000", "1"),
            Key("endpoint", "Observation ", "a", "1"),
            Key("endpoint ", "Observation", "a", "1"),
        ];
        foreach (SourceVersionKey key in keys.Reverse())
        {
            await stores.Ingestion.RecordFailureAsync(Tenant1, key, "failed", 1, CancellationToken.None);
        }

        var query = stores.ReceiptQuery.ShouldNotBeNull();
        SourceVersionKey? cursor = null;
        foreach (SourceVersionKey key in keys)
        {
            IReadOnlyList<SourceReceipt> page = await query.ListReceiptsAsync(
                Tenant1, ReceiptState.Failed, null, 1, cursor, CancellationToken.None);
            cursor = page.ShouldHaveSingleItem().Key;
            cursor.ShouldBe(key);
        }

        (await query.ListReceiptsAsync(Tenant1, ReceiptState.Failed, null, 1, cursor, CancellationToken.None)).ShouldBeEmpty();
        (await query.ListReceiptsAsync(Tenant1, ReceiptState.Failed, "endpoint ", 10, null, CancellationToken.None))
            .ShouldHaveSingleItem().Key.ShouldBe(keys[^1]);
    }

    private static SourceVersionKey Key(string endpoint, string type, string id, string version) =>
        new(new SourceResourceKey(endpoint, type, id), version);
}
