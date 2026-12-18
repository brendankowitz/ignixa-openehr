// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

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

    [SqlServerFact]
    public async Task GivenAnIssuedRenewal_WhenItsConfirmationCrossesTheOldLocalCutoff_ThenItCannotReviveTheHolder()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        using var holder = new SqlTemplateAuthority(
            database, "fhir-connect:pending:", "fhir-connect", default, new SqlTemplateLeaseOptions(8, 1, 2));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        (await holder.TryAcquireAsync(default)).ShouldBeTrue();
        long acquired = Stopwatch.GetTimestamp();
        const string expirySql = "SELECT LeaseExpiresUtc FROM dbo.TemplateAuthorityLease WHERE LeaseId = 1;";
        DateTime originalExpiry = await TestSql.ScalarAsync<DateTime>(database, expirySql);

        await using var blocker = new SqlConnection(database);
        await blocker.OpenAsync(deadline.Token);
        await using var transaction = (SqlTransaction)await blocker.BeginTransactionAsync(deadline.Token);
        await using var command = blocker.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT @@SPID FROM dbo.TemplateAuthorityLease WITH (XLOCK, HOLDLOCK) WHERE LeaseId = 1;";
        int blockingSession = Convert.ToInt32(await command.ExecuteScalarAsync(deadline.Token), System.Globalization.CultureInfo.InvariantCulture);

        await Task.Delay(TimeSpan.FromSeconds(1), deadline.Token);
        Task renewal = holder.RenewAsync(deadline.Token);
        while (await TestSql.ScalarAsync<int>(
            database,
            "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE database_id = DB_ID() AND blocking_session_id = @blocker;",
            ("@blocker", blockingSession)) == 0)
        {
            await Task.Delay(20, deadline.Token);
        }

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
            while (await TestSql.ScalarAsync<DateTime>(database, expirySql) <= originalExpiry)
            {
                await Task.Delay(20, deadline.Token);
            }

            Stopwatch.GetElapsedTime(acquired).ShouldBeLessThan(TimeSpan.FromSeconds(6));
            renewal.IsCompleted.ShouldBeFalse();
            TimeSpan untilCutoff = TimeSpan.FromSeconds(6.1) - Stopwatch.GetElapsedTime(acquired);
            if (untilCutoff > TimeSpan.Zero)
            {
                await Task.Delay(untilCutoff, deadline.Token);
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
        DateTime confirmedExpiry = await TestSql.ScalarAsync<DateTime>(database, expirySql);
        await holder.RenewAsync(deadline.Token);
        (await holder.TryReleaseDrainedAsync(deadline.Token)).ShouldBeFalse();
        (await TestSql.ScalarAsync<DateTime>(database, expirySql)).ShouldBe(confirmedExpiry);
    }
}
