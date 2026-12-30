// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Creates uniquely named databases on the configured server and drops exactly those databases when
/// disposed. Nothing touches the server until a database is requested, so test classes whose facts
/// are all skipped never need the connection.
/// </summary>
public sealed class SqlServerTestDatabases : IAsyncLifetime
{
    private const string NamePrefix = "IgnixaOpenEhr_Heron_";

    private readonly Lock _gate = new();
    private readonly List<string> _created = [];

    public Task InitializeAsync() => Task.CompletedTask;

    /// <summary>Creates an empty database and returns a connection string that targets it.</summary>
    public async Task<string> CreateEmptyDatabaseAsync(CancellationToken cancellationToken)
    {
        string serverConnection = SqlServerTestConnection.Required;
        string name = NamePrefix + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);

        await ExecuteOnServerAsync(
            serverConnection,
            """
            DECLARE @sql nvarchar(max) = N'CREATE DATABASE ' + QUOTENAME(@name) + N';';
            EXEC sys.sp_executesql @sql;
            """,
            name,
            cancellationToken);

        lock (_gate)
        {
            _created.Add(name);
        }

        return ForDatabase(serverConnection, name);
    }

    /// <summary>Returns a connection string for the database <paramref name="name"/>, creating it if absent. Disposal never drops it.</summary>
    internal static async Task<string> OpenPersistentAsync(string name, CancellationToken cancellationToken)
    {
        await ExecuteOnServerAsync(
            SqlServerTestConnection.Required,
            """
            DECLARE @sql nvarchar(max) = N'CREATE DATABASE ' + QUOTENAME(@name) + N';';
            IF DB_ID(@name) IS NULL EXEC sys.sp_executesql @sql;
            """,
            name,
            cancellationToken);
        return ForDatabase(SqlServerTestConnection.Required, name);
    }

    /// <summary>Returns a connection string for the database <paramref name="name"/>, which must exist. Disposal never drops it.</summary>
    internal static async Task<string> OpenExistingAsync(string name)
    {
        int found = await TestSql.ScalarAsync<int>(SqlServerTestConnection.Required, "SELECT COUNT(*) FROM sys.databases WHERE name = @name;", ("@name", name));
        return found == 1
            ? ForDatabase(SqlServerTestConnection.Required, name)
            : throw new InvalidOperationException($"The database '{name}' does not exist. Restore the loaded benchmark database first.");
    }

    internal Task<string> RestoreSeedAsync(AqlBenchmarkSeed seed, CancellationToken cancellationToken) =>
        RestoreAsync(name => seed.RestoreAsync(name, cancellationToken));

    /// <summary>
    /// Runs <paramref name="restore"/> to create a database with a fresh fixture-generated name. The name is
    /// registered before the restore starts: a RESTORE that is interrupted leaves a RESTORING database and its
    /// files behind, and disposal must still drop exactly that database.
    /// </summary>
    internal async Task<string> RestoreAsync(Func<string, Task> restore)
    {
        string name = NamePrefix + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
        lock (_gate)
        {
            _created.Add(name);
        }

        await restore(name);
        return ForDatabase(SqlServerTestConnection.Required, name);
    }

    public async Task DisposeAsync()
    {
        string[] created;
        lock (_gate)
        {
            created = [.. _created];
            _created.Clear();
        }

        if (created.Length == 0)
        {
            return;
        }

        string serverConnection = SqlServerTestConnection.Required;
        List<Exception> failures = [];
        foreach (string name in created)
        {
            try
            {
                await DropAsync(serverConnection, name);
            }
            catch (SqlException ex)
            {
                failures.Add(ex);
            }
        }

        if (failures.Count > 0)
        {
            throw new AggregateException("Dropping fixture databases failed; they may need manual removal.", failures);
        }
    }

    private static async Task DropAsync(string serverConnection, string name)
    {
        using (var pooled = new SqlConnection(ForDatabase(serverConnection, name)))
        {
            SqlConnection.ClearPool(pooled);
        }

        // Only an ONLINE database can be switched to SINGLE_USER to evict its sessions. A RESTORING (interrupted
        // restore) or OFFLINE one cannot, and has no sessions to evict, so it is dropped as is.
        await ExecuteOnServerAsync(
            serverConnection,
            """
            DECLARE @state nvarchar(60) = (SELECT state_desc FROM sys.databases WHERE name = @name);
            IF @state IS NOT NULL
            BEGIN
                DECLARE @sql nvarchar(max) =
                    CASE WHEN @state = N'ONLINE'
                        THEN N'ALTER DATABASE ' + QUOTENAME(@name) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; '
                        ELSE N'' END
                    + N'DROP DATABASE ' + QUOTENAME(@name) + N';';
                EXEC sys.sp_executesql @sql;
            END
            """,
            name,
            CancellationToken.None);
    }

    private static string ForDatabase(string serverConnection, string name) =>
        new SqlConnectionStringBuilder(serverConnection) { InitialCatalog = name }.ConnectionString;

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Callers pass constant SQL; the database name is bound as @name and quoted server-side with QUOTENAME.")]
    private static async Task ExecuteOnServerAsync(string serverConnection, string sql, string name, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(serverConnection);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add(new SqlParameter("@name", System.Data.SqlDbType.NVarChar, 128) { Value = name });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
