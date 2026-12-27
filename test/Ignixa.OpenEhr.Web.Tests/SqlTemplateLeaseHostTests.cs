// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using Autofac;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.DataLayer.SqlServer;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Web.Composition;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;

namespace Ignixa.OpenEhr.Web.Tests;

[Trait("Category", "Integration")]
[Collection(ProcessWideHttpEventSources.Name)]
public sealed class SqlTemplateLeaseHostTests : IAsyncLifetime
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(30);
    private readonly string _database = $"task4_lease_{Guid.NewGuid():N}";
    private bool _created;

    [SqlServerFact]
    public async Task GivenTheOwningSessionDies_WhenTheOldHostIsStillAlive_ThenTheStandbyDoesNotImmediatelyAdmit()
    {
        await DeployAsync();
        await using WebFactory first = Host();
        using HttpClient firstClient = first.CreateClient();
        await WaitForStatusAsync(first, firstClient, HttpStatusCode.OK, Deadline);
        await using WebFactory second = Host();
        using HttpClient secondClient = second.CreateClient();
        await WaitForStatusAsync(second, secondClient, HttpStatusCode.ServiceUnavailable, Deadline);

        using var drain = new ManualResetEventSlim();
        var stopping = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenRegistration pauseShutdown = first.Services.GetRequiredService<IHostApplicationLifetime>()
            .ApplicationStopping.Register(() =>
            {
                stopping.TrySetResult();
                drain.Wait(Deadline);
            });

        try
        {
            await KillAuthorityAsync();
            // The default renewal cadence is five seconds; don't allow the 25-second local cutoff to satisfy this.
            await stopping.Task.WaitAsync(TimeSpan.FromSeconds(8));
            (await ScalarAsync<int>("SELECT 1;")).ShouldBe(1);
            await AssertStatusAsync(firstClient, "/health/live", HttpStatusCode.OK);
            await AssertStatusAsync(firstClient, "/health/ready", HttpStatusCode.ServiceUnavailable);
            // Three polls of the acquisition loop can run while the old HTTP server is still alive.
            await Task.Delay(TimeSpan.FromSeconds(3));
            await AssertStatusAsync(secondClient, "/health/ready", HttpStatusCode.ServiceUnavailable);
        }
        finally
        {
            drain.Set();
        }
    }

    [SqlServerFact]
    public async Task GivenTheLeaseRowStallsBeforeCutoff_WhenRequestsArrive_ThenOnlyAuthorityBoundWorkWaitsOrIsRefused()
    {
        await DeployAsync();
        using var folder = new BootstrapFolder();
        folder.CopyBloodPressure(4);
        await using WebFactory factory = folder.ConfigureFhirIntegration(
            Lease(Host(commandTimeout: 5), 20, 1, 2), withBootstrapPath: true, 4);
        using HttpClient client = factory.CreateClient();
        await WaitForStatusAsync(factory, client, HttpStatusCode.OK, Deadline);

        const string reloadPath = "/tenant/4/admin/fhir-connect/$reload";
        string ehrPath = $"/tenant/4/openehr/v1/ehr/{Guid.NewGuid():D}";
        CancellationToken stopping = factory.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
        using var stallBudget = new CancellationTokenSource(TimeSpan.FromSeconds(16));
        await using var blocker = new SqlConnection(ConnectionString());
        await blocker.OpenAsync(stallBudget.Token);
        await using var transaction = (SqlTransaction)await blocker.BeginTransactionAsync(stallBudget.Token);
        await StallLeaseRenewalAsync(transaction, stallBudget.Token);
        await Task.Delay(TimeSpan.FromSeconds(6), stallBudget.Token);

        await AssertStatusAsync(client, "/health/ready", HttpStatusCode.OK, stallBudget.Token);
        using HttpResponseMessage created = await client.PutAsync(ehrPath, null, stallBudget.Token);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        await AssertStatusAsync(client, ehrPath, HttpStatusCode.OK, stallBudget.Token);

        // Do not wait for TestServer to finish aborting the reload while SQL is still blocked.
        using var recoveryBudget = new CancellationTokenSource(Deadline);
        Task<HttpResponseMessage> reload = client.PostAsync(reloadPath, null, recoveryBudget.Token);
        if (await Task.WhenAny(reload, Task.Delay(TimeSpan.FromSeconds(2), stallBudget.Token)) == reload)
        {
            (await reload).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        }

        stopping.IsCancellationRequested.ShouldBeFalse();
        await transaction.RollbackAsync(stallBudget.Token);

        using HttpResponseMessage completed = await reload;
        if (completed.StatusCode == HttpStatusCode.ServiceUnavailable)
        {
            using HttpResponseMessage retried = await client.PostAsync(reloadPath, null, recoveryBudget.Token);
            retried.StatusCode.ShouldBe(HttpStatusCode.OK);
        }
        else
        {
            completed.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        stopping.IsCancellationRequested.ShouldBeFalse();
    }

    [SqlServerFact]
    public async Task GivenTheLeaseRowStaysLocked_WhenTheLocalCutoffPasses_ThenTheIdleHostStopsBeforeTheLockIsReleased()
    {
        await DeployAsync();
        await using WebFactory factory = Lease(Host(), 16, 1, 2);
        using HttpClient client = factory.CreateClient();
        await WaitForStatusAsync(factory, client, HttpStatusCode.OK, Deadline);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenRegistration onStopping = factory.Services.GetRequiredService<IHostApplicationLifetime>()
            .ApplicationStopping.Register(() => stopped.TrySetResult());

        using var deadline = new CancellationTokenSource(Deadline);
        await using var blocker = new SqlConnection(ConnectionString());
        await blocker.OpenAsync(deadline.Token);
        await using var transaction = (SqlTransaction)await blocker.BeginTransactionAsync(deadline.Token);
        await StallLeaseRenewalAsync(transaction, deadline.Token);

        // No request can notice expiry for the host. Allow for the one-second renewal cadence and scheduling
        // around the 14-second cutoff while keeping the lock until ApplicationStopping has fired.
        await Task.Delay(TimeSpan.FromSeconds(10), deadline.Token);
        stopped.Task.IsCompleted.ShouldBeFalse();
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(8), deadline.Token);
        (await factory.Logs.WaitForAsync(entry => entry.EventId.Name == "AuthorityLost", 1, Deadline)).ShouldBe(1);
        var loss = factory.Logs.Entries.Single(entry => entry.EventId.Name == "AuthorityLost");
        loss.StateValue("Reason").ShouldBe("local-cutoff");
        loss.StateValue("Stage").ShouldBe("cutoff");
        loss.StateValue("ProbeStage").ShouldBe("renew");
        loss.StateValue("Attempts").ShouldNotBe("0");
        loss.Exception.ShouldBeNull();
        await transaction.RollbackAsync(deadline.Token);
    }

    [SqlServerFact]
    public async Task GivenRenewalIsBlocked_WhenTheHostStops_ThenItDoesNotWaitForTheProbeOrClearTheLease()
    {
        await DeployAsync();
        await using WebFactory factory = Lease(Host(), 30, 1, 2);
        using HttpClient client = factory.CreateClient();
        await WaitForStatusAsync(factory, client, HttpStatusCode.OK, Deadline);

        using var deadline = new CancellationTokenSource(Deadline);
        await using var blocker = new SqlConnection(ConnectionString());
        await blocker.OpenAsync(deadline.Token);
        await using var transaction = (SqlTransaction)await blocker.BeginTransactionAsync(deadline.Token);
        await StallLeaseRenewalAsync(transaction, deadline.Token);

        while (await ScalarAsync<int>(
            "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE database_id = DB_ID() AND blocking_session_id > 0;") == 0)
        {
            await Task.Delay(50, deadline.Token);
        }

        var service = factory.Services.GetRequiredService<OpenEhrServerModule.SqlAuthorityService>();
        await service.StopAsync(deadline.Token).WaitAsync(TimeSpan.FromSeconds(3), deadline.Token);
        await factory.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3), deadline.Token);
        await transaction.RollbackAsync(deadline.Token);

        (await ScalarAsync<int>("SELECT COUNT(*) FROM dbo.TemplateAuthorityLease WHERE OwnerId IS NOT NULL;")).ShouldBe(1);
    }

    [SqlServerFact]
    public async Task GivenAShorterStandbyConfiguration_WhenTheHolderDies_ThenTakeoverUsesThePersistedHolderDeadline()
    {
        await DeployAsync();
        await using WebFactory first = Lease(Host(commandTimeout: 2), 8, 1, 2);
        using HttpClient firstClient = first.CreateClient();
        await WaitForStatusAsync(first, firstClient, HttpStatusCode.OK, Deadline);
        await using WebFactory second = Lease(Host(commandTimeout: 1), 4, 1, 1);
        using HttpClient secondClient = second.CreateClient();
        await AssertStatusAsync(secondClient, "/health/ready", HttpStatusCode.ServiceUnavailable);
        await KillAuthorityAsync();

        long generation = await ScalarAsync<long>("SELECT Generation FROM dbo.TemplateAuthorityLease WHERE LeaseId = 1;");
        DateTime takeover = await ScalarAsync<DateTime>("SELECT TakeoverNotBeforeUtc FROM dbo.TemplateAuthorityLease WHERE LeaseId = 1;");
        (await ScalarAsync<int>(
            "SELECT DATEDIFF(second, LeaseExpiresUtc, TakeoverNotBeforeUtc) FROM dbo.TemplateAuthorityLease WHERE LeaseId = 1;"))
            .ShouldBe(10);
        await Task.Delay(TimeSpan.FromSeconds(6));
        await AssertStatusAsync(secondClient, "/health/ready", HttpStatusCode.ServiceUnavailable);
        (await ScalarAsync<long>("SELECT Generation FROM dbo.TemplateAuthorityLease WHERE LeaseId = 1;")).ShouldBe(generation);

        await WaitForStatusAsync(second, secondClient, HttpStatusCode.OK, Deadline);
        (await ScalarAsync<long>("SELECT Generation FROM dbo.TemplateAuthorityLease WHERE LeaseId = 1;")).ShouldBe(generation + 1);
        (await ScalarAsync<DateTime>("SELECT SYSUTCDATETIME();")).ShouldBeGreaterThanOrEqualTo(takeover);
    }

    [SqlServerFact]
    public async Task GivenATenantLockBlocksReconciliation_WhenItIsReleased_ThenTheSameHostBecomesReady()
    {
        await DeployAsync();
        await using var blocker = new SqlConnection(ConnectionString());
        await blocker.OpenAsync();
        await using var transaction = (SqlTransaction)await blocker.BeginTransactionAsync();
        await using SqlCommand command = blocker.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = N'Ignixa.OpenEhr.Tenant.4', @LockMode = N'Exclusive',
                @LockOwner = N'Transaction', @DbPrincipal = N'public', @LockTimeout = 0;
            SELECT @result;
            """;
        ((int)(await command.ExecuteScalarAsync())!).ShouldBe(0);
        await using WebFactory factory = Host();
        using HttpClient client = factory.CreateClient();

        await Task.Delay(TimeSpan.FromSeconds(8));
        await AssertStatusAsync(client, "/health/live", HttpStatusCode.OK);
        await AssertStatusAsync(client, "/health/ready", HttpStatusCode.ServiceUnavailable);
        await transaction.RollbackAsync();

        await WaitForStatusAsync(factory, client, HttpStatusCode.OK, Deadline);
        (await ScalarAsync<long>("SELECT Generation FROM dbo.TemplateAuthorityLease WHERE LeaseId = 1;")).ShouldBe(1);
    }

    [SqlServerFact]
    public async Task GivenAnAdmittedRequestDuringOrderlyStop_WhenItDrains_ThenTheStandbyCanTakeOverWithoutTheQuietPeriod()
    {
        await DeployAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        IAqlExecutor executor = Substitute.For<IAqlExecutor>();
        executor.ExecuteAsync(
                Arg.Any<TenantId>(), Arg.Any<AqlQuery>(), Arg.Any<IReadOnlyDictionary<string, object?>>(),
                Arg.Any<int?>(), Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns(_ => HoldRequestAsync());
        await using WebFactory first = Host()
            .WithSetting("OpenEhr:Api:Aql:Enabled", "true")
            .WithContainer(builder => builder.RegisterInstance(executor).As<IAqlExecutor>());
        using HttpClient firstClient = first.CreateClient();
        await WaitForStatusAsync(first, firstClient, HttpStatusCode.OK, Deadline);
        await using WebFactory second = Host();
        using HttpClient secondClient = second.CreateClient();
        string query = Uri.EscapeDataString("SELECT e/ehr_id/value AS id FROM EHR e");
        Task<HttpResponseMessage> request = firstClient.GetAsync($"/tenant/4/openehr/v1/query/aql?q={query}");
        using var stopDeadline = new CancellationTokenSource(Deadline);
        Task stop;
        try
        {
            await entered.Task.WaitAsync(Deadline);
            // Drive the hosted shutdown boundary explicitly. TestServer's application-stopping notification
            // alone does not reliably join host shutdown, and disposal aborts the HTTP client.
            stop = first.Services.GetRequiredService<OpenEhrServerModule.SqlAuthorityService>().StopAsync(stopDeadline.Token);
            await Task.Delay(TimeSpan.FromSeconds(2));
            await AssertStatusAsync(secondClient, "/health/ready", HttpStatusCode.ServiceUnavailable);
            (await ScalarAsync<int>("SELECT COUNT(*) FROM dbo.TemplateAuthorityLease WHERE OwnerId IS NOT NULL AND Generation = 1;"))
                .ShouldBe(1);
        }
        finally
        {
            release.TrySetResult();
        }

        using HttpResponseMessage drainedResponse = await request.WaitAsync(Deadline);
        await stop;
        (await ScalarAsync<int>("SELECT COUNT(*) FROM dbo.TemplateAuthorityLease WHERE OwnerId IS NULL AND Generation = 1;"))
            .ShouldBe(1);
        await first.DisposeAsync();
        await WaitForStatusAsync(second, secondClient, HttpStatusCode.OK, Deadline);

        async Task<AqlExecutionResult> HoldRequestAsync()
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(Deadline);
            // The test observes the request's lifetime, not an AQL result. The host handles this fixed test fault.
            throw new InvalidOperationException("The test request has drained.");
        }
    }

    [SqlServerFact]
    public async Task GivenAStandbyWait_WhenTheTestStopsTheHost_ThenFailureIdentifiesTheShutdown()
    {
        await DeployAsync();
        await using WebFactory owner = Host();
        using HttpClient ownerClient = owner.CreateClient();
        await WaitForStatusAsync(owner, ownerClient, HttpStatusCode.OK, Deadline);
        await using WebFactory standby = Host();
        using HttpClient client = standby.CreateDefaultClient(new StopAfterReadinessResponse(standby));
        (await standby.Logs.WaitForAsync(entry => entry.EventId.Name == "AuthorityHeld", 1, Deadline)).ShouldBe(1);

        InvalidOperationException failure = await Should.ThrowAsync<InvalidOperationException>(
            () => WaitForStatusAsync(standby, client, HttpStatusCode.OK, TimeSpan.FromSeconds(5)));

        failure.Message.ShouldContain("ApplicationStopping fired");
        failure.Message.ShouldContain(nameof(StopAfterReadinessResponse));
        failure.Message.ShouldContain("IsHeld=False, Lost=False");
        failure.Message.ShouldContain("generation=1, owner present=True");
        failure.Message.ShouldMatch(@"Event -?\d+: SQL template authority held by another instance\.");
        OperationCanceledException cause = failure.InnerException.ShouldBeOfType<OperationCanceledException>();
        cause.StackTrace.ShouldNotBeNull().ShouldContain(nameof(WaitForStatusAsync));
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (_created)
        {
            await ScalarAsync<int>(
                """
                DECLARE @sql nvarchar(max) = N'ALTER DATABASE ' + QUOTENAME(@name)
                    + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + QUOTENAME(@name);
                EXEC sys.sp_executesql @sql;
                SELECT 1;
                """, server: true);
        }
    }

    private async Task DeployAsync()
    {
        await ScalarAsync<int>(
            "DECLARE @sql nvarchar(max) = N'CREATE DATABASE ' + QUOTENAME(@name); EXEC sys.sp_executesql @sql; SELECT 1;",
            server: true);
        _created = true;
        await SchemaDeployer.DeployAsync(ConnectionString(), default);
    }

    private WebFactory Host(int commandTimeout = 30) => BootstrapFolder.Serve(
        new WebFactory()
            .WithSetting("OpenEhr:Authentication:Mode", "LocalDemo")
            .WithSetting("OpenEhr:Storage:Provider", "SqlServer")
            .WithSetting("OpenEhr:Storage:SqlServer:ConnectionString", ConnectionString(commandTimeout)), 4);

    private string ConnectionString(int commandTimeout = 30) =>
        new SqlConnectionStringBuilder(SqlServerFactAttribute.ServerConnection)
        {
            InitialCatalog = _database,
            CommandTimeout = commandTimeout,
        }.ConnectionString;

    private static WebFactory Lease(WebFactory factory, int lifetime, int renewal, int margin) => factory
        .WithSetting("OpenEhr:Storage:SqlServer:Lease:LifetimeSeconds", lifetime.ToString(System.Globalization.CultureInfo.InvariantCulture))
        .WithSetting("OpenEhr:Storage:SqlServer:Lease:RenewalIntervalSeconds", renewal.ToString(System.Globalization.CultureInfo.InvariantCulture))
        .WithSetting("OpenEhr:Storage:SqlServer:Lease:SafetyMarginSeconds", margin.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static async Task AssertStatusAsync(
        HttpClient client, string path, HttpStatusCode expected, CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await client.GetAsync(path, cancellationToken);
        response.StatusCode.ShouldBe(expected);
    }

    private static async Task StallLeaseRenewalAsync(SqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using SqlCommand command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            UPDATE dbo.TemplateAuthorityLease WITH (ROWLOCK) SET Generation = Generation WHERE LeaseId = 1;
            SELECT CASE WHEN @@ROWCOUNT = 1 THEN CONVERT(int, @@SPID) ELSE 0 END;
            """;
        int blocker = (int)(await command.ExecuteScalarAsync(cancellationToken))!;
        blocker.ShouldBeGreaterThan(0);

        command.CommandText =
            """
            SELECT COUNT(*) FROM sys.dm_exec_requests AS r
            JOIN sys.dm_tran_locks AS l ON l.request_session_id = r.session_id
            WHERE r.database_id = DB_ID() AND r.blocking_session_id = @blocker AND r.wait_type LIKE N'LCK[_]M[_]%'
                AND l.resource_database_id = DB_ID() AND l.resource_type = 'APPLICATION'
                AND l.request_owner_type = 'SESSION' AND l.request_status = 'GRANT';
            """;
        command.Parameters.Add(new SqlParameter("@blocker", SqlDbType.Int) { Value = blocker });
        while ((int)(await command.ExecuteScalarAsync(cancellationToken))! == 0)
        {
            await Task.Delay(100, cancellationToken);
        }
    }

    private Task WaitForStatusAsync(WebFactory factory, HttpClient client, HttpStatusCode status, TimeSpan timeout) =>
        SqlHostWait.ObserveAsync(factory, ConnectionString(), async stopping =>
        {
            using var deadline = new CancellationTokenSource(timeout);
            try
            {
                while (true)
                {
                    using HttpResponseMessage response = await client.GetAsync("/health/ready", deadline.Token);
                    stopping.ThrowIfCancellationRequested();
                    if (response.StatusCode == status)
                    {
                        return;
                    }

                    await Task.Delay(100, deadline.Token);
                }
            }
            catch (OperationCanceledException exception) when (deadline.IsCancellationRequested)
            {
                throw new TimeoutException("SQL readiness did not reach the expected status before the test deadline.", exception);
            }
        });

    private async Task KillAuthorityAsync()
    {
        (await ScalarAsync<int>(
            """
            DECLARE @spid int = (SELECT request_session_id FROM sys.dm_tran_locks
                WHERE resource_database_id = DB_ID() AND resource_type = 'APPLICATION' AND request_owner_type = 'SESSION'
                    AND request_status = 'GRANT');
            DECLARE @kill nvarchar(40) = N'KILL ' + CONVERT(nvarchar(10), @spid);
            EXEC sys.sp_executesql @kill;
            SELECT IIF(@spid IS NULL, 0, 1);
            """)).ShouldBe(1);
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Callers supply literal SQL; the generated database name is parameterized and quoted.")]
    private async Task<T> ScalarAsync<T>(string sql, bool server = false)
    {
        await using var connection = new SqlConnection(server ? SqlServerFactAttribute.ServerConnection : ConnectionString());
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add(new SqlParameter("@name", SqlDbType.NVarChar, 128) { Value = _database });
        return (T)(await command.ExecuteScalarAsync())!;
    }

    private sealed class StopAfterReadinessResponse(WebFactory factory) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            HttpResponseMessage response = await base.SendAsync(request, cancellationToken);
            factory.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
            return response;
        }
    }
}
