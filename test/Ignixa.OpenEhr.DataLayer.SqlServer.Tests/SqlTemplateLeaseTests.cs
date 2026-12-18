// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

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
    public async Task GivenNoRenewalConfirmation_WhenTheLocalWindowEnds_ThenANewRenewalCannotReviveTheHolder()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        using var holder = new SqlTemplateAuthority(
            database, "fhir-connect:pending:", "fhir-connect", default, new SqlTemplateLeaseOptions(4, 1, 1));
        (await holder.TryAcquireAsync(default)).ShouldBeTrue();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await holder.WatchExpiryAsync(deadline.Token);
        holder.Lost.IsCompletedSuccessfully.ShouldBeTrue();
        await holder.RenewAsync(deadline.Token);
        holder.IsHeld.ShouldBeFalse();
        (await holder.TryReleaseDrainedAsync(deadline.Token)).ShouldBeFalse();
    }
}
