// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text.Json;
using Autofac;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.DataLayer.SqlServer;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Web.Composition;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Ignixa.OpenEhr.Web.Tests;

[Trait("Category", "Integration")]
[Collection(ProcessWideHttpEventSources.Name)]
public sealed class SqlTemplateAuthorityHostTests : IAsyncLifetime, IDisposable
{
    private const int Tenant = 4;
    private const string PendingPrefix = "fhir-connect:pending:";
    private const string Pending = PendingPrefix + "abandoned";
    private const string Live = PendingPrefix + "02349369-f7b2-42d7-a40c-0edfa50ef26e";
    private const string RefusalMarker = "never-echo-this";
    private const string FailPendingRelease =
        """
        EXEC(N'CREATE TRIGGER dbo.FailPendingRelease ON dbo.TemplateProtection AFTER DELETE AS
        IF EXISTS (SELECT 1 FROM deleted WHERE SUBSTRING(OwnerId, 1, 42) =
            CONVERT(varbinary(max), N''fhir-connect:pending:''))
            THROW 51000, ''test-private-release-fault'', 1;');
        SELECT 1;
        """;
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(30);
    private readonly BootstrapFolder _folder = new();
    private readonly string _database = $"task4_{Guid.NewGuid():N}";

    [SqlServerFact]
    public async Task GivenAnEmptyDatabase_WhenTheHostStarts_ThenDeployAndBootstrapPrecedeReadiness()
    {
        await CreateDatabaseAsync();
        _folder.CopyBloodPressure(Tenant);
        await using WebFactory factory = Host(applySchema: true);
        using HttpClient client = factory.CreateClient();

        await WaitForReadyAsync(factory, client);

        factory.Services.GetRequiredService<FhirConnectEngineRegistry>().TryGet(new TenantId(Tenant), out _).ShouldBeTrue();
        (await ScalarAsync("SELECT COUNT(*) FROM dbo.TemplateProtection;")).ShouldBe(1);
    }

    [SqlServerFact]
    public async Task GivenTheDatabaseDoesNotExist_WhenTheHostStarts_ThenLivenessDoesNotWaitForSql()
    {
        await using WebFactory factory = Host();
        using HttpClient client = factory.CreateClient();

        await AssertUnavailableAsync(client);
        using HttpResponseMessage liveness = await client.GetAsync("/health/live");
        liveness.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [SqlServerFact]
    public async Task GivenTheDatabaseDoesNotExist_WhenItIsCreatedAndDeployedExternally_ThenTheSameHostBecomesReady()
    {
        _folder.CopyBloodPressure(Tenant);
        await using WebFactory factory = Host();
        using HttpClient client = factory.CreateClient();
        await AssertNotReadyAsync(factory, client, "SQL storage is not ready: the database is unreachable.");

        await CreateDatabaseAsync();
        await SchemaDeployer.DeployAsync(DatabaseConnection, default);

        await WaitForReadyAsync(factory, client);
        factory.Services.GetRequiredService<FhirConnectEngineRegistry>().TryGet(new TenantId(Tenant), out _).ShouldBeTrue();
    }

    [SqlServerFact]
    public async Task GivenAnEmptyDatabase_WhenTheDefaultHostStarts_ThenItIsNotReadyAndWritesNoSchema()
    {
        await CreateDatabaseAsync();
        await using WebFactory factory = Host();
        using HttpClient client = factory.CreateClient();

        await AssertNotReadyAsync(factory, client, "SQL storage is not ready: the schema ledger dbo.SchemaVersion does not exist.");

        (await ScalarAsync("SELECT COUNT(*) FROM sys.tables;")).ShouldBe(0);
        factory.Services.GetServices<IHostedService>().OfType<SqlServerSchemaDeploymentService>().ShouldBeEmpty();
    }

    [SqlServerFact]
    public async Task GivenAnOlderSchema_WhenTheDefaultHostStarts_ThenNoAuthorityIsTakenUntilAnExternalUpgradeMakesItReady()
    {
        await CreateDatabaseAsync();
        await SchemaDeployer.DeployAsync(DatabaseConnection, SchemaDeployer.LatestVersion - 1, default);
        _folder.CopyBloodPressure(Tenant);
        await using WebFactory factory = Host();
        using HttpClient client = factory.CreateClient();

        await AssertNotReadyAsync(factory, client, "SQL storage is not ready: the schema is older than this server requires.");
        (await factory.Logs.WaitForAsync(
            entry => entry.Message == $"SQL schema is at version {SchemaDeployer.LatestVersion - 1}, older than the required version "
                + $"{SchemaDeployer.LatestVersion}; upgrade it out of band; the probe will retry.", 1, Deadline)).ShouldBe(1);
        (await ScalarAsync("SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_database_id = DB_ID() AND resource_type = 'APPLICATION';"))
            .ShouldBe(0);
        (await ScalarAsync("SELECT MAX(Version) FROM dbo.SchemaVersion;")).ShouldBe(SchemaDeployer.LatestVersion - 1);
        factory.Services.GetRequiredService<FhirConnectEngineRegistry>().TryGet(new TenantId(Tenant), out _).ShouldBeFalse();

        await SchemaDeployer.DeployAsync(DatabaseConnection, default);

        await WaitForReadyAsync(factory, client);
        (await ScalarAsync("SELECT COUNT(*) FROM dbo.TemplateProtection;")).ShouldBe(1);
        factory.Services.GetRequiredService<FhirConnectEngineRegistry>().TryGet(new TenantId(Tenant), out _).ShouldBeTrue();
    }

    [SqlServerFact]
    public async Task GivenANewerSchemaThatStillRecordsTheRequiredVersion_WhenTheDefaultHostStarts_ThenItIsReadyAndLogsBothVersionsOnce()
    {
        await CreateDatabaseAsync();
        await SchemaDeployer.DeployAsync(DatabaseConnection, default);
        await ScalarAsync($"INSERT dbo.SchemaVersion (Version, Name) VALUES ({SchemaDeployer.LatestVersion + 1}, N'Future'); SELECT 1;");
        await using WebFactory factory = Host();
        using HttpClient client = factory.CreateClient();

        await WaitForReadyAsync(factory, client);

        string expected = $"SQL schema is at version {SchemaDeployer.LatestVersion + 1}, newer than the required version "
            + $"{SchemaDeployer.LatestVersion}; it is accepted because the required version is present.";
        factory.Logs.Entries.Where(entry => entry.Message == expected).ShouldHaveSingleItem();
    }

    [SqlServerFact]
    public async Task GivenANewerSchemaWithoutTheRequiredVersion_WhenTheDefaultHostStarts_ThenItStaysNotReadyAndIsNotReportedAsOlder()
    {
        await CreateDatabaseAsync();
        await SchemaDeployer.DeployAsync(DatabaseConnection, default);
        await ScalarAsync(
            $"DELETE dbo.SchemaVersion WHERE Version = {SchemaDeployer.LatestVersion}; "
            + $"INSERT dbo.SchemaVersion (Version, Name) VALUES ({SchemaDeployer.LatestVersion + 1}, N'Future'); SELECT 1;");
        await using WebFactory factory = Host();
        using HttpClient client = factory.CreateClient();

        await AssertNotReadyAsync(
            factory, client, "SQL storage is not ready: the schema ledger dbo.SchemaVersion does not record the version this server requires.");

        string expected = $"SQL schema ledger dbo.SchemaVersion is at version {SchemaDeployer.LatestVersion + 1} but does not record the required version "
            + $"{SchemaDeployer.LatestVersion}; reconcile the schema out of band; the probe will retry.";
        (await factory.Logs.WaitForAsync(entry => entry.Message == expected, 1, Deadline)).ShouldBe(1);
        factory.Logs.Entries.ShouldNotContain(entry => entry.Message.Contains("older than", StringComparison.Ordinal));
        factory.Logs.Entries.ShouldNotContain(entry => entry.Message.Contains("accepted because", StringComparison.Ordinal));
        (await ScalarAsync("SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_database_id = DB_ID() AND resource_type = 'APPLICATION';"))
            .ShouldBe(0);
    }

    [SqlLoginFact]
    public async Task GivenARuntimeLoginWithoutSelectOnTheLedger_WhenTheDefaultHostStarts_ThenTheLedgerIsUnreadableNotMissingUntilGranted()
    {
        await SqlLoginSupport.RequirePrerequisitesAsync(SqlServerFactAttribute.ServerConnection!);
        await CreateDatabaseAsync();
        await SchemaDeployer.DeployAsync(DatabaseConnection, default);
        string login = "q50_" + Guid.NewGuid().ToString("N");
        string password = "Pw!" + Guid.NewGuid().ToString("N");
        await ScalarAsync(
            """
            DECLARE @sql nvarchar(max) = N'CREATE LOGIN ' + QUOTENAME(@login) + N' WITH PASSWORD = ' + QUOTENAME(@password, '''')
                + N', CHECK_POLICY = OFF;';
            EXEC sys.sp_executesql @sql;
            SELECT 1;
            """, SqlServerFactAttribute.ServerConnection!, login: login, password: password);
        try
        {
            await ScalarAsync(
                """
                DECLARE @sql nvarchar(max) = N'CREATE USER ' + QUOTENAME(@login) + N' FOR LOGIN ' + QUOTENAME(@login) + N';';
                EXEC sys.sp_executesql @sql;
                SELECT 1;
                """, login: login);
            string runtime = SqlLoginSupport.ConnectionFor(DatabaseConnection, login, password);
            await using WebFactory factory = Host().WithSetting("OpenEhr:Storage:SqlServer:ConnectionString", runtime);
            using HttpClient client = factory.CreateClient();

            await AssertNotReadyAsync(
                factory, client, "SQL storage is not ready: the schema ledger dbo.SchemaVersion cannot be read; the runtime login needs SELECT on it.");

            await ScalarAsync(
                """
                DECLARE @sql nvarchar(max) = N'GRANT SELECT ON OBJECT::dbo.SchemaVersion TO ' + QUOTENAME(@login) + N';';
                EXEC sys.sp_executesql @sql;
                SELECT 1;
                """, login: login);

            // The ledger is now readable; the login lacks the rest of the runtime grants, so authority is what remains.
            await SqlHostWait.ObserveAsync(factory, DatabaseConnection, stopping => WaitUntilAsync(async () =>
            {
                using HttpResponseMessage ready = await client.GetAsync("/health/ready");
                stopping.ThrowIfCancellationRequested();
                using JsonDocument body = JsonDocument.Parse(await ready.Content.ReadAsStringAsync());
                return body.RootElement.GetProperty("message").GetString() == "SQL storage is not ready.";
            }));
        }
        finally
        {
            await ScalarAsync(
                """
                DECLARE @sql nvarchar(max) = N'DROP LOGIN ' + QUOTENAME(@login) + N';';
                EXEC sys.sp_executesql @sql;
                SELECT 1;
                """, SqlServerFactAttribute.ServerConnection!, login: login);
        }
    }

    [SqlServerFact]
    public async Task GivenAnActiveHost_WhenAnotherStarts_ThenItCannotMutateBeforeItTakesOver()
    {
        await CreateDatabaseAsync();
        await using WebFactory first = Host(applySchema: true);
        using HttpClient firstClient = first.CreateClient();
        await WaitForReadyAsync(first, firstClient);
        await using WebFactory second = Host();
        using HttpClient secondClient = second.CreateClient();

        await AssertUnavailableAsync(secondClient);
        ITemplateLifecycle lifecycle = second.Services.GetRequiredService<ITemplateLifecycle>();
        await Should.ThrowAsync<InvalidOperationException>(() => lifecycle.ProvisionAsync(new TenantId(Tenant), Pending, [], default));
        await Should.ThrowAsync<InvalidOperationException>(() => lifecycle.ProtectAsync(new TenantId(Tenant), Pending, new Dictionary<string, TemplateRevision>(), default));
        (await second.Logs.WaitForAsync(entry => entry.Message == "SQL template authority held by another instance.", 1, Deadline))
            .ShouldBeGreaterThanOrEqualTo(1);
        await AssertUnavailableAsync(secondClient);

        await first.DisposeAsync();
        await WaitForReadyAsync(second, secondClient);
    }

    [SqlServerFact]
    public async Task GivenAbandonedOwners_WhenAHostStarts_ThenItReconcilesOnlyItsServedTenantsAndExactNames()
    {
        await CreateDatabaseAsync();
        _folder.CopyBloodPressure(Tenant);
        _folder.CopyBloodPressure(5);
        await using (WebFactory seed = _folder.Configure(Host(applySchema: true), withBootstrapPath: true, Tenant, 5))
        {
            using HttpClient client = seed.CreateClient();
            await WaitForReadyAsync(seed, client);
        }

        await ScalarAsync(
            """
            INSERT dbo.TemplateProtection (TenantId, TemplateKey, OwnerId)
            SELECT TenantId, TemplateKey, CONVERT(varbinary(max), owners.Id)
            FROM dbo.Template CROSS JOIN (VALUES
                (N'fhir-connect:pending:abandoned'), (N'FHIR-connect:pending:abandoned'),
                (N'fhir-connect:pending'), (N'fhir-connect ')) AS owners(Id);
            SELECT 1;
            """);

        await using WebFactory factory = BootstrapFolder.Serve(Host(), Tenant, 6);
        using HttpClient restarted = factory.CreateClient();
        await WaitForReadyAsync(factory, restarted);

        (await OwnerCountAsync(Tenant, Pending)).ShouldBe(0);
        (await OwnerCountAsync(Tenant, "fhir-connect")).ShouldBe(1);
        (await OwnerCountAsync(Tenant, "FHIR-connect:pending:abandoned")).ShouldBe(1);
        (await OwnerCountAsync(Tenant, "fhir-connect:pending")).ShouldBe(1);
        (await OwnerCountAsync(Tenant, "fhir-connect ")).ShouldBe(1);
        (await OwnerCountAsync(5, Pending)).ShouldBe(1);
        (await OwnerCountAsync(5, "fhir-connect")).ShouldBe(1);

        await factory.DisposeAsync();
        await using WebFactory disabled = BootstrapFolder.Serve(
            new WebFactory().WithSetting("OpenEhr:Storage:Provider", "SqlServer")
                .WithSetting("OpenEhr:Storage:SqlServer:ConnectionString", DatabaseConnection), Tenant);
        using HttpClient withoutIntegration = disabled.CreateClient();
        await WaitForReadyAsync(disabled, withoutIntegration);
        (await OwnerCountAsync(Tenant, "fhir-connect")).ShouldBe(0);
        (await OwnerCountAsync(Tenant, "fhir-connect ")).ShouldBe(1);
    }

    [SqlServerFact]
    public async Task GivenHostedSqlLifecycleIsBusy_WhenReloaded_ThenItReturnsRetryable503AndKeepsTheEngine()
    {
        await CreateDatabaseAsync();
        _folder.CopyBloodPressure(Tenant);
        await using WebFactory factory = Host(applySchema: true);
        using HttpClient client = factory.CreateClient();
        await WaitForReadyAsync(factory, client);
        var registry = factory.Services.GetRequiredService<FhirConnectEngineRegistry>();
        var tenant = new TenantId(Tenant);
        registry.TryGet(tenant, out var original).ShouldBeTrue();
        string path = $"/tenant/{Tenant}/admin/fhir-connect/$reload";

        using var deadline = new CancellationTokenSource(Deadline);
        await using var connection = new SqlConnection(DatabaseConnection);
        await connection.OpenAsync(deadline.Token);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(deadline.Token);
        await using var command = new SqlCommand(
            """
            DECLARE @status int;
            EXEC @status = sys.sp_getapplock @Resource = @resource, @LockMode = 'Exclusive',
                @LockOwner = 'Transaction', @LockTimeout = 0;
            SELECT @status;
            """, connection, transaction);
        command.Parameters.Add(new SqlParameter("@resource", SqlDbType.NVarChar, 255) { Value = $"Ignixa.OpenEhr.Tenant.{tenant}" });
        ((int)(await command.ExecuteScalarAsync(deadline.Token))!).ShouldBeGreaterThanOrEqualTo(0);

        using HttpResponseMessage busy = await client.PostAsync(path, null, deadline.Token);

        busy.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        busy.Headers.RetryAfter.ShouldNotBeNull().Delta.ShouldBe(TimeSpan.FromSeconds(1));
        using var body = JsonDocument.Parse(await busy.Content.ReadAsStringAsync(deadline.Token));
        body.RootElement.GetProperty("code").GetInt32().ShouldBe(503);
        body.RootElement.GetProperty("message").GetString().ShouldBe("The server cannot reload FHIR Connect now; retry later.");
        body.RootElement.GetProperty("errors").GetArrayLength().ShouldBe(0);
        registry.TryGet(tenant, out var retained).ShouldBeTrue();
        retained.ShouldBeSameAs(original);

        await transaction.RollbackAsync(deadline.Token);
        using HttpResponseMessage retried = await client.PostAsync(path, null, deadline.Token);
        retried.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [SqlServerFact]
    public async Task GivenPendingCleanupFails_WhenReloadPublishes_ThenItReturnsSuccessAndRetriesOnlyThatOwner()
    {
        await CreateDatabaseAsync();
        await using WebFactory factory = Host(applySchema: true);
        using HttpClient client = factory.CreateClient();
        await WaitForReadyAsync(factory, client);
        _folder.CopyBloodPressure(Tenant);
        await ScalarAsync(FailPendingRelease);

        using HttpResponseMessage reload = await client.PostAsync($"/tenant/{Tenant}/admin/fhir-connect/$reload", null);

        reload.StatusCode.ShouldBe(HttpStatusCode.OK);
        factory.Services.GetRequiredService<FhirConnectEngineRegistry>().TryGet(new TenantId(Tenant), out _).ShouldBeTrue();
        (await ScalarAsync("SELECT COUNT(*) FROM dbo.TemplateProtection;")).ShouldBe(2);
        factory.Logs.Entries.ShouldContain(entry => entry.Message == "SQL pending template release failed; protection will be retained until cleanup succeeds.");
        factory.Logs.Entries.ShouldNotContain(entry => entry.Message.Contains("test-private-release-fault", StringComparison.Ordinal));

        var tenant = new TenantId(Tenant);
        TemplateRecord liveTemplate = (await factory.Services.GetRequiredService<ITemplateStore>()
            .GetAsync(tenant, BootstrapFolder.BloodPressureTemplateId, default))!;
        TemplateProvisionResult reserved =
            await factory.Services.GetRequiredService<ITemplateLifecycle>().ProvisionAsync(tenant, Live, [liveTemplate], default);
        reserved.Outcomes.ShouldBe([TemplateProvisionOutcome.Existing]);
        await ScalarAsync("DROP TRIGGER dbo.FailPendingRelease; SELECT 1;");
        await WaitUntilAsync(async () => await ScalarAsync("SELECT COUNT(*) FROM dbo.TemplateProtection;") == 2);
        (await OwnerCountAsync(Tenant, Live)).ShouldBe(1);
    }

    [SqlServerFact]
    public async Task GivenAReleaseRemainsFaultedAtShutdown_WhenAReplacementHostStarts_ThenItClearsTheAbandonedReservation()
    {
        await CreateDatabaseAsync();
        await using (WebFactory factory = Host(applySchema: true))
        {
            using HttpClient client = factory.CreateClient();
            await WaitForReadyAsync(factory, client);
            _folder.CopyBloodPressure(Tenant);
            await ScalarAsync(FailPendingRelease);
            using HttpResponseMessage reload = await client.PostAsync($"/tenant/{Tenant}/admin/fhir-connect/$reload", null);
            reload.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        (await ScalarAsync("SELECT COUNT(*) FROM dbo.TemplateProtection;")).ShouldBe(2);
        await ScalarAsync("DROP TRIGGER dbo.FailPendingRelease; SELECT 1;");

        await using WebFactory restarted = Host();
        using HttpClient restartedClient = restarted.CreateClient();
        await WaitForReadyAsync(restarted, restartedClient);
        (await ScalarAsync("SELECT COUNT(*) FROM dbo.TemplateProtection;")).ShouldBe(1);
        (await OwnerCountAsync(Tenant, "fhir-connect")).ShouldBe(1);
    }

    [SqlServerFact]
    public async Task GivenAnAuthoritySessionIsKilled_WhenThePoolStillWorks_ThenAdmissionClosesAndSyncIsCanceled()
    {
        await CreateDatabaseAsync();
        _folder.CopyBloodPressure(Tenant);
        var sourceStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sourceCanceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        IFhirSourceClient source = Substitute.For<IFhirSourceClient>();
        source.GetAsync(default, default!, default).ReturnsForAnyArgs(args => HoldSourceAsync(args.Arg<CancellationToken>()));
        await using WebFactory factory = Host(applySchema: true)
            .WithContainer(builder => builder.RegisterInstance(source).As<IFhirSourceClient>())
            .WithSetting("OpenEhr:FhirSync:Tenants:0:TenantId", "4")
            .WithSetting("OpenEhr:FhirSync:Tenants:0:Enabled", "true")
            .WithSetting("OpenEhr:FhirSync:Tenants:0:Interval", "01:00:00")
            .WithSetting("OpenEhr:FhirSync:Tenants:0:InitialStart", "2026-12-01T00:00:00Z")
            .WithSetting("OpenEhr:FhirSync:Tenants:0:TemplateId", BootstrapFolder.BloodPressureTemplateId);
        using HttpClient client = factory.CreateClient();
        await WaitForReadyAsync(factory, client);
        await sourceStarted.Task.WaitAsync(Deadline);
        CancellationToken stopping = factory.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
        var shutdownStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var continueShutdown = new ManualResetEventSlim();
        using CancellationTokenRegistration pauseShutdown = stopping.Register(() =>
        {
            // Hold the TestServer open while stopping has been signaled, to inspect the admission response.
            shutdownStarted.SetResult();
            continueShutdown.Wait(Deadline);
        });

        (await ScalarAsync(
            """
            DECLARE @spid int = (SELECT request_session_id FROM sys.dm_tran_locks
                WHERE resource_database_id = DB_ID() AND resource_type = 'APPLICATION' AND request_owner_type = 'SESSION');
            IF @spid IS NULL SELECT 0;
            ELSE BEGIN
                DECLARE @kill nvarchar(40) = N'KILL ' + CONVERT(nvarchar(10), @spid);
                EXEC sys.sp_executesql @kill;
                SELECT 1;
            END
            """)).ShouldBe(1);

        try
        {
            await shutdownStarted.Task.WaitAsync(Deadline);
            stopping.IsCancellationRequested.ShouldBeTrue();
            (await ScalarAsync("SELECT 1;")).ShouldBe(1);
            await AssertUnavailableAsync(client);
        }
        finally
        {
            continueShutdown.Set();
        }

        await sourceCanceled.Task.WaitAsync(Deadline);

        async Task<FhirSourceRead> HoldSourceAsync(CancellationToken cancellationToken)
        {
            sourceStarted.SetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                throw new InvalidOperationException("The delay should only finish by cancellation.");
            }
            finally
            {
                sourceCanceled.SetResult();
            }
        }
    }

    [SqlServerFact]
    public async Task GivenTheLossDiagnosticBlocks_WhenAuthorityDies_ThenActiveSyncAndHostStoppingAreSignaled()
    {
        await CreateDatabaseAsync();
        _folder.CopyBloodPressure(Tenant);
        using var lossLog = new BlockingLossLogger();
        var sourceStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sourceCanceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        IFhirSourceClient source = Substitute.For<IFhirSourceClient>();
        source.GetAsync(default, default!, default).ReturnsForAnyArgs(args => HoldSourceAsync(args.Arg<CancellationToken>()));
        await using WebFactory factory = Host(applySchema: true)
            .WithContainer(builder =>
            {
                builder.RegisterInstance(source).As<IFhirSourceClient>();
                builder.RegisterInstance(lossLog).As<ILogger<OpenEhrServerModule.SqlAuthorityService>>().ExternallyOwned();
            })
            .WithSetting("OpenEhr:FhirSync:Tenants:0:TenantId", "4")
            .WithSetting("OpenEhr:FhirSync:Tenants:0:Enabled", "true")
            .WithSetting("OpenEhr:FhirSync:Tenants:0:Interval", "01:00:00")
            .WithSetting("OpenEhr:FhirSync:Tenants:0:InitialStart", "2026-12-01T00:00:00Z")
            .WithSetting("OpenEhr:FhirSync:Tenants:0:TemplateId", BootstrapFolder.BloodPressureTemplateId);
        using HttpClient client = factory.CreateClient();
        await WaitForReadyAsync(factory, client);
        await sourceStarted.Task.WaitAsync(Deadline);
        var stopping = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenRegistration onStopping = factory.Services.GetRequiredService<IHostApplicationLifetime>()
            .ApplicationStopping.Register(() => stopping.TrySetResult());

        try
        {
            (await ScalarAsync(
                """
                DECLARE @spid int = (SELECT request_session_id FROM sys.dm_tran_locks
                    WHERE resource_database_id = DB_ID() AND resource_type = 'APPLICATION' AND request_owner_type = 'SESSION');
                IF @spid IS NULL SELECT 0;
                ELSE BEGIN
                    DECLARE @kill nvarchar(40) = N'KILL ' + CONVERT(nvarchar(10), @spid);
                    EXEC sys.sp_executesql @kill;
                    SELECT 1;
                END
                """)).ShouldBe(1);
            var diagnostic = await lossLog.Entered.Task.WaitAsync(Deadline);
            await Task.WhenAll(sourceCanceled.Task, stopping.Task).WaitAsync(TimeSpan.FromSeconds(5));
            lossLog.Calls.ShouldBe(1);
            diagnostic.Message.ShouldStartWith("SQL template authority was lost; admission is closed and the host is stopping.");
            diagnostic.Message.ShouldContain("Reason=session-unavailable Stage=renew");
            diagnostic.Exception.ShouldBeNull();
        }
        finally
        {
            lossLog.Release.Set();
            if (lossLog.Entered.Task.IsCompletedSuccessfully)
            {
                await lossLog.Exited.Task.WaitAsync(Deadline);
            }
        }

        async Task<FhirSourceRead> HoldSourceAsync(CancellationToken cancellationToken)
        {
            sourceStarted.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                throw new InvalidOperationException("The delay should only finish by cancellation.");
            }
            finally
            {
                sourceCanceled.TrySetResult();
            }
        }
    }

    public Task InitializeAsync() => Task.CompletedTask;

    private sealed class BlockingLossLogger : ILogger<OpenEhrServerModule.SqlAuthorityService>, IDisposable
    {
        private int _calls;

        internal TaskCompletionSource<(string Message, Exception? Exception)> Entered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal ManualResetEventSlim Release { get; } = new();

        internal TaskCompletionSource Exited { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal int Calls => Volatile.Read(ref _calls);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (eventId.Name == "AuthorityLost")
            {
                Interlocked.Increment(ref _calls);
                Entered.TrySetResult((formatter(state, exception), exception));
                Release.Wait(Deadline);
                Exited.TrySetResult();
            }
        }

        public void Dispose() => Release.Dispose();
    }

    public async Task DisposeAsync()
    {
        if (SqlServerFactAttribute.ServerConnection is { } server)
        {
            await ScalarAsync(
                """
                IF DB_ID(@name) IS NOT NULL
                BEGIN
                    DECLARE @sql nvarchar(max) = N'ALTER DATABASE ' + QUOTENAME(@name)
                        + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + QUOTENAME(@name);
                    EXEC sys.sp_executesql @sql;
                END
                SELECT 1;
                """, server);
        }
    }

    public void Dispose() => _folder.Dispose();

    private string DatabaseConnection =>
        new SqlConnectionStringBuilder(SqlServerFactAttribute.ServerConnection) { InitialCatalog = _database }.ConnectionString;

    private WebFactory Host(bool applySchema = false) =>
        _folder.Configure(new WebFactory(), withBootstrapPath: true, Tenant)
            .WithSetting("OpenEhr:Authentication:Mode", "LocalDemo")
            .WithSetting("OpenEhr:Storage:Provider", "SqlServer")
            .WithSetting("OpenEhr:Storage:SqlServer:ConnectionString", DatabaseConnection)
            .WithSetting("OpenEhr:Storage:SqlServer:ApplySchemaOnStartup", applySchema ? "true" : "false");

    private async Task CreateDatabaseAsync() =>
        await ScalarAsync(
            """
            DECLARE @sql nvarchar(max) = N'CREATE DATABASE ' + QUOTENAME(@name);
            EXEC sys.sp_executesql @sql;
            SELECT 1;
            """, SqlServerFactAttribute.ServerConnection!);

    private Task<int> OwnerCountAsync(int tenant, string owner) =>
        ScalarAsync(
            """
            SELECT COUNT(*) FROM dbo.TemplateProtection WHERE TenantId = @tenant
                AND OwnerId = CONVERT(varbinary(max), @owner) AND DATALENGTH(OwnerId) = DATALENGTH(@owner);
            """, tenant: tenant, owner: owner);

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Callers pass only constant SQL and bind all data.")]
    private async Task<int> ScalarAsync(
        string sql, string? server = null, int tenant = Tenant, string owner = "", string login = "", string password = "")
    {
        await using var connection = new SqlConnection(server ?? DatabaseConnection);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add(new SqlParameter("@name", SqlDbType.NVarChar, 128) { Value = _database });
        command.Parameters.Add(new SqlParameter("@tenant", SqlDbType.Int) { Value = tenant });
        command.Parameters.Add(new SqlParameter("@owner", SqlDbType.NVarChar, 128) { Value = owner });
        command.Parameters.Add(new SqlParameter("@login", SqlDbType.NVarChar, 128) { Value = login });
        command.Parameters.Add(new SqlParameter("@password", SqlDbType.NVarChar, 128) { Value = password });
        return (int)(await command.ExecuteScalarAsync())!;
    }

    private static async Task AssertUnavailableAsync(HttpClient client)
    {
        using HttpResponseMessage ready = await client.GetAsync("/health/ready");
        ready.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        using HttpResponseMessage request = await client.GetAsync($"/tenant/4/openehr/v1/ehr?marker={RefusalMarker}");
        request.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        request.Headers.RetryAfter.ShouldNotBeNull().Delta.ShouldBe(TimeSpan.FromSeconds(1));
        using JsonDocument body = JsonDocument.Parse(await request.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("message").GetString().ShouldBe("SQL storage is not ready.");
    }

    private Task AssertNotReadyAsync(WebFactory factory, HttpClient client, string reason) =>
        SqlHostWait.ObserveAsync(factory, DatabaseConnection, async stopping =>
        {
            await WaitUntilAsync(async () =>
            {
                using HttpResponseMessage ready = await client.GetAsync("/health/ready");
                stopping.ThrowIfCancellationRequested();
                using JsonDocument body = JsonDocument.Parse(await ready.Content.ReadAsStringAsync());
                return ready.StatusCode == HttpStatusCode.ServiceUnavailable && body.RootElement.GetProperty("message").GetString() == reason;
            });
            using HttpResponseMessage ready = await client.GetAsync("/health/ready", stopping);
            (ready.Headers.RetryAfter?.Delta).ShouldBe(TimeSpan.FromSeconds(1));
            using HttpResponseMessage live = await client.GetAsync("/health/live", stopping);
            live.StatusCode.ShouldBe(HttpStatusCode.OK);
        });

    private Task WaitForReadyAsync(WebFactory factory, HttpClient client) =>
        SqlHostWait.ObserveAsync(factory, DatabaseConnection, stopping => WaitUntilAsync(async () =>
        {
            using HttpResponseMessage ready = await client.GetAsync("/health/ready");
            stopping.ThrowIfCancellationRequested();
            return ready.IsSuccessStatusCode;
        }));

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        using var deadline = new CancellationTokenSource(Deadline);
        while (!await condition())
        {
            await Task.Delay(100, deadline.Token);
        }
    }
}
