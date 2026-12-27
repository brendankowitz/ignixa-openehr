// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Storage;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// SQL Server implementation of the openEHR storage ports over the schema deployed by <see cref="SchemaDeployer"/>.
/// </summary>
/// <remarks>
/// <para>
/// Every statement is bound to one tenant: the tenant id selects the connection string (through the resolver given
/// to the constructor) and is bound as <c>@tenantId</c> into every statement, whose predicates lead with it. Several
/// tenants may share a database. The default <see cref="TenantId"/> is rejected before the resolver is called.
/// </para>
/// <para>
/// Key strings (template ids, subject keys, source keys) match exactly, as ordinal C# equality does: a statement
/// narrows candidates by the persisted SHA2_256 hash, then compares the text under its binary collation and its
/// <c>DATALENGTH</c>, because the collation's <c>=</c> ignores trailing spaces. The schema does not make these keys
/// unique; writes keep them unique by running under the tenant's exclusive write lock (see
/// <see cref="RunInWriteTransactionAsync{T}"/>).
/// </para>
/// <para>
/// Instants are stored as UTC <c>datetime2(7)</c>, whose 100 ns tick equals <see cref="DateTimeOffset"/>'s, and read
/// back with offset zero: the instant is preserved exactly, the caller's offset is not. Methods are asynchronous
/// throughout, so failures, including argument errors, surface through the returned task. The store holds no
/// connection between calls and is safe for concurrent use.
/// </para>
/// </remarks>
public sealed partial class SqlServerOpenEhrStore :
    IEhrStore,
    ISubjectLinkStore,
    IVersionedObjectStore,
    IFolderStore,
    IContributionStore,
    ITemplateStore,
    ITemplateSummaryStore,
    IIngestionStore,
    IPhysicalDelete
{
    private readonly Func<TenantId, string> _connectionStringResolver;
    private readonly ISourceKeyDigester _sourceKeyDigester;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Creates a store that connects to the database the resolver names for each tenant, with no purge key: it refuses
    /// every physical delete.
    /// </summary>
    /// <param name="connectionStringResolver">
    /// Returns the connection string of the database holding a tenant's data. It is called once per operation, never
    /// for the default tenant.
    /// </param>
    public SqlServerOpenEhrStore(Func<TenantId, string> connectionStringResolver)
        : this(connectionStringResolver, new HmacSourceKeyDigester(NoPurgeKeys.Instance), TimeProvider.System)
    {
    }

    /// <summary>Creates a store that connects to the database the resolver names for each tenant.</summary>
    /// <param name="connectionStringResolver">
    /// Returns the connection string of the database holding a tenant's data. It is called once per operation, never
    /// for the default tenant.
    /// </param>
    /// <param name="sourceKeyDigester">Digests the sources a physical delete erases, and those a write is checked for.</param>
    /// <param name="timeProvider">Dates the tombstones.</param>
    public SqlServerOpenEhrStore(
        Func<TenantId, string> connectionStringResolver, ISourceKeyDigester sourceKeyDigester, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(connectionStringResolver);
        ArgumentNullException.ThrowIfNull(sourceKeyDigester);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _connectionStringResolver = connectionStringResolver;
        _sourceKeyDigester = sourceKeyDigester;
        _timeProvider = timeProvider;
    }

    /// <summary>Opens a connection to <paramref name="tenantId"/>'s database; the caller disposes it.</summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default; the resolver is not called.</exception>
    private async Task<SqlConnection> OpenConnectionAsync(TenantId tenantId, CancellationToken cancellationToken)
    {
        TenantId.ThrowIfDefault(tenantId);
        var connection = new SqlConnection(_connectionStringResolver(tenantId));
        try
        {
            await connection.OpenAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// Runs <paramref name="work"/> in one transaction that first takes <paramref name="tenantId"/>'s exclusive write
    /// lock, then commits it. Every write of a tenant runs under this lock, so checks made by <paramref name="work"/>
    /// still hold when it writes. If <paramref name="work"/> throws, nothing it wrote is kept.
    /// </summary>
    /// <remarks>
    /// The lock is a transaction-owned <c>sp_getapplock</c> on a per-tenant resource, taken after <c>XACT_ABORT</c> is
    /// turned on for the session. The lock wait is bounded by the command timeout and <paramref name="cancellationToken"/>.
    /// </remarks>
    private async Task<T> RunInWriteTransactionAsync<T>(
        TenantId tenantId,
        Func<SqlTransaction, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken)
    {
        await using SqlConnection connection = await OpenConnectionAsync(tenantId, cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await TransactionSession.EnableXactAbortAsync(transaction, connection.CommandTimeout, cancellationToken);
        await SqlTenantWriteLock.AcquireAsync(transaction, tenantId, cancellationToken);
        T result = await work(transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    /// <summary>Runs a tenant-scoped query and maps its first row, or returns the default when it has none.</summary>
    private async Task<T?> QueryFirstOrDefaultAsync<T>(
        TenantId tenantId,
        string sql,
        Func<SqlDataReader, T> map,
        CancellationToken cancellationToken,
        params SqlParameter[] parameters)
    {
        await using SqlConnection connection = await OpenConnectionAsync(tenantId, cancellationToken);
        await using SqlCommand command = CreateCommand(connection, null, tenantId, sql, parameters);
        await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? map(reader) : default;
    }

    /// <summary>Runs a tenant-scoped query and maps every row, in the order the statement returns them.</summary>
    private async Task<List<T>> QueryListAsync<T>(
        TenantId tenantId,
        string sql,
        Func<SqlDataReader, T> map,
        CancellationToken cancellationToken,
        params SqlParameter[] parameters)
    {
        await using SqlConnection connection = await OpenConnectionAsync(tenantId, cancellationToken);
        await using SqlCommand command = CreateCommand(connection, null, tenantId, sql, parameters);
        await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        List<T> rows = [];
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(map(reader));
        }

        return rows;
    }

    private static SqlCommand CreateCommand(
        SqlTransaction transaction, TenantId tenantId, string sql, params SqlParameter[] parameters) =>
        CreateCommand(transaction.Connection, transaction, tenantId, sql, parameters);

    /// <summary>Creates a command over constant SQL that binds <c>@tenantId</c> and <paramref name="parameters"/>.</summary>
    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Every caller passes a constant statement of this class; all values are bound as typed parameters.")]
    private static SqlCommand CreateCommand(
        SqlConnection connection, SqlTransaction? transaction, TenantId tenantId, string sql, SqlParameter[] parameters)
    {
        var command = new SqlCommand(sql, connection, transaction);
        command.Parameters.Add(SqlParameters.Int("@tenantId", tenantId.Value));
        command.Parameters.AddRange(parameters);
        return command;
    }
}
