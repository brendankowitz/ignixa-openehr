// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

[Trait("Category", "Integration")]
public sealed class SchemaProbeTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>, IAsyncLifetime
{
    private const string LedgerTableSql =
        """
        CREATE TABLE dbo.SchemaVersion (Version int NOT NULL PRIMARY KEY, Name nvarchar(128) NOT NULL);
        """;

    // Every login is recorded the moment CREATE LOGIN succeeds, before anything else can fail, so DisposeAsync always drops it.
    private readonly List<string> _logins = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        List<Exception> failures = [];
        foreach (string login in _logins)
        {
            try
            {
                await SqlLoginSupport.DropLoginAsync(SqlServerTestConnection.Required, login);
            }
            catch (SqlException exception)
            {
                failures.Add(exception);
            }
        }

        if (failures.Count > 0)
        {
            throw new AggregateException("Dropping the test logins failed; they may need manual removal (probe_*).", failures);
        }
    }

    [SqlServerFact]
    public async Task GivenNoLedgerTable_WhenProbing_ThenItIsMissingAndTheProbeCreatesNothing()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);

        SchemaProbeResult result = await SchemaProbe.ProbeAsync(database, CancellationToken.None);

        result.ShouldBe(new SchemaProbeResult(SchemaProbeStatus.LedgerMissing, SchemaDeployer.LatestVersion, null));
        (await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM sys.tables;")).ShouldBe(0);
    }

    [SqlServerFact]
    public async Task GivenAnEmptyLedger_WhenProbing_ThenItIsEmpty()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await TestSql.ExecuteAsync(database, LedgerTableSql);

        SchemaProbeResult result = await SchemaProbe.ProbeAsync(database, CancellationToken.None);

        result.ShouldBe(new SchemaProbeResult(SchemaProbeStatus.LedgerEmpty, SchemaDeployer.LatestVersion, null));
    }

    [SqlServerFact]
    public async Task GivenALedgerOneVersionBehind_WhenProbing_ThenItIsTooOldAndReportsTheLedgerVersion()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, SchemaDeployer.LatestVersion - 1, CancellationToken.None);

        SchemaProbeResult result = await SchemaProbe.ProbeAsync(database, CancellationToken.None);

        result.ShouldBe(new SchemaProbeResult(SchemaProbeStatus.LedgerTooOld, SchemaDeployer.LatestVersion, SchemaDeployer.LatestVersion - 1));
    }

    [SqlServerFact]
    public async Task GivenTheExactLatestVersion_WhenProbing_ThenItIsCompatibleAndNotNewer()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        SchemaProbeResult result = await SchemaProbe.ProbeAsync(database, CancellationToken.None);

        result.ShouldBe(new SchemaProbeResult(SchemaProbeStatus.Compatible, SchemaDeployer.LatestVersion, SchemaDeployer.LatestVersion));
        result.IsNewer.ShouldBeFalse();
    }

    [SqlServerFact]
    public async Task GivenANewerLedgerThatStillRecordsTheRequiredVersion_WhenProbing_ThenItIsCompatibleAndNewer()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, CancellationToken.None);
        await TestSql.ExecuteAsync(
            database, "INSERT INTO dbo.SchemaVersion (Version, Name) VALUES (@version, N'Future');", ("@version", SchemaDeployer.LatestVersion + 1));

        SchemaProbeResult result = await SchemaProbe.ProbeAsync(database, CancellationToken.None);

        result.ShouldBe(new SchemaProbeResult(SchemaProbeStatus.Compatible, SchemaDeployer.LatestVersion, SchemaDeployer.LatestVersion + 1));
        result.IsNewer.ShouldBeTrue();
    }

    [SqlServerFact]
    public async Task GivenANewerLedgerWithoutTheRequiredVersion_WhenProbing_ThenItIsNotAcceptedAndIsNotReportedAsOlder()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, CancellationToken.None);
        await TestSql.ExecuteAsync(
            database,
            """
            DELETE FROM dbo.SchemaVersion WHERE Version = @required;
            INSERT INTO dbo.SchemaVersion (Version, Name) VALUES (@newer, N'Future');
            """,
            ("@required", SchemaDeployer.LatestVersion),
            ("@newer", SchemaDeployer.LatestVersion + 1));

        SchemaProbeResult result = await SchemaProbe.ProbeAsync(database, CancellationToken.None);

        result.ShouldBe(
            new SchemaProbeResult(SchemaProbeStatus.LedgerLacksRequiredVersion, SchemaDeployer.LatestVersion, SchemaDeployer.LatestVersion + 1));
        result.IsNewer.ShouldBeFalse();
    }

    [SqlServerFact]
    public async Task GivenAnOlderDatabase_WhenItIsUpgradedOutOfBand_ThenTheSameProbeBecomesCompatibleWithoutProbeWrites()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, SchemaDeployer.LatestVersion - 1, CancellationToken.None);
        (await SchemaProbe.ProbeAsync(database, CancellationToken.None)).Status.ShouldBe(SchemaProbeStatus.LedgerTooOld);
        (await TestSql.ScalarAsync<int>(database, "SELECT MAX(Version) FROM dbo.SchemaVersion;")).ShouldBe(SchemaDeployer.LatestVersion - 1);

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await SchemaProbe.ProbeAsync(database, CancellationToken.None)).Status.ShouldBe(SchemaProbeStatus.Compatible);
    }

    [SqlLoginFact]
    public async Task GivenAnUnpooledLoginSessionStillExists_WhenCleaningUp_ThenTheLoginIsDroppedAfterTheSessionCloses()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        string runtime = await CreateLoginAsync(database, grantLedgerSelect: false);
        string login = new SqlConnectionStringBuilder(runtime).UserID;
        await using var session = new SqlConnection(runtime);
        await session.OpenAsync();

        Task cleanup = DisposeAsync();
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(1));
            await session.CloseAsync();
        }
        finally
        {
            await cleanup;
        }

        await using var admin = new SqlConnection(SqlServerTestConnection.Required);
        await admin.OpenAsync();
        await using var command = new SqlCommand("SELECT COUNT(*) FROM sys.server_principals WHERE name = @login;", admin);
        command.Parameters.Add("@login", System.Data.SqlDbType.NVarChar, 128).Value = login;
        (await command.ExecuteScalarAsync()).ShouldBe(0);
    }

    [SqlLoginFact]
    public async Task GivenTheLoginSessionDoesNotClose_WhenDroppingTheLogin_ThenTheBusySessionErrorSurfaces()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        string runtime = await CreateLoginAsync(database, grantLedgerSelect: false);
        string login = new SqlConnectionStringBuilder(runtime).UserID;
        await using var session = new SqlConnection(runtime);
        await session.OpenAsync();

        var error = await Should.ThrowAsync<SqlException>(
            () => SqlLoginSupport.DropLoginAsync(SqlServerTestConnection.Required, login));

        error.Number.ShouldBe(15434);
    }

    [SqlLoginFact]
    public async Task GivenALoginWithOnlyObjectLevelSelectOnTheLedger_WhenProbing_ThenItIsCompatible()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, CancellationToken.None);
        string runtime = await CreateLoginAsync(database, grantLedgerSelect: true);

        SchemaProbeResult result = await SchemaProbe.ProbeAsync(runtime, CancellationToken.None);

        result.Status.ShouldBe(SchemaProbeStatus.Compatible);
    }

    [SqlLoginFact]
    public async Task GivenALoginWithoutSelectOnAnExistingLedger_WhenProbing_ThenItIsUnreadableNotMissing()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, CancellationToken.None);
        string runtime = await CreateLoginAsync(database, grantLedgerSelect: false);

        SchemaProbeResult result = await SchemaProbe.ProbeAsync(runtime, CancellationToken.None);

        result.ShouldBe(new SchemaProbeResult(SchemaProbeStatus.Unreadable, SchemaDeployer.LatestVersion, null));
    }

    [SqlLoginFact]
    public async Task GivenALoginWithoutAnyGrantAndNoLedger_WhenProbing_ThenItIsStillMissing()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        string runtime = await CreateLoginAsync(database, grantLedgerSelect: false);

        SchemaProbeResult result = await SchemaProbe.ProbeAsync(runtime, CancellationToken.None);

        result.Status.ShouldBe(SchemaProbeStatus.LedgerMissing);
    }

    [SqlServerFact]
    public async Task GivenALedgerWithoutAVersionColumn_WhenProbing_ThenItIsUnreadable()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await TestSql.ExecuteAsync(database, "CREATE TABLE dbo.SchemaVersion (Name nvarchar(128) NOT NULL);");

        SchemaProbeResult result = await SchemaProbe.ProbeAsync(database, CancellationToken.None);

        result.Status.ShouldBe(SchemaProbeStatus.Unreadable);
    }

    [SqlServerFact]
    public async Task GivenALedgerWhoseVersionsAreNotIntegers_WhenProbing_ThenItIsUnreadable()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await TestSql.ExecuteAsync(
            database,
            """
            CREATE TABLE dbo.SchemaVersion (Version nvarchar(20) NOT NULL, Name nvarchar(128) NOT NULL);
            INSERT INTO dbo.SchemaVersion (Version, Name) VALUES (N'not-a-number', N'Broken');
            """);

        SchemaProbeResult result = await SchemaProbe.ProbeAsync(database, CancellationToken.None);

        result.Status.ShouldBe(SchemaProbeStatus.Unreadable);
    }

    [SqlServerFact]
    public async Task GivenADatabaseThatDoesNotExist_WhenProbing_ThenItIsUnavailable()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        string missing = new SqlConnectionStringBuilder(database) { InitialCatalog = "NoSuchDb_" + Guid.NewGuid().ToString("N") }.ConnectionString;

        SchemaProbeResult result = await SchemaProbe.ProbeAsync(missing, CancellationToken.None);

        result.ShouldBe(new SchemaProbeResult(SchemaProbeStatus.Unavailable, SchemaDeployer.LatestVersion, null));
    }

    [Fact]
    public async Task GivenAnUnreachableServer_WhenProbing_ThenItIsUnavailableWithoutAnyServerText()
    {
        const string Unreachable = "Server=tcp:127.0.0.1,1;Database=openehr;User ID=u;Password=p;Encrypt=False;Connect Timeout=1";

        SchemaProbeResult result = await SchemaProbe.ProbeAsync(Unreachable, CancellationToken.None);

        result.ShouldBe(new SchemaProbeResult(SchemaProbeStatus.Unavailable, SchemaDeployer.LatestVersion, null));
    }

    [Fact]
    public async Task GivenACanceledToken_WhenProbing_ThenTheCancellationPropagates()
    {
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() =>
            SchemaProbe.ProbeAsync("Server=tcp:127.0.0.1,1;Database=openehr;User ID=u;Password=p;Connect Timeout=1", canceled.Token));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task GivenABlankConnectionString_WhenProbing_ThenItThrows(string? connectionString) =>
        await Should.ThrowAsync<ArgumentException>(() => SchemaProbe.ProbeAsync(connectionString!, CancellationToken.None));

    // Creates a SQL login mapped to a user in the test's database, with at most object-level SELECT on the ledger, and
    // returns the connection string that logs in as it. The fixture drops the database; DisposeAsync drops the login.
    private async Task<string> CreateLoginAsync(string database, bool grantLedgerSelect)
    {
        await SqlLoginSupport.RequirePrerequisitesAsync(SqlServerTestConnection.Required);
        string login = "probe_" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
        string password = "Pw!" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
        await TestSql.ExecuteAsync(
            SqlServerTestConnection.Required,
            """
            DECLARE @sql nvarchar(max) = N'CREATE LOGIN ' + QUOTENAME(@login) + N' WITH PASSWORD = ' + QUOTENAME(@password, '''')
                + N', CHECK_POLICY = OFF;';
            EXEC sys.sp_executesql @sql;
            """,
            ("@login", login),
            ("@password", password));
        _logins.Add(login);
        await TestSql.ExecuteAsync(
            database,
            """
            DECLARE @sql nvarchar(max) = N'CREATE USER ' + QUOTENAME(@login) + N' FOR LOGIN ' + QUOTENAME(@login) + N';';
            IF @grant = 1
                SET @sql += N' GRANT SELECT ON OBJECT::dbo.SchemaVersion TO ' + QUOTENAME(@login) + N';';
            EXEC sys.sp_executesql @sql;
            """,
            ("@login", login),
            ("@grant", grantLedgerSelect ? 1 : 0));
        return SqlLoginSupport.ConnectionFor(database, login, password);
    }
}
