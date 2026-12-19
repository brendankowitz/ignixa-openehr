// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Pins how the fixture drops what it created. Each test owns a private fixture instance, so disposing it touches
/// only the databases that instance created. The backup is of a fixture-created empty database and lives in the
/// server's default backup folder; nothing outside those fixture-generated names is read, written or removed.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerTestDatabasesTests
{
    [SqlServerFact]
    public async Task GivenOnlineDatabaseWithAnOpenConnection_WhenDisposing_ThenItIsDropped()
    {
        var fixture = new SqlServerTestDatabases();
        string database = await fixture.CreateEmptyDatabaseAsync(CancellationToken.None);
        string name = new SqlConnectionStringBuilder(database).InitialCatalog;
        await using var open = new SqlConnection(database);
        await open.OpenAsync();

        await fixture.DisposeAsync();

        (await StateAsync(name)).ShouldBeNull();
    }

    [SqlServerFact]
    public async Task GivenOfflineDatabase_WhenDisposing_ThenItIsDroppedWithoutSingleUserMode()
    {
        var fixture = new SqlServerTestDatabases();
        string name = "";
        try
        {
            await fixture.RestoreAsync(async created =>
            {
                name = created;
                await ServerAsync(
                    """
                    DECLARE @sql nvarchar(max) = N'CREATE DATABASE ' + QUOTENAME(@name) + N'; ALTER DATABASE ' + QUOTENAME(@name) + N' SET OFFLINE;';
                    EXEC sys.sp_executesql @sql;
                    """,
                    ("@name", created));
            });
            (await StateAsync(name)).ShouldBe("OFFLINE");

            await fixture.DisposeAsync();

            (await StateAsync(name)).ShouldBeNull();
        }
        finally
        {
            await ForceDropAsync(name);
        }
    }

    [SqlServerFact]
    public async Task GivenRestoreInterruptedAfterCreatingFiles_WhenDisposing_ThenTheRestoringDatabaseAndItsFilesAreDropped()
    {
        var fixture = new SqlServerTestDatabases();
        string source = new SqlConnectionStringBuilder(await fixture.CreateEmptyDatabaseAsync(CancellationToken.None)).InitialCatalog!;
        string backup = await BackupAsync(source);
        string target = "";
        try
        {
            await Should.ThrowAsync<InvalidOperationException>(() => fixture.RestoreAsync(async created =>
            {
                target = created;
                await RestoreWithoutRecoveryAsync(source, backup, created);
                throw new InvalidOperationException("The restore was interrupted.");
            }));
            (await StateAsync(target)).ShouldBe("RESTORING");
            (await FileCountAsync(target)).ShouldBe(2);

            await fixture.DisposeAsync();

            (await StateAsync(target)).ShouldBeNull();
            (await FileCountAsync(target)).ShouldBe(0);
        }
        finally
        {
            await ForceDropAsync(target);
            await DeleteBackupAsync(backup);
            await fixture.DisposeAsync();
        }
    }

    [SqlServerFact]
    public async Task GivenRestoreThatReturns_WhenDisposing_ThenTheRestoredDatabaseIsDropped()
    {
        var fixture = new SqlServerTestDatabases();
        string source = new SqlConnectionStringBuilder(await fixture.CreateEmptyDatabaseAsync(CancellationToken.None)).InitialCatalog!;
        string backup = await BackupAsync(source);
        string target = "";
        try
        {
            string restored = await fixture.RestoreAsync(async created =>
            {
                target = created;
                await RestoreWithoutRecoveryAsync(source, backup, created);
                await ServerAsync("""
                    DECLARE @sql nvarchar(max) = N'RESTORE DATABASE ' + QUOTENAME(@name) + N' WITH RECOVERY;';
                    EXEC sys.sp_executesql @sql;
                    """, ("@name", created));
            });
            new SqlConnectionStringBuilder(restored).InitialCatalog.ShouldBe(target);
            (await StateAsync(target)).ShouldBe("ONLINE");

            await fixture.DisposeAsync();

            (await StateAsync(target)).ShouldBeNull();
        }
        finally
        {
            await ForceDropAsync(target);
            await DeleteBackupAsync(backup);
            await fixture.DisposeAsync();
        }
    }

    private static Task ServerAsync(string sql, params (string Name, object? Value)[] parameters) =>
        TestSql.ExecuteAsync(SqlServerTestConnection.Required, sql, parameters);

    private static async Task<string?> StateAsync(string name) =>
        (await TestSql.QueryAsync(
            SqlServerTestConnection.Required,
            "SELECT state_desc FROM sys.databases WHERE name = @name;",
            r => r.GetString(0),
            ("@name", name))).SingleOrDefault();

    private static Task<int> FileCountAsync(string name) =>
        TestSql.ScalarAsync<int>(
            SqlServerTestConnection.Required,
            "SELECT COUNT(*) FROM sys.master_files WHERE database_id = DB_ID(@name);",
            ("@name", name));

    private static async Task<string> BackupAsync(string source)
    {
        string file = await TestSql.ScalarAsync<string>(
            SqlServerTestConnection.Required,
            "SELECT CONVERT(nvarchar(260), SERVERPROPERTY('InstanceDefaultBackupPath')) + @source + N'.bak';",
            ("@source", source));
        await ServerAsync(
            """
            DECLARE @sql nvarchar(max) = N'BACKUP DATABASE ' + QUOTENAME(@source) + N' TO DISK = @file WITH COPY_ONLY, INIT;';
            EXEC sys.sp_executesql @sql, N'@file nvarchar(260)', @file = @file;
            """,
            ("@source", source),
            ("@file", file));
        return file;
    }

    // MOVE takes literals, so quote the source's logical names (its own name and name_log) and the target's new paths.
    private static Task RestoreWithoutRecoveryAsync(string source, string file, string target) =>
        ServerAsync(
            """
            DECLARE @data nvarchar(260) = CONVERT(nvarchar(260), SERVERPROPERTY('InstanceDefaultDataPath'));
            DECLARE @sql nvarchar(max) = N'RESTORE DATABASE ' + QUOTENAME(@target) + N' FROM DISK = @file WITH NORECOVERY, MOVE '
                + QUOTENAME(@source, '''') + N' TO ' + QUOTENAME(@data + @target + N'.mdf', '''')
                + N', MOVE ' + QUOTENAME(@source + N'_log', '''') + N' TO ' + QUOTENAME(@data + @target + N'_log.ldf', '''') + N';';
            EXEC sys.sp_executesql @sql, N'@file nvarchar(260)', @file = @file;
            """,
            ("@source", source),
            ("@file", file),
            ("@target", target));

    // Safety net so a failing test cannot orphan its own scratch database; only ever the name this test generated.
    private static Task ForceDropAsync(string name) =>
        name.Length == 0
            ? Task.CompletedTask
            : ServerAsync(
                """
                IF DB_ID(@name) IS NOT NULL
                BEGIN
                    DECLARE @sql nvarchar(max) = N'DROP DATABASE ' + QUOTENAME(@name) + N';';
                    EXEC sys.sp_executesql @sql;
                END
                """,
                ("@name", name));

    private static Task DeleteBackupAsync(string file) =>
        ServerAsync("EXEC master.dbo.xp_delete_file 0, @file;", ("@file", file));
}
