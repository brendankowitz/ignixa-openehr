// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Xml.Linq;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using Microsoft.Data.SqlClient;
using Xunit.Abstractions;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

[Trait("Category", "Integration")]
public sealed class SqlServerAqlNumericPopulationTests(SqlServerTestDatabases databases, ITestOutputHelper output) : IClassFixture<SqlServerTestDatabases>
{
    private const string Query = "SELECT COUNT(*) FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure
        + "] WHERE o/" + EventPath + "/data[at0003]/items[at0004]/value/magnitude >= 140";
    private static readonly TenantId Tenant = new(1);

    [SqlServerFact]
    public async Task GivenRepeatedAndNestedObservations_WhenCounting_ThenOnlyVisibleCurrentAnchorsCountOnce()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateAsync(snapshot: true);
        Guid ehr = await NewEhrWithAsync(store, Tenant,
            Composition("siblings", Reading(140, 151), Section("nested", Reading(139, 150), Reading(139))),
            Composition("same ordinal", Reading(140)),
            Composition("different path", Observation(BloodPressure, Event(null, Quantity("at0005", "other", 199)))),
            Composition("different id", Observation(Pulse, Event(null, Quantity("at0004", "other", 199)))));
        var updated = Guid.NewGuid();
        await CommitAsync(store, Tenant, ehr, updated, Composition("old", Reading(190)));
        await CommitAsync(store, Tenant, ehr, updated, Composition("new", Reading(130)), trunk: 2);
        var deleted = Guid.NewGuid();
        await CommitAsync(store, Tenant, ehr, deleted, Composition("deleted", Reading(170)));
        await store.CommitAsync(Tenant, TestWrites.DeleteComposition(ehr, deleted, 2, TestRm.At(3)), null, CancellationToken.None);
        Guid hidden = await NewEhrWithAsync(store, Tenant, Composition("hidden", Reading(170)));
        Guid status = await TestSql.ScalarAsync<Guid>(database, "SELECT EhrStatusUid FROM dbo.Ehr WHERE TenantId = 1 AND EhrId = @ehr;", ("@ehr", hidden));
        VersionWrite change = TestWrites.UpdateEhrStatusVersion(status, 2, null, TestRm.At(2));
        ((EhrStatus)change.Data!).IsQueryable = false;
        await store.CommitAsync(Tenant, TestWrites.Contribution(hidden, TestRm.At(2), [change]), null, CancellationToken.None);
        var other = new TenantId(2);
        await NewEhrAsync(store, other, ehr);
        await CommitAsync(store, other, ehr, updated, Composition("other", Reading(180)));

        RowsOf(await ControlAsync(database)).ShouldBe([[3L]]);
        using var recorder = SqlCommandRecorder.Start(database);
        RowsOf(await QueryAsync(database, Query)).ShouldBe([[3L]]);
        recorder.Commands.Count(c => c.Text.Contains("dbo.NumericFact", StringComparison.Ordinal)).ShouldBe(1);
        await CheckPlanAsync(database, expectJson: false);
        await CheckPlanAsync(database, expectJson: true, repeatableRead: true);
        var limited = new SqlServerAqlExecutor(_ => database, new SqlServerAqlOptions { MaxResultBytes = 7 });
        (await limited.ExecuteAsync(Tenant, Parse(Query), new Dictionary<string, object?>(), null, null, CancellationToken.None))
            .ShouldBeOfType<AqlExecutionResult.NotSupported>();
    }

    [SqlServerFact]
    public async Task GivenHashCollisions_WhenComparingAnExactParameter_ThenOnlyTheFullLengthBinaryKeyMatches()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateAsync(snapshot: true);
        await NewEhrWithAsync(store, Tenant,
            Composition("boundary", Reading(140)),
            Composition("above", Reading(140.5)),
            Composition("other", Observation(Pulse, Event(null, Quantity("at0004", "other", 160)))),
            Composition("padded", Observation(Note, Event(null, Quantity("at0004", "other", 170)))));
        await TestSql.ExecuteAsync(database,
            """
            UPDATE other SET PathHash = target.PathHash,
                Path = CASE WHEN JSON_VALUE(other.Path, '$[1]') = @note THEN target.Path + N' ' ELSE other.Path END
            FROM dbo.NumericPath AS other JOIN dbo.NumericPath AS target ON target.TenantId = other.TenantId
            WHERE target.TenantId = 1 AND JSON_VALUE(target.Path, '$[1]') = @bp AND other.PathId <> target.PathId;
            """, ("@bp", BloodPressure), ("@note", Note));

        string aql = Query.Replace(">= 140", ">= $minimum", StringComparison.Ordinal);
        RowsOf(await QueryAsync(database, aql, new() { ["minimum"] = 140.000000000000000001m })).ShouldBe([[1L]]);
        RowsOf(await QueryAsync(database, aql, new() { ["minimum"] = 140m })).ShouldBe([[2L]]);
    }

    [SqlServerFact]
    public async Task GivenOneUnsupportedWitnessAmongMatches_WhenCounting_ThenJsonRefusalIsPreserved()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateAsync(snapshot: true);
        await NewEhrWithAsync(store, Tenant, Composition("marker", Reading(1e30, 160), Reading(170)));

        string refusal = (await ControlAsync(database)).ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason;
        refusal.ShouldContain("exactly");
        (await QueryAsync(database, Query)).ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldBe(refusal);
    }

    [SqlServerFact]
    public async Task GivenIncompleteLiveCoverage_WhenCounting_ThenTheJsonBranchRuns()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateAsync(snapshot: true);
        await NewEhrWithAsync(store, Tenant, Composition("gap", Reading(140)));
        await TestSql.ExecuteAsync(database, "UPDATE dbo.ObjectVersion SET NumericFactsComplete = 0 WHERE TenantId = 1;");
        RowsOf(await ControlAsync(database)).ShouldBe([[1L]]);
        RowsOf(await QueryAsync(database, Query)).ShouldBe([[1L]]);
        await CheckPlanAsync(database, expectJson: true);
    }

    [SqlServerFact]
    public async Task GivenLockingReadCommitted_WhenCounting_ThenTheOriginalJsonRunsWithoutATenantReaderLock()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateAsync(snapshot: false);
        await NewEhrWithAsync(store, Tenant, Composition("locking", Reading(140)));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var connection = new SqlConnection(database);
        await connection.OpenAsync(timeout.Token);
        await using var writer = (SqlTransaction)await connection.BeginTransactionAsync(timeout.Token);
        await SqlTenantWriteLock.AcquireAsync(writer, Tenant, timeout.Token);
        using var recorder = SqlCommandRecorder.Start(database);
        RowsOf(await ExecuteAsync(database, timeout.Token)).ShouldBe([[1L]]);
        recorder.Commands[^1].Text.ShouldStartWith("SELECT COUNT_BIG(*) FROM dbo.Ehr");
        recorder.Commands.ShouldNotContain(c => c.Text.Contains("dbo.NumericFact", StringComparison.Ordinal));
        await writer.RollbackAsync(timeout.Token);
        await CheckPlanAsync(database, expectJson: true);
        await NewEhrWithAsync(store, Tenant, Composition("new", Reading(150)));
        RowsOf(await ExecuteAsync(database, timeout.Token)).ShouldBe([[2L]]);
    }

    // On Azure SQL Database, DB_ID() in a user database need not equal that database's database_id in sys.databases, so
    // both RCSI probes find the current database by name (as SchemaDeployer does) and run without a database_id compare.
    [SqlServerTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenSnapshotSetting_WhenCounting_ThenTheCapabilityProbeFindsTheCurrentDatabaseByName(bool snapshot)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateAsync(snapshot);
        await NewEhrWithAsync(store, Tenant, Composition("probe", Reading(140)));
        using var recorder = SqlCommandRecorder.Start(database);

        RowsOf(await ExecuteAsync(database, CancellationToken.None)).ShouldBe([[1L]]);

        string probe = recorder.Commands.Select(c => c.Text).First(t => t.Contains("sys.databases", StringComparison.Ordinal));
        probe.ShouldBe(AqlSqlCompiler.SnapshotCapability);
        probe.ShouldContain("db.name = DB_NAME()");
        probe.ShouldNotContain("DB_ID");
        probe.ShouldNotContain("database_id");
        recorder.Commands.Any(c => c.Text.Contains("dbo.NumericFact", StringComparison.Ordinal)).ShouldBe(snapshot);
    }

    [SqlServerTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenSnapshotSetting_WhenReadingRcsi_ThenTheDiagnosticFindsTheCurrentDatabaseByName(bool snapshot)
    {
        (string database, _) = await CreateAsync(snapshot);
        using var recorder = SqlCommandRecorder.Start(database);

        (await SqlServerAqlExecutor.ReadRcsiAsync(database, CancellationToken.None)).ShouldBe(snapshot);

        string text = recorder.Commands.Single().Text;
        text.ShouldContain("name = DB_NAME()");
        text.ShouldNotContain("DB_ID");
        text.ShouldNotContain("database_id");
    }

    [SqlServerFact]
    public async Task GivenSnapshotReads_WhenFirstPathThenMarkerCommit_ThenReadersSeeOnlyCommittedVersions()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateAsync(snapshot: true);
        Guid ehr = await NewEhrWithAsync(store, Tenant, Composition("seed"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var writer = new SqlConnection(database);
        await writer.OpenAsync(timeout.Token);
        await StageAsync(database, writer, ehr, Document("150"), 0L, timeout.Token);
        RowsOf(await ExecuteAsync(database, timeout.Token)).ShouldBe([[1L]]);
        await StageAsync(database, writer, ehr, Document("1e30"), 1L, timeout.Token);
        (await ExecuteAsync(database, timeout.Token)).ShouldBeOfType<AqlExecutionResult.NotSupported>();
    }

    [SqlServerTheory]
    [InlineData("COMPOSITION", "OBSERVATION ", false, 1L)]
    [InlineData("COM POSITION", "OBSERVATION", false, 0L)]
    [InlineData("COMPOSITION", "OBSERVATION", true, 2L)]
    public async Task GivenLegacyRmSpellingsOrExtraAncestors_WhenCounting_ThenTheNodeBindingsWin(
        string root, string anchor, bool nested, long expected)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateAsync(snapshot: true);
        Guid ehr = await NewEhrWithAsync(store, Tenant, Composition("seed"));
        string json = Document("150").Replace("COMPOSITION", root, StringComparison.Ordinal)
            .Replace("\"OBSERVATION\"", "\"" + anchor + "\"", StringComparison.Ordinal);
        if (nested)
        {
            json = """{"_type":"COMPOSITION","content":[""" + json + "]}";
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var writer = new SqlConnection(database);
        await writer.OpenAsync(timeout.Token);
        await StageAsync(database, writer, ehr, json, 0L, timeout.Token);
        RowsOf(await ControlAsync(database)).ShouldBe([[expected]]);
        RowsOf(await ExecuteAsync(database, timeout.Token)).ShouldBe([[expected]]);
    }

    private static Observation Reading(params double[] values) =>
        Observation(BloodPressure, [.. values.Select(value => Event(null, Quantity("at0004", "Systolic", value)))]);

    private async Task<(string Database, SqlServerOpenEhrStore Store)> CreateAsync(bool snapshot)
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await TestSql.ExecuteAsync(database, snapshot
            ? "ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON;"
            : "ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT OFF;");
        await SchemaDeployer.DeployAsync(database, CancellationToken.None);
        return (database, new SqlServerOpenEhrStore(_ => database));
    }

    private static Task<AqlExecutionResult> ExecuteAsync(string database, CancellationToken cancellationToken) =>
        new SqlServerAqlExecutor(_ => database).ExecuteAsync(Tenant, Parse(Query), new Dictionary<string, object?>(), null, null, cancellationToken);

    private static Task<AqlExecutionResult> ControlAsync(string database) =>
        new SqlServerAqlExecutor(_ => database, null, jsonOnly: true)
            .ExecuteAsync(Tenant, Parse(Query), new Dictionary<string, object?>(), null, null, CancellationToken.None);

    private static string Document(string magnitude) =>
        $$$"""
        {"_type":"COMPOSITION","content":[{"_type":"OBSERVATION","archetype_node_id":"{{{BloodPressure}}}",
        "data":{"_type":"HISTORY","archetype_node_id":"at0001","events":[{"_type":"POINT_EVENT","archetype_node_id":"at0006",
        "data":{"_type":"ITEM_TREE","archetype_node_id":"at0003","items":[{"_type":"ELEMENT","archetype_node_id":"at0004",
        "value":{"_type":"DV_QUANTITY","magnitude":{{{magnitude}}}}}]}}]}}]}
        """;

    // Hold the same transaction and tenant lock as the store across the dictionary, node, fact and coverage writes.
    private static async Task StageAsync(string database, SqlConnection writer, Guid ehr, string json, long before, CancellationToken cancellationToken)
    {
        var uid = Guid.NewGuid();
        await using var transaction = (SqlTransaction)await writer.BeginTransactionAsync(cancellationToken);
        await SqlTenantWriteLock.AcquireAsync(transaction, Tenant, cancellationToken);
        await using var command = new SqlCommand(
            """
            DECLARE @contribution uniqueidentifier = NEWID();
            INSERT dbo.VersionedObject VALUES (1, @ehr, @uid, 1, SYSUTCDATETIME());
            INSERT dbo.Contribution VALUES (1, @ehr, @contribution, N'{}', SYSUTCDATETIME());
            INSERT dbo.ObjectVersion (TenantId,EhrId,ObjectUid,TrunkVersion,VersionUid,ContributionUid,ContributionOrdinal,
                                      AuditJson,LifecycleState,TimeCommitted,DataJson,IsLatest)
            VALUES (1, @ehr, @uid, 1, CONVERT(nvarchar(36), @uid), @contribution, 0, N'{}', '532', SYSUTCDATETIME(), @json, 1);
            """, writer, transaction);
        command.Parameters.AddWithValue("@ehr", ehr);
        command.Parameters.AddWithValue("@uid", uid);
        command.Parameters.AddWithValue("@json", json);
        await command.ExecuteNonQueryAsync(cancellationToken);
        await SqlCompositionNodeIndex.InsertAsync(writer, transaction, Tenant, ehr, uid, 1, json, cancellationToken);
        RowsOf(await ExecuteAsync(database, cancellationToken)).ShouldBe([[before]]);
        await transaction.CommitAsync(cancellationToken);
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Only compiler-generated parameterized SQL.")]
    private async Task CheckPlanAsync(string database, bool expectJson, bool repeatableRead = false)
    {
        CompiledAqlQuery compiled = AqlSqlCompiler.Compile(Parse(Query), new Dictionary<string, object?>(), 1, 0, 1001);
        await using var connection = new SqlConnection(new SqlConnectionStringBuilder(database) { Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        await using var statistics = new SqlCommand(repeatableRead
            ? "SET TRANSACTION ISOLATION LEVEL REPEATABLE READ; SET STATISTICS XML ON;"
            : "SET STATISTICS XML ON;", connection);
        await statistics.ExecuteNonQueryAsync();
        await using var command = new SqlCommand(compiled.Sql, connection);
        command.Parameters.AddRange([.. compiled.Parameters]);
        await using SqlDataReader reader = await command.ExecuteReaderAsync();
        (await reader.NextResultAsync()).ShouldBeTrue();
        (await reader.ReadAsync()).ShouldBeTrue();
        XDocument plan = XDocument.Parse(reader.GetString(0));
        XNamespace ns = "http://schemas.microsoft.com/sqlserver/2004/07/showplan";
        long Executions(string name, Func<XElement, bool> matches)
        {
            XElement[] ops = [.. plan.Descendants(ns + "Object").Where(matches).Select(o => o.Ancestors(ns + "RelOp").First())];
            ops.ShouldNotBeEmpty(name);
            XElement[] counters = [.. ops.SelectMany(op => op.Elements(ns + "RunTimeInformation").Elements(ns + "RunTimeCountersPerThread"))];
            counters.Length.ShouldBeGreaterThanOrEqualTo(ops.Length);
            long executions = counters.Sum(c => (long)c.Attribute("ActualExecutions")!);
            long read = counters.Sum(c => (long?)c.Attribute("ActualRowsRead") ?? (long)c.Attribute("ActualRows")!);
            output.WriteLine($"{name}: {ops.Length} operators, {executions} executions, {read} rows read.");
            return executions;
        }

        (Executions("JSON nodes", o => (string?)o.Attribute("Table") == "[Node]" && (string?)o.Attribute("Alias") != "[shape]") > 0)
            .ShouldBe(expectJson);
        (Executions("OPENJSON", o => ((string?)o.Attribute("Table"))?.Contains("OPENJSON", StringComparison.OrdinalIgnoreCase) == true) > 0)
            .ShouldBe(expectJson);
        if (!expectJson)
        {
            Executions("Structural check", o => (string?)o.Attribute("Alias") == "[shape]").ShouldBeGreaterThan(0);
            Executions("Matching facts", o => (string?)o.Attribute("Alias") == "[f]").ShouldBeGreaterThan(0);
        }
    }
}
