// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>Template publishing and reads against a deployed database.</summary>
[Trait("Category", "Integration")]
public sealed class SqlServerTemplateStoreTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private static readonly TenantId Tenant = new(1);
    private static readonly TenantId OtherTenant = new(2);
    private static readonly DateTimeOffset Created = new(2026, 3, 4, 5, 6, 7, 891, TimeSpan.FromHours(5));

    [SqlServerFact]
    public async Task GivenNewTemplate_WhenAdded_ThenItReadsBackEqualWithTheSameInstantInUtc()
    {
        SqlServerOpenEhrStore store = await CreateStoreAsync();
        var template = new TemplateRecord("vitals", "<template>vitals</template>", null, null, Created.AddTicks(1));

        bool added = await store.AddAsync(Tenant, template, CancellationToken.None);
        TemplateRecord? read = await store.GetAsync(Tenant, "vitals", CancellationToken.None);

        added.ShouldBeTrue();
        read.ShouldBe(template);
        read!.CreatedTimestamp.Offset.ShouldBe(TimeSpan.Zero);
        read.CreatedTimestamp.UtcTicks.ShouldBe(Created.AddTicks(1).UtcTicks);
    }

    [SqlServerFact]
    public async Task GivenExistingTemplateId_WhenAddedAgain_ThenItReturnsFalseAndKeepsTheFirst()
    {
        SqlServerOpenEhrStore store = await CreateStoreAsync();
        var first = new TemplateRecord("vitals", "<first/>", "Vitals", "openEHR-EHR-COMPOSITION.vitals.v1", Created);
        var second = new TemplateRecord("vitals", "<second/>", null, null, Created.AddDays(1));
        await store.AddAsync(Tenant, first, CancellationToken.None);

        bool added = await store.AddAsync(Tenant, second, CancellationToken.None);

        added.ShouldBeFalse();
        (await store.GetAsync(Tenant, "vitals", CancellationToken.None)).ShouldBe(first);
        (await store.ListAsync(Tenant, CancellationToken.None)).ShouldBe([first]);
    }

    [SqlServerFact]
    public async Task GivenIdsDifferingInCaseOrTrailingSpace_WhenReading_ThenEachMatchesOnlyItselfAndListsInOrdinalOrder()
    {
        SqlServerOpenEhrStore store = await CreateStoreAsync();
        string[] ids = ["vitals ", "b", "vitals", "B", "a"];
        foreach (string id in ids)
        {
            (await store.AddAsync(Tenant, new TemplateRecord(id, $"<{id.Trim()}/>", id, null, Created), CancellationToken.None))
                .ShouldBeTrue(id);
        }

        IReadOnlyList<TemplateRecord> listed = await store.ListAsync(Tenant, CancellationToken.None);

        listed.Select(t => t.TemplateId).ShouldBe(["B", "a", "b", "vitals", "vitals "]);
        foreach (string id in ids)
        {
            (await store.GetAsync(Tenant, id, CancellationToken.None))!.Concept.ShouldBe(id);
        }

        (await store.GetAsync(Tenant, "Vitals", CancellationToken.None)).ShouldBeNull();
        (await store.GetAsync(Tenant, "vitals  ", CancellationToken.None)).ShouldBeNull();
    }

    [SqlServerFact]
    public async Task GivenTemplateInOneTenant_WhenReadingAnotherTenant_ThenItIsInvisibleAndCanBeAddedThere()
    {
        SqlServerOpenEhrStore store = await CreateStoreAsync();
        var template = new TemplateRecord("vitals", "<template/>", null, null, Created);
        await store.AddAsync(Tenant, template, CancellationToken.None);

        (await store.GetAsync(OtherTenant, "vitals", CancellationToken.None)).ShouldBeNull();
        (await store.ListAsync(OtherTenant, CancellationToken.None)).ShouldBeEmpty();
        (await store.AddAsync(OtherTenant, template, CancellationToken.None)).ShouldBeTrue();
    }

    [SqlServerFact]
    public async Task GivenConcurrentAddsOfOneTemplateId_WhenTheyRace_ThenExactlyOneIsAdded()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        var store = new SqlServerOpenEhrStore(_ => database);

        bool[] results = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(i => Task.Run(() => store.AddAsync(
                Tenant,
                new TemplateRecord("vitals", $"<attempt{i}/>", null, null, Created),
                CancellationToken.None))));

        results.Count(added => added).ShouldBe(1);
        int rows = await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.Template WHERE TenantId = 1;");
        rows.ShouldBe(1);
    }

    private async Task<SqlServerOpenEhrStore> CreateStoreAsync()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        return new SqlServerOpenEhrStore(_ => database);
    }
}
