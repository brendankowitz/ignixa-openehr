// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Text;
using Autofac;
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.Web.Composition;
using Microsoft.Data.SqlClient;
using NSubstitute;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// The real host on a SQL Server database it deploys the schema to: the SQL Server store implements the ports the FHIR
/// sync job and the failed-receipts listing need, so neither answers 501. Each test creates its own database and drops it.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ProcessWideHttpEventSources.Name)]
public sealed class FhirSyncSqlServerTests : IAsyncLifetime, IDisposable
{
    private const string DatabasePrefix = "bison_p23b_";
    private const int Tenant = 4;
    private const string EmptyHistory = """{"resourceType":"Bundle","type":"history","entry":[]}""";

    private readonly BootstrapFolder _bootstrap = new();
    private string? _database;

    [SqlServerFact]
    public async Task GivenTheSqlServerStore_WhenTheFailedReceiptsAreListed_ThenTheAnswerIsAnEmptyPage()
    {
        await using WebFactory factory = await SqlServerHostAsync(syncEnabled: false);
        using HttpClient client = factory.CreateClient();

        await SqlHostWait.ObserveAsync(factory, DatabaseConnection, async stopping =>
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try
            {
                while (true)
                {
                    using HttpResponseMessage readiness = await client.GetAsync("/health/ready", deadline.Token);
                    stopping.ThrowIfCancellationRequested();
                    if (readiness.StatusCode == HttpStatusCode.OK)
                    {
                        break;
                    }

                    await Task.Delay(TimeSpan.FromMilliseconds(100), deadline.Token);
                }
            }
            catch (OperationCanceledException exception) when (deadline.IsCancellationRequested)
            {
                throw new TimeoutException("The SQL host did not return 200 from /health/ready within 30 seconds.", exception);
            }
        });

        using HttpResponseMessage response = await client.GetAsync($"/tenant/{Tenant}/admin/fhir-sync/failed-receipts");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).ShouldBe("""{"receipts":[],"next":null}""");
    }

    [SqlServerFact]
    public async Task GivenTheSqlServerStoreAndAnEmptySource_WhenTheJobRuns_ThenTheRunCompletesAndAdvancesTheCheckpoint()
    {
        IFhirSourceClient source = Substitute.For<IFhirSourceClient>();
        source.GetAsync(default, default!, default)
            .ReturnsForAnyArgs(Task.FromResult<FhirSourceRead>(new FhirSourceRead.Succeeded(Encoding.UTF8.GetBytes(EmptyHistory))));
        await using WebFactory factory = (await SqlServerHostAsync(syncEnabled: true))
            .WithContainer(builder => builder.RegisterInstance(source).As<IFhirSourceClient>());
        using HttpClient client = factory.CreateClient();

        await SqlHostWait.ObserveAsync(factory, DatabaseConnection, async stopping =>
        {
            int runs = await factory.Logs.WaitForAsync(IsRunSummary, 1, TimeSpan.FromSeconds(30));
            stopping.ThrowIfCancellationRequested();
            runs.ShouldBe(1);
        });
        string summary = factory.Logs.Entries.First(IsRunSummary).Message;
        summary.ShouldStartWith($"FHIR sync run of tenant {Tenant}: Completed,");
        summary.ShouldContain("checkpoint advanced True");
        factory.Logs.Entries.ShouldNotContain(entry => entry.Category == typeof(FhirSyncHostedService).FullName && entry.EventId.Id != 1);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (_database is not null)
        {
            await DropDatabaseAsync(SqlServerFactAttribute.ServerConnection!, _database);
        }
    }

    public void Dispose() => _bootstrap.Dispose();

    private string DatabaseConnection => ForDatabase(SqlServerFactAttribute.ServerConnection!, _database!);

    private static bool IsRunSummary(RecordedLogEntry entry) =>
        entry.Category == typeof(FhirSyncHostedService).FullName && entry.EventId.Id == 1;

    private static string ForDatabase(string serverConnection, string name) =>
        new SqlConnectionStringBuilder(serverConnection) { InitialCatalog = name }.ConnectionString;

    private static async Task DropDatabaseAsync(string serverConnection, string name)
    {
        using (var pooled = new SqlConnection(ForDatabase(serverConnection, name)))
        {
            SqlConnection.ClearPool(pooled);
        }

        await ExecuteOnServerAsync(
            serverConnection,
            """
            IF DB_ID(@name) IS NOT NULL
            BEGIN
                DECLARE @sql nvarchar(max) =
                    N'ALTER DATABASE ' + QUOTENAME(@name) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; '
                    + N'DROP DATABASE ' + QUOTENAME(@name) + N';';
                EXEC sys.sp_executesql @sql;
            END
            """,
            name);
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Callers pass constant SQL; the database name is bound as @name and quoted server-side with QUOTENAME.")]
    private static async Task ExecuteOnServerAsync(string serverConnection, string sql, string name)
    {
        await using var connection = new SqlConnection(serverConnection);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add(new SqlParameter("@name", System.Data.SqlDbType.NVarChar, 128) { Value = name });
        await command.ExecuteNonQueryAsync();
    }

    // A fresh database the host deploys the schema to at startup, tenant 4 served with the blood pressure mappings, and
    // its sync tenant enabled or not.
    private async Task<WebFactory> SqlServerHostAsync(bool syncEnabled)
    {
        string serverConnection = SqlServerFactAttribute.ServerConnection!;
        string name = DatabasePrefix + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
        await ExecuteOnServerAsync(
            serverConnection,
            """
            DECLARE @sql nvarchar(max) = N'CREATE DATABASE ' + QUOTENAME(@name) + N';';
            EXEC sys.sp_executesql @sql;
            """,
            name);
        _database = name;

        _bootstrap.CopyBloodPressure(Tenant);
        return _bootstrap.Configure(new WebFactory(), withBootstrapPath: true, Tenant)
            .WithSetting("OpenEhr:Authentication:Mode", "LocalDemo")
            .WithSetting("OpenEhr:Storage:Provider", "SqlServer")
            .WithSetting("OpenEhr:Storage:SqlServer:ConnectionString", ForDatabase(serverConnection, name))
            .WithSetting("OpenEhr:Storage:SqlServer:ApplySchemaOnStartup", "true")
            .WithSetting("OpenEhr:FhirSync:Tenants:0:TenantId", Tenant.ToString(CultureInfo.InvariantCulture))
            .WithSetting("OpenEhr:FhirSync:Tenants:0:Enabled", syncEnabled ? "true" : "false")
            .WithSetting("OpenEhr:FhirSync:Tenants:0:Interval", "01:00:00")
            .WithSetting("OpenEhr:FhirSync:Tenants:0:InitialStart", "2026-12-01T00:00:00Z")
            .WithSetting("OpenEhr:FhirSync:Tenants:0:TemplateId", BootstrapFolder.BloodPressureTemplateId);
    }
}
