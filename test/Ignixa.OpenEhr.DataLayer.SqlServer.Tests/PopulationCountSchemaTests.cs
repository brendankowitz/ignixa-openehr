// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using Microsoft.Data.SqlClient;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>Migration 9: the columns a numeric population count reads, their backfill, and the trigger that keeps <c>Ehr.IsQueryable</c>.</summary>
[Trait("Category", "Integration")]
public sealed class PopulationCountSchemaTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>, IAsyncLifetime
{
    private const string LedgerSql = "SELECT CONCAT(Version, N':', AppliedAtUtc) FROM dbo.SchemaVersion ORDER BY Version;";

    // Both columns against what they stand for, one row per version and per EHR.
    private const string MarksSql =
        """
        SELECT CONCAT(TenantId, N'|', ObjectUid, N'|', TrunkVersion, N'|', NumericFactsComplete, N'|', ISNULL(CONVERT(nvarchar(4), NumericFactsTrusted), N'NULL'))
        FROM dbo.ObjectVersion
        UNION ALL
        SELECT CONCAT(TenantId, N'|', EhrId, N'|', IsQueryable) FROM dbo.Ehr
        ORDER BY 1;
        """;

    private const string AddedObjectsSql =
        """
        SELECT name FROM sys.columns
        WHERE object_id IN (OBJECT_ID(N'dbo.Ehr'), OBJECT_ID(N'dbo.ObjectVersion')) AND name IN (N'IsQueryable', N'NumericFactsTrusted')
        UNION ALL SELECT name FROM sys.indexes WHERE name = N'IX_ObjectVersion_NumericFactsUntrusted'
        UNION ALL SELECT name FROM sys.triggers WHERE name = N'TR_ObjectVersion_IsQueryable'
        ORDER BY 1;
        """;

    private static readonly string[] AddedObjects =
        ["IsQueryable", "IX_ObjectVersion_NumericFactsUntrusted", "NumericFactsTrusted", "TR_ObjectVersion_IsQueryable"];

    // Each document with the value the JSON test gives it, missing and odd values included.
    private static readonly (string Json, bool Expected)[] StatusDocuments =
    [
        ("""{"is_queryable":true}""", true),
        ("""{"is_queryable":false}""", false),
        ("""{"is_queryable":"true"}""", true),
        ("""{"is_queryable":" true"}""", false),
        ("""{"is_queryable":null}""", false),
        ("""{"is_queryable":1}""", false),
        ("""{"is_queryable":{"value":true}}""", false),
        ("""{"other":{"is_queryable":true}}""", false),
        ("{}", false),
    ];

    private static readonly TenantId Tenant = new(1);
    private readonly List<string> _logins = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (string login in _logins)
        {
            await SqlLoginSupport.DropLoginAsync(SqlServerTestConnection.Required, login);
        }
    }

    [SqlServerTheory]
    [InlineData(8)]
    [InlineData(4)]
    public async Task GivenAnOlderDatabaseWithData_WhenDeployingLatest_ThenNoVersionIsSuspectAndIsQueryableIsWhatTheTriggerStores(int version)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        Guid ehr = await NewEhrWithAsync(store, Tenant, Reading("a", 150), Composition("no facts"));
        var amended = Guid.NewGuid();
        await CommitAsync(store, Tenant, ehr, amended, Reading("old", 150));
        await CommitAsync(store, Tenant, ehr, amended, Reading("new", 130), trunk: 2);
        await store.CommitAsync(Tenant, TestWrites.DeleteComposition(ehr, amended, 3, TestRm.At(3)), null, CancellationToken.None);
        await NewEhrAsync(store, Tenant, Guid.NewGuid(), isQueryable: false);
        Guid hidden = await NewEhrWithAsync(store, Tenant, Reading("hidden", 150));
        await SetQueryableAsync(database, store, hidden, trunk: 2, isQueryable: false);
        await NewEhrAsync(store, new TenantId(2), ehr, isQueryable: false);
        IReadOnlyList<string> stored = await TestSql.StringsAsync(database, MarksSql);
        stored.Count(m => m.EndsWith("|1|1", StringComparison.Ordinal)).ShouldBe(5);
        stored.Count(m => m.EndsWith("|0|1", StringComparison.Ordinal)).ShouldBe(6);
        stored.Where(m => m.Split('|').Length == 3).Select(m => m[^1]).Order().ShouldBe(['0', '0', '0', '1']);
        string[] migrated = [.. stored.Select(m => m.Split('|').Length == 5 ? m[..^1] + "NULL" : m)];
        await (version == 8 ? SchemaReverts.ToVersionEightAsync(database) : SchemaReverts.ToVersionFourAsync(database));

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, MarksSql)).ShouldBe(migrated);
        (await TestSql.StringsAsync(database, AddedObjectsSql)).ShouldBe(AddedObjects);
        IReadOnlyList<string> ledger = await TestSql.StringsAsync(database, LedgerSql);

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, MarksSql)).ShouldBe(migrated);
        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(ledger);
    }

    [SqlServerTheory]
    [InlineData(4)]
    [InlineData(8)]
    public async Task GivenAnOlderEmptyDatabase_WhenDeployingLatest_ThenAStoreCanUseIt(int version)
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, version, CancellationToken.None);

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, AddedObjectsSql)).ShouldBe(AddedObjects);
        await NewEhrWithAsync(new SqlServerOpenEhrStore(_ => database), Tenant, Reading("a", 150));
        (await TestSql.ScalarAsync<bool>(database, "SELECT IsQueryable FROM dbo.Ehr;")).ShouldBeTrue();
        (await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.ObjectVersion WHERE NumericFactsTrusted = 1;")).ShouldBe(2);
    }

    // The counting statement names this index, so SQL Server refuses it when the index is missing, disabled or filtered
    // otherwise. A server only reaches the statement on the latest version, however the database came to it.
    [SqlServerTheory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(8)]
    public async Task GivenAnyUpgradePath_WhenCountingOnTheLatestVersion_ThenTheNamedIndexIsAsTheStatementNeedsIt(int from)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, Reading("a", 150), Reading("b", 130));
        if (from != 0)
        {
            await (from == 8 ? SchemaReverts.ToVersionEightAsync(database) : SchemaReverts.ToVersionFourAsync(database));
            await SchemaDeployer.DeployAsync(database, CancellationToken.None);
        }

        (await TestSql.StringsAsync(
            database,
            """
            SELECT CONCAT(i.type_desc COLLATE DATABASE_DEFAULT, N'|', CONVERT(int, i.is_disabled), CONVERT(int, i.is_hypothetical), N'|',
                (SELECT STRING_AGG(CONCAT(COL_NAME(ic.object_id, ic.column_id) COLLATE DATABASE_DEFAULT, N':', ic.is_descending_key, ic.is_included_column), N',')
                    WITHIN GROUP (ORDER BY ic.index_column_id)
                 FROM sys.index_columns AS ic WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id),
                N'|', i.filter_definition COLLATE DATABASE_DEFAULT)
            FROM sys.indexes AS i
            WHERE i.object_id = OBJECT_ID(N'dbo.ObjectVersion') AND i.name = N'IX_ObjectVersion_LatestLive';
            """)).ShouldBe(
            ["NONCLUSTERED|00|TenantId:00,EhrId:00,ObjectUid:00,TrunkVersion:00|([IsLatest]=(1) AND [DataJson] IS NOT NULL)"]);

        await TestSql.ExecuteAsync(database, "ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;");
        string query = "SELECT COUNT(*) FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure
            + "] WHERE o/" + ItemPath("at0004") + "/value/magnitude >= 140";
        RowsOf(await QueryAsync(database, query)).ShouldBe([[1L]]);
        CompiledAqlQuery count = AqlSqlCompiler.Compile(Parse(query), new Dictionary<string, object?>(), 1, 0, 1001);
        string evidence = string.Join('\n', await AqlBenchmarkPlan.DescribeAsync(database, count, "count", TimeSpan.FromSeconds(30), CancellationToken.None));
        evidence.ShouldContain("JSON/OPENJSON executions=0");
        evidence.ShouldContain("[IX_ObjectVersion_LatestLive]");
    }

    // Each breaks one part of the shape test; the last pair of rows guard the values it must let through.
    [SqlServerTheory]
    [InlineData("UPDATE dbo.Node SET RmType = N'COM POSITION' WHERE Ordinal = 0;", true)]
    [InlineData("UPDATE dbo.Node SET RmType = N'COMPOSITION' WHERE Ordinal = 1;", true)]
    [InlineData("UPDATE dbo.Node SET RmType = N'OBSERVATION ' WHERE RmType = N'OBSERVATION';", true)]
    [InlineData("UPDATE dbo.ObjectVersion SET NumericFactsComplete = 0;", true)]
    [InlineData("UPDATE dbo.Node SET RmType = N'COMPOSITION ' WHERE Ordinal = 0;", false)]
    [InlineData("UPDATE dbo.Node SET RmType = N'EVALUATION' WHERE RmType = N'OBSERVATION';", false)]
    public async Task GivenAVersionOfAnyShapeMarkedComplete_WhenDeployingLatest_ThenItStopsCountsUnlessItHasTheShapeTheyNeed(string change, bool stops)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, Reading("a", 150));
        await SchemaReverts.ToVersionEightAsync(database);
        await TestSql.ExecuteAsync(database, change);

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await CompositionTrustAsync(database)).ShouldBe([stops ? false : null]);
        (await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.ObjectVersion WHERE NumericFactsTrusted IS NOT NULL;")).ShouldBe(stops ? 1 : 0);
    }

    [SqlServerFact]
    public async Task GivenOddStatusDocuments_WhenDeployingLatest_ThenIsQueryableIsWhatTheJsonTestGives()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await SchemaReverts.ToVersionEightAsync(database);
        foreach ((string json, _) in StatusDocuments)
        {
            await InsertEhrRowsAsync(database, [(1, Guid.NewGuid(), json)]);
        }

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        await ShouldMatchTheDocumentsAsync(database, StatusDocuments.Length);
    }

    // The trigger is the last statement, so its taken name fails the migration after everything else in it has run.
    [SqlServerFact]
    public async Task GivenVersionEightWithTheTriggerNameTaken_WhenDeployingLatest_ThenNothingOfVersionNineStaysUntilTheNameIsFree()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, Reading("a", 150));
        await SchemaReverts.ToVersionEightAsync(database);
        await TestSql.ExecuteAsync(database, "CREATE TABLE dbo.TR_ObjectVersion_IsQueryable (Id int);");
        IReadOnlyList<string> ledger = await TestSql.StringsAsync(database, LedgerSql);

        SqlException failure = await Should.ThrowAsync<SqlException>(() => SchemaDeployer.DeployAsync(database, CancellationToken.None));

        failure.Number.ShouldBe(2714);
        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(ledger);
        (await TestSql.StringsAsync(database, AddedObjectsSql)).ShouldBeEmpty();

        await TestSql.ExecuteAsync(database, "DROP TABLE dbo.TR_ObjectVersion_IsQueryable;");
        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, AddedObjectsSql)).ShouldBe(AddedObjects);
    }

    [SqlServerFact]
    public async Task GivenAStatusThatIsNotJson_WhenDeployingLatest_ThenItRollsBackNamingTheRowAndNotItsContent()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, new TenantId(2), Reading("a", 150));
        var broken = Guid.NewGuid();
        await NewEhrAsync(store, new TenantId(7), broken);
        var alsoBroken = Guid.NewGuid();
        await NewEhrAsync(store, new TenantId(8), alsoBroken);
        Guid status = await StatusAsync(database, broken);
        await SchemaReverts.ToVersionEightAsync(database);
        await TestSql.ExecuteAsync(database, "UPDATE dbo.ObjectVersion SET DataJson = N'Zq-private' WHERE ObjectUid IN (@uid, @other);",
            ("@uid", status), ("@other", await StatusAsync(database, alsoBroken)));

        SqlException failure = await Should.ThrowAsync<SqlException>(() => SchemaDeployer.DeployAsync(database, CancellationToken.None));

        failure.Number.ShouldBe(50103);
        failure.Message.ShouldBe(
            $"Migration 9 cannot read is_queryable. EHR_STATUS documents that are not valid JSON: 2. The first is tenant 7, EHR {Sql(broken)}, "
            + $"object {Sql(status)}, version 1; if there are more, any of them may be the one that stopped the migration.");
        failure.Errors.Cast<SqlError>().ShouldAllBe(e => !e.Message.Contains("'Z'", StringComparison.Ordinal));
        (await TestSql.StringsAsync(database, AddedObjectsSql)).ShouldBeEmpty();
        (await TestSql.ScalarAsync<int>(database, "SELECT MAX(Version) FROM dbo.SchemaVersion;")).ShouldBe(8);
    }

    // The migration is stopped while it reads Node, to show that no other session can store a version: one stored before the
    // trigger exists would leave IsQueryable wrong. One stored afterwards without a mark stops counts.
    [SqlServerFact]
    public async Task GivenAMigrationStoppedAtTheNodes_WhenAnotherSessionInserts_ThenItIsBlockedAndALaterVersionStopsCounts()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, Reading("a", 150));
        await SchemaReverts.ToVersionEightAsync(database);
        await using SqlConnection blocker = await OpenAsync(database);
        await RunAsync(blocker, "BEGIN TRANSACTION; UPDATE dbo.Node WITH (TABLOCKX) SET RmType = RmType;");

        Task deployment = SchemaDeployer.DeployAsync(database, CancellationToken.None);
        await WaitUntilBlockedByAsync(database, blocker);
        SqlException refused = await Should.ThrowAsync<SqlException>(() => TestSql.ExecuteAsync(
            database, "SET LOCK_TIMEOUT 300; EXEC (N'INSERT INTO dbo.ObjectVersion (TenantId) VALUES (1);');"));
        await RunAsync(blocker, "ROLLBACK;");
        await deployment;

        refused.Number.ShouldBe(1222);
        await InsertEhrRowsAsync(database, [(1, Guid.NewGuid(), "{}")]);
        (await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.ObjectVersion WHERE NumericFactsTrusted = 0;")).ShouldBe(2);
    }

    // Create, update and a contribution that also ingests: every status version goes through the store's one insert.
    [SqlServerFact]
    public async Task GivenEveryStoreWriteOfAStatus_WhenCommitted_ThenIsQueryableFollowsItInTheSameTenantOnly()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        var ehr = Guid.NewGuid();
        await NewEhrAsync(store, Tenant, ehr);
        await NewEhrAsync(store, new TenantId(2), ehr, isQueryable: false);
        (await QueryableAsync(database)).ShouldBe(["1:1", "2:0"]);

        await SetQueryableAsync(database, store, ehr, trunk: 2, isQueryable: false);
        (await QueryableAsync(database)).ShouldBe(["1:0", "2:0"]);

        await CommitAsync(store, Tenant, ehr, Guid.NewGuid(), Reading("a", 150));
        (await QueryableAsync(database)).ShouldBe(["1:0", "2:0"]);

        Guid status = await StatusAsync(database, ehr, tenant: 1);
        var ingested = Guid.NewGuid();
        VersionWrite change = StatusChange(status, 3, isQueryable: true);
        VersionWrite created = TestWrites.CreateComposition(ehr, ingested, TestRm.At(3)).Versions[0];
        (await store.CommitAsync(
            Tenant,
            TestWrites.Contribution(ehr, TestRm.At(3), [created, change]),
            TestWrites.Ingestion(TestWrites.SourceVersion("obs-1"), ehr, ingested),
            CancellationToken.None)).ShouldBeOfType<CommitResult.Committed>();
        (await QueryableAsync(database)).ShouldBe(["1:1", "2:0"]);
    }

    [SqlServerFact]
    public async Task GivenOneInsertOfManyRows_WhenItCommitsOrRollsBack_ThenEveryStatusAndNoOtherRowSetsIsQueryable()
    {
        (string database, _) = await CreateStoreAsync(databases);
        var shared = Guid.NewGuid();
        (int Tenant, Guid Ehr, string Json)[] rows =
        [
            .. StatusDocuments.Select(d => (1, Guid.NewGuid(), d.Json)),
            (1, shared, """{"is_queryable":true}"""),
            (2, shared, """{"is_queryable":false}"""),
        ];

        await InsertEhrRowsAsync(database, rows, rollBack: true);
        (await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.Ehr WHERE IsQueryable = 1;")).ShouldBe(0);
        await TestSql.ExecuteAsync(database, "DELETE FROM dbo.Ehr;");

        await InsertEhrRowsAsync(database, rows);

        await ShouldMatchTheDocumentsAsync(database, rows.Length);
        (await TestSql.StringsAsync(database, "SELECT CONCAT(TenantId, N':', IsQueryable) FROM dbo.Ehr WHERE EhrId = @ehr ORDER BY 1;", ("@ehr", shared)))
            .ShouldBe(["1:1", "2:0"]);
    }

    // A superseded status, a version of another object and a composition holding the member are all not the EHR's status.
    [SqlServerFact]
    public async Task GivenARowThatIsNotTheLatestStatus_WhenInserted_ThenIsQueryableDoesNotChange()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        var ehr = Guid.NewGuid();
        await NewEhrAsync(store, Tenant, ehr, isQueryable: false);
        Guid status = await StatusAsync(database, ehr);
        const string Insert =
            """
            INSERT INTO dbo.ObjectVersion (TenantId, EhrId, ObjectUid, TrunkVersion, VersionUid, ContributionUid, ContributionOrdinal,
                                           AuditJson, LifecycleState, TimeCommitted, DataJson, IsLatest)
            SELECT 1, @ehr, @uid, 5, CONVERT(nvarchar(36), NEWID()), ContributionUid, @ordinal, N'{}', N'532', SYSUTCDATETIME(),
                   N'{"is_queryable":true}', @latest
            FROM dbo.Contribution WHERE TenantId = 1 AND EhrId = @ehr;
            """;
        var other = Guid.NewGuid();
        await StorageRows.InsertVersionedObjectAsync(database, 1, ehr, other);

        await TestSql.ExecuteAsync(database, Insert, ("@ehr", ehr), ("@uid", status), ("@ordinal", 8), ("@latest", false));
        await TestSql.ExecuteAsync(database, Insert, ("@ehr", ehr), ("@uid", other), ("@ordinal", 9), ("@latest", true));

        (await TestSql.ScalarAsync<bool>(database, "SELECT IsQueryable FROM dbo.Ehr;")).ShouldBeFalse();
    }

    [SqlServerTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenOneInsertOfASupersededAndALatestStatus_WhenInserted_ThenIsQueryableIsTheLatestOnes(bool latest)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        var ehr = Guid.NewGuid();
        await NewEhrAsync(store, Tenant, ehr, isQueryable: !latest);

        await TestSql.ExecuteAsync(
            database,
            """
            UPDATE dbo.ObjectVersion SET IsLatest = 0;
            INSERT INTO dbo.ObjectVersion (TenantId, EhrId, ObjectUid, TrunkVersion, VersionUid, ContributionUid, ContributionOrdinal,
                                           AuditJson, LifecycleState, TimeCommitted, DataJson, IsLatest)
            SELECT 1, @ehr, @uid, v.Trunk, CONVERT(nvarchar(36), NEWID()), ContributionUid, v.Trunk, N'{}', N'532', SYSUTCDATETIME(), v.Json, v.Latest
            FROM dbo.Contribution
            CROSS JOIN (VALUES (2, @superseded, 0), (3, @latest, 1), (4, @superseded, 0)) AS v (Trunk, Json, Latest);
            """,
            ("@ehr", ehr),
            ("@uid", await StatusAsync(database, ehr)),
            ("@latest", latest ? """{"is_queryable":true}""" : """{"is_queryable":false}"""),
            ("@superseded", latest ? """{"is_queryable":false}""" : """{"is_queryable":true}"""));

        (await TestSql.ScalarAsync<bool>(database, "SELECT IsQueryable FROM dbo.Ehr;")).ShouldBe(latest);
    }

    // The trigger's update runs under the owner of both tables, so an existing runtime principal needs no new grant.
    [SqlLoginFact]
    public async Task GivenAStoreThatMayNotUpdateEhr_WhenItCommitsStatuses_ThenTheTriggerStillSetsIsQueryable()
    {
        (string database, _) = await CreateStoreAsync(databases);
        string login = await CreateRuntimeLoginAsync(database);
        var store = new SqlServerOpenEhrStore(_ => login);
        var ehr = Guid.NewGuid();

        await NewEhrAsync(store, Tenant, ehr);
        (await QueryableAsync(database)).ShouldBe(["1:1"]);
        await SetQueryableAsync(database, store, ehr, trunk: 2, isQueryable: false);
        (await QueryableAsync(database)).ShouldBe(["1:0"]);
        await CommitAsync(store, Tenant, ehr, Guid.NewGuid(), Reading("a", 150));

        (await CompositionTrustAsync(database)).ShouldBe([true]);
        SqlException refused = await Should.ThrowAsync<SqlException>(() => TestSql.ExecuteAsync(login, "UPDATE dbo.Ehr SET IsQueryable = 1;"));
        refused.Number.ShouldBe(229);
    }

    // A server of an earlier release leaves the column at its default and marks any shape complete.
    [SqlServerFact]
    public async Task GivenVersionsAnEarlierReleaseWrote_WhenRunningTheRepairStatementOfTheReadme_ThenOnlyCompleteVersionsOfTheRightShapeAreTrusted()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        Guid ehr = await NewEhrWithAsync(store, Tenant, Reading("clean", 150), Reading("clean too", 130));
        await NewEhrWithAsync(store, new TenantId(2), Reading("other tenant", 130));
        Guid[] broken = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];
        foreach (Guid uid in broken)
        {
            await CommitAsync(store, Tenant, ehr, uid, Reading("broken", 150));
        }

        await TestSql.ExecuteAsync(
            database,
            """
            UPDATE dbo.ObjectVersion SET NumericFactsTrusted = 0;
            UPDATE dbo.Node SET RmType = N'COM POSITION' WHERE ObjectUid = @root AND Ordinal = 0;
            UPDATE dbo.Node SET RmType = N'COMPOSITION' WHERE ObjectUid = @nested AND Ordinal = 1;
            UPDATE dbo.Node SET RmType = N'OBSERVATION ' WHERE ObjectUid = @padded AND RmType = N'OBSERVATION';
            UPDATE dbo.ObjectVersion SET NumericFactsComplete = 0 WHERE ObjectUid = @incomplete;
            """,
            ("@root", broken[0]), ("@nested", broken[1]), ("@padded", broken[2]), ("@incomplete", broken[3]));
        string repair = RepairStatement();
        string untrusted = ReadmeSql("count-untrusted-versions");
        (await TenantCountsAsync(database, untrusted)).ShouldBe([(1, 6L), (2, 1L)]);

        // sqlcmd's default, under which a change of a filtered index is refused.
        await TestSql.ExecuteAsync(database, "SET QUOTED_IDENTIFIER OFF; EXEC sys.sp_executesql @repair;", ("@repair", repair));

        IReadOnlyList<string> marks = await TestSql.StringsAsync(database, MarksSql);
        marks.Count(m => m.EndsWith("|1|1", StringComparison.Ordinal)).ShouldBe(3);
        (await TestSql.ScalarAsync<int>(
            database,
            "SELECT COUNT(*) FROM dbo.ObjectVersion WHERE NumericFactsTrusted = 1 AND ObjectUid IN (@a, @b, @c, @d);",
            ("@a", broken[0]), ("@b", broken[1]), ("@c", broken[2]), ("@d", broken[3]))).ShouldBe(0);

        (await TestSql.ScalarAsync<int>(
            database,
            "SELECT COUNT(*) FROM dbo.ObjectVersion AS v JOIN dbo.VersionedObject AS o ON o.ObjectUid = v.ObjectUid WHERE o.Kind <> 1 AND v.NumericFactsTrusted = 0;"))
            .ShouldBe(0);

        (await TenantCountsAsync(database, untrusted)).ShouldBe([(1, 4L)]);

        await TestSql.ExecuteAsync(database, repair);

        (await TestSql.StringsAsync(database, MarksSql)).ShouldBe(marks);
    }

    // The writer holds the version the repair reaches last and then wants the first, as two commits' rows may lie. Its
    // priority is just above LOW, so without the statement's own SET the writer would be the one to fail.
    [SqlServerFact]
    public async Task GivenARepairAndAWriterThatDeadlock_WhenBothRun_ThenTheWriterCommitsAndTheRepairStillFinishes()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, Reading("a", 150), Reading("b", 150));
        await TestSql.ExecuteAsync(database, "UPDATE dbo.ObjectVersion SET NumericFactsTrusted = 0 WHERE NumericFactsComplete = 1;");
        IReadOnlyList<Guid> uids = await TestSql.QueryAsync(
            database, "SELECT ObjectUid FROM dbo.ObjectVersion WHERE NumericFactsComplete = 1 ORDER BY ObjectUid;", reader => reader.GetGuid(0));
        await using SqlConnection writer = await OpenAsync(database);
        await RunAsync(writer, $"SET DEADLOCK_PRIORITY -4; BEGIN TRANSACTION; UPDATE dbo.ObjectVersion SET LifecycleState = N'553' WHERE ObjectUid = '{uids[1]}';");

        Task repair = TestSql.ExecuteAsync(database, RepairStatement());
        await WaitUntilBlockedByAsync(database, writer);
        await RunAsync(writer, $"UPDATE dbo.ObjectVersion SET LifecycleState = N'553' WHERE ObjectUid = '{uids[0]}'; COMMIT;");
        await repair;

        (await TestSql.ScalarAsync<int>(
            database, "SELECT COUNT(*) FROM dbo.ObjectVersion WHERE NumericFactsTrusted = 1 AND LifecycleState = N'553';")).ShouldBe(2);
    }

    // The repair reads versions in key order: the first one, which starts its snapshot, then the second one, where it waits
    // for the writer, and then the update that the writer has committed by now and that must not be trusted. Read as of
    // the snapshot, the update has no node yet, so none that speaks against it.
    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenAnUpdateThatCommitsWhileTheRepairWaits_WhenItHasTheWrongShape_ThenItStaysUntrusted(bool rowVersioning)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await TestSql.ExecuteAsync(
            database, $"ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT {(rowVersioning ? "ON" : "OFF")} WITH ROLLBACK IMMEDIATE;");
        var ehr = Guid.NewGuid();
        await NewEhrAsync(store, Tenant, ehr);
        var first = new Guid("00000000-0000-0000-0000-000000000001");
        var held = new Guid("00000000-0000-0000-0000-000000000002");
        var updated = new Guid("00000000-0000-0000-0000-000000000003");
        foreach (Guid uid in (Guid[])[first, held, updated])
        {
            await CommitAsync(store, Tenant, ehr, uid, Reading("reading", 150));
        }

        await TestSql.ExecuteAsync(
            database,
            "UPDATE dbo.ObjectVersion SET NumericFactsTrusted = 0 WHERE NumericFactsComplete = 1 AND ObjectUid <> @updated;",
            ("@updated", updated));
        await using SqlConnection writer = await OpenAsync(database);
        await RunAsync(
            writer,
            $"""
            BEGIN TRANSACTION;
            UPDATE dbo.ObjectVersion SET LifecycleState = N'553' WHERE ObjectUid = '{held}';
            UPDATE dbo.ObjectVersion SET IsLatest = 0 WHERE ObjectUid = '{updated}';
            INSERT INTO dbo.ObjectVersion (TenantId, EhrId, ObjectUid, TrunkVersion, VersionUid, ContributionUid, ContributionOrdinal,
                                           AuditJson, LifecycleState, TimeCommitted, DataJson, IsLatest, NumericFactsComplete, NumericFactsTrusted)
            SELECT TenantId, EhrId, ObjectUid, 2, CONVERT(nvarchar(36), NEWID()), ContributionUid, ContributionOrdinal + 1,
                   AuditJson, LifecycleState, TimeCommitted, DataJson, 1, 1, 0
            FROM dbo.ObjectVersion WHERE ObjectUid = '{updated}';
            INSERT INTO dbo.Node (TenantId, EhrId, ObjectUid, TrunkVersion, Ordinal, ParentOrdinal, AncestorPath, ArchetypeNodeId, RmType, ArchetypePath, JsonFragment)
            SELECT TenantId, EhrId, ObjectUid, 2, Ordinal, ParentOrdinal, AncestorPath, ArchetypeNodeId,
                   CASE WHEN Ordinal = 1 THEN N'COMPOSITION' ELSE RmType END, ArchetypePath, JsonFragment
            FROM dbo.Node WHERE ObjectUid = '{updated}';
            """);

        Task repair = TestSql.ExecuteAsync(database, RepairStatement());
        await WaitUntilBlockedByAsync(database, writer);
        await RunAsync(writer, "COMMIT;");
        await repair;

        (await TestSql.StringsAsync(
            database,
            "SELECT CONCAT(RIGHT(ObjectUid, 1), N' v', TrunkVersion, N' trusted ', NumericFactsTrusted) FROM dbo.ObjectVersion WHERE NumericFactsComplete = 1 ORDER BY 1;"))
            .ShouldBe(["1 v1 trusted 1", "2 v1 trusted 1", "3 v1 trusted 1", "3 v2 trusted 0"]);
    }

    // The migration and the README cannot share the writer's constant, so they are held to it here.
    [Fact]
    public void GivenTheShapeTest_WhenReadingTheMigrationAndTheRepairStatement_ThenBothHoldItExactly()
    {
        string migration = File.ReadAllText(Path.Combine(DataLayerDirectory(), "Migrations", "0009_PopulationCount.sql"));

        Collapse(migration.Replace("''", "'", StringComparison.Ordinal)).ShouldContain(Collapse(SqlNumericPathIndex.AnomalousShape("shape")));
        Collapse(RepairStatement()).ShouldContain(Collapse(SqlNumericPathIndex.AnomalousShape("shape")));
    }

    [Fact]
    public void GivenTheQueryForUntrustedCompositions_WhenReadingTheOperationsPage_ThenItIsTheOneOfTheReadme()
    {
        string page = File.ReadAllText(Path.Combine(
            DataLayerDirectory(), "..", "..", "..", "docs", "site", "src", "content", "docs", "server", "sql-server-operations.md"));

        Collapse(page).ShouldContain(Collapse(ReadmeSql("count-untrusted-versions")));
    }

    private static string Collapse(string sql) => string.Concat(sql.Where(c => !char.IsWhiteSpace(c)));

    private static string RepairStatement() => ReadmeSql("repair-untrusted-versions");

    // The SQL block that follows the named comment in the README.
    private static string ReadmeSql(string name)
    {
        string readme = File.ReadAllText(Path.Combine(DataLayerDirectory(), "README.md")).ReplaceLineEndings("\n");
        string opening = $"<!-- {name} -->\n```sql\n";
        int start = readme.IndexOf(opening, StringComparison.Ordinal);
        start.ShouldBeGreaterThan(0);
        start += opening.Length;
        return readme[start..readme.IndexOf("```", start, StringComparison.Ordinal)];
    }

    private static Task<IReadOnlyList<(int Tenant, long Count)>> TenantCountsAsync(string database, string sql) =>
        TestSql.QueryAsync(database, sql, reader => (reader.GetInt32(0), reader.GetInt64(1)));

    private static string DataLayerDirectory()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "All.slnx")))
        {
            directory = directory.Parent;
        }

        return Path.Combine(directory.ShouldNotBeNull().FullName, "src", "DataLayer", "Ignixa.OpenEhr.DataLayer.SqlServer");
    }

    private static Composition Reading(string name, double systolic) =>
        Composition(name, BloodPressureObservation(("2026-01-01T10:00:00Z", systolic, null)));

    private static string Sql(Guid value) => value.ToString("D", CultureInfo.InvariantCulture).ToUpperInvariant();

    private static VersionWrite StatusChange(Guid status, int trunk, bool isQueryable)
    {
        VersionWrite change = TestWrites.UpdateEhrStatusVersion(status, trunk, null, TestRm.At(trunk));
        ((EhrStatus)change.Data!).IsQueryable = isQueryable;
        return change;
    }

    private static async Task SetQueryableAsync(string database, SqlServerOpenEhrStore store, Guid ehr, int trunk, bool isQueryable) =>
        (await store.CommitAsync(
            Tenant,
            TestWrites.Contribution(ehr, TestRm.At(trunk), [StatusChange(await StatusAsync(database, ehr, tenant: 1), trunk, isQueryable)]),
            null,
            CancellationToken.None)).ShouldBeOfType<CommitResult.Committed>();

    private static Task<Guid> StatusAsync(string database, Guid ehr, int? tenant = null) =>
        TestSql.ScalarAsync<Guid>(
            database,
            "SELECT EhrStatusUid FROM dbo.Ehr WHERE EhrId = @ehr AND TenantId = ISNULL(@tenant, TenantId);",
            ("@ehr", ehr),
            ("@tenant", tenant));

    private static Task<IReadOnlyList<string>> QueryableAsync(string database) =>
        TestSql.StringsAsync(database, "SELECT CONCAT(TenantId, N':', IsQueryable) FROM dbo.Ehr ORDER BY TenantId;");

    private static Task<IReadOnlyList<bool?>> CompositionTrustAsync(string database) =>
        TestSql.QueryAsync(
            database,
            """
            SELECT v.NumericFactsTrusted FROM dbo.ObjectVersion AS v
            JOIN dbo.VersionedObject AS o ON o.TenantId = v.TenantId AND o.EhrId = v.EhrId AND o.ObjectUid = v.ObjectUid
            WHERE o.Kind = 1;
            """,
            reader => reader.IsDBNull(0) ? (bool?)null : reader.GetBoolean(0));

    // The rows as the documents give them, so a wrong expectation in StatusDocuments cannot hide a wrong column.
    private static async Task ShouldMatchTheDocumentsAsync(string database, int count)
    {
        IReadOnlyList<(string Json, bool Stored, bool Expected)> rows = await TestSql.QueryAsync(
            database,
            """
            SELECT s.DataJson, e.IsQueryable, CONVERT(bit, CASE WHEN JSON_VALUE(s.DataJson, '$.is_queryable') = 'true' THEN 1 ELSE 0 END)
            FROM dbo.Ehr AS e
            JOIN dbo.ObjectVersion AS s ON s.TenantId = e.TenantId AND s.EhrId = e.EhrId AND s.ObjectUid = e.EhrStatusUid AND s.IsLatest = 1;
            """,
            reader => (reader.GetString(0), reader.GetBoolean(1), reader.GetBoolean(2)));
        rows.Count.ShouldBe(count);
        rows.ShouldAllBe(r => r.Stored == r.Expected);
        foreach ((string json, bool expected) in StatusDocuments)
        {
            rows.First(r => r.Json == json).Stored.ShouldBe(expected, json);
        }
    }

    /// <summary>Inserts EHRs whose status versions are all one <c>INSERT</c>, with a composition version beside each. The status has the EHR's id, so an EHR id in two tenants also shares its status id.</summary>
    private static Task InsertEhrRowsAsync(string database, (int Tenant, Guid Ehr, string Json)[] rows, bool rollBack = false) =>
        TestSql.ExecuteAsync(
            database,
            """
            DECLARE @rows TABLE (TenantId int, EhrId uniqueidentifier, StatusUid uniqueidentifier, CompositionUid uniqueidentifier,
                                 ContributionUid uniqueidentifier, DataJson nvarchar(max));
            INSERT INTO @rows
            SELECT TenantId, EhrId, EhrId, NEWID(), NEWID(), DataJson
            FROM OPENJSON(@documents) WITH (TenantId int '$.Item1', EhrId uniqueidentifier '$.Item2', DataJson nvarchar(max) '$.Item3');

            INSERT INTO dbo.Ehr (TenantId, EhrId, SystemId, TimeCreated, EhrStatusUid)
            SELECT TenantId, EhrId, N'test.system', SYSUTCDATETIME(), StatusUid FROM @rows;
            INSERT INTO dbo.VersionedObject (TenantId, EhrId, ObjectUid, Kind, TimeCreated)
            SELECT TenantId, EhrId, StatusUid, 2, SYSUTCDATETIME() FROM @rows
            UNION ALL SELECT TenantId, EhrId, CompositionUid, 1, SYSUTCDATETIME() FROM @rows;
            INSERT INTO dbo.Contribution (TenantId, EhrId, ContributionUid, AuditJson, TimeCommitted)
            SELECT TenantId, EhrId, ContributionUid, N'{}', SYSUTCDATETIME() FROM @rows;

            BEGIN TRANSACTION;
            INSERT INTO dbo.ObjectVersion (TenantId, EhrId, ObjectUid, TrunkVersion, VersionUid, ContributionUid, ContributionOrdinal,
                                           AuditJson, LifecycleState, TimeCommitted, DataJson, IsLatest)
            SELECT TenantId, EhrId, StatusUid, 1, CONVERT(nvarchar(36), StatusUid), ContributionUid, 0, N'{}', N'532', SYSUTCDATETIME(), DataJson, 1 FROM @rows
            UNION ALL
            SELECT TenantId, EhrId, CompositionUid, 1, CONVERT(nvarchar(36), CompositionUid), ContributionUid, 1, N'{}', N'532', SYSUTCDATETIME(),
                   N'{"is_queryable":true}', 1 FROM @rows;
            IF @rollBack = 1
            BEGIN
                ROLLBACK;
                DELETE c FROM dbo.Contribution AS c JOIN @rows AS r ON r.TenantId = c.TenantId AND r.ContributionUid = c.ContributionUid;
                DELETE o FROM dbo.VersionedObject AS o JOIN @rows AS r ON r.TenantId = o.TenantId AND r.EhrId = o.EhrId;
            END
            ELSE
                COMMIT;
            """,
            ("@documents", System.Text.Json.JsonSerializer.Serialize(rows, TupleOptions)),
            ("@rollBack", rollBack));

    private static readonly System.Text.Json.JsonSerializerOptions TupleOptions = new() { IncludeFields = true };

    private static async Task<SqlConnection> OpenAsync(string database)
    {
        var connection = new SqlConnection(new SqlConnectionStringBuilder(database) { Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Literal statements of this class.")]
    private static async Task RunAsync(SqlConnection connection, string sql)
    {
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static Task WaitUntilBlockedByAsync(string database, SqlConnection blocker) =>
        TestSql.ExecuteAsync(
            database,
            """
            DECLARE @tries int = 0;
            WHILE NOT EXISTS (SELECT 1 FROM sys.dm_exec_requests WHERE blocking_session_id = @blocker)
            BEGIN
                SET @tries += 1;
                IF @tries > 200 THROW 50001, N'Nothing is blocked.', 1;
                WAITFOR DELAY '00:00:00.100';
            END;
            """,
            ("@blocker", blocker.ServerProcessId));

    private async Task<string> CreateRuntimeLoginAsync(string database)
    {
        await SqlLoginSupport.RequirePrerequisitesAsync(SqlServerTestConnection.Required);
        string login = "runtime_" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
        string password = "Pw!" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
        await TestSql.ExecuteAsync(
            SqlServerTestConnection.Required,
            """
            DECLARE @sql nvarchar(max) = N'CREATE LOGIN ' + QUOTENAME(@login) + N' WITH PASSWORD = ' + QUOTENAME(@password, '''') + N', CHECK_POLICY = OFF;';
            EXEC sys.sp_executesql @sql;
            """,
            ("@login", login),
            ("@password", password));
        _logins.Add(login);
        await TestSql.ExecuteAsync(
            database,
            """
            DECLARE @user nvarchar(258) = QUOTENAME(@login);
            DECLARE @sql nvarchar(max) = N'CREATE USER ' + @user + N' FOR LOGIN ' + @user + N';'
                + N' GRANT SELECT, INSERT, DELETE ON SCHEMA::dbo TO ' + @user + N';'
                + N' GRANT UPDATE ON OBJECT::dbo.ObjectVersion TO ' + @user + N';';
            EXEC sys.sp_executesql @sql;
            """,
            ("@login", login));
        return SqlLoginSupport.ConnectionFor(database, login, password);
    }
}
