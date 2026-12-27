// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Serialization;
using Microsoft.Data.SqlClient;
using Xunit.Abstractions;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

[Trait("Category", "Integration")]
public sealed class SqlServerTemplateMigrationBenchmarkTests(SqlServerTestDatabases databases, ITestOutputHelper output)
    : IClassFixture<SqlServerTestDatabases>
{
    private const string SeedSql =
        """
        SELECT value AS Number, 1 + (value % 4) AS TenantId, NEWID() AS EhrId, NEWID() AS StatusUid
        INTO #Ehrs FROM GENERATE_SERIES(0, 999);
        SELECT e.TenantId, e.EhrId, NEWID() AS ObjectUid, e.Number * 4 + c.value AS Number
        INTO #Compositions FROM #Ehrs AS e CROSS JOIN GENERATE_SERIES(0, 3) AS c;
        DECLARE @now datetime2 = SYSUTCDATETIME();
        INSERT dbo.Ehr SELECT TenantId, EhrId, N'test.system', @now, StatusUid FROM #Ehrs;
        INSERT dbo.VersionedObject SELECT TenantId, EhrId, StatusUid, 2, @now FROM #Ehrs;
        INSERT dbo.VersionedObject SELECT TenantId, EhrId, ObjectUid, 1, @now FROM #Compositions;

        SELECT c.TenantId, c.EhrId, c.ObjectUid, v.value AS Trunk, NEWID() AS ContributionUid,
            CASE WHEN v.value = 3 AND c.Number % 10 = 0 THEN NULL
                 ELSE JSON_MODIFY(@composition, '$.archetype_details.template_id.value',
                             CONCAT(N'bp-', (c.Number / 4 + 7 * v.value) % 32)) END AS Payload,
            CAST(IIF(v.value = 3, 1, 0) AS bit) AS IsLatest
        INTO #Versions FROM #Compositions AS c CROSS JOIN GENERATE_SERIES(1, 3) AS v;

        INSERT #Versions SELECT TenantId, EhrId, StatusUid, 1, NEWID(), @status, 1 FROM #Ehrs;
        INSERT dbo.Contribution SELECT TenantId, EhrId, ContributionUid, @audit, @now FROM #Versions;
        INSERT dbo.ObjectVersion
        SELECT TenantId, EhrId, ObjectUid, Trunk, CONCAT(ObjectUid, N'::test.system::', Trunk),
            CASE WHEN Trunk > 1 THEN CONCAT(ObjectUid, N'::test.system::', Trunk - 1) END,
            ContributionUid, 0, @audit, IIF(Payload IS NULL, N'523', N'532'), @now, Payload, IsLatest
        FROM #Versions;

        INSERT dbo.Template (TenantId, TemplateId, OptXml, CreatedTimestamp)
        SELECT t.value, CONCAT(N'bp-', id.value), @opt, @now
        FROM GENERATE_SERIES(1, 4) AS t CROSS JOIN GENERATE_SERIES(0, 15) AS id;
        """;

    private const string LogFileBytesSql = "SELECT SUM(CONVERT(bigint, size)) * 8192 FROM sys.database_files WHERE type = 1;";

    [SqlServerFact]
    public async Task GivenTwelveThousandCompositionVersions_WhenMigrating_ThenMeasureLogAndVerifyEveryDataVersionIsReferenced()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, 4, CancellationToken.None);
        string composition = OpenEhrJson.Serialize(AqlTestData.Composition(
            "Blood pressure review",
            AqlTestData.BloodPressureObservation(("2026-01-01T01:00:00Z", 120, 80), ("2026-01-01T01:30:00Z", 125, 82))));
        string status = OpenEhrJson.Serialize(OpenEhrTestRm.EhrStatus());
        string audit = OpenEhrJson.Serialize(OpenEhrTestRm.Audit(OpenEhrTestRm.BaseTime));
        string opt = "\uFEFF" + OpenEhrTestRm.TemplateOptXml().ReplaceLineEndings("\r\n");
        await TestSql.ExecuteAsync(database, "ALTER DATABASE CURRENT SET RECOVERY SIMPLE;");
        await TestSql.ExecuteAsync(
            database, SeedSql, ("@composition", composition), ("@status", status), ("@audit", audit), ("@opt", opt));
        await SchemaDeployer.DeployAsync(database, 5, CancellationToken.None);
        await TestSql.ExecuteAsync(
            database,
            """
            CHECKPOINT;
            DECLARE @log sysname = (SELECT name FROM sys.database_files WHERE type = 1);
            DBCC SHRINKFILE (@log, 1) WITH NO_INFOMSGS;
            """);

        long before = await TestSql.ScalarAsync<long>(database, LogFileBytesSql);
        await using var connection = new SqlConnection(database);
        await connection.OpenAsync();
        var timer = Stopwatch.StartNew();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        await TransactionSession.EnableXactAbortAsync(transaction, 0, CancellationToken.None);
        await using (var appLock = new SqlCommand(
            """
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = N'Ignixa.OpenEhr.SchemaDeployment',
                @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = -1;
            SELECT @result;
            """, connection, transaction))
        {
            ((int)(await appLock.ExecuteScalarAsync())!).ShouldBeGreaterThanOrEqualTo(0);
        }

        // Run the unmodified embedded DDL before the ledger insert; sample this transaction's log bytes before commit.
        await ExecuteEmbeddedMigrationAsync(transaction);

        await using var ledger = new SqlCommand("INSERT dbo.SchemaVersion (Version, Name) VALUES (6, N'DomainPorts');", connection, transaction);
        await ledger.ExecuteNonQueryAsync();
        await using var logUsed = new SqlCommand(
            """
            SELECT database_transaction_log_bytes_used
            FROM sys.dm_tran_database_transactions
            WHERE transaction_id = CURRENT_TRANSACTION_ID() AND database_id = DB_ID();
            """, connection, transaction);
        long logicalLogBytes = (long)(await logUsed.ExecuteScalarAsync())!;
        await transaction.CommitAsync();
        timer.Stop();
        long after = await TestSql.ScalarAsync<long>(database, LogFileBytesSql);

        int versions = await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.ObjectVersion;");
        int references = await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.CompositionTemplateReference;");
        int revisions = await TestSql.ScalarAsync<int>(database, "SELECT COUNT(Revision) FROM dbo.Template;");
        versions.ShouldBe(13000);
        references.ShouldBe(11600);
        revisions.ShouldBe(64);
        logicalLogBytes.ShouldBeGreaterThan(0);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"versions={versions}; reference rows={references}; OPT revisions={revisions}; composition UTF-16 bytes before id substitution={composition.Length * 2}; OPT UTF-16 bytes={opt.Length * 2}; elapsed ms={timer.Elapsed.TotalMilliseconds:F1}; logical log bytes before commit={logicalLogBytes}; physical log bytes before={before}; after={after}; growth={after - before}"));
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "The command is the fixed embedded DomainPorts migration, not external input.")]
    private static async Task ExecuteEmbeddedMigrationAsync(SqlTransaction transaction)
    {
        using Stream resource = typeof(SchemaDeployer).Assembly.GetManifestResourceStream("Migrations.0006_DomainPorts.sql")!;
        using var script = new StreamReader(resource);
        await using var ddl = new SqlCommand(await script.ReadToEndAsync(), transaction.Connection, transaction) { CommandTimeout = 0 };
        await ddl.ExecuteNonQueryAsync();
    }
}
