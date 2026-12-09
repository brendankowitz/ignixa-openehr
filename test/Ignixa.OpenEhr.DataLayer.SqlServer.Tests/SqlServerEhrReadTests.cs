// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>EHR and subject-link reads over rows seeded directly into a deployed database.</summary>
[Trait("Category", "Integration")]
public sealed class SqlServerEhrReadTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const int TenantValue = 1;
    private static readonly TenantId Tenant = new(TenantValue);
    private static readonly TenantId OtherTenant = new(2);

    [SqlServerFact]
    public async Task GivenSeededEhr_WhenRead_ThenItRoundTripsInItsTenantOnly()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        var store = new SqlServerOpenEhrStore(_ => database);
        Guid ehrId = Guid.NewGuid();
        Guid statusUid = Guid.NewGuid();
        var created = new DateTimeOffset(2026, 3, 4, 5, 6, 7, 891, TimeSpan.FromHours(9)).AddTicks(3);
        await StoreSeedRows.InsertEhrAsync(database, TenantValue, ehrId, "system ", created, statusUid);

        EhrRecord? read = await store.GetAsync(Tenant, ehrId, CancellationToken.None);

        read.ShouldBe(new EhrRecord(ehrId, "system ", created, statusUid));
        read!.TimeCreated.Offset.ShouldBe(TimeSpan.Zero);
        (await store.GetAsync(OtherTenant, ehrId, CancellationToken.None)).ShouldBeNull();
        (await store.GetAsync(Tenant, Guid.NewGuid(), CancellationToken.None)).ShouldBeNull();
    }

    [SqlServerFact]
    public async Task GivenSeededSubjectLinks_WhenFindingEhr_ThenOnlyTheExactSubjectInItsTenantMatches()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        var store = new SqlServerOpenEhrStore(_ => database);
        Guid ehrId = Guid.NewGuid();
        Guid spacedEhrId = Guid.NewGuid();
        DateTimeOffset created = DateTimeOffset.UnixEpoch;
        await StoreSeedRows.InsertEhrAsync(database, TenantValue, ehrId, StoreTestRm.SystemId, created, Guid.NewGuid());
        await StoreSeedRows.InsertEhrAsync(database, TenantValue, spacedEhrId, StoreTestRm.SystemId, created, Guid.NewGuid());
        await StoreSeedRows.InsertSubjectLinkAsync(database, TenantValue, ehrId, "patients", "p-1");
        await StoreSeedRows.InsertSubjectLinkAsync(database, TenantValue, spacedEhrId, "patients", "p-1 ");

        (await store.FindEhrIdAsync(Tenant, new SubjectKey("patients", "p-1"), CancellationToken.None)).ShouldBe(ehrId);
        (await store.FindEhrIdAsync(Tenant, new SubjectKey("patients", "p-1 "), CancellationToken.None)).ShouldBe(spacedEhrId);
        (await store.FindEhrIdAsync(Tenant, new SubjectKey("patients", "P-1"), CancellationToken.None)).ShouldBeNull();
        (await store.FindEhrIdAsync(Tenant, new SubjectKey("patients ", "p-1"), CancellationToken.None)).ShouldBeNull();
        (await store.FindEhrIdAsync(Tenant, new SubjectKey("Patients", "p-1"), CancellationToken.None)).ShouldBeNull();
        (await store.FindEhrIdAsync(Tenant, new SubjectKey("p-1", "patients"), CancellationToken.None)).ShouldBeNull();
        (await store.FindEhrIdAsync(OtherTenant, new SubjectKey("patients", "p-1"), CancellationToken.None)).ShouldBeNull();
    }
}
