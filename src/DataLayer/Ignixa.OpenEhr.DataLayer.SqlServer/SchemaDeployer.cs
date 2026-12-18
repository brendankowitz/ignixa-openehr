// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// Brings a provisioned SQL Server database up to a schema version by applying the embedded,
/// ordered migration scripts that it does not have yet.
/// </summary>
/// <remarks>
/// <para>
/// A deployment runs on one connection in one transaction. It first takes an exclusive
/// transaction-owned application lock that is database-wide, so concurrent deployers against the
/// same database run one after another; later ones find nothing to apply. Under the lock it reads
/// the <c>dbo.SchemaVersion</c> ledger, creating the ledger if missing, then applies each pending
/// script and records one ledger row for it. Either every pending script is applied and recorded,
/// or none is.
/// </para>
/// <para>
/// Migration 5 also backfills the node rows and numeric facts of every live composition version stored before it,
/// before its ledger row; it requires the service to be stopped (its locks block readers as well as writers for the
/// whole deployment), and refuses (rolling back the whole deployment) when a version's data or node tree is invalid.
/// See 'Upgrading to schema version 5' in the README.
/// </para>
/// <para>
/// Commands and the lock wait have no timeout, whatever the connection string sets, including the compatibility check
/// and the session setup; the caller's cancellation token bounds the deployment. The deployer sets
/// <c>XACT_ABORT ON</c> for its session. Before it starts the transaction it requires the database to be at
/// compatibility level 160 or higher (the SQL Server 2022 floor), and fails if that level cannot be determined.
/// </para>
/// </remarks>
public static class SchemaDeployer
{
    private const string ResourcePrefix = "Migrations.";
    private const string ResourceSuffix = ".sql";
    private const string LockResource = "Ignixa.OpenEhr.SchemaDeployment";
    private const int MaxNameLength = 128;
    private const int MinimumCompatibilityLevel = 160;

    // Migration 5 adds the numeric facts; every live composition version stored before it is backfilled and verified
    // in the same transaction, before its ledger row (SqlNumericPathIndex.BackfillAsync).
    private const int NumericPathFactsVersion = 5;

    // Every deployment command runs without a timeout, whatever the connection string sets; the caller's cancellation
    // token bounds the deployment.
    private const int NoTimeout = 0;

    private static readonly IReadOnlyList<SchemaMigration> Migrations = LoadMigrations();

    /// <summary>Gets the version produced by the last embedded migration.</summary>
    public static int LatestVersion => Migrations[^1].Version;

    /// <summary>Deploys every embedded migration the database does not have yet.</summary>
    /// <exception cref="InvalidOperationException">The database is at a newer schema version than this code, or below compatibility level 160, or migration 5 refused to backfill a stored version.</exception>
    public static Task DeployAsync(string connectionString, CancellationToken cancellationToken) =>
        DeployAsync(connectionString, LatestVersion, cancellationToken);

    /// <summary>Deploys the embedded migrations up to and including <paramref name="targetVersion"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="targetVersion"/> is not an embedded version.</exception>
    /// <exception cref="InvalidOperationException">The database is already past <paramref name="targetVersion"/>, which downgrades do not support, or it is below compatibility level 160, or migration 5 refused to backfill a stored version.</exception>
    public static async Task DeployAsync(string connectionString, int targetVersion, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentOutOfRangeException.ThrowIfLessThan(targetVersion, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(targetVersion, LatestVersion);

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await RequireSupportedCompatibilityLevelAsync(connection, cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);

        await TransactionSession.EnableXactAbortAsync(transaction, NoTimeout, cancellationToken);
        await AcquireDeploymentLockAsync(transaction, cancellationToken);
        int currentVersion = await ReadCurrentVersionAsync(transaction, cancellationToken);
        if (currentVersion > targetVersion)
        {
            throw new InvalidOperationException(
                $"The database is at schema version {currentVersion}, past the requested version {targetVersion}; downgrades are not supported.");
        }

        foreach (SchemaMigration migration in Migrations.Where(m => m.Version > currentVersion && m.Version <= targetVersion))
        {
            await ExecuteNonQueryAsync(transaction, migration.Script, cancellationToken);
            if (migration.Version == NumericPathFactsVersion)
            {
                // The backfill is code, not script, so it must keep working against exactly the version 5 schema.
                await SqlNumericPathIndex.BackfillAsync(connection, transaction, cancellationToken);
            }

            await ExecuteNonQueryAsync(
                transaction,
                "INSERT INTO dbo.SchemaVersion (Version, Name) VALUES (@version, @name);",
                cancellationToken,
                new SqlParameter("@version", SqlDbType.Int) { Value = migration.Version },
                new SqlParameter("@name", SqlDbType.NVarChar, MaxNameLength) { Value = migration.Name });
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// The store reads composition nodes through <c>OPENJSON</c>, and the deployment targets the SQL Server 2022 feature
    /// set, so it requires database compatibility level 160 or higher. A lower level would otherwise deploy cleanly and
    /// fail later.
    /// </summary>
    /// <remarks>
    /// The current database is found by name: on Azure SQL Database, <c>DB_ID()</c> in a user database need not equal
    /// that database's <c>database_id</c> in <c>sys.databases</c>. No row (or a NULL level) means the level cannot be
    /// determined, which fails the deployment rather than being read as a level.
    /// </remarks>
    private static async Task RequireSupportedCompatibilityLevelAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(
            "SELECT compatibility_level FROM sys.databases WHERE name = DB_NAME();", connection)
        {
            CommandTimeout = NoTimeout,
        };
        object? result = await command.ExecuteScalarAsync(cancellationToken);
        if (result is null or DBNull)
        {
            throw new InvalidOperationException(
                $"Could not determine the compatibility level of database '{connection.Database}': it is not visible in sys.databases. Schema deployment requires compatibility level {MinimumCompatibilityLevel} or higher. No schema was applied.");
        }

        int level = Convert.ToInt32(result, CultureInfo.InvariantCulture);
        if (level < MinimumCompatibilityLevel)
        {
            throw new InvalidOperationException(
                $"The database is below the required compatibility level {MinimumCompatibilityLevel}; schema deployment requires compatibility level {MinimumCompatibilityLevel} or higher. No schema was applied.");
        }
    }

    private static async Task AcquireDeploymentLockAsync(SqlTransaction transaction, CancellationToken cancellationToken)
    {
        object? result = await ExecuteScalarAsync(
            transaction,
            """
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock
                @Resource = @resource, @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = -1;
            SELECT @result;
            """,
            cancellationToken,
            new SqlParameter("@resource", SqlDbType.NVarChar, 255) { Value = LockResource });

        // 0 = granted, 1 = granted after waiting; negative values are timeout, cancel or deadlock.
        int status = (int)result!;
        if (status < 0)
        {
            throw new InvalidOperationException($"Could not acquire the schema deployment lock (sp_getapplock returned {status}).");
        }
    }

    private static async Task<int> ReadCurrentVersionAsync(SqlTransaction transaction, CancellationToken cancellationToken)
    {
        await ExecuteNonQueryAsync(
            transaction,
            """
            IF OBJECT_ID(N'dbo.SchemaVersion', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.SchemaVersion
                (
                    Version      int           NOT NULL,
                    Name         nvarchar(128) COLLATE Latin1_General_100_BIN2 NOT NULL,
                    AppliedAtUtc datetime2(7)  NOT NULL CONSTRAINT DF_SchemaVersion_AppliedAtUtc DEFAULT SYSUTCDATETIME(),
                    CONSTRAINT PK_SchemaVersion PRIMARY KEY CLUSTERED (Version)
                );
            END
            """,
            cancellationToken);

        object? version = await ExecuteScalarAsync(
            transaction,
            "SELECT ISNULL(MAX(Version), 0) FROM dbo.SchemaVersion;",
            cancellationToken);
        return (int)version!;
    }

    private static async Task ExecuteNonQueryAsync(
        SqlTransaction transaction,
        string sql,
        CancellationToken cancellationToken,
        params SqlParameter[] parameters)
    {
        await using SqlCommand command = CreateCommand(transaction, sql, parameters);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<object?> ExecuteScalarAsync(
        SqlTransaction transaction,
        string sql,
        CancellationToken cancellationToken,
        params SqlParameter[] parameters)
    {
        await using SqlCommand command = CreateCommand(transaction, sql, parameters);
        return await command.ExecuteScalarAsync(cancellationToken);
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "SQL is either a constant in this class or a migration script embedded at build time; values are bound as parameters.")]
    private static SqlCommand CreateCommand(SqlTransaction transaction, string sql, SqlParameter[] parameters)
    {
        var command = new SqlCommand(sql, transaction.Connection, transaction) { CommandTimeout = NoTimeout };
        command.Parameters.AddRange(parameters);
        return command;
    }

    private static List<SchemaMigration> LoadMigrations()
    {
        Assembly assembly = typeof(SchemaDeployer).Assembly;
        List<SchemaMigration> migrations = [];
        foreach (string resource in assembly.GetManifestResourceNames())
        {
            if (!resource.StartsWith(ResourcePrefix, StringComparison.Ordinal) || !resource.EndsWith(ResourceSuffix, StringComparison.Ordinal))
            {
                continue;
            }

            string stem = resource[ResourcePrefix.Length..^ResourceSuffix.Length];
            int separator = stem.IndexOf('_', StringComparison.Ordinal);
            if (separator <= 0
                || !int.TryParse(stem.AsSpan(0, separator), NumberStyles.None, CultureInfo.InvariantCulture, out int version)
                || stem.Length - separator - 1 is 0 or > MaxNameLength)
            {
                throw new InvalidOperationException($"Embedded migration '{resource}' is not named 'NNNN_Name.sql'.");
            }

            using Stream stream = assembly.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream);
            migrations.Add(new SchemaMigration(version, stem[(separator + 1)..], reader.ReadToEnd()));
        }

        migrations.Sort((left, right) => left.Version.CompareTo(right.Version));
        for (int i = 0; i < migrations.Count; i++)
        {
            if (migrations[i].Version != i + 1)
            {
                throw new InvalidOperationException(
                    $"Embedded migration versions must run 1..N without gaps or duplicates; found {migrations[i].Version} at position {i + 1}.");
            }
        }

        if (migrations.Count == 0)
        {
            throw new InvalidOperationException("No embedded schema migrations were found.");
        }

        return migrations;
    }
}
