// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Domain.Storage;
using Microsoft.Data.SqlClient;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

[Collection(SqlServerContractSuites.Name)]
[Trait("Category", "Integration")]
public sealed class SqlServerDirectoryStoreContractTests(SqlServerContractDatabase database) : DirectoryStoreContractTests
{
    // The tenants of a test's own database; the contract tests use Tenant1 and Tenant2 of the shared one.
    private static readonly TenantId Tenant = new(1);
    private static readonly TenantId OtherTenant = new(2);

    // Every row a commit can write, in key order, as one JSON text per table.
    private const string CommitRowsSql =
        """
        SELECT CONCAT(N'VersionedObject', (SELECT * FROM dbo.VersionedObject ORDER BY TenantId, ObjectUid FOR JSON PATH))
        UNION ALL SELECT CONCAT(N'Contribution', (SELECT * FROM dbo.Contribution ORDER BY TenantId, ContributionUid FOR JSON PATH))
        UNION ALL SELECT CONCAT(N'ObjectVersion', (SELECT * FROM dbo.ObjectVersion ORDER BY TenantId, ObjectUid, TrunkVersion FOR JSON PATH))
        UNION ALL SELECT CONCAT(N'Node', (SELECT * FROM dbo.Node ORDER BY TenantId, ObjectUid, TrunkVersion, Ordinal FOR JSON PATH))
        UNION ALL SELECT CONCAT(N'SubjectLink', (SELECT * FROM dbo.SubjectLink ORDER BY TenantId, EhrId FOR JSON PATH))
        UNION ALL SELECT CONCAT(N'TemplateReference',
            (SELECT * FROM dbo.CompositionTemplateReference ORDER BY TenantId, ObjectUid, TrunkVersion FOR JSON PATH));
        """;

    protected override Task<OpenEhrStoreSet> AllocateStoresAsync() => database.AllocateStoresAsync();

    // The failure comes from the database after the FOLDER's object row, and so the directory link, was written: with the
    // FOLDER's own version (ordinal 1), or with a later sibling once the FOLDER is complete (ordinal 2).
    [SqlServerTheory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task GivenADatabaseFailureAfterADirectoryIsWritten_WhenCommittingItWithSiblings_ThenNothingIsKeptAndARetryCommits(int failingOrdinal)
    {
        await using var databases = new SqlServerTestDatabases();
        (string connectionString, OpenEhrStoreSet stores, IFolderStore folders) = await CreatePrivateStoresAsync(databases);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant);
        var folderUid = Guid.NewGuid();
        ContributionWrite write = TestWrites.Contribution(
            ehr.EhrId,
            TestRm.At(2),
            [
                TestWrites.UpdateEhrStatusVersion(ehr.StatusUid, 2, new SubjectKey("directory", "rollback"), TestRm.At(2)),
                TestWrites.CreateFolderVersion(folderUid, TestRm.At(2)),
                TestWrites.CreateCompositionVersion(Guid.NewGuid(), TestRm.At(2)),
            ]);
        IReadOnlyList<string> before = await TestSql.StringsAsync(connectionString, CommitRowsSql);
        await FailVersionInsertsAsync(connectionString, failingOrdinal);

        SqlException failure = await Should.ThrowAsync<SqlException>(
            () => stores.UnitOfWork.CommitAsync(Tenant, write, null, CancellationToken.None));

        failure.Number.ShouldBe(50901);
        (await TestSql.StringsAsync(connectionString, CommitRowsSql)).ShouldBe(before);
        (await folders.GetDirectoryUidAsync(Tenant, ehr.EhrId, CancellationToken.None)).ShouldBeNull();

        await StopFailingAsync(connectionString);
        await CommitAsync(stores, Tenant, write);
        (await folders.GetDirectoryUidAsync(Tenant, ehr.EhrId, CancellationToken.None)).ShouldBe(folderUid);
    }

    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenADatabaseFailureAfterADirectoryChange_WhenCommittingItWithASibling_ThenItsHistoryAndTheSiblingAreUnchanged(bool delete)
    {
        await using var databases = new SqlServerTestDatabases();
        (string connectionString, OpenEhrStoreSet stores, IFolderStore folders) = await CreatePrivateStoresAsync(databases);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant);
        var folderUid = Guid.NewGuid();
        await CommitAsync(stores, Tenant, TestWrites.CreateFolder(ehr.EhrId, folderUid, TestRm.At(1)));
        ContributionWrite write = TestWrites.Contribution(
            ehr.EhrId,
            TestRm.At(2),
            [
                delete
                    ? TestWrites.DeleteFolderVersion(folderUid, 2, TestRm.At(2))
                    : TestWrites.UpdateFolderVersion(folderUid, 2, TestRm.At(2), "changed"),
                TestWrites.CreateCompositionVersion(Guid.NewGuid(), TestRm.At(2)),
            ]);
        IReadOnlyList<string> before = await TestSql.StringsAsync(connectionString, CommitRowsSql);
        await FailVersionInsertsAsync(connectionString, 1);

        SqlException failure = await Should.ThrowAsync<SqlException>(
            () => stores.UnitOfWork.CommitAsync(Tenant, write, null, CancellationToken.None));

        failure.Number.ShouldBe(50901);
        (await TestSql.StringsAsync(connectionString, CommitRowsSql)).ShouldBe(before);
        (await folders.GetDirectoryUidAsync(Tenant, ehr.EhrId, CancellationToken.None)).ShouldBe(folderUid);
    }

    [SqlServerFact]
    public async Task GivenADirectoryCreatedChangedAndDeleted_WhenReadingItsRows_ThenOneFolderObjectRemainsWithItsVersionsAndNoNodes()
    {
        await using var databases = new SqlServerTestDatabases();
        (string connectionString, OpenEhrStoreSet stores, IFolderStore folders) = await CreatePrivateStoresAsync(databases);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant);
        var folderUid = Guid.NewGuid();
        ContributionWrite create = TestWrites.CreateFolder(ehr.EhrId, folderUid, TestRm.At(1));
        await CommitAsync(stores, Tenant, create);
        await CommitAsync(stores, Tenant, TestWrites.UpdateFolder(ehr.EhrId, folderUid, 2, TestRm.At(2), "changed"));
        await CommitAsync(stores, Tenant, TestWrites.DeleteFolder(ehr.EhrId, folderUid, 3, TestRm.At(3)));

        (await folders.GetDirectoryUidAsync(Tenant, ehr.EhrId, CancellationToken.None)).ShouldBe(folderUid);
        (await TestSql.QueryAsync(
            connectionString,
            "SELECT ObjectUid, Kind FROM dbo.VersionedObject WHERE TenantId = @tenantId AND EhrId = @ehrId AND Kind <> 2;",
            reader => (reader.GetGuid(0), reader.GetByte(1)),
            ("@tenantId", Tenant.Value),
            ("@ehrId", ehr.EhrId))).ShouldBe([(folderUid, (byte)3)]);
        (await TestSql.StringsAsync(
            connectionString,
            """
            SELECT CONCAT(TrunkVersion, N'|', ISNULL(JSON_VALUE(DataJson, N'$._type'), N'deleted'), N'|', IsLatest)
            FROM dbo.ObjectVersion WHERE TenantId = @tenantId AND ObjectUid = @uid ORDER BY TrunkVersion;
            """,
            ("@tenantId", Tenant.Value),
            ("@uid", folderUid))).ShouldBe(["1|FOLDER|0", "2|FOLDER|0", "3|deleted|1"]);
        (await TestSql.ScalarAsync<int>(
            connectionString,
            "SELECT COUNT(*) FROM dbo.Node WHERE TenantId = @tenantId AND EhrId = @ehrId;",
            ("@tenantId", Tenant.Value),
            ("@ehrId", ehr.EhrId))).ShouldBe(0);
        ContributionRecord contribution = (await stores.Contributions.GetAsync(
            Tenant, ehr.EhrId, create.Uid, CancellationToken.None)).ShouldNotBeNull();
        ContributionVersionRef version = contribution.Versions.ShouldHaveSingleItem();
        version.Kind.ShouldBe(VersionedObjectKind.Folder);
        version.Uid.Value.ShouldBe(VersionText(folderUid, 1));
    }

    // The shared contract separates tenants; this separates two EHRs of one tenant, in the lookup and in the commit's check.
    [SqlServerFact]
    public async Task GivenAnEhrWithADirectory_WhenAnotherEhrOfTheTenantHasNone_ThenItReadsNoneAndCanCreateItsOwn()
    {
        await using var databases = new SqlServerTestDatabases();
        (_, OpenEhrStoreSet stores, IFolderStore folders) = await CreatePrivateStoresAsync(databases);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant);
        EhrIds otherEhr = await CreateEhrAsync(stores, Tenant);
        var folderUid = Guid.NewGuid();
        var otherFolderUid = Guid.NewGuid();
        await CommitAsync(stores, Tenant, TestWrites.CreateFolder(ehr.EhrId, folderUid, TestRm.At(1)));

        (await folders.GetDirectoryUidAsync(Tenant, otherEhr.EhrId, CancellationToken.None)).ShouldBeNull();

        await CommitAsync(stores, Tenant, TestWrites.CreateFolder(otherEhr.EhrId, otherFolderUid, TestRm.At(1)));
        (await folders.GetDirectoryUidAsync(Tenant, otherEhr.EhrId, CancellationToken.None)).ShouldBe(otherFolderUid);
        (await folders.GetDirectoryUidAsync(Tenant, ehr.EhrId, CancellationToken.None)).ShouldBe(folderUid);
    }

    [SqlServerFact]
    public async Task GivenAnEhrWithADirectory_WhenQueryingWithAql_ThenNoFolderContentIsReachable()
    {
        await using var databases = new SqlServerTestDatabases();
        (string connectionString, OpenEhrStoreSet stores, _) = await CreatePrivateStoresAsync(databases);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant);
        var compositionUid = Guid.NewGuid();
        await CommitAsync(stores, Tenant, TestWrites.Contribution(
            ehr.EhrId,
            TestRm.At(1),
            [
                TestWrites.CreateFolderVersion(Guid.NewGuid(), TestRm.At(1)),
                TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(1)),
            ]));

        foreach (string containment in (string[])["COMPOSITION c", "VERSION v[ALL_VERSIONS] CONTAINS COMPOSITION c"])
        {
            AqlTestData.RowsOf(await AqlTestData.QueryAsync(connectionString, $"SELECT c/uid/value FROM EHR e CONTAINS {containment}"))
                .ShouldBe([[VersionText(compositionUid, 1)]]);
        }

        foreach (string containment in (string[])["FOLDER f", "VERSION v CONTAINS FOLDER f"])
        {
            (await AqlTestData.QueryAsync(connectionString, $"SELECT f/name/value FROM EHR e CONTAINS {containment}"))
                .ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldContain("FOLDER");
        }
    }

    // The store checks for a directory before it writes one; this is the database's own guard against a writer that does not.
    [SqlServerFact]
    public async Task GivenAnEhrWithADirectory_WhenAnotherFolderObjectIsInserted_ThenTheDatabaseRefusesOnlyASecondOneForThatTenantAndEhr()
    {
        await using var databases = new SqlServerTestDatabases();
        (string connectionString, OpenEhrStoreSet stores, _) = await CreatePrivateStoresAsync(databases);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant);
        EhrIds otherEhr = await CreateEhrAsync(stores, Tenant);
        await StorageRows.InsertEhrAsync(connectionString, OtherTenant.Value, ehr.EhrId);
        await CommitAsync(stores, Tenant, TestWrites.CreateFolder(ehr.EhrId, Guid.NewGuid(), TestRm.At(1)));

        SqlException refused = await Should.ThrowAsync<SqlException>(() => InsertObjectAsync(Tenant, ehr.EhrId, kind: 3));

        refused.Number.ShouldBe(2601);
        refused.Message.ShouldContain("UX_VersionedObject_Directory");
        await InsertObjectAsync(Tenant, otherEhr.EhrId, kind: 3);
        await InsertObjectAsync(OtherTenant, ehr.EhrId, kind: 3);
        await InsertObjectAsync(Tenant, ehr.EhrId, kind: 1);
        await InsertObjectAsync(Tenant, ehr.EhrId, kind: 1);

        Task InsertObjectAsync(TenantId tenant, Guid ehrId, byte kind) =>
            StoreSeedRows.InsertVersionedObjectAsync(connectionString, tenant.Value, ehrId, Guid.NewGuid(), kind, TestRm.At(1));
    }

    // A database of the test's own, whose schema and rows it can change and inspect.
    private static async Task<(string ConnectionString, OpenEhrStoreSet Stores, IFolderStore Folders)> CreatePrivateStoresAsync(
        SqlServerTestDatabases databases)
    {
        string connectionString = await StoreSeedRows.DeployAsync(databases);
        var store = new SqlServerOpenEhrStore(_ => connectionString);
        var stores = new OpenEhrStoreSet(store, store, store, store, store, store, store, Tenant, OtherTenant);
        return (connectionString, stores, stores.Folders.ShouldNotBeNull());
    }

    // Fails the version at one position of a contribution, but only once a FOLDER object row is there to roll back.
    private static Task FailVersionInsertsAsync(string connectionString, int ordinal) =>
        TestSql.ExecuteAsync(
            connectionString,
            $"""
            CREATE TRIGGER dbo.TR_ObjectVersion_InjectedFailure ON dbo.ObjectVersion AFTER INSERT
            AS
            IF EXISTS (SELECT 1 FROM inserted WHERE ContributionOrdinal = {ordinal})
                AND EXISTS (SELECT 1 FROM dbo.VersionedObject WHERE Kind = 3)
                THROW 50901, N'Injected version failure.', 1;
            """);

    private static Task StopFailingAsync(string connectionString) =>
        TestSql.ExecuteAsync(connectionString, "DROP TRIGGER dbo.TR_ObjectVersion_InjectedFailure;");
}
