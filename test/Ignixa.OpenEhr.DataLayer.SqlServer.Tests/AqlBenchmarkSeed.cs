// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>A dedicated host directory mounted into the disposable SQL container. Never overwrite a seed.</summary>
internal sealed record AqlBenchmarkSeed(string DirectoryPath, string? ExpectedHash)
{
    public const string DirectoryVariable = "IGNIXA_OPENEHR_BENCHMARK_SEED";
    public const string HashVariable = "IGNIXA_OPENEHR_BENCHMARK_SEED_SHA256";
    private const string ServerFile = "/var/opt/ignixa-seed/v4.bak";
    private string HostFile => Path.Combine(DirectoryPath, "v4.bak");

    internal sealed record Schema(int Version, bool HasFacts, bool HasPaths, bool HasCoverage, string Recovery, int Compatibility, bool Rcsi)
    {
        public void Validate()
        {
            if (Version != 4 || HasFacts || HasPaths || HasCoverage || Recovery != "SIMPLE" || Compatibility != 160 || !Rcsi)
            {
                throw new InvalidDataException($"Expected a clean v4 seed, SIMPLE recovery, compatibility 160 and RCSI ON. Found {this}");
            }
        }
    }

    public static async Task VerifySchemaAsync(string database)
    {
        Schema schema = (await TestSql.QueryAsync(database, """
            SELECT ISNULL((SELECT MAX(Version) FROM dbo.SchemaVersion), 0),
                OBJECT_ID(N'dbo.NumericFact'), OBJECT_ID(N'dbo.NumericPath'),
                COL_LENGTH(N'dbo.ObjectVersion', N'NumericFactsComplete'),
                recovery_model_desc, compatibility_level, is_read_committed_snapshot_on
            FROM sys.databases WHERE database_id = DB_ID();
            """, r => new Schema(r.GetInt32(0), !r.IsDBNull(1), !r.IsDBNull(2), !r.IsDBNull(3),
                r.GetString(4), r.GetByte(5), r.GetBoolean(6)))).Single();
        schema.Validate();
    }

    public static AqlBenchmarkSeed? FromEnvironment()
    {
        string? directory = Environment.GetEnvironmentVariable(DirectoryVariable);
        string? hash = Environment.GetEnvironmentVariable(HashVariable);
        if (directory is null && hash is null)
        {
            return null;
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        return new AqlBenchmarkSeed(directory, hash);
    }

    public void RequireEmptyDirectory()
    {
        if (!Path.IsPathFullyQualified(DirectoryPath) || Directory.EnumerateFileSystemEntries(DirectoryPath).Any())
        {
            throw new InvalidOperationException($"Use an empty dedicated absolute directory or supply {HashVariable} to restore.");
        }
    }

    public async Task SaveAsync(string database, Action<string> log, CancellationToken cancellationToken)
    {
        RequireEmptyDirectory();
        log($"starting v4 COPY_ONLY compressed backup with checksums: {HostFile}");
        await using var connection = new SqlConnection(database);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand("""
            DECLARE @db sysname = DB_NAME();
            BACKUP DATABASE @db TO DISK = @file WITH COPY_ONLY, COMPRESSION, CHECKSUM;
            RESTORE VERIFYONLY FROM DISK = @file WITH CHECKSUM;
            """, connection) { CommandTimeout = 3600 };
        command.Parameters.Add("@file", SqlDbType.NVarChar, 260).Value = ServerFile;
        await command.ExecuteNonQueryAsync(cancellationToken);
        string hash = await HashAsync(cancellationToken);
        log(FormattableString.Invariant($"verified v4 backup bytes={new FileInfo(HostFile).Length} SHA256={hash}"));
    }

    public async Task RestoreAsync(string name, CancellationToken cancellationToken)
    {
        string hash = await HashAsync(cancellationToken);
        if (!hash.Equals(ExpectedHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The v4 backup SHA-256 does not match the pinned seed.");
        }

        await using var connection = new SqlConnection(SqlServerTestConnection.Required);
        await connection.OpenAsync(cancellationToken);
        await using var files = new SqlCommand("RESTORE FILELISTONLY FROM DISK = @file;", connection);
        files.Parameters.Add("@file", SqlDbType.NVarChar, 260).Value = ServerFile;
        var logical = new Dictionary<string, string>(StringComparer.Ordinal);
        await using (SqlDataReader reader = await files.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                logical.Add(reader.GetString(2), reader.GetString(0));
            }
        }

        logical.Count.ShouldBe(2);
        // MOVE takes literals. Quote the logical names from the backup and new paths derived from the
        // fixture-generated name. Never use REPLACE, even if an unrelated database has the same name.
        await using var command = new SqlCommand("""
            IF DB_ID(@db) IS NOT NULL THROW 50002, N'Restore requires a new fixture database', 1;
            DECLARE @sql nvarchar(max) = N'RESTORE DATABASE @target FROM DISK = @path WITH CHECKSUM, MOVE '
                + QUOTENAME(@data, '''') + N' TO ' + QUOTENAME(N'/var/opt/mssql/data/' + @db + N'.mdf', '''')
                + N', MOVE ' + QUOTENAME(@log, '''') + N' TO ' + QUOTENAME(N'/var/opt/mssql/data/' + @db + N'_log.ldf', '''');
            EXEC sys.sp_executesql @sql, N'@target sysname, @path nvarchar(260)', @target = @db, @path = @file;
            """, connection) { CommandTimeout = 3600 };
        command.Parameters.Add("@file", SqlDbType.NVarChar, 260).Value = ServerFile;
        command.Parameters.Add("@db", SqlDbType.NVarChar, 128).Value = name;
        command.Parameters.Add("@data", SqlDbType.NVarChar, 128).Value = logical["D"];
        command.Parameters.Add("@log", SqlDbType.NVarChar, 128).Value = logical["L"];
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<string> HashAsync(CancellationToken cancellationToken)
    {
        await using FileStream file = File.OpenRead(HostFile);
        return Convert.ToHexString(await SHA256.HashDataAsync(file, cancellationToken));
    }
}
