// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// That FOLDER and EHR_STATUS queries read the calling tenant's rows only. Both tenants use the same EHR, object and
/// version ids, so nothing but the tenant tells their rows apart. Every expected object is read from
/// <c>dbo.ObjectVersion</c>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerAqlTenantScopeTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private static readonly TenantId Tenant1 = new(1);
    private static readonly TenantId Tenant2 = new(2);
    private static readonly TenantId[] BothTenants = [Tenant1, Tenant2];

    [SqlServerFact]
    public async Task GivenTheSameEhrAndFolderIdsInTwoTenants_WhenSelectingFolders_ThenEachReadsOnlyItsOwnVersions()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        var ehrId = Guid.NewGuid();
        var folderUid = Guid.NewGuid();
        foreach (TenantId tenant in BothTenants)
        {
            await NewEhrAsync(store, tenant, ehrId);
            await store.CommitAsync(
                tenant, TestWrites.CreateFolder(ehrId, folderUid, TestRm.At(1), $"tenant {tenant.Value}"), null, CancellationToken.None);
            await store.CommitAsync(
                tenant, TestWrites.UpdateFolder(ehrId, folderUid, 2, TestRm.At(2), $"tenant {tenant.Value}"), null, CancellationToken.None);
        }

        foreach (TenantId tenant in BothTenants)
        {
            IReadOnlyList<string> stored = await StoredAsync(database, tenant, folderUid);
            stored.Count.ShouldBe(2);

            await ShouldSelectAsync(database, tenant, "SELECT f FROM EHR e CONTAINS FOLDER f", stored[1]);
            await ShouldSelectAsync(database, tenant, "SELECT f FROM EHR e CONTAINS VERSION v CONTAINS FOLDER f", stored[1]);
            await ShouldSelectAsync(
                database, tenant, "SELECT f FROM EHR e CONTAINS VERSION v[ALL_VERSIONS] CONTAINS FOLDER f", stored[0], stored[1]);
        }
    }

    // Tenant 2's composition has every id of tenant 1's directory, so only the tenant says which of them is a FOLDER.
    [SqlServerFact]
    public async Task GivenAnotherTenantsDirectoryWithTheIdsOfAComposition_WhenQueryingFolders_ThenTheCompositionIsNotOne()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        var ehrId = Guid.NewGuid();
        var objectUid = Guid.NewGuid();
        await NewEhrAsync(store, Tenant1, ehrId);
        await NewEhrAsync(store, Tenant2, ehrId);
        await store.CommitAsync(Tenant1, TestWrites.CreateFolder(ehrId, objectUid, TestRm.At(1)), null, CancellationToken.None);
        await CommitAsync(store, Tenant2, ehrId, objectUid, Composition("not a directory"));

        string folder = (await StoredAsync(database, Tenant1, objectUid)).ShouldHaveSingleItem();
        string[] wholeFolders =
        [
            "SELECT f FROM EHR e CONTAINS FOLDER f",
            "SELECT f FROM EHR e CONTAINS VERSION v CONTAINS FOLDER f",
            "SELECT f FROM EHR e CONTAINS VERSION v[ALL_VERSIONS] CONTAINS FOLDER f",
        ];
        foreach (string aql in wholeFolders)
        {
            await ShouldSelectAsync(database, Tenant1, aql, folder);
            await ShouldSelectAsync(database, Tenant2, aql);
        }

        // Unbound FOLDER classes only test that a directory exists, under the EHR and under a VERSION.
        const string UnderEhr = "SELECT e/ehr_id/value FROM EHR e CONTAINS FOLDER";
        const string UnderVersion = "SELECT v/uid/value FROM EHR e CONTAINS VERSION v[ALL_VERSIONS] CONTAINS FOLDER";
        (await RowsAsync(database, Tenant1, UnderEhr)).ShouldBe([[ehrId.ToString("D")]]);
        (await RowsAsync(database, Tenant1, UnderVersion)).ShouldBe([[TestRm.VersionId(objectUid, 1).Value]]);
        (await RowsAsync(database, Tenant2, UnderEhr)).ShouldBeEmpty();
        (await RowsAsync(database, Tenant2, UnderVersion)).ShouldBeEmpty();
    }

    [SqlServerFact]
    public async Task GivenTheSameEhrAndStatusIdsInTwoTenants_WhenSelectingTheStatus_ThenEachReadsOnlyItsOwnVersions()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        var ehrId = Guid.NewGuid();
        var statusUid = Guid.NewGuid();
        foreach (TenantId tenant in BothTenants)
        {
            var subject = new SubjectKey("test-ns", $"tenant-{tenant.Value}");
            await store.CommitAsync(tenant, TestWrites.NewEhr(ehrId, statusUid, subject, TestRm.At(0)), null, CancellationToken.None);
            await store.CommitAsync(
                tenant, TestWrites.UpdateEhrStatus(ehrId, statusUid, 2, subject, TestRm.At(1)), null, CancellationToken.None);
        }

        foreach (TenantId tenant in BothTenants)
        {
            IReadOnlyList<string> stored = await StoredAsync(database, tenant, statusUid);
            stored.Count.ShouldBe(2);

            await ShouldSelectAsync(database, tenant, "SELECT s FROM EHR e CONTAINS EHR_STATUS s", stored[1]);
            await ShouldSelectAsync(database, tenant, "SELECT e/ehr_status FROM EHR e", stored[1]);
            await ShouldSelectAsync(database, tenant, "SELECT s FROM EHR e CONTAINS VERSION v CONTAINS EHR_STATUS s", stored[1]);
            await ShouldSelectAsync(
                database, tenant, "SELECT s FROM EHR e CONTAINS VERSION v[ALL_VERSIONS] CONTAINS EHR_STATUS s", stored[0], stored[1]);
        }
    }

    /// <summary>The stored documents of one tenant's object, oldest first.</summary>
    private static Task<IReadOnlyList<string>> StoredAsync(string database, TenantId tenant, Guid objectUid) =>
        TestSql.StringsAsync(
            database,
            "SELECT DataJson FROM dbo.ObjectVersion WHERE TenantId = @tenant AND ObjectUid = @uid ORDER BY TrunkVersion;",
            ("@tenant", tenant.Value),
            ("@uid", objectUid));

    private static async Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(string database, TenantId tenant, string aql) =>
        RowsOf(await new SqlServerAqlExecutor(_ => database).ExecuteAsync(
            tenant, Parse(aql), new Dictionary<string, object?>(), null, null, CancellationToken.None));

    private static async Task ShouldSelectAsync(string database, TenantId tenant, string aql, params string[] expected) =>
        (await RowsAsync(database, tenant, aql))
            .Select(row => TextOf(row.ShouldHaveSingleItem()))
            .ShouldBe(expected, ignoreOrder: true, $"tenant {tenant.Value}: {aql}");
}
