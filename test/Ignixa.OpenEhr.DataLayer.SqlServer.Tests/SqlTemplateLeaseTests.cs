// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using System.Diagnostics;
using System.Reflection;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Templates;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

[Trait("Category", "Integration")]
public sealed class SqlTemplateLeaseTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private static readonly TenantId Tenant = new(1);
    private static readonly TemplateRecord Template = new("test", "<test/>", null, null, DateTimeOffset.UnixEpoch);
    private const string ExpirySql = "SELECT LeaseExpiresUtc FROM dbo.TemplateAuthorityLease WHERE LeaseId = 1;";

    [Fact]
    public void GivenAReleaseFault_WhenClassified_ThenDisposalIsNotRecoverableButContentionIs()
    {
        SqlServerOpenEhrStore.IsPendingReleaseFailure(new ObjectDisposedException(nameof(SqlTemplateAuthority))).ShouldBeFalse();
        SqlServerOpenEhrStore.IsPendingReleaseFailure(new TemplateLifecycleContentionException()).ShouldBeTrue();
    }

    [SqlServerFact]
    public async Task GivenTheSessionStillHoldsItsLock_WhenTheDatabaseGenerationChanges_ThenTheTransactionCannotProvision()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        using var holder = new SqlTemplateAuthority(database, "fhir-connect:pending:", "fhir-connect", default);
        var store = new SqlServerOpenEhrStore(holder, static () => { });
        (await holder.TryAcquireAsync(default)).ShouldBeTrue();
        await store.ReconcileTemplateProtectionAsync(new Dictionary<TenantId, bool> { [Tenant] = true }, default);

        await using var connection = new SqlConnection(database);
        await connection.OpenAsync();
        await using SqlCommand command = connection.CreateCommand();
        command.CommandText = "UPDATE dbo.TemplateAuthorityLease SET Generation = Generation + 1 WHERE LeaseId = 1;";
        (await command.ExecuteNonQueryAsync()).ShouldBe(1);

        await Should.ThrowAsync<InvalidOperationException>(() => store.ProvisionAsync(Tenant, "owner", [Template], default));
        holder.Lost.IsCompletedSuccessfully.ShouldBeTrue();
        holder.IsHeld.ShouldBeFalse();
        (await store.GetAsync(Tenant, Template.TemplateId, default)).ShouldBeNull();
    }

    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenATenantWriteLockIsBusy_WhenALifecycleWriteRefuses_ThenTheSameAuthorityRenewsPastItsOldCutoff(bool provision)
    {
        var lease = new SqlTemplateLeaseOptions(12, 1, 2);
        string database = await StoreSeedRows.DeployAsync(databases);
        using var holder = new SqlTemplateAuthority(
            database, "fhir-connect:pending:", "fhir-connect", default, lease);
        var store = new SqlServerOpenEhrStore(holder, static () => { });
        (await holder.TryAcquireAsync(default)).ShouldBeTrue();
        await store.ReconcileTemplateProtectionAsync(new Dictionary<TenantId, bool>(), default);

        await using var blocker = new SqlConnection(database);
        await blocker.OpenAsync();
        await using var transaction = (SqlTransaction)await blocker.BeginTransactionAsync();
        await SqlTenantWriteLock.AcquireAsync(transaction, Tenant, default);
        await holder.RenewAsync(default);
        holder.IsHeld.ShouldBeTrue();

        using var refusalDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var refusal = await Should.ThrowAsync<TemplateLifecycleContentionException>(() => provision
            ? store.ProvisionAsync(Tenant, "owner", [Template], refusalDeadline.Token)
            : (Task)store.ProtectAsync(Tenant, "owner", new Dictionary<string, TemplateRevision>(), refusalDeadline.Token));
        refusal.Message.ShouldBe("SQL template lifecycle could not acquire the tenant write lock.");

        // Re-baseline after refusal so periodic renewals run for a full local lease window under contention.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await holder.RenewAsync(deadline.Token);
        holder.IsHeld.ShouldBeTrue();
        long start = Stopwatch.GetTimestamp();
        DateTime previousExpiry = await TestSql.ScalarAsync<DateTime>(database, ExpirySql);
        TimeSpan oldLocalLeaseWindow = TimeSpan.FromSeconds(lease.LifetimeSeconds - lease.SafetyMarginSeconds);
        using var timer = new PeriodicTimer(holder.RenewalInterval);
        while (Stopwatch.GetElapsedTime(start) <= oldLocalLeaseWindow)
        {
            await timer.WaitForNextTickAsync(deadline.Token);
            await holder.RenewAsync(deadline.Token);
            holder.IsHeld.ShouldBeTrue();
            holder.Lost.IsCompleted.ShouldBeFalse();
        }

        (await TestSql.ScalarAsync<DateTime>(database, ExpirySql)).ShouldBeGreaterThan(previousExpiry);
        await transaction.RollbackAsync(deadline.Token);
        (await store.GetAsync(Tenant, Template.TemplateId, deadline.Token)).ShouldBeNull();
        (await store.ProvisionAsync(Tenant, "owner", [Template], deadline.Token)).Outcomes.ShouldBe([TemplateProvisionOutcome.Added]);
    }

    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenTheDefaultCommandTimeoutExceedsTheLeaseBudget_WhenPersistingTheLease_ThenOnlyTheSessionTimeoutIsCapped(bool renew)
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        var lease = new SqlTemplateLeaseOptions(8, 1, 2);
        using var holder = new SqlTemplateAuthority(
            database, "fhir-connect:pending:", "fhir-connect", default, lease);
        (await holder.TryAcquireAsync(default)).ShouldBeTrue();

        if (renew)
        {
            DateTime originalExpiry = await TestSql.ScalarAsync<DateTime>(database, ExpirySql);
            await WaitForDatabaseClockAfterAcquireAsync(database, originalExpiry, lease.LifetimeSeconds);
            await holder.RenewAsync(default);
            var isHeld = holder.IsHeld;
            var lost = holder.Lost.IsCompleted;
            (isHeld, lost).ShouldBe((true, false), "the holder must remain live immediately after renewal");
            (await TestSql.ScalarAsync<DateTime>(database, ExpirySql))
                .ShouldBeGreaterThan(originalExpiry, $"post-renewal authority state: IsHeld={isHeld}, Lost.IsCompleted={lost}");
        }

        // Takeover allows a full lease lifetime plus the ordinary writer's unchanged 30-second timeout.
        (await TestSql.ScalarAsync<int>(
            database,
            "SELECT DATEDIFF(second, LeaseExpiresUtc, TakeoverNotBeforeUtc) FROM dbo.TemplateAuthorityLease WHERE LeaseId = 1;"))
            .ShouldBe(38);

        // The dedicated session has a separate bound: the largest whole second strictly below 8 - 2 - 1 is 4.
        int workCommandTimeout = await holder.RunAsync(
            static (session, _) =>
            {
                using SqlCommand command = session.CreateCommand();
                return Task.FromResult(command.CommandTimeout);
            }, default);
        workCommandTimeout.ShouldBe(4);
        new SqlConnectionStringBuilder(holder.ConnectionString).CommandTimeout.ShouldBe(30);
    }

    [SqlServerFact]
    public async Task GivenOnlyTheDatabaseLeaseExpired_WhenRenewing_ThenItIsNotRevived()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        using var holder = new SqlTemplateAuthority(database, "fhir-connect:pending:", "fhir-connect", default);
        (await holder.TryAcquireAsync(default)).ShouldBeTrue();
        await ExpireDatabaseLeaseAsync(database);
        DateTime expired = await TestSql.ScalarAsync<DateTime>(database, ExpirySql);
        holder.IsHeld.ShouldBeTrue();

        await holder.RenewAsync(default);

        (await TestSql.ScalarAsync<DateTime>(database, ExpirySql)).ShouldBe(expired);
        holder.Lost.IsCompletedSuccessfully.ShouldBeTrue();
    }

    [SqlServerFact]
    public async Task GivenOnlyTheDatabaseLeaseExpired_WhenProvisioning_ThenTheGenerationFenceRefusesTheWrite()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        using var holder = new SqlTemplateAuthority(database, "fhir-connect:pending:", "fhir-connect", default);
        var store = new SqlServerOpenEhrStore(holder, static () => { });
        (await holder.TryAcquireAsync(default)).ShouldBeTrue();
        await store.ReconcileTemplateProtectionAsync(new Dictionary<TenantId, bool> { [Tenant] = true }, default);
        await ExpireDatabaseLeaseAsync(database);
        holder.IsHeld.ShouldBeTrue();

        await Should.ThrowAsync<InvalidOperationException>(() => store.ProvisionAsync(Tenant, "owner", [Template], default));

        holder.Lost.IsCompletedSuccessfully.ShouldBeTrue();
        (await store.GetAsync(Tenant, Template.TemplateId, default)).ShouldBeNull();
    }

    [SqlServerFact]
    public async Task GivenTheLeaseRowIsStalled_WhenCheckingAuthority_ThenTheHolderRemainsLiveAndRetries()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        using var holder = new SqlTemplateAuthority(database, "fhir-connect:pending:", "fhir-connect", default);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        (await holder.TryAcquireAsync(deadline.Token)).ShouldBeTrue();

        await using var blocker = new SqlConnection(database);
        await blocker.OpenAsync(deadline.Token);
        await using var transaction = (SqlTransaction)await blocker.BeginTransactionAsync(deadline.Token);
        await using var command = blocker.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT @@SPID FROM dbo.TemplateAuthorityLease WITH (XLOCK, HOLDLOCK) WHERE LeaseId = 1;";
        await command.ExecuteScalarAsync(deadline.Token);

        Task check = holder.CheckAsync(deadline.Token);
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(6), deadline.Token);
            holder.IsHeld.ShouldBeTrue();
            holder.Lost.IsCompleted.ShouldBeFalse();
            check.IsCompleted.ShouldBeFalse();
        }
        finally
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }

        await check.WaitAsync(deadline.Token);
        holder.IsHeld.ShouldBeTrue();
        var recovery = holder.TakeRecoveryDiagnostic().ShouldNotBeNull();
        recovery.Stage.ShouldBe("check");
        recovery.Attempts.ShouldBeGreaterThanOrEqualTo(1);
        holder.TakeRecoveryDiagnostic().ShouldBeNull();
    }

    [SqlServerFact]
    public async Task GivenAProbeIsStillInSql_WhenItsCallerCancels_ThenTheNextCallerCannotUseTheSession()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        using var holder = new SqlTemplateAuthority(database, "fhir-connect:pending:", "fhir-connect", default);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        (await holder.TryAcquireAsync(deadline.Token)).ShouldBeTrue();

        await using var blocker = new SqlConnection(database);
        await blocker.OpenAsync(deadline.Token);
        await using var transaction = (SqlTransaction)await blocker.BeginTransactionAsync(deadline.Token);
        await using var command = blocker.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT CONVERT(int, @@SPID) FROM dbo.TemplateAuthorityLease WITH (XLOCK, HOLDLOCK) WHERE LeaseId = 1;";
        int blockingSession = (int)(await command.ExecuteScalarAsync(deadline.Token))!;
        Task<int> first = holder.RunAsync<int>(static (_, _) => throw new InvalidOperationException("Unexpected work."), caller.Token);
        await WaitForBlockedRequestAsync(database, blockingSession, deadline.Token);
        await caller.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => first.WaitAsync(TimeSpan.FromSeconds(2), deadline.Token));

        Task<int> second = holder.RunAsync<int>(static (_, _) => throw new InvalidOperationException("Unexpected work."), deadline.Token);
        await Should.ThrowAsync<TemplateLifecycleContentionException>(() => second);
        await WaitForBlockedRequestAsync(database, blockingSession, deadline.Token);

        await transaction.RollbackAsync(deadline.Token);
        (await holder.RunAsync(static (_, _) => Task.FromResult(42), deadline.Token)).ShouldBe(42);
        holder.IsHeld.ShouldBeTrue();
        holder.TakeRecoveryDiagnostic().ShouldBeNull();
    }

    [SqlServerFact]
    public async Task GivenTheMonitorFencedTheHolderWhileWorkWasInFlight_WhenTheWorkResumes_ThenItRollsBack()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        using var holder = new SqlTemplateAuthority(
            database, "fhir-connect:pending:", "fhir-connect", default);
        var store = new SqlServerOpenEhrStore(holder, static () => { });
        (await holder.TryAcquireAsync(default)).ShouldBeTrue();
        await store.ReconcileTemplateProtectionAsync(new Dictionary<TenantId, bool> { [Tenant] = true }, default);

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var blocker = new SqlConnection(database);
        await blocker.OpenAsync(deadline.Token);
        await using var transaction = (SqlTransaction)await blocker.BeginTransactionAsync(deadline.Token);
        await using var command = blocker.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            DECLARE @count bigint;
            SELECT @count = COUNT_BIG(*) FROM dbo.TemplateProtection WITH (TABLOCKX, HOLDLOCK);
            SELECT CONVERT(int, @@SPID);
            """;
        int blockingSession = (int)(await command.ExecuteScalarAsync(deadline.Token))!;
        Task<TemplateProvisionResult> provision = store.ProvisionAsync(Tenant, "owner", [Template], deadline.Token);
        try
        {
            await WaitForBlockedRequestAsync(database, blockingSession, deadline.Token);
            var clock = (Lock)typeof(SqlTemplateAuthority).GetField("_leaseClock", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(holder)!;
            lock (clock)
            {
                typeof(SqlTemplateAuthority).GetField("_lastRenewalStarted", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(holder, Stopwatch.GetTimestamp() - (26 * Stopwatch.Frequency));
            }

            await holder.WatchExpiryAsync(deadline.Token);
            holder.Lost.IsCompletedSuccessfully.ShouldBeTrue();
            provision.IsCompleted.ShouldBeFalse();
        }
        finally
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }

        await Should.ThrowAsync<InvalidOperationException>(() => provision);
        (await store.GetAsync(Tenant, Template.TemplateId, default)).ShouldBeNull();
        // The persisted lease did not expire; only the monitor's local fence can explain refusal.
        (await TestSql.ScalarAsync<int>(
            database, "SELECT COUNT(*) FROM dbo.TemplateAuthorityLease WHERE LeaseExpiresUtc > SYSUTCDATETIME();"))
            .ShouldBe(1);
    }

    [SqlServerFact]
    public async Task GivenARenewalConfirmedAfterTheWaitBudget_WhenWatchingExpiry_ThenTheWindowExtendsFromIssueTime()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        using var holder = new SqlTemplateAuthority(
            database, "fhir-connect:pending:", "fhir-connect", default, new SqlTemplateLeaseOptions(14, 1, 2));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        (await holder.TryAcquireAsync(deadline.Token)).ShouldBeTrue();
        long acquired = Stopwatch.GetTimestamp();
        Task<long> expiry = ObserveExpiryAsync();

        await using var blocker = new SqlConnection(database);
        await blocker.OpenAsync(deadline.Token);
        await using var transaction = (SqlTransaction)await blocker.BeginTransactionAsync(deadline.Token);
        await using var command = blocker.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT CONVERT(int, @@SPID) FROM dbo.TemplateAuthorityLease WITH (XLOCK, HOLDLOCK) WHERE LeaseId = 1;";
        int blockingSession = (int)(await command.ExecuteScalarAsync(deadline.Token))!;

        TimeSpan untilIssue = TimeSpan.FromSeconds(2) - Stopwatch.GetElapsedTime(acquired);
        if (untilIssue > TimeSpan.Zero)
        {
            await Task.Delay(untilIssue, deadline.Token);
        }

        long beforeIssue = Stopwatch.GetTimestamp();
        Task renewal = holder.RenewAsync(deadline.Token);
        long afterIssue;
        try
        {
            await WaitForBlockedRequestAsync(database, blockingSession, deadline.Token);
            afterIssue = Stopwatch.GetTimestamp();
            await Task.Delay(TimeSpan.FromSeconds(7), deadline.Token);
            renewal.IsCompleted.ShouldBeFalse();
            holder.IsHeld.ShouldBeTrue();
        }
        finally
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }

        await renewal.WaitAsync(deadline.Token);
        holder.IsHeld.ShouldBeTrue();
        holder.TakeRecoveryDiagnostic().ShouldNotBeNull().Stage.ShouldBe("renew");

        // Issue-time expiry is at 12 seconds; confirmation-time expiry would be at least 19 seconds.
        long expired = await expiry;
        Stopwatch.GetElapsedTime(beforeIssue, expired).ShouldBeGreaterThanOrEqualTo(TimeSpan.FromSeconds(11.5));
        Stopwatch.GetElapsedTime(acquired, expired).ShouldBeGreaterThan(TimeSpan.FromSeconds(13));
        Stopwatch.GetElapsedTime(afterIssue, expired).ShouldBeLessThanOrEqualTo(TimeSpan.FromSeconds(16));
        holder.LossDiagnostic.ShouldNotBeNull().Reason.ShouldBe("local-cutoff");

        async Task<long> ObserveExpiryAsync()
        {
            await holder.WatchExpiryAsync(deadline.Token);
            return Stopwatch.GetTimestamp();
        }
    }

    [SqlServerFact]
    public async Task GivenAnIssuedRenewal_WhenItsConfirmationMissesTheCutoff_ThenTheHolderCannotRevive()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        using var holder = new SqlTemplateAuthority(
            database, "fhir-connect:pending:", "fhir-connect", default, new SqlTemplateLeaseOptions(8, 1, 2));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        (await holder.TryAcquireAsync(default)).ShouldBeTrue();
        long acquired = Stopwatch.GetTimestamp();
        DateTime originalExpiry = await TestSql.ScalarAsync<DateTime>(database, ExpirySql);

        await using var blocker = new SqlConnection(database);
        await blocker.OpenAsync(deadline.Token);
        await using var transaction = (SqlTransaction)await blocker.BeginTransactionAsync(deadline.Token);
        await using var command = blocker.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT @@SPID FROM dbo.TemplateAuthorityLease WITH (XLOCK, HOLDLOCK) WHERE LeaseId = 1;";
        int blockingSession = Convert.ToInt32(await command.ExecuteScalarAsync(deadline.Token), System.Globalization.CultureInfo.InvariantCulture);

        await Task.Delay(TimeSpan.FromSeconds(1), deadline.Token);
        Task renewal = holder.RenewAsync(deadline.Token);
        await WaitForBlockedRequestAsync(database, blockingSession, deadline.Token);

        // Let SQL complete successfully, but hold the real publication gate until after the old local cutoff.
        // A SQL lock alone can instead exercise SqlClient's command cancellation, never reaching publication.
        var clock = (Lock)typeof(SqlTemplateAuthority).GetField("_leaseClock", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(holder)!;
        using var releasePublication = new ManualResetEventSlim();
        var publicationBlocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task blockPublication = Task.Run(() =>
        {
            lock (clock)
            {
                publicationBlocked.SetResult();
                releasePublication.Wait(deadline.Token);
            }
        });
        try
        {
            await publicationBlocked.Task.WaitAsync(deadline.Token);
            await transaction.RollbackAsync(deadline.Token);
            while (await TestSql.ScalarAsync<DateTime>(database, ExpirySql) <= originalExpiry)
            {
                await Task.Delay(20, deadline.Token);
            }

            Stopwatch.GetElapsedTime(acquired).ShouldBeLessThan(TimeSpan.FromSeconds(6));
            renewal.IsCompleted.ShouldBeFalse();
            TimeSpan untilPublication = TimeSpan.FromSeconds(6.1) - Stopwatch.GetElapsedTime(acquired);
            if (untilPublication > TimeSpan.Zero)
            {
                await Task.Delay(untilPublication, deadline.Token);
            }
        }
        finally
        {
            releasePublication.Set();
            await blockPublication;
        }

        await renewal.WaitAsync(deadline.Token);
        // No subsequent lease read is allowed to be what first fences the old holder.
        holder.Lost.IsCompletedSuccessfully.ShouldBeTrue();
        holder.IsHeld.ShouldBeFalse();
        holder.LossDiagnostic.ShouldNotBeNull().Reason.ShouldBe("local-cutoff");
        DateTime confirmedExpiry = await TestSql.ScalarAsync<DateTime>(database, ExpirySql);
        await holder.RenewAsync(deadline.Token);
        (await holder.TryReleaseDrainedAsync(deadline.Token)).ShouldBeFalse();
        (await TestSql.ScalarAsync<DateTime>(database, ExpirySql)).ShouldBe(confirmedExpiry);
    }

    private static Task ExpireDatabaseLeaseAsync(string database) =>
        TestSql.ExecuteAsync(database, "UPDATE dbo.TemplateAuthorityLease SET LeaseExpiresUtc = DATEADD(second, -1, SYSUTCDATETIME()) WHERE LeaseId = 1;");

    private static async Task WaitForDatabaseClockAfterAcquireAsync(string database, DateTime originalExpiry, int lifetimeSeconds)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await using var connection = new SqlConnection(database);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CAST(CASE WHEN SYSUTCDATETIME() > DATEADD(second, -@lifetime, @expiry) THEN 1 ELSE 0 END AS bit);";
        command.Parameters.Add("@lifetime", SqlDbType.Int).Value = lifetimeSeconds;
        SqlParameter expiry = command.Parameters.Add("@expiry", SqlDbType.DateTime2);
        expiry.Scale = 7;
        expiry.Value = originalExpiry;

        try
        {
            await connection.OpenAsync(deadline.Token);
            while (await command.ExecuteScalarAsync(deadline.Token) is not true)
            {
                await Task.Delay(10, deadline.Token);
            }
        }
        catch (OperationCanceledException exception) when (deadline.IsCancellationRequested)
        {
            throw new TimeoutException("The database clock did not pass the lease acquisition instant within two seconds.", exception);
        }
    }

    private static async Task WaitForBlockedRequestAsync(string database, int blockingSession, CancellationToken cancellationToken)
    {
        while (await TestSql.ScalarAsync<int>(
            database,
            "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE database_id = DB_ID() AND blocking_session_id = @blocker;",
            ("@blocker", blockingSession)) == 0)
        {
            await Task.Delay(20, cancellationToken);
        }
    }
}
