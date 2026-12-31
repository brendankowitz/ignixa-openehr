// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Domain.Storage;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// Runs AQL over one tenant's node index and numeric facts. One read-only statement reads all the tenant data of an
/// answer. An eligible numeric count first checks database and session metadata on the same connection, then runs a
/// read-only batch, whose answer is still wholly that of one of its statements.
/// </summary>
/// <remarks>
/// The query is compiled before any connection is resolved, so an unsupported query, an empty window or an
/// over-limit request never touches the database. The tenant is bound as a parameter on every table the statement
/// reads, and the connection comes from the same resolver the store uses. SQL errors and cancellation propagate;
/// only a query outside the supported subset, a stored value that cannot be compared, ordered or aggregated exactly
/// (see <see cref="AqlUnsupportedValue"/>), a statement SQL Server reports as too complex to evaluate (error 8632, see
/// <see cref="DescribeQueryLimit"/>), or a result larger than <see cref="SqlServerAqlOptions"/> allows, is
/// reported as <see cref="AqlExecutionResult.NotSupported"/>. An admission timeout is reported as
/// <see cref="AqlExecutionResult.Busy"/>, and a statement stopped by <see cref="SqlServerAqlOptions.CommandTimeout"/> as
/// <see cref="AqlExecutionResult.TimedOut"/>; a timeout while connecting propagates like any other SQL error. A stored value that is not what the statement promises is an
/// <see cref="InvalidDataException"/> and returns no rows. Each thread-safe executor instance shares its admission limits across callers.
/// </remarks>
public sealed class SqlServerAqlExecutor : IAqlExecutor
{
    // SQL Server's "expression services limit has been reached": the optimizer expanded the statement past what it evaluates.
    private const int ExpressionServicesLimit = 8632;

    // SqlClient's own number for a timeout, whether of a command or of a login.
    private const int ClientTimeout = -2;

    private readonly Func<TenantId, string> _connectionStringResolver;
    private readonly SqlServerAqlOptions _options;
    private readonly AqlAdmissionLimiter _admissionLimiter;
    private readonly bool _jsonOnly;

    /// <summary>Initializes a new instance of the <see cref="SqlServerAqlExecutor"/> class.</summary>
    /// <param name="connectionStringResolver">Resolves a tenant's connection string; never called for the default tenant.</param>
    /// <param name="options">The limits to enforce; the defaults when <see langword="null"/>.</param>
    public SqlServerAqlExecutor(Func<TenantId, string> connectionStringResolver, SqlServerAqlOptions? options = null)
        : this(connectionStringResolver, options, jsonOnly: false)
    {
    }

    internal SqlServerAqlExecutor(Func<TenantId, string> connectionStringResolver, SqlServerAqlOptions? options, bool jsonOnly)
    {
        ArgumentNullException.ThrowIfNull(connectionStringResolver);
        _jsonOnly = jsonOnly;
        _connectionStringResolver = connectionStringResolver;
        _options = options ?? new SqlServerAqlOptions();
        _admissionLimiter = new AqlAdmissionLimiter(
            _options.MaxConcurrentQueries, _options.MaxConcurrentQueriesPerTenant, _options.AdmissionWaitTimeout);
    }

    /// <summary>
    /// Reads the current database's READ_COMMITTED_SNAPSHOT flag for diagnostics, or <see langword="null"/> if
    /// no flag is returned. Connection and query failures propagate. This does not establish the isolation level
    /// or capability of any query's connection.
    /// </summary>
    public static async Task<bool?> ReadRcsiAsync(string connectionString, CancellationToken cancellationToken)
    {
        // A failed diagnostic login must not put the application's connection pool into its blocking period.
        var settings = new SqlConnectionStringBuilder(connectionString) { Pooling = false };
        await using var connection = new SqlConnection(settings.ConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using SqlCommand command = connection.CreateCommand();
        command.CommandText = "SELECT is_read_committed_snapshot_on FROM sys.databases WHERE name = DB_NAME()";
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as bool?;
    }

    /// <inheritdoc />
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "FirstFailure.UseAsync disposes the connection on every path.")]
    public async Task<AqlExecutionResult> ExecuteAsync(
        TenantId tenantId,
        AqlQuery query,
        IReadOnlyDictionary<string, object?> parameters,
        int? fetch,
        int? offset,
        CancellationToken cancellationToken)
    {
        TenantId.ThrowIfDefault(tenantId);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentOutOfRangeException.ThrowIfNegative(fetch.GetValueOrDefault());
        ArgumentOutOfRangeException.ThrowIfNegative(offset.GetValueOrDefault());
        cancellationToken.ThrowIfCancellationRequested();

        // REST paging slices the window the AQL defines: LIMIT/OFFSET, or TOP, whose count is a LIMIT whichever
        // direction it takes (the compiler picks which rows a BACKWARD window holds). TOP and LIMIT never coexist.
        // A default limit supplied by the Application layer would apply here, as the window when the query has none.
        int? limit = query.Limit ?? query.Select.Top?.Count;
        long restOffset = offset.GetValueOrDefault();
        long skip = (long)(query.Offset ?? 0) + restOffset;
        long? take = limit is { } window ? Math.Max(0, window - restOffset) : null;
        if (fetch is { } requested)
        {
            take = take is { } limited ? Math.Min(limited, requested) : requested;
        }

        if (fetch > _options.MaxRows || take > _options.MaxRows)
        {
            return new AqlExecutionResult.NotSupported(
                $"The requested row count exceeds the configured limit of {_options.MaxRows} rows. Ask for at most {_options.MaxRows} and page through the rest.")
            {
                IsResultLimit = true,
            };
        }

        // Keep the lease through compilation and disposal of the reader, command, and connection.
        using IDisposable? lease = await _admissionLimiter.TryAcquireAsync(tenantId.Value, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (lease is null)
        {
            return new AqlExecutionResult.Busy();
        }

        CompiledAqlQuery compiled;
        try
        {
            // Without an explicit window one extra row is read, to tell an exact fit from an overflow.
            compiled = AqlSqlCompiler.Compile(query, parameters, tenantId.Value, skip, take ?? _options.MaxRows + 1L, _jsonOnly, _options, cancellationToken);
        }
        catch (AqlNotSupportedException ex)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new AqlExecutionResult.NotSupported(ex.Message)
            {
                ReasonCode = ex.ReasonCode,
                Feature = ex.Feature,
                IsFeaturePublic = ex.IsFeaturePublic,
            };
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (take == 0 || (compiled.IsAggregate && skip > 0))
        {
            return new AqlExecutionResult.Rows(compiled.Columns, []);
        }

        bool connected = false;
        try
        {
            var connection = new SqlConnection(_connectionStringResolver(tenantId));
            List<IReadOnlyList<object?>> rows = await FirstFailure.UseAsync(connection, async () =>
            {
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
                connected = true;
                return await ReadRowsAsync(connection, compiled, take is null, cancellationToken).ConfigureAwait(false);
            }).ConfigureAwait(false);
            return new AqlExecutionResult.Rows(compiled.Columns, rows);
        }
        catch (AqlNotSupportedException ex)
        {
            return new AqlExecutionResult.NotSupported(ex.Message) { ReasonCode = ex.ReasonCode, IsResultLimit = ex.IsResultLimit };
        }
        catch (SqlException ex) when (AqlUnsupportedValue.TryGetRefusal(ex, out AqlExecutionResult.NotSupported? refusal))
        {
            return refusal;
        }
        catch (SqlException ex) when (DescribeQueryLimit(ex.Number) is { } tooComplex)
        {
            return new AqlExecutionResult.NotSupported(tooComplex) { ReasonCode = AqlUnsupportedReason.Complexity };
        }
        catch (SqlException ex) when (connected && ex.Number == ClientTimeout)
        {
            // The exception's text can name the server, so only the fact of the timeout is kept.
            cancellationToken.ThrowIfCancellationRequested();
            return new AqlExecutionResult.TimedOut();
        }
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "The statement is assembled by AqlSqlCompiler from fixed fragments and generated aliases only; every query-derived value is a bound parameter.")]
    private async Task<List<IReadOnlyList<object?>>> ReadRowsAsync(
        SqlConnection connection, CompiledAqlQuery compiled, bool unlimited, CancellationToken cancellationToken)
    {
        await using SqlCommand command = connection.CreateCommand();
        command.CommandTimeout = _options.CommandTimeoutSeconds;
        if (compiled.JsonControl is { } json)
        {
            // This is only a routing hint. Recheck in the statement in case of a reconnect or setting
            // change; do not read any patient data, path ids, markers or coverage before that statement.
            command.CommandText = AqlSqlCompiler.SnapshotCapability;
            if (await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not 1)
            {
                compiled = json;
            }
        }

        command.CommandText = compiled.Sql;
        command.Parameters.AddRange([.. compiled.Parameters]);
        SqlDataReader reader = await command
            .ExecuteReaderAsync(CommandBehavior.SequentialAccess, cancellationToken)
            .ConfigureAwait(false);

        // After a timeout SqlClient can fail to close the reader, because the read that timed out is still pending. It
        // then discards the connection instead of returning it to the pool.
        return await FirstFailure.UseAsync(reader, async () =>
        {
            try
            {
                return await AqlResultMaterializer
                    .ReadAsync(reader, compiled, _options.MaxRows, _options.MaxResultBytes, unlimited, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Closing a reader drains what is left of the result; an abandoned read must not pull it all in.
                FirstFailure.Attempt(command.Cancel);
                if (ex is IOException { InnerException: SqlException columnFailure })
                {
                    // A column's text reader wraps the SQL error that ends it; the handlers of ExecuteAsync must see the error itself.
                    ExceptionDispatchInfo.Throw(columnFailure);
                }

                throw;
            }
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// The fixed reason for a SQL error that means the statement is too complex to evaluate, or <see langword="null"/>.
    /// Only error 8632 ("internal error: an expression services limit has been reached") qualifies; the server's text
    /// is never passed on.
    /// </summary>
    internal static string? DescribeQueryLimit(int errorNumber) => errorNumber == ExpressionServicesLimit
        ? "The query is too complex for the database to evaluate. Nest fewer function calls, or select their arguments and combine them in the client."
        : null;
}
