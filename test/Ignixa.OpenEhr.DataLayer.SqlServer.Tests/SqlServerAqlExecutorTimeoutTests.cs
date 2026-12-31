// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Microsoft.Data.SqlClient;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>A statement the command timeout stops is an outcome of its own; any other failure to answer still propagates.</summary>
public sealed class SqlServerAqlExecutorTimeoutTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string Names = "SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c";

    private const string WholeObjects = "SELECT c FROM EHR e CONTAINS COMPOSITION c";

    // The numeric population shape, which reads the session's settings before its statement.
    private const string Population = "SELECT COUNT(*) FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure
        + "] WHERE o/data[at0001]/events[at0006]/data[at0003]/items[at0004]/value/magnitude >= 140";

    [SqlServerTheory]
    [InlineData(Names)]
    [InlineData(Population)]
    [Trait("Category", "Integration")]
    public async Task GivenAStatementBlockedPastTheCommandTimeout_WhenExecuting_ThenItTimedOutAndTheNextQueryRuns(string aql)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, new TenantId(1), Composition("a", BloodPressureObservation(("2026-01-01T10:00:00Z", 150, null))));
        var executor = new SqlServerAqlExecutor(_ => database, new SqlServerAqlOptions { CommandTimeout = TimeSpan.FromSeconds(1), MaxConcurrentQueries = 1, MaxConcurrentQueriesPerTenant = 1 });

        await using (SqlConnection blocker = await BlockAsync(database))
        {
            (await RunAsync(executor, aql, CancellationToken.None)).ShouldBeOfType<AqlExecutionResult.TimedOut>();
        }

        RowsOf(await RunAsync(executor, aql, CancellationToken.None)).Count.ShouldBe(1);
    }

    [SqlServerFact]
    [Trait("Category", "Integration")]
    public async Task GivenABlockedStatement_WhenTheCallerCancels_ThenItIsACancellationNotATimeout()
    {
        (string database, _) = await CreateStoreAsync(databases);
        var executor = new SqlServerAqlExecutor(_ => database);
        await using SqlConnection blocker = await BlockAsync(database);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

        // SqlClient reports a cancelled command as a SqlException of its own.
        SqlException failure = await Should.ThrowAsync<SqlException>(() => RunAsync(executor, Names, cancellation.Token));

        failure.Number.ShouldNotBe(-2);
    }

    // A population count is a batch. A lock on the facts stops its count; with an untrusted version, a lock on the nodes
    // stops the JSON statement after the count statement has run. The first run caches the plan, so neither stops the compile.
    [SqlServerTheory]
    [InlineData(true, "NumericFact")]
    [InlineData(false, "Node")]
    [Trait("Category", "Integration")]
    public async Task GivenEitherStatementOfAPopulationCountBlocked_WhenTimingOutOrCancelling_ThenItIsReportedAsForOneStatement(bool trusted, string table)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await TestSql.ExecuteAsync(database, "ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;");
        await NewEhrWithAsync(store, new TenantId(1), Composition("a", BloodPressureObservation(("2026-01-01T10:00:00Z", 150, null))));
        await TestSql.ExecuteAsync(database, "UPDATE dbo.ObjectVersion SET NumericFactsTrusted = @trusted;", ("@trusted", trusted));
        var executor = new SqlServerAqlExecutor(_ => database, new SqlServerAqlOptions { CommandTimeout = TimeSpan.FromSeconds(2), MaxConcurrentQueries = 1, MaxConcurrentQueriesPerTenant = 1 });
        RowsOf(await RunAsync(executor, Population, CancellationToken.None)).ShouldBe([[1L]]);

        await using (SqlConnection blocker = await BlockAsync(database, table))
        {
            Task<AqlExecutionResult> timedOut = RunAsync(executor, Population, CancellationToken.None);
            (await BlockedStatementAsync(database, blocker)).ShouldContain(trusted ? "SELECT @count = CASE" : "OPENJSON");
            (await timedOut).ShouldBeOfType<AqlExecutionResult.TimedOut>();

            using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
            SqlException failure = await Should.ThrowAsync<SqlException>(() => RunAsync(executor, Population, cancellation.Token));
            failure.Number.ShouldNotBe(-2);
        }

        RowsOf(await RunAsync(executor, Population, CancellationToken.None)).ShouldBe([[1L]]);
    }

    [SqlServerFact]
    [Trait("Category", "Integration")]
    public async Task GivenABlockedStatement_WhenItsConnectionIsLost_ThenTheSqlErrorPropagates()
    {
        (string database, _) = await CreateStoreAsync(databases);
        var executor = new SqlServerAqlExecutor(_ => database);
        await using SqlConnection blocker = await BlockAsync(database);

        Task<AqlExecutionResult> running = RunAsync(executor, Names, CancellationToken.None);
        await KillTheSessionBlockedByAsync(blocker, database);

        SqlException failure = await Should.ThrowAsync<SqlException>(() => running);
        failure.Number.ShouldNotBe(-2);
    }

    // A name of 400 KB, of which the client gets well under half, so the reads stop inside the text or object column.
    [SqlServerTheory]
    [InlineData(Names)]
    [InlineData(WholeObjects)]
    [Trait("Category", "Integration")]
    public async Task GivenAColumnThatStopsArrivingPartway_WhenTheCommandTimeoutPasses_ThenItTimedOut(string aql)
    {
        await using StallingSqlProxy proxy = await StallInsideAColumnAsync();
        var executor = new SqlServerAqlExecutor(_ => proxy.ConnectionString, new SqlServerAqlOptions { CommandTimeout = TimeSpan.FromSeconds(2) });

        AqlExecutionResult result = await RunAsync(executor, aql, CancellationToken.None);

        proxy.Stalled.IsCompleted.ShouldBeTrue();
        result.ShouldBeOfType<AqlExecutionResult.TimedOut>();
    }

    // SqlClient fails the read a moment before it marks the connection as broken. A reader closed in between reads again
    // and throws, because the first read is still pending. The test holds SqlClient at that moment.
    [SqlServerTheory]
    [InlineData(Names, false, false)]
    [InlineData(WholeObjects, false, false)]
    [InlineData(WholeObjects, false, true)]
    [InlineData(WholeObjects, true, false)]
    [Trait("Category", "Integration")]
    public async Task GivenAReaderThatCannotBeClosedAfterATimeout_WhenExecuting_ThenTheTimeoutDecides(string aql, bool callerCancels, bool commandCannotBeCancelled)
    {
        await using StallingSqlProxy proxy = await StallInsideAColumnAsync();

        // Unencrypted, closing the reader does not throw but waits for one more command timeout (F248). A test server's
        // certificate is usually self-signed.
        string pooled = new SqlConnectionStringBuilder(proxy.ConnectionString)
        {
            Pooling = true,
            Encrypt = true,
            TrustServerCertificate = true,
        }.ConnectionString;
        using var connections = new SqlConnectionObserver(pooled);
        using var activity = new Activity("test");
        activity.Start();
        using var cancellation = new CancellationTokenSource();
        var executor = new SqlServerAqlExecutor(_ => pooled);

        Task<AqlExecutionResult> running = RunAsync(executor, aql, cancellation.Token);
        await proxy.Stalled.WaitAsync(TimeSpan.FromSeconds(30));
        await connections.WaitForPendingReadAsync();
        if (callerCancels)
        {
            await cancellation.CancelAsync();
        }

        if (commandCannotBeCancelled)
        {
            connections.FailNextWrite(new InvalidOperationException());
        }

        connections.FailPendingRead(await TimeoutAsync());

        if (callerCancels)
        {
            await Should.ThrowAsync<OperationCanceledException>(() => running);
        }
        else
        {
            (await running).ShouldBeOfType<AqlExecutionResult.TimedOut>();
        }

        connections.IsDiscarded.ShouldBeTrue();
        activity.Events.Select(failure => failure.Tags.ShouldHaveSingleItem().Value).ShouldBe(commandCannotBeCancelled
            ? [typeof(InvalidOperationException).FullName, typeof(NotSupportedException).FullName]
            : [typeof(NotSupportedException).FullName]);
    }

    [SqlServerTheory]
    [InlineData(Names)]
    [InlineData(WholeObjects)]
    [Trait("Category", "Integration")]
    public async Task GivenAColumnThatStopsArrivingPartway_WhenTheCallerCancels_ThenItIsACancellationNotATimeout(string aql)
    {
        await using StallingSqlProxy proxy = await StallInsideAColumnAsync();
        var executor = new SqlServerAqlExecutor(_ => proxy.ConnectionString, new SqlServerAqlOptions { CommandTimeout = TimeSpan.FromSeconds(3) });
        using var cancellation = new CancellationTokenSource();

        Task<AqlExecutionResult> running = RunAsync(executor, aql, cancellation.Token);
        await proxy.Stalled.WaitAsync(TimeSpan.FromSeconds(30));
        await Task.Delay(200);
        await cancellation.CancelAsync();

        // SqlClient notices the token only once the pending read ends, which here is the command timeout.
        await Should.ThrowAsync<OperationCanceledException>(() => running);
    }

    [SqlServerTheory]
    [InlineData(Names)]
    [InlineData(WholeObjects)]
    [Trait("Category", "Integration")]
    public async Task GivenAColumnThatStopsArrivingPartway_WhenTheConnectionIsLost_ThenTheSqlErrorPropagates(string aql)
    {
        await using StallingSqlProxy proxy = await StallInsideAColumnAsync();
        var executor = new SqlServerAqlExecutor(_ => proxy.ConnectionString);

        Task<AqlExecutionResult> running = RunAsync(executor, aql, CancellationToken.None);
        await proxy.Stalled.WaitAsync(TimeSpan.FromSeconds(30));
        await Task.Delay(200);
        proxy.Disconnect();

        SqlException failure = await Should.ThrowAsync<SqlException>(() => running);
        failure.Number.ShouldNotBe(-2);
    }

    [SqlServerFact]
    [Trait("Category", "Integration")]
    public async Task GivenADatabaseWithoutTheSchema_WhenExecuting_ThenTheSqlErrorPropagates()
    {
        string master = new SqlConnectionStringBuilder((await CreateStoreAsync(databases)).Item1) { InitialCatalog = "master" }.ConnectionString;

        SqlException failure = await Should.ThrowAsync<SqlException>(
            () => RunAsync(new SqlServerAqlExecutor(_ => master), Names, CancellationToken.None));

        failure.Number.ShouldBe(208);
    }

    [Fact]
    public async Task GivenAServerThatNeverCompletesTheLogin_WhenExecuting_ThenTheConnectionTimeoutPropagates()
    {
        // Accepts the connection and says nothing, so SqlClient reports the same error number as for a command timeout.
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        int port = ((IPEndPoint)silent.LocalEndpoint).Port;
        var executor = new SqlServerAqlExecutor(
            _ => $"Server=127.0.0.1,{port};User ID=x;Password=x;Encrypt=False;Connect Timeout=1;ConnectRetryCount=0;Pooling=False");

        SqlException failure = await Should.ThrowAsync<SqlException>(() => RunAsync(executor, Names, CancellationToken.None));

        failure.Number.ShouldBe(-2);
    }

    private static Task<AqlExecutionResult> RunAsync(SqlServerAqlExecutor executor, string aql, CancellationToken cancellationToken) =>
        executor.ExecuteAsync(new TenantId(1), Parse(aql), new Dictionary<string, object?>(), null, null, cancellationToken);

    private async Task<StallingSqlProxy> StallInsideAColumnAsync()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, new TenantId(1), Composition(new string('n', 200_000)));
        return new StallingSqlProxy(database, bytesBeforeStall: 100_000);
    }

    /// <summary>A command timeout as SqlClient reports it.</summary>
    private async Task<SqlException> TimeoutAsync()
    {
        await using var connection = new SqlConnection((await CreateStoreAsync(databases)).Item1);
        await connection.OpenAsync();
        await using SqlCommand command = connection.CreateCommand();
        command.CommandTimeout = 1;
        command.CommandText = "WAITFOR DELAY '00:00:20';";
        SqlException timeout = await Should.ThrowAsync<SqlException>(() => command.ExecuteNonQueryAsync());
        timeout.Number.ShouldBe(-2);
        return timeout;
    }

    private static async Task KillTheSessionBlockedByAsync(SqlConnection blocker, string database)
    {
        // Not on the blocker's own connection: KILL is refused inside its transaction.
        await using var connection = new SqlConnection(database);
        await connection.OpenAsync();
        await using SqlCommand kill = connection.CreateCommand();
        kill.Parameters.AddWithValue("@blocker", blocker.ServerProcessId);
        kill.CommandText = """
            DECLARE @victim int, @statement nvarchar(20), @tries int = 0;
            WHILE @victim IS NULL AND @tries < 100
            BEGIN
                SELECT @victim = session_id FROM sys.dm_exec_requests WHERE blocking_session_id = @blocker;
                SET @tries += 1;
                IF @victim IS NULL WAITFOR DELAY '00:00:00.100';
            END;
            SET @statement = CONCAT(N'KILL ', @victim);
            EXEC (@statement);
            """;
        await kill.ExecuteNonQueryAsync();
    }

    private static Task<string> BlockedStatementAsync(string database, SqlConnection blocker) =>
        TestSql.ScalarAsync<string>(
            database,
            """
            DECLARE @statement nvarchar(max), @tries int = 0;
            WHILE @statement IS NULL AND @tries < 100
            BEGIN
                SELECT @statement = SUBSTRING(t.text, r.statement_start_offset / 2 + 1,
                    (CASE r.statement_end_offset WHEN -1 THEN DATALENGTH(t.text) ELSE r.statement_end_offset END - r.statement_start_offset) / 2 + 1)
                FROM sys.dm_exec_requests AS r CROSS APPLY sys.dm_exec_sql_text(r.sql_handle) AS t
                WHERE r.blocking_session_id = @blocker;
                SET @tries += 1;
                IF @statement IS NULL WAITFOR DELAY '00:00:00.010';
            END;
            SELECT ISNULL(@statement, N'nothing is blocked');
            """,
            ("@blocker", blocker.ServerProcessId));

    /// <summary>Holds a schema modification lock on a table, which blocks readers whatever their isolation, until disposed.</summary>
    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "The table name is a literal of this class.")]
    private static async Task<SqlConnection> BlockAsync(string database, string table = "Ehr")
    {
        // Unpooled, so disposing it ends the session and rolls the transaction back at once.
        var connection = new SqlConnection(new SqlConnectionStringBuilder(database) { Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        await using SqlCommand command = connection.CreateCommand();
        command.CommandText = $"BEGIN TRANSACTION; ALTER TABLE dbo.{table} SET (LOCK_ESCALATION = TABLE);";
        await command.ExecuteNonQueryAsync();
        return connection;
    }
}
