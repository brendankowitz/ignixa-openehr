// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Tags;
using Ignixa.OpenEhr.Rm;
using ItemTag = Ignixa.OpenEhr.Domain.Tags.ItemTag;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// A deployed database of its own with a store that can purge: over test keys, with a clock stopped just after
/// <see cref="DeletedAt"/>. <see cref="SnapshotAsync"/> reads every row, so a test can compare all that a purge left.
/// </summary>
internal sealed class PurgeTestDatabase
{
    public const string PatientId = "patient-42";
    public const string LaterPatientId = "patient-43";

    public static readonly TenantId Tenant = new(1);
    public static readonly TenantId OtherTenant = new(2);
    public static readonly PurgeAudit Audit = new("admin-7", PurgeReason.GdprErasure);
    public static readonly DateTimeOffset DeletedAt = new(2026, 3, 4, 5, 6, 7, 89, TimeSpan.Zero);

    private PurgeTestDatabase(string database)
    {
        Database = database;
        Store = CreateStore(Keys);
    }

    public string Database { get; }

    public TestPurgeKeyProvider Keys { get; } = new(TestPurgeKeyProvider.FirstKey);

    public SqlServerOpenEhrStore Store { get; }

    public static async Task<PurgeTestDatabase> CreateAsync(SqlServerTestDatabases databases) =>
        new(await StoreSeedRows.DeployAsync(databases));

    public static SourceResourceKey PatientSource(string id) => new(TestWrites.SourceEndpoint, "Patient", id);

    /// <summary>Creates another store over the same database with <paramref name="keys"/>.</summary>
    public SqlServerOpenEhrStore CreateStore(IPurgeKeyProvider keys) =>
        new(_ => Database, new HmacSourceKeyDigester(keys), new StoppedClock());

    public Task<PurgeResult> PurgeAsync(PurgeTarget target, TenantId? tenantId = null, int maxRows = int.MaxValue) =>
        Store.PurgeAsync(tenantId ?? Tenant, target, Audit, maxRows, CancellationToken.None);

    public async Task CommitAsync(TenantId tenantId, ContributionWrite contribution, IngestionWrite? ingestion = null) =>
        (await Store.CommitAsync(tenantId, contribution, ingestion, CancellationToken.None)).ShouldBeOfType<CommitResult.Committed>();

    /// <summary>Creates an EHR without a subject and returns its id.</summary>
    public async Task<Guid> NewEhrAsync(TenantId tenantId, SubjectKey? subject = null)
    {
        var ehrId = Guid.NewGuid();
        await CommitAsync(tenantId, TestWrites.NewEhr(ehrId, Guid.NewGuid(), subject, TestRm.At(0)));
        return ehrId;
    }

    /// <summary>Creates a composition ingested from <paramref name="source"/>, associated only if asked, and returns its uid.</summary>
    public async Task<Guid> IngestCompositionAsync(TenantId tenantId, Guid ehrId, SourceVersionKey source, bool associate)
    {
        var uid = Guid.NewGuid();
        await CommitAsync(
            tenantId,
            TestWrites.CreateComposition(ehrId, uid, TestRm.At(1)),
            associate ? TestWrites.Ingestion(source, ehrId, uid) : TestWrites.Ingestion(source));
        return uid;
    }

    /// <summary>Records the source of a contribution ingested without a version id, which the store does not write yet.</summary>
    public Task InsertContributionSourceAsync(TenantId tenantId, Guid ehrId, Guid contributionUid, SourceResourceKey source) =>
        TestSql.ExecuteAsync(
            Database,
            """
            INSERT INTO dbo.ContributionSource (TenantId, EhrId, ContributionUid, SourceEndpoint, ResourceType, LogicalId)
            VALUES (@tenantId, @ehrId, @contributionUid,
                CAST(@endpoint AS nvarchar(max)), CAST(@type AS nvarchar(max)), CAST(@id AS nvarchar(max)));
            """,
            ("@tenantId", tenantId.Value),
            ("@ehrId", ehrId),
            ("@contributionUid", contributionUid),
            ("@endpoint", TestSql.CodeUnits(source.SourceEndpoint)),
            ("@type", TestSql.CodeUnits(source.ResourceType)),
            ("@id", TestSql.CodeUnits(source.LogicalId)));

    /// <summary>
    /// Commits an EHR with a row of every kind a purge removes: relinked from one FHIR Patient to another, a directory,
    /// and a composition of three versions that shares its first contribution with one composition before it and one
    /// after, was ingested from <c>obs-1</c> (and failed once more) and <c>obs-7</c>, and is tagged on two levels.
    /// </summary>
    public async Task<PurgeSeed> SeedEhrAsync(TenantId tenantId, PurgeSeed? sameIds = null)
    {
        PurgeSeed ids = sameIds ?? new PurgeSeed();
        await CommitAsync(
            tenantId,
            TestWrites.Contribution(
                ids.EhrId,
                TestRm.At(0),
                [
                    TestWrites.CreateEhrStatusVersion(
                        ids.StatusUid,
                        new SubjectKey(TestWrites.SourceEndpoint, PatientId),
                        TestRm.At(0),
                        scheme: SubjectLinkIdentity.FhirPatientScheme,
                        partyType: SubjectLinkIdentity.FhirPatientPartyType),
                ],
                new NewEhrWrite(ids.EhrId, TestRm.SystemId, TestRm.At(0))));
        await CommitAsync(
            tenantId,
            TestWrites.Contribution(
                ids.EhrId,
                TestRm.At(1),
                [
                    TestWrites.UpdateEhrStatusVersion(
                        ids.StatusUid,
                        2,
                        new SubjectKey(TestWrites.SourceEndpoint, LaterPatientId),
                        TestRm.At(1),
                        scheme: SubjectLinkIdentity.FhirPatientScheme,
                        partyType: SubjectLinkIdentity.FhirPatientPartyType),
                ]));
        await CommitAsync(
            tenantId,
            TestWrites.Contribution(
                ids.EhrId,
                TestRm.At(2),
                [
                    TestWrites.CreateCompositionVersion(ids.BeforeUid, TestRm.At(2)),
                    WithReading(TestWrites.CreateCompositionVersion(ids.CompositionUid, TestRm.At(2))),
                    TestWrites.CreateCompositionVersion(ids.AfterUid, TestRm.At(2)),
                ],
                uid: ids.SharedContributionUid));
        await InsertContributionSourceAsync(
            tenantId, ids.EhrId, ids.SharedContributionUid, TestWrites.SourceVersion("obs-7").Resource);
        await CommitAsync(
            tenantId,
            TestWrites.Contribution(
                ids.EhrId,
                TestRm.At(3),
                [WithReading(TestWrites.UpdateCompositionVersion(ids.CompositionUid, 2, TestRm.At(3)))],
                uid: ids.UpdateContributionUid),
            TestWrites.Ingestion(TestWrites.SourceVersion("obs-1", "1"), ids.EhrId, ids.CompositionUid, TestRm.At(3)));
        await CommitAsync(
            tenantId,
            TestWrites.Contribution(
                ids.EhrId,
                TestRm.At(4),
                [TestWrites.DeleteCompositionVersion(ids.CompositionUid, 3, TestRm.At(4))],
                uid: ids.DeleteContributionUid));
        await CommitAsync(tenantId, TestWrites.CreateFolder(ids.EhrId, ids.DirectoryUid, TestRm.At(5)));
        (await Store.RecordFailureAsync(tenantId, TestWrites.SourceVersion("obs-1", "2"), "gave up", 1, CancellationToken.None))
            .State.ShouldBe(ReceiptState.Failed);
        await TagAsync(tenantId, ids.EhrId, new ItemTagTarget(VersionedObjectKind.Composition, ids.CompositionUid), "a");
        await TagAsync(
            tenantId,
            ids.EhrId,
            new ItemTagTarget(VersionedObjectKind.Composition, ids.CompositionUid, TestRm.VersionId(ids.CompositionUid, 2).Value),
            "a",
            "b");
        await TagAsync(tenantId, ids.EhrId, new ItemTagTarget(VersionedObjectKind.Composition, ids.AfterUid), "a");
        return ids;
    }

    /// <summary>
    /// Commits what a purge of the seeded EHR must leave: another EHR of the tenant with its own rows of the same kinds
    /// and the same numeric path, the tenant's template and stored query, and the seeded ids again in another tenant.
    /// </summary>
    public async Task SeedSurvivorsAsync(PurgeSeed ids)
    {
        (await Store.AddAsync(
            Tenant, new(TestRm.TemplateId, TestRm.TemplateOptXml(), null, null, TestRm.At(0)), CancellationToken.None)).ShouldBeTrue();
        await TestSql.ExecuteAsync(
            Database,
            """
            INSERT INTO dbo.StoredQuery (TenantId, QualifiedName, Major, Minor, Patch, QueryType, Q, Saved)
            VALUES (1, N'org.example::kept', 1, 0, 0, N'AQL', N'SELECT e FROM EHR e', SYSUTCDATETIME());
            """);
        Guid ehrId = await NewEhrAsync(Tenant, new SubjectKey(TestWrites.SourceEndpoint, "patient-7"));
        var composition = Guid.NewGuid();
        ContributionWrite kept = TestWrites.Contribution(
            ehrId, TestRm.At(1), [WithReading(TestWrites.CreateCompositionVersion(composition, TestRm.At(1)))]);
        await CommitAsync(Tenant, kept, TestWrites.Ingestion(TestWrites.SourceVersion("obs-2"), ehrId, composition));
        await InsertContributionSourceAsync(Tenant, ehrId, kept.Uid, TestWrites.SourceVersion("obs-8").Resource);
        await TagAsync(Tenant, ehrId, new ItemTagTarget(VersionedObjectKind.Composition, composition), "a");
        await SeedEhrAsync(OtherTenant, ids);
    }

    /// <summary>Every row of every table but the schema ledger, as JSON, in ordinal order.</summary>
    public async Task<SortedDictionary<string, IReadOnlyList<string>>> SnapshotAsync()
    {
        var snapshot = new SortedDictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (string table in await TestSql.StringsAsync(Database, "SELECT name FROM sys.tables WHERE name <> N'SchemaVersion';"))
        {
            IReadOnlyList<string> rows = await TestSql.StringsAsync(
                Database,
                $"SELECT (SELECT t.* FOR JSON PATH, WITHOUT_ARRAY_WRAPPER, INCLUDE_NULL_VALUES) FROM dbo.[{table}] AS t;");
            snapshot.Add(table, [.. rows.Order(StringComparer.Ordinal)]);
        }

        return snapshot;
    }

    /// <summary>Fails unless the database holds exactly the rows of <paramref name="expected"/>.</summary>
    public async Task ShouldHoldAsync(IReadOnlyDictionary<string, IReadOnlyList<string>> expected, string? because = null)
    {
        SortedDictionary<string, IReadOnlyList<string>> actual = await SnapshotAsync();
        actual.Keys.ShouldBe(expected.Keys);
        foreach ((string table, IReadOnlyList<string> rows) in expected)
        {
            actual[table].ShouldBe(rows, $"{table} {because}");
        }
    }

    private async Task TagAsync(TenantId tenantId, Guid ehrId, ItemTagTarget target, params string[] keys) =>
        (await ((IItemTagStore)Store).ReplaceAsync(
            tenantId, ehrId, target, [.. keys.Select(key => new ItemTag(key, "value", null))], CancellationToken.None))
            .ShouldBeOfType<ItemTagResult.TagList>();

    // A numeric reading gives the version nodes below its root, and numeric facts.
    private static VersionWrite WithReading(VersionWrite version)
    {
        version.Data.ShouldBeOfType<Composition>().Content = [AqlTestData.BloodPressureObservation(("2025-01-01T00:00:00Z", 120, 80))];
        return version;
    }

    /// <summary>Stopped 9 ticks into the millisecond a tombstone keeps.</summary>
    private sealed class StoppedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DeletedAt.AddTicks(9);
    }
}
