// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using Ignixa.OpenEhr.Domain;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// A unique database holding <see cref="AqlBenchmarkModel.Compositions"/> synthetic compositions, loaded set-based from a
/// template the real store wrote (see <see cref="AqlBenchmarkSql"/>). The database belongs to the
/// <see cref="SqlServerTestDatabases"/> fixture, which drops it on disposal. The load is not transactional: a failure leaves a
/// partial database that the fixture still drops.
/// </summary>
/// <param name="Database">A connection string that targets the loaded database.</param>
/// <param name="TemplateFacts">Production occurrence identities, with paths rather than database-local IDs.</param>
internal sealed record AqlBenchmarkDataset(string Database, string TemplateFacts)
{
    private const int BatchEhrs = 1000;
    private const int CommandTimeoutSeconds = 3600;

    private const string SentinelTime1 = "1901-01-01T01:01:01Z";
    private const string SentinelTime2 = "1902-02-02T02:02:02Z";
    private const string SentinelSystolic1 = "7777701.5";
    private const string SentinelDiastolic1 = "7777702.5";
    private const string SentinelSystolic2 = "7777703.5";
    private const string SentinelDiastolic2 = "7777704.5";

    private static readonly Guid TemplateCompositionUid = new("0badc0de-0000-4000-8000-000000000001");

    /// <summary>The loaded row counts of tenant <see cref="AqlBenchmarkModel.TenantId"/>.</summary>
    public sealed record Counts(long Ehrs, long LiveCompositions, long QueryableEhrs, long Nodes);

    public sealed record FactCounts(long Covered, long Facts, long Markers, long MatchingNodes, long Systolic, long Hits, long Anchors);

    private sealed record TemplateVersion(Guid ObjectUid, string VersionUid, string AuditJson, string Lifecycle, string DataJson, string ContributionAuditJson);

    /// <summary>Creates the database, deploys the schema, and loads every composition.</summary>
    public static async Task<AqlBenchmarkDataset> CreateAsync(SqlServerTestDatabases databases, Action<string> log, CancellationToken cancellationToken,
        int ehrs = AqlBenchmarkModel.Ehrs, AqlBenchmarkSeed? seed = null)
    {
        (SqlParameter[] templateParameters, string templateFacts) = await ReadTemplateAsync(databases, cancellationToken);
        using JsonDocument template = JsonDocument.Parse((string)templateParameters.Single(p => p.ParameterName == "@nodes").Value);
        template.RootElement.GetArrayLength().ShouldBe(11);

        log(FormattableString.Invariant($"seed schema=4 tenant={AqlBenchmarkModel.TenantId} EHRs={ehrs} compositions/EHR={AqlBenchmarkModel.CompositionsPerEhr} batch EHRs={BatchEhrs} epoch=2026-01-01T00:00:00Z systolic threshold={AqlBenchmarkModel.SystolicThreshold}"));
        string database;
        if (seed?.ExpectedHash is { } hash)
        {
            log($"checking and restoring pinned v4 SHA256={hash}");
            database = await databases.RestoreSeedAsync(seed, cancellationToken);
        }
        else
        {
            seed?.RequireEmptyDirectory();
            database = await databases.CreateEmptyDatabaseAsync(cancellationToken);
            await TestSql.ExecuteAsync(database, "ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON;");
            await SchemaDeployer.DeployAsync(database, 4, cancellationToken);
        }

        bool snapshot = await TestSql.ScalarAsync<bool>(database, "SELECT is_read_committed_snapshot_on FROM sys.databases WHERE database_id = DB_ID();");
        log($"READ_COMMITTED_SNAPSHOT={(snapshot ? "ON" : "OFF")}");
        snapshot.ShouldBeTrue();
        if (seed?.ExpectedHash is null)
        {
            await LoadAsync(database, templateParameters, ehrs, log, cancellationToken);
        }

        var dataset = new AqlBenchmarkDataset(database, templateFacts);
        log("v4 server: " + await dataset.DescribeServerAsync(cancellationToken));
        if (seed is not null)
        {
            await dataset.VerifySeedAsync(ehrs, log, cancellationToken);
            if (seed.ExpectedHash is null)
            {
                await seed.SaveAsync(database, log, cancellationToken);
            }
        }

        await UpgradeAsync(database, log, cancellationToken);
        await using var connection = new SqlConnection(database);
        await connection.OpenAsync(cancellationToken);
        await ExecuteAsync(connection, """
            UPDATE STATISTICS dbo.ObjectVersion;
            UPDATE STATISTICS dbo.NumericPath;
            UPDATE STATISTICS dbo.NumericFact;
            CHECKPOINT;
            ALTER DATABASE SCOPED CONFIGURATION SET LAST_QUERY_PLAN_STATS = ON;
            """, [], cancellationToken);
        return dataset;
    }

    /// <summary>
    /// Opens the database <paramref name="database"/> targets and loads it at the current schema, so no upgrade backfills it. Each
    /// batch commits with its progress, so a later call continues an interrupted load. The caller owns the database.
    /// </summary>
    public static async Task<AqlBenchmarkDataset> ResumeCurrentAsync(SqlServerTestDatabases databases, string database, Action<string> log,
        CancellationToken cancellationToken, int ehrs = AqlBenchmarkModel.Ehrs)
    {
        (SqlParameter[] templateParameters, string templateFacts) = await ReadTemplateAsync(databases, cancellationToken);
        await TestSql.ExecuteAsync(database, "IF (SELECT is_read_committed_snapshot_on FROM sys.databases WHERE database_id = DB_ID()) = 0 ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON;");
        await SchemaDeployer.DeployAsync(database, cancellationToken);

        await using var connection = new SqlConnection(database);
        await connection.OpenAsync(cancellationToken);
        await ExecuteAsync(connection, AqlBenchmarkSql.SetRecoverySimple, [], cancellationToken);
        await ExecuteAsync(connection, AqlBenchmarkSql.PrepareCurrentLoad, [], cancellationToken);
        long total = (long)ehrs * AqlBenchmarkModel.CompositionsPerEhr;
        (long next, long elapsed) = await ProgressAsync();
        log(FormattableString.Invariant($"current-schema load: schema={SchemaDeployer.LatestVersion} tenant={AqlBenchmarkModel.TenantId} EHRs={ehrs} compositions/EHR={AqlBenchmarkModel.CompositionsPerEhr} batch EHRs={BatchEhrs}; {next} of {total} compositions already loaded in {TimeSpan.FromMilliseconds(elapsed)}"));
        if (next < total)
        {
            await ExecuteAsync(connection, AqlBenchmarkSql.CreateTemporaryTables, [], cancellationToken);
            await ExecuteAsync(connection, AqlBenchmarkSql.LoadTemplate, templateParameters, cancellationToken);
            await ExecuteAsync(connection, AqlBenchmarkSql.LoadFactTemplate,
                [Text("@templateFacts", templateFacts), Parameter("@tenantId", SqlDbType.Int, AqlBenchmarkModel.TenantId)], cancellationToken);
            await InsertBatchesAsync(connection, AqlBenchmarkSql.InsertCurrentBatch, next, total, log, cancellationToken);
            var statistics = Stopwatch.StartNew();
            await ExecuteAsync(connection, AqlBenchmarkSql.Finish, [], cancellationToken);
            (_, elapsed) = await ProgressAsync();
            log(FormattableString.Invariant($"current-schema load: {total} compositions in {TimeSpan.FromMilliseconds(elapsed)} of batch time over every attempt, then statistics in {statistics.Elapsed}"));
        }

        await ExecuteAsync(connection, AqlBenchmarkSql.FinishCurrent, [], cancellationToken);
        return new AqlBenchmarkDataset(database, templateFacts);

        async Task<(long Next, long Elapsed)> ProgressAsync() =>
            (await QueryAsync(database, AqlBenchmarkSql.LoadProgress, r => (r.GetInt64(0), r.GetInt64(1)), cancellationToken)).Single();
    }

    private async Task VerifySeedAsync(int ehrs, Action<string> log, CancellationToken cancellationToken)
    {
        await AqlBenchmarkSeed.VerifySchemaAsync(Database);
        log("v4 schema verified: no numeric tables or coverage column; SIMPLE recovery, compatibility 160, RCSI ON");
        long total = (long)ehrs * AqlBenchmarkModel.CompositionsPerEhr;
        Counts counts = await CountAsync(cancellationToken);
        counts.ShouldBe(new Counts(ehrs, total, ehrs, 11 * total));
        log($"v4 verified: {counts}");
        string path = "/content[" + AqlTestData.BloodPressure + "]/" + AqlTestData.ItemPath("at0004");
        (long events, long anchors) = await CountHypertensiveAsync(path, cancellationToken);
        (events, anchors).ShouldBe(AqlBenchmarkModel.ExpectedHypertensive(total));
        log(FormattableString.Invariant($"v4 Node reference verified: hits={events} anchors={anchors}"));
        var executor = new SqlServerAqlExecutor(_ => Database, new SqlServerAqlOptions { CommandTimeout = TimeSpan.FromMinutes(5) });
        var result = await executor.ExecuteAsync(new TenantId(AqlBenchmarkModel.TenantId),
            AqlTestData.Parse("SELECT COUNT(*) FROM EHR e CONTAINS COMPOSITION c"), new Dictionary<string, object?>(), null, null, cancellationToken);
        AqlTestData.RowsOf(result).ShouldBe([[total]]);
        log(FormattableString.Invariant($"v4 AQL visibility verified: {total}"));
    }

    private static async Task LoadAsync(string database, SqlParameter[] templateParameters, int ehrs, Action<string> log, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(database);
        await connection.OpenAsync(cancellationToken);
        await ExecuteAsync(connection, AqlBenchmarkSql.SetRecoverySimple, [], cancellationToken);
        await ExecuteAsync(connection, AqlBenchmarkSql.CreateTemporaryTables, [], cancellationToken);
        await ExecuteAsync(connection, AqlBenchmarkSql.LoadTemplate, templateParameters, cancellationToken);

        var timer = Stopwatch.StartNew();
        long total = (long)ehrs * AqlBenchmarkModel.CompositionsPerEhr;
        await InsertBatchesAsync(connection, AqlBenchmarkSql.InsertBatch, 0, total, log, cancellationToken);
        await ExecuteAsync(connection, AqlBenchmarkSql.Finish, [], cancellationToken);
        timer.Stop();
        log(FormattableString.Invariant($"v4 bulk load and statistics: {total} compositions in {timer.Elapsed}"));
    }

    private static async Task InsertBatchesAsync(SqlConnection connection, string insertBatch, long from, long total, Action<string> log, CancellationToken cancellationToken)
    {
        var timer = Stopwatch.StartNew();
        const int BatchCompositions = BatchEhrs * AqlBenchmarkModel.CompositionsPerEhr;
        for (long first = from; first < total; first += BatchCompositions)
        {
            long loaded = Math.Min(first + BatchCompositions, total);
            await ExecuteAsync(
                connection,
                insertBatch,
                [
                    Parameter("@tenantId", SqlDbType.Int, AqlBenchmarkModel.TenantId),
                    Parameter("@fromN", SqlDbType.BigInt, first),
                    Parameter("@toN", SqlDbType.BigInt, loaded),
                    new SqlParameter("@baseTime", SqlDbType.DateTime2) { Scale = 7, Value = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) },
                    Text("@sentinelTime1", SentinelTime1),
                    Text("@sentinelTime2", SentinelTime2),
                    Text("@sentinelSystolic1", SentinelSystolic1),
                    Text("@sentinelDiastolic1", SentinelDiastolic1),
                    Text("@sentinelSystolic2", SentinelSystolic2),
                    Text("@sentinelDiastolic2", SentinelDiastolic2),
                ],
                cancellationToken);
            if (loaded % 100_000 == 0)
            {
                log(string.Create(CultureInfo.InvariantCulture, $"loaded {loaded:N0} of {total:N0} compositions after {timer.Elapsed:hh\\:mm\\:ss}"));
            }
        }
    }

    private static async Task UpgradeAsync(string database, Action<string> log, CancellationToken cancellationToken)
    {
        var usage = new AqlBenchmarkLog(log);
        await usage.SampleAsync(database);
        long? before = await ReadLogSizeAsync(database, log);
        log(FormattableString.Invariant($"starting atomic v5 deployment; allocated log bytes={before}"));
        using var stop = new CancellationTokenSource();
        Task sampling = usage.ObserveAsync(database, stop.Token);
        var deployment = Stopwatch.StartNew();
        bool committed = false;
        try
        {
            await SchemaDeployer.DeployAsync(database, 5, cancellationToken);
            committed = true;
        }
        finally
        {
            deployment.Stop();
            // Join the sole report writer before adding the outcome. No probe wait is inside the timing.
            await stop.CancelAsync();
            await sampling;
            log(FormattableString.Invariant($"atomic v5 deployment committed={committed}; wall={deployment.Elapsed}"));
            log(usage.Summary);
            long? after = await ReadLogSizeAsync(database, log);
            if (before.HasValue && after.HasValue)
            {
                log(FormattableString.Invariant($"allocated log bytes after={after}; growth={after - before}"));
            }
        }

        // The store and the compiler need the current schema, whatever is measured next.
        var rest = Stopwatch.StartNew();
        await SchemaDeployer.DeployAsync(database, cancellationToken);
        log(FormattableString.Invariant($"deployment from v5 to v{SchemaDeployer.LatestVersion}; wall={rest.Elapsed}"));
    }

    private static async Task<long?> ReadLogSizeAsync(string database, Action<string> log)
    {
        try
        {
            return await TestSql.ScalarAsync<long>(database, AqlBenchmarkSql.LogSize);
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException or InvalidCastException)
        {
            string reason = ex is SqlException sql ? $"SQL {sql.Number}" : ex.GetType().Name;
            log($"allocated log size unavailable ({reason})");
            return null;
        }
    }

    public async Task<FactCounts> CountFactsAsync(string systolicPath, CancellationToken cancellationToken) =>
        (await QueryAsync(Database, AqlBenchmarkSql.FactReference,
            r => new FactCounts(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4), r.GetInt64(5), r.GetInt64(6)),
            cancellationToken, Text("@templateFacts", TemplateFacts), Text("@systolicPath", systolicPath),
            Parameter("@threshold", SqlDbType.Int, AqlBenchmarkModel.SystolicThreshold),
            Parameter("@tenantId", SqlDbType.Int, AqlBenchmarkModel.TenantId))).Single();

    public async Task<Counts> CountAsync(CancellationToken cancellationToken) =>
        (await QueryAsync(
            Database,
            AqlBenchmarkSql.FixtureCounts,
            r => new Counts(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetInt64(3)),
            cancellationToken,
            Parameter("@tenantId", SqlDbType.Int, AqlBenchmarkModel.TenantId))).Single();

    /// <summary>Counts, in the loaded rows and without the AQL compiler, the systolic elements at or above the threshold and their live compositions.</summary>
    public async Task<(long Events, long Compositions)> CountHypertensiveAsync(string systolicPath, CancellationToken cancellationToken) =>
        (await QueryAsync(
            Database,
            AqlBenchmarkSql.HypertensiveReference,
            r => (r.GetInt64(0), r.GetInt64(1)),
            cancellationToken,
            Parameter("@tenantId", SqlDbType.Int, AqlBenchmarkModel.TenantId),
            Text("@systolicPath", systolicPath),
            Parameter("@threshold", SqlDbType.Int, AqlBenchmarkModel.SystolicThreshold))).Single();

    public Task<IReadOnlyList<Guid>> SampleEhrIdsAsync(int stride, CancellationToken cancellationToken) =>
        QueryAsync(
            Database,
            AqlBenchmarkSql.SampleEhrIds,
            r => r.GetGuid(0),
            cancellationToken,
            Parameter("@tenantId", SqlDbType.Int, AqlBenchmarkModel.TenantId),
            Parameter("@stride", SqlDbType.Int, stride));

    /// <summary>A one-line description of the server and database, or why it could not be read.</summary>
    public async Task<string> DescribeServerAsync(CancellationToken cancellationToken)
    {
        try
        {
            return (await QueryAsync(
                Database,
                AqlBenchmarkSql.ServerFacts,
                r => string.Create(
                    CultureInfo.InvariantCulture,
                    $"{r.GetString(0).ReplaceLineEndings(" ")} | compatibility level {r.GetByte(1)} | {r.GetInt32(2)} logical CPUs | {r.GetInt64(3)} MB physical memory | max server memory {r.GetInt64(4)} MB | data files {r.GetInt64(5)} MB"),
                cancellationToken)).Single();
        }
        catch (SqlException ex)
        {
            return "server facts unavailable: " + ex.Message;
        }
    }

    private static async Task<(SqlParameter[] Parameters, string Facts)> ReadTemplateAsync(SqlServerTestDatabases databases, CancellationToken cancellationToken)
    {
        (string database, SqlServerOpenEhrStore store) = await AqlTestData.CreateStoreAsync(databases);
        var tenant = new TenantId(AqlBenchmarkModel.TenantId);
        var ehrId = Guid.NewGuid();
        await AqlTestData.NewEhrAsync(store, tenant, ehrId);
        await AqlTestData.CommitAsync(
            store,
            tenant,
            ehrId,
            TemplateCompositionUid,
            AqlTestData.Composition(
                "Benchmark composition",
                AqlTestData.BloodPressureObservation(
                    (SentinelTime1, Number(SentinelSystolic1), Number(SentinelDiastolic1)),
                    (SentinelTime2, Number(SentinelSystolic2), Number(SentinelDiastolic2)))));

        (string systemId, Guid statusUid) = (await QueryAsync(
            database,
            AqlBenchmarkSql.TemplateEhr,
            r => (r.GetString(0), r.GetGuid(1)),
            cancellationToken,
            Parameter("@tenantId", SqlDbType.Int, AqlBenchmarkModel.TenantId),
            Parameter("@ehrId", SqlDbType.UniqueIdentifier, ehrId))).Single();
        IReadOnlyList<TemplateVersion> versions = await QueryAsync(
            database,
            AqlBenchmarkSql.TemplateVersions,
            r => new TemplateVersion(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5)),
            cancellationToken,
            Parameter("@tenantId", SqlDbType.Int, AqlBenchmarkModel.TenantId),
            Parameter("@ehrId", SqlDbType.UniqueIdentifier, ehrId));
        TemplateVersion composition = versions.Single(v => v.ObjectUid == TemplateCompositionUid);
        TemplateVersion status = versions.Single(v => v.ObjectUid == statusUid);
        string nodes = (await QueryAsync(
            database,
            AqlBenchmarkSql.TemplateNodes,
            r => r.GetString(0),
            cancellationToken,
            Parameter("@tenantId", SqlDbType.Int, AqlBenchmarkModel.TenantId),
            Parameter("@compositionUid", SqlDbType.UniqueIdentifier, TemplateCompositionUid))).Single();

        string compositionUidText = TemplateCompositionUid.ToString("D");
        string statusUidText = statusUid.ToString("D");
        foreach (string sentinel in new[] { SentinelTime1, SentinelTime2, SentinelSystolic1, SentinelDiastolic1, SentinelSystolic2, SentinelDiastolic2 })
        {
            RequireOnce(composition.DataJson, sentinel, "the template composition");
        }

        RequireOccurs(composition.DataJson, compositionUidText, "the template composition");
        RequireOccurs(composition.VersionUid, compositionUidText, "the template composition's version id");
        RequireOccurs(status.DataJson, statusUidText, "the template EHR_STATUS");
        RequireOccurs(status.VersionUid, statusUidText, "the template EHR_STATUS's version id");

        string facts = await TestSql.ScalarAsync<string>(database, AqlBenchmarkSql.TemplateFacts,
            ("@tenantId", AqlBenchmarkModel.TenantId), ("@compositionUid", TemplateCompositionUid));
        return (
        [
            Text("@systemId", systemId),
            Text("@compositionUidText", compositionUidText),
            Text("@compositionVersionUid", composition.VersionUid),
            Text("@compositionAuditJson", composition.AuditJson),
            Text("@compositionLifecycle", composition.Lifecycle),
            Text("@compositionDataJson", composition.DataJson),
            Text("@compositionContributionAuditJson", composition.ContributionAuditJson),
            Text("@statusUidText", statusUidText),
            Text("@statusVersionUid", status.VersionUid),
            Text("@statusAuditJson", status.AuditJson),
            Text("@statusLifecycle", status.Lifecycle),
            Text("@statusDataJson", status.DataJson),
            Text("@statusContributionAuditJson", status.ContributionAuditJson),
            Text("@nodes", nodes),
        ], facts);
    }

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    private static void RequireOnce(string json, string sentinel, string what)
    {
        int count = Occurrences(json, sentinel);
        if (count != 1)
        {
            throw new InvalidOperationException($"Expected sentinel {sentinel} exactly once in {what}, found {count}; the store's JSON shape has changed.");
        }
    }

    private static void RequireOccurs(string json, string text, string what)
    {
        if (Occurrences(json, text) == 0)
        {
            throw new InvalidOperationException($"Expected {text} in {what}; the store's JSON shape has changed.");
        }
    }

    private static int Occurrences(string haystack, string needle)
    {
        int count = 0;
        for (int at = haystack.IndexOf(needle, StringComparison.Ordinal); at >= 0; at = haystack.IndexOf(needle, at + needle.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private static SqlParameter Text(string name, string value) =>
        new(name, SqlDbType.NVarChar, -1) { Value = value };

    private static SqlParameter Parameter(string name, SqlDbType type, object value) =>
        new(name, type) { Value = value };

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Benchmark-only; every caller passes constant SQL and binds values as parameters.")]
    private static async Task ExecuteAsync(SqlConnection connection, string sql, SqlParameter[] parameters, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = CommandTimeoutSeconds };
        command.Parameters.AddRange(parameters);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Benchmark-only; every caller passes constant SQL and binds values as parameters.")]
    private static async Task<IReadOnlyList<T>> QueryAsync<T>(
        string database, string sql, Func<SqlDataReader, T> map, CancellationToken cancellationToken, params SqlParameter[] parameters)
    {
        await using var connection = new SqlConnection(database);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = CommandTimeoutSeconds };
        command.Parameters.AddRange(parameters);
        await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        List<T> rows = [];
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(map(reader));
        }

        return rows;
    }
}
