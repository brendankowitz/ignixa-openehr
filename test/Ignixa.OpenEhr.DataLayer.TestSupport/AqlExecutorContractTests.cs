// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Domain.Storage;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>
/// Contract of an <see cref="IAqlExecutor"/> that executes AQL, over compositions committed through the same store's
/// unit of work (<see cref="OpenEhrStoreSet.Aql"/>). Only the portable subset is exercised: a composition path selected
/// from an EHR containment, tenant scoping, REST paging of the query's window, and the row cap. A DataLayer subscribes
/// (subclasses this suite) once its executor runs AQL; a store that executes none (the in-memory one) does not, so it
/// runs none of these tests rather than passing them vacuously (xUnit 2 has no runtime skip).
/// </summary>
public abstract class AqlExecutorContractTests : OpenEhrStoreContractTestBase
{
    private static readonly IReadOnlyDictionary<string, object?> NoParameters = new Dictionary<string, object?>();

    [Fact]
    public async Task GivenACommittedComposition_WhenItsUidIsSelected_ThenItIsTheOneRowWithThePathColumn()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);

        AqlExecutionResult result = await ExecuteAsync(
            stores, Tenant1, "SELECT c/uid/value FROM EHR e CONTAINS COMPOSITION c", fetch: null, offset: null);

        AqlExecutionResult.Rows rows = result.ShouldBeOfType<AqlExecutionResult.Rows>();
        rows.Columns.ShouldBe([new AqlResultColumn("#0", "/uid/value")]);
        rows.Values.ShouldHaveSingleItem().ShouldBe([VersionText(compositionUid, 1)]);
    }

    [Fact]
    public async Task GivenCompositionsInTwoTenants_WhenEachTenantQueries_ThenItSeesOnlyItsOwn()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds first = await CreateEhrAsync(stores, Tenant1);
        var firstUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, first.EhrId, firstUid);
        EhrIds second = await CreateEhrAsync(stores, Tenant2);
        var secondUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant2, second.EhrId, secondUid);
        const string Query = "SELECT c/uid/value FROM EHR e CONTAINS COMPOSITION c";

        AqlExecutionResult tenant1 = await ExecuteAsync(stores, Tenant1, Query, fetch: null, offset: null);
        AqlExecutionResult tenant2 = await ExecuteAsync(stores, Tenant2, Query, fetch: null, offset: null);

        tenant1.ShouldBeOfType<AqlExecutionResult.Rows>().Values.ShouldHaveSingleItem().ShouldBe([VersionText(firstUid, 1)]);
        tenant2.ShouldBeOfType<AqlExecutionResult.Rows>().Values.ShouldHaveSingleItem().ShouldBe([VersionText(secondUid, 1)]);
    }

    [Fact]
    public async Task GivenFiveCompositions_WhenRestPagingIsGiven_ThenItSlicesTheWindowTheQuerySelects()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await SeedFiveNamedCompositionsAsync(stores);

        // The query's window is c2..c5; the REST offset 1 and fetch 2 then select c3 and c4.
        AqlExecutionResult result = await ExecuteAsync(
            stores,
            Tenant1,
            "SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c ORDER BY c/name/value LIMIT 4 OFFSET 1",
            fetch: 2,
            offset: 1);

        result.ShouldBeOfType<AqlExecutionResult.Rows>().Values.ShouldBe([["c3"], ["c4"]]);
    }

    [Fact]
    public async Task GivenAFetchLargerThanTheQueryWindow_WhenRestPagingIsGiven_ThenTheQueryLimitStillBoundsTheRows()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await SeedFiveNamedCompositionsAsync(stores);

        // The query's window is c2..c4. The REST offset 1 leaves c3 and c4, though fetch 3 would allow
        // a third row: an executor that ignored the query's LIMIT would also return c5.
        AqlExecutionResult result = await ExecuteAsync(
            stores,
            Tenant1,
            "SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c ORDER BY c/name/value LIMIT 3 OFFSET 1",
            fetch: 3,
            offset: 1);

        result.ShouldBeOfType<AqlExecutionResult.Rows>().Values.ShouldBe([["c3"], ["c4"]]);
    }

    [Fact]
    public async Task GivenAFetchAboveTheStoreCap_WhenExecuting_ThenTheQueryIsNotSupportedRatherThanTruncated()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, Guid.NewGuid());

        AqlExecutionResult result = await ExecuteAsync(
            stores, Tenant1, "SELECT c/uid/value FROM EHR e CONTAINS COMPOSITION c", fetch: int.MaxValue, offset: null);

        result.ShouldBeOfType<AqlExecutionResult.NotSupported>().Scope.ShouldBe(AqlNotSupportedScope.Query);
    }

    private async Task SeedFiveNamedCompositionsAsync(OpenEhrStoreSet stores)
    {
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        foreach (string name in (string[])["c5", "c3", "c1", "c4", "c2"])
        {
            await CommitAsync(
                stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), OpenEhrTestRm.At(1), name));
        }
    }

    private static Task<AqlExecutionResult> ExecuteAsync(
        OpenEhrStoreSet stores, TenantId tenantId, string text, int? fetch, int? offset)
    {
        IAqlExecutor aql = stores.Aql.ShouldNotBeNull("A DataLayer that runs this suite must set OpenEhrStoreSet.Aql.");
        AqlQuery query = AqlParser.Parse(text).Query.ShouldNotBeNull();
        return aql.ExecuteAsync(tenantId, query, NoParameters, fetch, offset, CancellationToken.None);
    }
}
