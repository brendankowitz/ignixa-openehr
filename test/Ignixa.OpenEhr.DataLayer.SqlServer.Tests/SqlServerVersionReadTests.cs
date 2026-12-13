// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Versioned object, version and contribution reads over a history seeded directly into a deployed database:
/// contribution A holds the EHR_STATUS and version 1 of a COMPOSITION, B holds version 2, and C deletes it as
/// version 3 at the same instant as version 2.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerVersionReadTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const int TenantValue = 1;
    private const string Complete = "532";
    private static readonly TenantId Tenant = new(TenantValue);
    private static readonly TenantId OtherTenant = new(2);
    private static readonly DateTimeOffset T0 = new DateTimeOffset(2026, 3, 4, 5, 6, 7, 891, TimeSpan.FromHours(5)).AddTicks(4);
    private static readonly DateTimeOffset T1 = T0.AddMilliseconds(1);

    private readonly Guid _ehrId = Guid.NewGuid();
    private readonly Guid _compositionUid = Guid.NewGuid();
    private readonly Guid _statusUid = Guid.NewGuid();
    private readonly Guid _contributionA = Guid.NewGuid();
    private readonly Guid _contributionB = Guid.NewGuid();
    private readonly Guid _contributionC = Guid.NewGuid();
    private SeededVersion _status = null!;
    private SeededVersion _v1 = null!;
    private SeededVersion _v2 = null!;
    private SeededVersion _v3 = null!;

    [SqlServerFact]
    public async Task GivenSeededObjects_WhenReadingVersionedObjects_ThenKindAndCreationTimeRoundTripInTheirEhrAndTenantOnly()
    {
        SqlServerOpenEhrStore store = await SeedAsync();

        (await store.GetVersionedObjectAsync(Tenant, _ehrId, _compositionUid, CancellationToken.None))
            .ShouldBe(new VersionedObjectRecord(_compositionUid, _ehrId, VersionedObjectKind.Composition, T0));
        (await store.GetVersionedObjectAsync(Tenant, _ehrId, _statusUid, CancellationToken.None))
            .ShouldBe(new VersionedObjectRecord(_statusUid, _ehrId, VersionedObjectKind.EhrStatus, T0));
        (await store.GetVersionedObjectAsync(Tenant, Guid.NewGuid(), _compositionUid, CancellationToken.None)).ShouldBeNull();
        (await store.GetVersionedObjectAsync(OtherTenant, _ehrId, _compositionUid, CancellationToken.None)).ShouldBeNull();
    }

    [SqlServerFact]
    public async Task GivenSeededHistory_WhenReadingVersions_ThenEveryFieldRoundTripsInTrunkOrder()
    {
        SqlServerOpenEhrStore store = await SeedAsync();

        IReadOnlyList<VersionRecord> versions = await store.GetVersionsAsync(Tenant, _ehrId, _compositionUid, CancellationToken.None);
        VersionRecord? latest = await store.GetLatestVersionAsync(Tenant, _ehrId, _compositionUid, CancellationToken.None);
        VersionRecord? status = await store.GetLatestVersionAsync(Tenant, _ehrId, _statusUid, CancellationToken.None);

        versions.Select(Describe).ShouldBe([Expected(_v1), Expected(_v2), Expected(_v3)]);
        versions[0].Data.ShouldBeOfType<Composition>();
        versions[2].IsDeleted.ShouldBeTrue();
        versions[2].TimeCommitted.Offset.ShouldBe(TimeSpan.Zero);
        Describe(latest!).ShouldBe(Expected(_v3));
        Describe(status!).ShouldBe(Expected(_status, VersionedObjectKind.EhrStatus));
        status!.Data.ShouldBeOfType<EhrStatus>();
    }

    [SqlServerFact]
    public async Task GivenSeededHistory_WhenReadingOutsideTheObjectsEhrOrTenant_ThenNothingIsFound()
    {
        SqlServerOpenEhrStore store = await SeedAsync();
        Guid otherEhr = Guid.NewGuid();

        (await store.GetVersionsAsync(Tenant, otherEhr, _compositionUid, CancellationToken.None)).ShouldBeEmpty();
        (await store.GetVersionsAsync(OtherTenant, _ehrId, _compositionUid, CancellationToken.None)).ShouldBeEmpty();
        (await store.GetLatestVersionAsync(Tenant, otherEhr, _compositionUid, CancellationToken.None)).ShouldBeNull();
        (await store.GetLatestVersionAsync(OtherTenant, _ehrId, _compositionUid, CancellationToken.None)).ShouldBeNull();
        (await store.GetVersionAsync(Tenant, otherEhr, Uid(_v2), CancellationToken.None)).ShouldBeNull();
        (await store.GetVersionAsync(OtherTenant, _ehrId, Uid(_v2), CancellationToken.None)).ShouldBeNull();
        (await store.GetVersionAtTimeAsync(Tenant, otherEhr, _compositionUid, T1, CancellationToken.None)).ShouldBeNull();
        (await store.GetVersionAtTimeAsync(OtherTenant, _ehrId, _compositionUid, T1, CancellationToken.None)).ShouldBeNull();
    }

    [SqlServerFact]
    public async Task GivenSeededHistory_WhenReadingAVersionByUid_ThenOnlyTheExactUidMatches()
    {
        SqlServerOpenEhrStore store = await SeedAsync();
        string upperObjectPart = _compositionUid.ToString("D").ToUpperInvariant();

        VersionRecord? found = await store.GetVersionAsync(Tenant, _ehrId, Uid(_v2), CancellationToken.None);

        Describe(found!).ShouldBe(Expected(_v2));
        (await store.GetVersionAsync(Tenant, _ehrId, ObjectVersionId.Create(upperObjectPart, StoreTestRm.SystemId, 2), CancellationToken.None))
            .ShouldBeNull();
        (await store.GetVersionAsync(Tenant, _ehrId, ObjectVersionId.Create(_compositionUid.ToString("D"), "other.system", 2), CancellationToken.None))
            .ShouldBeNull();
        (await store.GetVersionAsync(Tenant, _ehrId, ObjectVersionId.Create("not-a-guid", StoreTestRm.SystemId, 2), CancellationToken.None))
            .ShouldBeNull();
        (await store.GetVersionAsync(Tenant, _ehrId, StoreTestRm.VersionUid(_compositionUid, 4), CancellationToken.None)).ShouldBeNull();
    }

    [SqlServerFact]
    public async Task GivenSeededHistory_WhenReadingAtATime_ThenTheLatestVersionCommittedByThenWinsAndTiesGoToTheHigherVersion()
    {
        SqlServerOpenEhrStore store = await SeedAsync();

        async Task<int?> VersionAt(DateTimeOffset time) =>
            (await store.GetVersionAtTimeAsync(Tenant, _ehrId, _compositionUid, time, CancellationToken.None))?.Version;

        (await VersionAt(T0.AddTicks(-1))).ShouldBeNull();
        (await VersionAt(T0)).ShouldBe(1);
        (await VersionAt(T1.AddTicks(-1))).ShouldBe(1);
        (await VersionAt(T1.ToOffset(TimeSpan.FromHours(-7)))).ShouldBe(3);
        (await VersionAt(DateTimeOffset.MaxValue)).ShouldBe(3);
    }

    [SqlServerFact]
    public async Task GivenSeededContribution_WhenRead_ThenItListsItsVersionsInContributionOrderWithinItsEhrAndTenant()
    {
        SqlServerOpenEhrStore store = await SeedAsync();

        ContributionRecord? contribution = await store.GetAsync(Tenant, _ehrId, _contributionA, CancellationToken.None);

        contribution.ShouldNotBeNull();
        contribution.Uid.ShouldBe(_contributionA);
        contribution.EhrId.ShouldBe(_ehrId);
        StoreTestRm.Json(contribution.Audit).ShouldBe(StoreTestRm.Json(StoreTestRm.Audit("contribution A")));
        contribution.TimeCommitted.ShouldBe(T0);
        contribution.Versions.Select(v => (v.Uid.Value, v.Kind)).ShouldBe(
        [
            (_status.VersionUid, VersionedObjectKind.EhrStatus),
            (_v1.VersionUid, VersionedObjectKind.Composition),
        ]);
        (await store.ExistsAsync(Tenant, _contributionA, CancellationToken.None)).ShouldBeTrue();
        (await store.GetAsync(Tenant, Guid.NewGuid(), _contributionA, CancellationToken.None)).ShouldBeNull();
        (await store.GetAsync(OtherTenant, _ehrId, _contributionA, CancellationToken.None)).ShouldBeNull();
        (await store.ExistsAsync(OtherTenant, _contributionA, CancellationToken.None)).ShouldBeFalse();
        (await store.GetAsync(Tenant, _ehrId, Guid.NewGuid(), CancellationToken.None)).ShouldBeNull();
        (await store.ExistsAsync(Tenant, Guid.NewGuid(), CancellationToken.None)).ShouldBeFalse();
    }

    private static ObjectVersionId Uid(SeededVersion version) => ObjectVersionId.Parse(version.VersionUid);

    private static (string?, Guid, Guid, VersionedObjectKind, int, string?, Guid, string, string, DateTimeOffset, string?) Describe(
        VersionRecord record) =>
        (record.Uid.Value,
         record.VersionedObjectUid,
         record.EhrId,
         record.Kind,
         record.Version,
         record.PrecedingVersionUid?.Value,
         record.ContributionUid,
         StoreTestRm.Json(record.CommitAudit),
         record.LifecycleState,
         record.TimeCommitted,
         record.Data is null ? null : StoreTestRm.Json(record.Data));

    private (string?, Guid, Guid, VersionedObjectKind, int, string?, Guid, string, string, DateTimeOffset, string?) Expected(
        SeededVersion version, VersionedObjectKind kind = VersionedObjectKind.Composition) =>
        (version.VersionUid,
         version.ObjectUid,
         _ehrId,
         kind,
         version.TrunkVersion,
         version.PrecedingVersionUid,
         version.ContributionUid,
         version.AuditJson,
         version.LifecycleState,
         version.TimeCommitted,
         version.DataJson);

    private async Task<SqlServerOpenEhrStore> SeedAsync()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        string v1Uid = StoreTestRm.VersionUid(_compositionUid, 1).Value!;
        string v2Uid = StoreTestRm.VersionUid(_compositionUid, 2).Value!;
        _status = new SeededVersion(
            _statusUid, 1, StoreTestRm.VersionUid(_statusUid, 1).Value!, null, _contributionA, 0,
            StoreTestRm.Json(StoreTestRm.Audit("status v1")), Complete, T0, StoreTestRm.Json(StoreTestRm.EhrStatus("status")), IsLatest: true);
        _v1 = new SeededVersion(
            _compositionUid, 1, v1Uid, null, _contributionA, 1,
            StoreTestRm.Json(StoreTestRm.Audit("v1")), Complete, T0, StoreTestRm.Json(StoreTestRm.Composition("first")), IsLatest: false);
        _v2 = new SeededVersion(
            _compositionUid, 2, v2Uid, v1Uid, _contributionB, 0,
            StoreTestRm.Json(StoreTestRm.Audit("v2")), Complete, T1, StoreTestRm.Json(StoreTestRm.Composition("second")), IsLatest: false);
        _v3 = new SeededVersion(
            _compositionUid, 3, StoreTestRm.VersionUid(_compositionUid, 3).Value!, v2Uid, _contributionC, 0,
            StoreTestRm.Json(StoreTestRm.Audit("v3")), OpenEhrTerms.LifecycleDeleted, T1, null, IsLatest: true);

        await StoreSeedRows.InsertEhrAsync(database, TenantValue, _ehrId, StoreTestRm.SystemId, T0, _statusUid);
        await StoreSeedRows.InsertVersionedObjectAsync(database, TenantValue, _ehrId, _compositionUid, 1, T0);
        await StoreSeedRows.InsertVersionedObjectAsync(database, TenantValue, _ehrId, _statusUid, 2, T0);
        await StoreSeedRows.InsertContributionAsync(
            database, TenantValue, _ehrId, _contributionA, StoreTestRm.Json(StoreTestRm.Audit("contribution A")), T0);
        await StoreSeedRows.InsertContributionAsync(
            database, TenantValue, _ehrId, _contributionB, StoreTestRm.Json(StoreTestRm.Audit("contribution B")), T1);
        await StoreSeedRows.InsertContributionAsync(
            database, TenantValue, _ehrId, _contributionC, StoreTestRm.Json(StoreTestRm.Audit("contribution C")), T1);

        // Inserted out of trunk and contribution order, so reads must order them.
        foreach (SeededVersion version in new[] { _v3, _v1, _status, _v2 })
        {
            await StoreSeedRows.InsertVersionAsync(database, TenantValue, _ehrId, version);
        }

        return new SqlServerOpenEhrStore(_ => database);
    }
}
