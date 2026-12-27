// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Templates;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

[Trait("Category", "Integration")]
public sealed class SqlTemplateAuthorityTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string Stable = "fhir-connect";
    private const string Prefix = "fhir-connect:pending:";
    private const string Pending = Prefix + "f9ece526-b721-4b85-99af-9b157fe2240c";
    private static readonly TenantId Tenant = new(1);
    private static readonly TemplateRecord Template = new("test", "<test/>", null, null, DateTimeOffset.UnixEpoch);

    [SqlServerFact]
    public async Task GivenAHostedStoreBeforeAuthority_WhenProtectionIsRequested_ThenNeitherMutationReachesSql()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        using var authority = new SqlTemplateAuthority(database, Prefix, Stable, default);
        var hosted = new SqlServerOpenEhrStore(authority, static () => throw new InvalidOperationException("No release was attempted."));

        await Should.ThrowAsync<InvalidOperationException>(() => hosted.ProvisionAsync(Tenant, Pending, [Template], default));
        await Should.ThrowAsync<InvalidOperationException>(() => hosted.ProtectAsync(Tenant, Pending, new Dictionary<string, TemplateRevision>(), default));
        (await hosted.GetAsync(Tenant, Template.TemplateId, default)).ShouldBeNull();

        var direct = new SqlServerOpenEhrStore(_ => database);
        (await direct.ProvisionAsync(Tenant, Pending, [Template], default)).Outcomes.ShouldBe([TemplateProvisionOutcome.Added]);
    }

    [SqlServerFact]
    public async Task GivenProtectionWrites_WhenSqlObservesTheMutatingSession_ThenBothLocksAreHeldForEveryMutation()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        var fixture = new SqlServerOpenEhrStore(_ => database);
        await fixture.ProvisionAsync(Tenant, Pending, [Template], default);
        await using var pooled = new SqlConnection(database);
        await pooled.OpenAsync();
        await using SqlCommand trigger = pooled.CreateCommand();
        trigger.CommandText =
            """
            CREATE TRIGGER dbo.ProveOwningSession ON dbo.TemplateProtection AFTER INSERT, DELETE AS
            IF APPLOCK_MODE(N'public', N'Ignixa.OpenEhr.TemplateAuthority', N'Session') <> N'Exclusive'
               OR APPLOCK_MODE(N'public', N'Ignixa.OpenEhr.Tenant.1', N'Transaction') <> N'Exclusive'
                THROW 51000, 'Protection mutation did not own both locks', 1;
            """;
        await trigger.ExecuteNonQueryAsync();

        using var authority = new SqlTemplateAuthority(database, Prefix, Stable, default);
        var hosted = new SqlServerOpenEhrStore(authority, static () => throw new InvalidOperationException("The owning session should release."));
        (await authority.TryAcquireAsync(default)).ShouldBeTrue();
        await hosted.ReconcileTemplateProtectionAsync(new Dictionary<TenantId, bool> { [Tenant] = true }, default);
        (await hosted.ProvisionAsync(Tenant, Pending, [Template], default)).Outcomes.ShouldBe([TemplateProvisionOutcome.Existing]);
        var revisions = new Dictionary<string, TemplateRevision> { [Template.TemplateId] = TemplateRevision.Of(Template.OptXml) };
        (await hosted.ProtectAsync(Tenant, Stable, revisions, default)).ShouldBe(TemplateProtectionResult.Protected);
        (await hosted.ProtectAsync(Tenant, Pending, new Dictionary<string, TemplateRevision>(), default))
            .ShouldBe(TemplateProtectionResult.Protected);
    }
}
