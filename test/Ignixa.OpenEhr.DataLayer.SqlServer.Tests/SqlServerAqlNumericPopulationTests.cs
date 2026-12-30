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

    // Every state in which the facts may not, or need not, answer. The counts are literal for the first comparison and
    // equal the JSON statement's for all of them; the route shows which statement answered.
    [SqlServerTheory]
    [InlineData("clean", true)]
    [InlineData("superseded and broken", true)]
    [InlineData("deleted and broken", true)]
    [InlineData("other tenant broken", true)]
    [InlineData("statuses of an earlier release", true)]
    [InlineData("path listed twice", false)]
    [InlineData("untrusted", false)]
    [InlineData("unsupported number", false)]
    [InlineData("root is not COMPOSITION", false)]
    [InlineData("nested COMPOSITION", false)]
    [InlineData("padded OBSERVATION", false)]
    public async Task GivenAnyVisibilityOrStructure_WhenCounting_ThenTheAnswerIsTheJsonStatements(string state, bool fromFacts)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateAsync(snapshot: true);
        Guid ehr = await NewEhrWithAsync(store, Tenant,
            Composition("siblings", Reading(140, 151), Section("nested", Reading(139, 150), Reading(139))),
            Composition("different path", Observation(BloodPressure, Event(null, Quantity("at0005", "other", 199)))));
        var changed = Guid.NewGuid();
        await CommitAsync(store, Tenant, ehr, changed, Composition("old", Reading(190)));
        var deleted = Guid.NewGuid();
        await CommitAsync(store, Tenant, ehr, deleted, Composition("deleted", Reading(170)));
        var never = Guid.NewGuid();
        await NewEhrAsync(store, Tenant, never, isQueryable: false);
        await CommitAsync(store, Tenant, never, Guid.NewGuid(), Composition("hidden", Reading(150)));
        await SetQueryableAsync(database, store, await NewEhrWithAsync(store, Tenant, Composition("hidden later", Reading(170))), 2, false);
        Guid again = await NewEhrWithAsync(store, Tenant, Composition("back", Reading(145)));
        await SetQueryableAsync(database, store, again, 2, false);
        await SetQueryableAsync(database, store, again, 3, true);
        var other = new TenantId(2);
        await NewEhrAsync(store, other, ehr);
        var foreign = Guid.NewGuid();
        await CommitAsync(store, other, ehr, foreign, Composition("other tenant", Reading(180)));
        var target = Guid.NewGuid();
        await CommitAsync(store, Tenant, ehr, target, Composition("target", Section("s", Reading(160)), Reading(120)));

        // The version is broken before it is superseded or deleted, as a stored one would be.
        await (state switch
        {
            "clean" => Task.CompletedTask,
            "superseded and broken" => BreakAsync(database, changed, "Ordinal = 0", "COM POSITION"),
            "deleted and broken" => BreakAsync(database, deleted, "RmType = N'OBSERVATION'", "COMPOSITION"),
            "other tenant broken" => BreakAsync(database, foreign, "Ordinal = 0", "COM POSITION"),
            "statuses of an earlier release" => TestSql.ExecuteAsync(database, "UPDATE dbo.ObjectVersion SET NumericFactsTrusted = 0 WHERE NumericFactsComplete = 0;"),
            "path listed twice" => TestSql.ExecuteAsync(
                database,
                """
                INSERT INTO dbo.NumericPath (TenantId, Path, PathHash) SELECT TenantId, Path, PathHash FROM dbo.NumericPath WHERE TenantId = 1;
                UPDATE f SET PathId = twin.PathId
                FROM dbo.NumericFact AS f
                JOIN dbo.NumericPath AS p ON p.TenantId = f.TenantId AND p.PathId = f.PathId
                JOIN dbo.NumericPath AS twin ON twin.TenantId = p.TenantId AND twin.Path = p.Path AND twin.PathId > p.PathId
                WHERE f.ObjectUid = @uid;
                """,
                ("@uid", target)),
            "untrusted" => TestSql.ExecuteAsync(
                database,
                """
                UPDATE dbo.ObjectVersion SET NumericFactsComplete = 0, NumericFactsTrusted = 0 WHERE ObjectUid = @uid;
                DELETE dbo.NumericFact WHERE ObjectUid = @uid;
                """,
                ("@uid", target)),
            "unsupported number" => CommitAsync(store, Tenant, ehr, Guid.NewGuid(), Composition("marker", Reading(1e30, 160))),
            "root is not COMPOSITION" => BreakAsync(database, target, "Ordinal = 0", "COM POSITION"),
            "nested COMPOSITION" => BreakAsync(database, target, "RmType = N'SECTION'", "COMPOSITION"),
            "padded OBSERVATION" => BreakAsync(database, target, "RmType = N'OBSERVATION'", "OBSERVATION "),
            _ => throw new ArgumentOutOfRangeException(nameof(state)),
        });
        await CommitAsync(store, Tenant, ehr, changed, Composition("new", Reading(130)), trunk: 2);
        await store.CommitAsync(Tenant, TestWrites.DeleteComposition(ehr, deleted, 2, TestRm.At(3)), null, CancellationToken.None);

        foreach (string comparison in new[] { ">= 140", "> 150", "< 140", "<= 139", "= 150", "!= 140", ">= 1000" })
        {
            string aql = Query.Replace(">= 140", comparison, StringComparison.Ordinal);
            AqlExecutionResult json = await ControlAsync(database, aql);
            AqlExecutionResult actual = await QueryAsync(database, aql);

            long? counted = await FactCountAsync(database, aql);
            counted.HasValue.ShouldBe(fromFacts, comparison);
            if (json is AqlExecutionResult.NotSupported refusal)
            {
                state.ShouldBe("unsupported number");
                actual.ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldBe(refusal.Reason);
                continue;
            }

            RowsOf(actual).ShouldBe(RowsOf(json), comparison);
            if (fromFacts)
            {
                RowsOf(actual).ShouldBe([[counted]], comparison);
            }
        }

        if (fromFacts)
        {
            // Two siblings, one nested in them, the EHR that is queryable again, and the target.
            RowsOf(await QueryAsync(database, Query)).ShouldBe([[4L]]);
        }
    }

    // What the capability check allows: only READ COMMITTED with row versioning gives each statement one snapshot.
    [SqlServerTheory]
    [InlineData(true, "READ COMMITTED", true)]
    [InlineData(true, "REPEATABLE READ", false)]
    [InlineData(true, "SERIALIZABLE", false)]
    [InlineData(true, "SNAPSHOT", false)]
    [InlineData(true, "READ UNCOMMITTED", false)]
    [InlineData(false, "READ COMMITTED", false)]
    [InlineData(false, "SERIALIZABLE", false)]
    public async Task GivenAnIsolationLevel_WhenRunningTheBatch_ThenOnlyRowVersionedReadCommittedCountsFacts(bool snapshot, string level, bool fromFacts)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateAsync(snapshot);
        await TestSql.ExecuteAsync(database, "ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION ON;");
        await NewEhrWithAsync(store, Tenant, Composition("a", Reading(140)), Composition("b", Reading(150)));

        (await FactCountAsync(database, Query, level)).ShouldBe(fromFacts ? 2L : null);
        (await BatchAsync(database, Compile(Query).Sql, level)).ShouldBe(2L);
    }

    // The batch is held between its statements while one contribution hides an EHR's match, another EHR gains two and an
    // untrusted version arrives. The answer is the state before or after all of them, never a mixture.
    [SqlServerTheory]
    [InlineData(true, 1L)]
    [InlineData(false, 3L)]
    public async Task GivenACommitBetweenTheStatements_WhenCounting_ThenTheAnswerIsOneMomentsOwn(bool trusted, long expected)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateAsync(snapshot: true);
        Guid first = await NewEhrWithAsync(store, Tenant, Composition("first", Reading(140)));
        Guid second = await NewEhrWithAsync(store, Tenant, Composition("second", Reading(130)));
        if (!trusted)
        {
            await TestSql.ExecuteAsync(database, "UPDATE dbo.ObjectVersion SET NumericFactsTrusted = 0;");
        }

        (await HoldBeforeAsync(database, "IF @count IS NOT NULL", async () =>
        {
            await SetQueryableAsync(database, store, first, 2, false);
            await CommitAsync(store, Tenant, second, Guid.NewGuid(), Composition("more", Reading(150), Reading(160), Reading(170)));
        })).ShouldBe(expected);
        RowsOf(await ControlAsync(database, Query)).ShouldBe([[3L]]);
    }

    // The path's id is looked up before the counting statement, which must see that the id is no longer the whole answer.
    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenThePathIsListedBetweenTheStatements_WhenCounting_ThenTheAnswerIncludesItsMatch(bool listedBefore)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateAsync(snapshot: true);
        Guid ehr = await NewEhrWithAsync(store, Tenant, Composition("no such path"));
        if (listedBefore)
        {
            await CommitAsync(store, Tenant, ehr, Guid.NewGuid(), Composition("first", Reading(140)));
        }

        var added = Guid.NewGuid();
        long? counted = await HoldBeforeAsync(database, "SELECT @count = CASE", async () =>
        {
            if (listedBefore)
            {
                // The twin has the greater id, so the least id alone would still look right.
                await TestSql.ExecuteAsync(
                    database, "INSERT INTO dbo.NumericPath (TenantId, Path, PathHash) SELECT TenantId, Path, PathHash FROM dbo.NumericPath;");
            }

            await CommitAsync(store, Tenant, ehr, added, Composition("added", Reading(150)));
            if (listedBefore)
            {
                await TestSql.ExecuteAsync(database, "UPDATE dbo.NumericFact SET PathId = (SELECT MAX(PathId) FROM dbo.NumericPath) WHERE ObjectUid = @uid;", ("@uid", added));
            }
        });

        counted.ShouldBe(listedBefore ? 2L : 1L);
        RowsOf(await ControlAsync(database, Query)).ShouldBe([[counted]]);
    }

    [SqlServerFact]
    public async Task GivenAPathNoVersionHas_WhenCounting_ThenTheFactsAnswerZero()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateAsync(snapshot: true);
        (await FactCountAsync(database, Query)).ShouldBe(0L);
        await NewEhrWithAsync(store, Tenant, Composition("no such path"));
        await NewEhrWithAsync(store, new TenantId(2), Composition("other tenant", Reading(150)));

        (await FactCountAsync(database, Query)).ShouldBe(0L);
        RowsOf(await QueryAsync(database, Query)).ShouldBe([[0L]]);
        RowsOf(await ControlAsync(database, Query)).ShouldBe([[0L]]);
    }

    /// <summary>Runs the batch, holding it before the statement that starts with <paramref name="statement"/> while <paramref name="meanwhile"/> commits.</summary>
    private static async Task<long?> HoldBeforeAsync(string database, string statement, Func<Task> meanwhile)
    {
        string sql = Compile(Query).Sql;
        sql.Split(statement).Length.ShouldBe(2);
        sql = sql.Replace(statement, "EXEC sys.sp_getapplock N'gate', N'Shared', N'Session'; EXEC sys.sp_releaseapplock N'gate', N'Session'; " + statement, StringComparison.Ordinal);
        await using var holder = new SqlConnection(new SqlConnectionStringBuilder(database) { Pooling = false }.ConnectionString);
        await holder.OpenAsync();
        await using var gate = new SqlCommand("EXEC sys.sp_getapplock N'gate', N'Exclusive', N'Session';", holder);
        await gate.ExecuteNonQueryAsync();

        Task<long?> running = BatchAsync(database, sql, "READ COMMITTED");
        await TestSql.ExecuteAsync(
            database,
            """
            DECLARE @tries int = 0;
            WHILE NOT EXISTS (SELECT 1 FROM sys.dm_exec_requests WHERE blocking_session_id = @holder)
            BEGIN
                SET @tries += 1;
                IF @tries > 200 THROW 50001, N'The batch did not reach the gate.', 1;
                WAITFOR DELAY '00:00:00.050';
            END;
            """,
            ("@holder", holder.ServerProcessId));
        await meanwhile();
        gate.CommandText = "EXEC sys.sp_releaseapplock N'gate', N'Session';";
        await gate.ExecuteNonQueryAsync();

        return await running;
    }

    // One contribution moves the match from one composition to the other, so every committed state holds exactly one.
    [SqlServerFact]
    public async Task GivenContributionsThatMoveAMatch_WhenCountingMeanwhile_ThenEveryAnswerIsOne()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateAsync(snapshot: true);
        Guid ehr = await NewEhrWithAsync(store, Tenant);
        Guid[] uids = [Guid.NewGuid(), Guid.NewGuid()];
        await CommitAsync(store, Tenant, ehr, uids[0], Composition("a", Reading(150)));
        await CommitAsync(store, Tenant, ehr, uids[1], Composition("b", Reading(130)));
        using var stop = new CancellationTokenSource();
        Task<int>[] readers = [.. Enumerable.Range(0, 3).Select(_ => Task.Run(async () =>
        {
            int read = 0;
            for (; !stop.IsCancellationRequested; read++)
            {
                RowsOf(await QueryAsync(database, Query)).ShouldBe([[1L]]);
            }

            return read;
        }))];

        try
        {
            for (int trunk = 2; trunk <= 40; trunk++)
            {
                VersionWrite[] move = [.. uids.Select((uid, i) =>
                {
                    VersionWrite write = TestWrites.UpdateCompositionVersion(uid, trunk, TestRm.At(trunk));
                    ((Composition)write.Data!).Content = [Reading(i == trunk % 2 ? 150 : 130)];
                    return write;
                })];
                (await store.CommitAsync(Tenant, TestWrites.Contribution(ehr, TestRm.At(trunk), move), null, CancellationToken.None))
                    .ShouldBeOfType<CommitResult.Committed>();
            }
        }
        finally
        {
            await stop.CancelAsync();
        }

        (await Task.WhenAll(readers)).ShouldAllBe(read => read > 0);
        (await FactCountAsync(database, Query)).ShouldBe(1L);
    }

    // A divide by zero ends only its statement, so the server goes on to the fallback and sends an answer after the error.
    // The request must still fail: the caller would otherwise never learn that the count is broken.
    [SqlServerFact]
    public async Task GivenTheCountStatementFails_WhenCounting_ThenTheErrorSurfacesAndNoAnswerDoes()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateAsync(snapshot: true);
        await NewEhrWithAsync(store, Tenant, Composition("a", Reading(140)));
        await TestSql.ExecuteAsync(
            database,
            """
            EXEC sys.sp_rename N'dbo.NumericFact', N'StoredFact';
            EXEC (N'CREATE VIEW dbo.NumericFact AS
                SELECT TenantId, EhrId, ObjectUid, TrunkVersion, AnchorOrdinal, LeafOrdinal, PathId,
                       CONVERT(decimal(38, 18), ExactValue / (ExactValue - ExactValue)) AS ExactValue FROM dbo.StoredFact;');
            """);

        RowsOf(await ControlAsync(database, Query)).ShouldBe([[1L]]);
        SqlException failure = await Should.ThrowAsync<SqlException>(() => QueryAsync(database, Query));
        failure.Number.ShouldBe(8134);
    }

    [SqlServerFact]
    public async Task GivenUntrustedLiveCoverage_WhenCounting_ThenTheJsonBranchRuns()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateAsync(snapshot: true);
        await NewEhrWithAsync(store, Tenant, Composition("gap", Reading(140)));
        await TestSql.ExecuteAsync(database, "UPDATE dbo.ObjectVersion SET NumericFactsTrusted = 0 WHERE TenantId = 1;");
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

    private static Task<AqlExecutionResult> ControlAsync(string database) => ControlAsync(database, Query);

    private static Task<AqlExecutionResult> ControlAsync(string database, string aql) =>
        new SqlServerAqlExecutor(_ => database, null, jsonOnly: true)
            .ExecuteAsync(Tenant, Parse(aql), new Dictionary<string, object?>(), null, null, CancellationToken.None);

    private static CompiledAqlQuery Compile(string aql) => AqlSqlCompiler.Compile(Parse(aql), new Dictionary<string, object?>(), 1, 0, 1001);

    /// <summary>What the batch counted from the facts, or null when it would fall back: the batch without its JSON statement.</summary>
    private static Task<long?> FactCountAsync(string database, string aql, string level = "READ COMMITTED")
    {
        CompiledAqlQuery compiled = Compile(aql);
        string fallback = compiled.JsonControl.ShouldNotBeNull().Sql;
        compiled.Sql.ShouldEndWith(" ELSE " + fallback + ";");
        return BatchAsync(database, compiled.Sql.Replace(" ELSE " + fallback, " ELSE SELECT CONVERT(bigint, NULL)", StringComparison.Ordinal), level, aql);
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Compiler-generated parameterized SQL and literals of this class.")]
    private static async Task<long?> BatchAsync(string database, string sql, string level, string aql = Query)
    {
        await using var connection = new SqlConnection(new SqlConnectionStringBuilder(database) { Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        await using (var isolation = new SqlCommand($"SET TRANSACTION ISOLATION LEVEL {level};", connection))
        {
            await isolation.ExecuteNonQueryAsync();
        }

        await using var command = new SqlCommand(sql, connection);
        command.Parameters.AddRange([.. Compile(aql).Parameters]);
        await using SqlDataReader reader = await command.ExecuteReaderAsync();
        (await reader.ReadAsync()).ShouldBeTrue();
        long? answer = await reader.IsDBNullAsync(0) ? null : reader.GetInt64(0);
        (await reader.ReadAsync()).ShouldBeFalse();
        (await reader.NextResultAsync()).ShouldBeFalse();
        return answer;
    }

    // Gives the nodes a type and the version the mark the writer would have given it for that shape, facts included.
    private static Task BreakAsync(string database, Guid uid, string nodes, string type) =>
        TestSql.ExecuteAsync(
            database,
            $"""
            UPDATE dbo.Node SET RmType = @type WHERE ObjectUid = @uid AND {nodes};
            UPDATE dbo.ObjectVersion SET NumericFactsTrusted = 0 WHERE ObjectUid = @uid;
            IF @type = N'OBSERVATION' DELETE dbo.NumericFact WHERE ObjectUid = @uid;
            """,
            ("@uid", uid),
            ("@type", type));

    private static async Task SetQueryableAsync(string database, SqlServerOpenEhrStore store, Guid ehr, int trunk, bool isQueryable)
    {
        Guid status = await TestSql.ScalarAsync<Guid>(database, "SELECT EhrStatusUid FROM dbo.Ehr WHERE TenantId = 1 AND EhrId = @ehr;", ("@ehr", ehr));
        VersionWrite change = TestWrites.UpdateEhrStatusVersion(status, trunk, null, TestRm.At(trunk));
        ((EhrStatus)change.Data!).IsQueryable = isQueryable;
        (await store.CommitAsync(Tenant, TestWrites.Contribution(ehr, TestRm.At(trunk), [change]), null, CancellationToken.None))
            .ShouldBeOfType<CommitResult.Committed>();
    }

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
        CompiledAqlQuery compiled = Compile(Query);
        await using var connection = new SqlConnection(new SqlConnectionStringBuilder(database) { Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        await using var statistics = new SqlCommand(repeatableRead
            ? "SET TRANSACTION ISOLATION LEVEL REPEATABLE READ; SET STATISTICS XML ON;"
            : "SET STATISTICS XML ON;", connection);
        await statistics.ExecuteNonQueryAsync();
        await using var command = new SqlCommand(compiled.Sql, connection);
        command.Parameters.AddRange([.. compiled.Parameters]);
        await using SqlDataReader reader = await command.ExecuteReaderAsync();
        // One plan for each statement that ran, among the answer's own result.
        List<XDocument> plans = [];
        do
        {
            while (await reader.ReadAsync())
            {
                if (reader.GetFieldType(0) == typeof(string))
                {
                    plans.Add(XDocument.Parse(reader.GetString(0)));
                }
            }
        }
        while (await reader.NextResultAsync());
        XNamespace ns = "http://schemas.microsoft.com/sqlserver/2004/07/showplan";
        long Executions(string name, Func<XElement, bool> matches)
        {
            XElement[] ops = [.. plans.SelectMany(p => p.Descendants(ns + "Object")).Where(matches).Select(o => o.Ancestors(ns + "RelOp").First())];
            XElement[] counters = [.. ops.SelectMany(op => op.Elements(ns + "RunTimeInformation").Elements(ns + "RunTimeCountersPerThread"))];
            long executions = counters.Sum(c => (long)c.Attribute("ActualExecutions")!);
            long read = counters.Sum(c => (long?)c.Attribute("ActualRowsRead") ?? (long)c.Attribute("ActualRows")!);
            output.WriteLine($"{name}: {ops.Length} operators, {executions} executions, {read} rows read.");
            return executions;
        }

        bool Table(XElement o, string name) => (string?)o.Attribute("Table") == name;
        (Executions("Nodes", o => Table(o, "[Node]")) > 0).ShouldBe(expectJson);
        (Executions("OPENJSON", o => ((string?)o.Attribute("Table"))?.Contains("OPENJSON", StringComparison.OrdinalIgnoreCase) == true) > 0)
            .ShouldBe(expectJson);
        if (!expectJson)
        {
            Executions("Matching facts", o => (string?)o.Attribute("Alias") == "[f]").ShouldBeGreaterThan(0);
        }
    }
}
