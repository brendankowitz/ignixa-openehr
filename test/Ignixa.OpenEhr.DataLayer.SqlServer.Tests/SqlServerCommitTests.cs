// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using Microsoft.Data.SqlClient;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// What a SQL Server commit persists beyond the portable contract: the <c>dbo.Node</c> rows of every live composition
/// version, in the commit's own tenant, the exact matching of version uids, and that a write failing after earlier
/// rows were written keeps none of them.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerCommitTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const int InjectedFailure = 50901;

    private static readonly TenantId Tenant = new(1);
    private static readonly TenantId OtherTenant = new(2);

    [SqlServerFact]
    public async Task GivenNewEhrCommitWhoseFinalCheckpointWriteFails_WhenCommitted_ThenTheErrorSurfacesAndNoRowIsKept()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        await FailCheckpointWritesAsync(database);
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        var subject = new SubjectKey("patients", "rollback-1");
        SourceVersionKey receipt = TestWrites.SourceVersion();
        ContributionWrite write = TestWrites.Contribution(
            ehrId,
            TestRm.At(0),
            [
                TestWrites.CreateEhrStatusVersion(Guid.NewGuid(), subject, TestRm.At(0)),
                TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(0)),
            ],
            new NewEhrWrite(ehrId, TestRm.SystemId, TestRm.At(0)));

        SqlException failure = await Should.ThrowAsync<SqlException>(() => store.CommitAsync(
            Tenant, write, TestWrites.Ingestion(receipt, ehrId, compositionUid, TestRm.At(0)), CancellationToken.None));

        failure.Number.ShouldBe(InjectedFailure);
        (await CountRowsAsync(database, Tenant)).Where(table => table.Rows != 0).ShouldBeEmpty();
    }

    [SqlServerFact]
    public async Task GivenUpdateCommitWhoseFinalCheckpointWriteFails_WhenCommitted_ThenThePreviousLatestVersionAndIngestionStateRemain()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        SourceVersionKey firstReceipt = TestWrites.SourceVersion(versionId: "1");
        SourceVersionKey secondReceipt = TestWrites.SourceVersion(versionId: "2");
        await CommitAsync(store, Tenant, TestWrites.NewEhr(ehrId, Guid.NewGuid(), null, TestRm.At(0)));
        await CommitAsync(
            store,
            Tenant,
            TestWrites.CreateComposition(ehrId, compositionUid, TestRm.At(1), "first"),
            TestWrites.Ingestion(firstReceipt, ehrId, compositionUid, TestRm.At(1)));
        SourceReceipt pending = await store.RecordFailureAsync(Tenant, secondReceipt, "transient", 5, CancellationToken.None);
        IReadOnlyList<(string Table, int Rows)> before = await CountRowsAsync(database, Tenant);
        await FailCheckpointWritesAsync(database);

        SqlException failure = await Should.ThrowAsync<SqlException>(() => store.CommitAsync(
            Tenant,
            TestWrites.UpdateComposition(ehrId, compositionUid, 2, TestRm.At(2), "second"),
            TestWrites.Ingestion(secondReceipt, ehrId, compositionUid, TestRm.At(2)),
            CancellationToken.None));

        failure.Number.ShouldBe(InjectedFailure);
        (await CountRowsAsync(database, Tenant)).ShouldBe(before);
        VersionRecord latest = (await store.GetLatestVersionAsync(Tenant, ehrId, compositionUid, CancellationToken.None))!;
        latest.Version.ShouldBe(1);
        latest.Data.ShouldBeOfType<Composition>().Name!.Value.ShouldBe("first");
        (await store.GetReceiptAsync(Tenant, secondReceipt, CancellationToken.None)).ShouldBe(pending);
        (await store.GetCheckpointAsync(Tenant, firstReceipt.Resource.SourceEndpoint, CancellationToken.None))
            .ShouldBe(TestRm.At(1));
    }

    [SqlServerFact]
    public async Task GivenCompositionWithInvalidNodeId_WhenCommitted_ThenTheNodeIndexFailureSurfacesAndNoRowIsKept()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        VersionWrite composition = TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(0));
        composition.Data.ShouldBeOfType<Composition>().Content =
            [new Section { Name = new DvText { Value = "Section" }, ArchetypeNodeId = "at0001]/x[at0002" }];
        ContributionWrite write = TestWrites.Contribution(
            ehrId,
            TestRm.At(0),
            [TestWrites.CreateEhrStatusVersion(Guid.NewGuid(), new SubjectKey("patients", "bad-node-id"), TestRm.At(0)), composition],
            new NewEhrWrite(ehrId, TestRm.SystemId, TestRm.At(0)));

        InvalidOperationException failure = await Should.ThrowAsync<InvalidOperationException>(
            () => store.CommitAsync(Tenant, write, null, CancellationToken.None));

        failure.Message.ShouldContain("archetype_node_id");
        (await CountRowsAsync(database, Tenant)).Where(table => table.Rows != 0).ShouldBeEmpty();
    }

    [SqlServerFact]
    public async Task GivenCompositionCreatedUpdatedAndDeleted_WhenCommitted_ThenEachLiveVersionHasNodeRowsFromItsStoredJsonAndNothingElseHasAny()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        var ehrId = Guid.NewGuid();
        var statusUid = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();

        await CommitAsync(store, Tenant, TestWrites.NewEhr(ehrId, statusUid, null, TestRm.At(0)));
        await CommitAsync(store, Tenant, TestWrites.CreateComposition(ehrId, compositionUid, TestRm.At(1), "first"));
        await CommitAsync(store, Tenant, TestWrites.UpdateComposition(ehrId, compositionUid, 2, TestRm.At(2), "second"));
        await CommitAsync(store, Tenant, TestWrites.DeleteComposition(ehrId, compositionUid, 3, TestRm.At(3)));

        IReadOnlyList<(Guid ObjectUid, int TrunkVersion, int Nodes, bool RootIsStoredData)> nodes = await TestSql.QueryAsync(
            database,
            """
            SELECT n.ObjectUid, n.TrunkVersion, COUNT(*),
                   MAX(CASE WHEN n.Ordinal = 0 AND n.JsonFragment = v.DataJson
                            AND DATALENGTH(n.JsonFragment) = DATALENGTH(v.DataJson) THEN 1 ELSE 0 END)
            FROM dbo.Node AS n
            JOIN dbo.ObjectVersion AS v
                ON v.TenantId = n.TenantId AND v.EhrId = n.EhrId AND v.ObjectUid = n.ObjectUid AND v.TrunkVersion = n.TrunkVersion
            WHERE n.TenantId = 1
            GROUP BY n.ObjectUid, n.TrunkVersion
            ORDER BY n.TrunkVersion;
            """,
            reader => (reader.GetGuid(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3) == 1));

        nodes.ShouldBe([(compositionUid, 1, 1, true), (compositionUid, 2, 1, true)]);
    }

    [SqlServerFact]
    public async Task GivenObservationCommitWhoseFinalCheckpointWriteFails_WhenCommitted_ThenNoNumericFactOrPathIsKept()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        await FailCheckpointWritesAsync(database);
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        ContributionWrite write = TestWrites.Contribution(
            ehrId,
            TestRm.At(0),
            [
                TestWrites.CreateEhrStatusVersion(Guid.NewGuid(), new SubjectKey("patients", "numeric-rollback"), TestRm.At(0)),
                WithQuantity(TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(0)), 72.5),
            ],
            new NewEhrWrite(ehrId, TestRm.SystemId, TestRm.At(0)));

        SqlException failure = await Should.ThrowAsync<SqlException>(() => store.CommitAsync(
            Tenant, write, TestWrites.Ingestion(TestWrites.SourceVersion(), ehrId, compositionUid, TestRm.At(0)), CancellationToken.None));

        failure.Number.ShouldBe(InjectedFailure);
        (await CountRowsAsync(database, Tenant)).Where(table => table.Rows != 0).ShouldBeEmpty();
    }

    [SqlServerFact]
    public async Task GivenObservationCreatedUpdatedAndDeleted_WhenCommitted_ThenEachLiveVersionKeepsItsOwnFactsAndTheDeletionAddsNone()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        await CommitAsync(store, Tenant, TestWrites.NewEhr(ehrId, Guid.NewGuid(), null, TestRm.At(0)));

        await CommitAsync(
            store, Tenant, TestWrites.Contribution(ehrId, TestRm.At(1), [WithQuantity(TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(1)), 72.5)]));
        await CommitAsync(
            store, Tenant, TestWrites.Contribution(ehrId, TestRm.At(2), [WithQuantity(TestWrites.UpdateCompositionVersion(compositionUid, 2, TestRm.At(2)), 80)]));
        await CommitAsync(store, Tenant, TestWrites.DeleteComposition(ehrId, compositionUid, 3, TestRm.At(3)));

        IReadOnlyList<(int TrunkVersion, string Value)> facts = await TestSql.QueryAsync(
            database,
            """
            SELECT TrunkVersion, CONVERT(varchar(48), ExactValue)
            FROM dbo.NumericFact
            WHERE TenantId = 1 AND ObjectUid = @objectUid
            ORDER BY TrunkVersion;
            """,
            reader => (reader.GetInt32(0), reader.GetString(1)),
            ("@objectUid", compositionUid));

        facts.ShouldBe([(1, "72.500000000000000000"), (2, "80.000000000000000000")]);
        (await CountRowsAsync(database, Tenant)).ShouldContain(("NumericPath", 1));
    }

    [SqlServerFact]
    public async Task GivenEhrStatusAndCompositionVersionsCommitted_WhenReadingNumericFactCoverage_ThenOnlyIndexedLiveCompositionVersionsAreComplete()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        var ehrId = Guid.NewGuid();
        var ehrStatusUid = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        await CommitAsync(store, Tenant, TestWrites.NewEhr(ehrId, ehrStatusUid, null, TestRm.At(0)));
        await CommitAsync(store, Tenant, TestWrites.CreateComposition(ehrId, compositionUid, TestRm.At(1)));
        await CommitAsync(
            store, Tenant, TestWrites.Contribution(ehrId, TestRm.At(2), [WithQuantity(TestWrites.UpdateCompositionVersion(compositionUid, 2, TestRm.At(2)), 80)]));
        await CommitAsync(store, Tenant, TestWrites.DeleteComposition(ehrId, compositionUid, 3, TestRm.At(3)));

        IReadOnlyList<(bool IsComposition, int TrunkVersion, bool Complete, bool Trusted)> coverage = await TestSql.QueryAsync(
            database,
            """
            SELECT CONVERT(bit, CASE WHEN ObjectUid = @compositionUid THEN 1 ELSE 0 END), TrunkVersion, NumericFactsComplete, NumericFactsTrusted
            FROM dbo.ObjectVersion
            WHERE TenantId = 1 AND ObjectUid IN (@ehrStatusUid, @compositionUid)
            ORDER BY 1, TrunkVersion;
            """,
            reader => (reader.GetBoolean(0), reader.GetInt32(1), reader.GetBoolean(2), reader.GetBoolean(3)),
            ("@ehrStatusUid", ehrStatusUid),
            ("@compositionUid", compositionUid));

        coverage.ShouldBe([(false, 1, false, false), (true, 1, true, true), (true, 2, true, true), (true, 3, false, false)]);
    }

    [SqlServerFact]
    public async Task GivenSourceDeletionWithAuditProvenance_WhenReloadingTheTombstone_ThenItsAuditAndReceiptNameTheSameDeletion()
    {
        const string Description = "FHIR source deletion Observation/obs-1/_history/2 lastUpdated 2026-01-01T00:00:02.1234567+00:00";
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        await CommitAsync(store, Tenant, TestWrites.NewEhr(ehrId, Guid.NewGuid(), null, TestRm.At(0)));
        await CommitAsync(store, Tenant, TestWrites.CreateComposition(ehrId, compositionUid, TestRm.At(1)));
        ContributionWrite deletion = TestWrites.DeleteComposition(ehrId, compositionUid, 2, TestRm.At(2));
        deletion.Versions[0].CommitAudit.Description = new DvText { Value = Description };
        SourceVersionKey key = TestWrites.SourceVersion(logicalId: "obs-1", versionId: "2");
        await CommitAsync(store, Tenant, deletion, TestWrites.Ingestion(key));

        var reader = new SqlServerOpenEhrStore(_ => database);
        VersionRecord latest = (await reader.GetLatestVersionAsync(Tenant, ehrId, compositionUid, CancellationToken.None)).ShouldNotBeNull();
        SourceReceipt receipt = (await reader.GetReceiptAsync(Tenant, key, CancellationToken.None)).ShouldNotBeNull();

        latest.Data.ShouldBeNull();
        latest.CommitAudit.Description.ShouldNotBeNull().Value.ShouldBe(Description);
        latest.ContributionUid.ShouldBe(deletion.Uid);
        receipt.State.ShouldBe(ReceiptState.Committed);
        receipt.ContributionUid.ShouldBe(deletion.Uid);
    }

    [SqlServerFact]
    public async Task GivenCoincidingEhrObjectAndContributionIdsInTwoTenants_WhenCommitted_ThenEachTenantHasOnlyItsOwnNodeRowsAndVersions()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        var ehrId = Guid.NewGuid();
        var statusUid = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        var contributionUid = Guid.NewGuid();
        foreach ((TenantId tenant, string name) in new[] { (Tenant, "tenant one"), (OtherTenant, "tenant two") })
        {
            await CommitAsync(store, tenant, TestWrites.NewEhr(ehrId, statusUid, null, TestRm.At(0)));
            await CommitAsync(
                store,
                tenant,
                TestWrites.Contribution(
                    ehrId, TestRm.At(1), [TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(1), name)], uid: contributionUid));
        }

        await CommitAsync(store, Tenant, TestWrites.DeleteComposition(ehrId, compositionUid, 2, TestRm.At(2)));

        IReadOnlyList<(int TenantId, int TrunkVersion, string Name)> roots = await TestSql.QueryAsync(
            database,
            """
            SELECT TenantId, TrunkVersion, JSON_VALUE(JsonFragment, '$.name.value')
            FROM dbo.Node
            WHERE EhrId = @ehrId AND ObjectUid = @objectUid AND Ordinal = 0
            ORDER BY TenantId, TrunkVersion;
            """,
            reader => (reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2)),
            ("@ehrId", ehrId),
            ("@objectUid", compositionUid));
        roots.ShouldBe([(1, 1, "tenant one"), (2, 1, "tenant two")]);
        (await store.GetLatestVersionAsync(Tenant, ehrId, compositionUid, CancellationToken.None))!.Data.ShouldBeNull();
        (await store.GetLatestVersionAsync(OtherTenant, ehrId, compositionUid, CancellationToken.None))!
            .Data.ShouldBeOfType<Composition>().Name!.Value.ShouldBe("tenant two");
    }

    [SqlServerFact]
    public async Task GivenExpectedPrecedingUidDifferingFromTheLatestOnlyInCase_WhenCommitted_ThenVersionConflictAndNothingIsApplied()
    {
        (_, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        await CommitAsync(store, Tenant, TestWrites.NewEhr(ehrId, Guid.NewGuid(), null, TestRm.At(0)));
        await CommitAsync(store, Tenant, TestWrites.CreateComposition(ehrId, compositionUid, TestRm.At(1)));
        ObjectVersionId upperCased = ObjectVersionId.Create(compositionUid.ToString("D").ToUpperInvariant(), TestRm.SystemId, 1);
        ContributionWrite update = TestWrites.Contribution(
            ehrId, TestRm.At(2), [TestWrites.UpdateCompositionVersion(compositionUid, 2, TestRm.At(2), "never", upperCased)]);

        CommitResult result = await store.CommitAsync(Tenant, update, null, CancellationToken.None);

        CommitResult.VersionConflict conflict = result.ShouldBeOfType<CommitResult.VersionConflict>();
        conflict.VersionedObjectUid.ShouldBe(compositionUid);
        conflict.LatestVersionUid.Value.ShouldBe(TestRm.VersionId(compositionUid, 1).Value);
        (await store.GetLatestVersionAsync(Tenant, ehrId, compositionUid, CancellationToken.None))!.Version.ShouldBe(1);
        (await store.ExistsAsync(Tenant, update.Uid, CancellationToken.None)).ShouldBeFalse();
    }

    [SqlServerFact]
    public async Task GivenAuditsNamingALeapSecond_WhenCommittedAtTheInstantItRollsOverTo_ThenCommittedAndTheAuditTextIsStoredAsWritten()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        const string LeapSecond = "2016-12-31T23:59:60.500Z";
        var rolledOver = new DateTimeOffset(2017, 1, 1, 0, 0, 0, 500, TimeSpan.Zero);
        await CommitAsync(store, Tenant, TestWrites.NewEhr(ehrId, Guid.NewGuid(), null, new DateTimeOffset(2016, 12, 31, 0, 0, 0, TimeSpan.Zero)));
        VersionWrite version = TestWrites.CreateCompositionVersion(compositionUid, rolledOver);
        version.CommitAudit.TimeCommitted = new DvDateTime { Value = LeapSecond };
        ContributionWrite write = TestWrites.Contribution(ehrId, rolledOver, [version]);
        write.Audit.TimeCommitted = new DvDateTime { Value = LeapSecond };

        await CommitAsync(store, Tenant, write);

        IReadOnlyList<(string Table, string TimeCommitted, DateTime Indexed)> stored = await TestSql.QueryAsync(
            database,
            """
            SELECT 'Contribution', JSON_VALUE(AuditJson, '$.time_committed.value'), TimeCommitted
            FROM dbo.Contribution WHERE TenantId = 1 AND ContributionUid = @contributionUid
            UNION ALL
            SELECT 'ObjectVersion', JSON_VALUE(AuditJson, '$.time_committed.value'), TimeCommitted
            FROM dbo.ObjectVersion WHERE TenantId = 1 AND ObjectUid = @objectUid;
            """,
            reader => (reader.GetString(0), reader.GetString(1), reader.GetDateTime(2)),
            ("@contributionUid", write.Uid),
            ("@objectUid", compositionUid));
        stored.ShouldBe(
            [("Contribution", LeapSecond, rolledOver.UtcDateTime), ("ObjectVersion", LeapSecond, rolledOver.UtcDateTime)],
            ignoreOrder: true);
    }

    // The failures below carry InMemory's fixed messages: exception text reaches logs, so it names no EHR, object or
    // version, any of which can lead back to a patient.
    [SqlServerFact]
    public async Task GivenAssociationForAnotherEhr_WhenCommitted_ThenTheFixedMessageNamesNoIdentifier()
    {
        (_, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        var ehrId = Guid.NewGuid();
        var otherEhrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();

        ArgumentException failure = await Should.ThrowAsync<ArgumentException>(() => store.CommitAsync(
            Tenant,
            TestWrites.CreateComposition(ehrId, compositionUid, TestRm.At(1)),
            TestWrites.Ingestion(TestWrites.SourceVersion(), otherEhrId, compositionUid, TestRm.At(1)),
            CancellationToken.None));

        ShouldBeFixed(failure, "The association's EHR must match the contribution's EHR.", ehrId, otherEhrId, compositionUid);
        failure.ParamName.ShouldBe("ingestion");
    }

    [SqlServerFact]
    public async Task GivenAssociationTargetingAnObjectOutsideTheContributionAndEhr_WhenCommitted_ThenTheFixedMessageNamesNoIdentifier()
    {
        (_, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        var strayUid = Guid.NewGuid();
        await CommitAsync(store, Tenant, TestWrites.NewEhr(ehrId, Guid.NewGuid(), null, TestRm.At(0)));

        ArgumentException failure = await Should.ThrowAsync<ArgumentException>(() => store.CommitAsync(
            Tenant,
            TestWrites.CreateComposition(ehrId, compositionUid, TestRm.At(1)),
            TestWrites.Ingestion(TestWrites.SourceVersion(), ehrId, strayUid, TestRm.At(1)),
            CancellationToken.None));

        ShouldBeFixed(
            failure, "The associated versioned object must belong to the contribution or its EHR.", ehrId, compositionUid, strayUid);
        failure.ParamName.ShouldBe("ingestion");
    }

    [SqlServerFact]
    public async Task GivenUpdateSkippingATrunkVersion_WhenCommitted_ThenTheFixedMessageNamesNoIdentifierAndTheContribution()
    {
        (_, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        await CommitAsync(store, Tenant, TestWrites.NewEhr(ehrId, Guid.NewGuid(), null, TestRm.At(0)));
        await CommitAsync(store, Tenant, TestWrites.CreateComposition(ehrId, compositionUid, TestRm.At(1)));
        ContributionWrite skipping = TestWrites.Contribution(
            ehrId,
            TestRm.At(2),
            [TestWrites.UpdateCompositionVersion(compositionUid, 3, TestRm.At(2), expectedPreceding: TestRm.VersionId(compositionUid, 1))]);

        ArgumentException failure = await Should.ThrowAsync<ArgumentException>(
            () => store.CommitAsync(Tenant, skipping, null, CancellationToken.None));

        ShouldBeFixed(failure, "A version's trunk number must be one more than its predecessor's.", ehrId, compositionUid);
        failure.ParamName.ShouldBe("contribution");
    }

    [SqlServerFact]
    public async Task GivenUpdateCommittedBeforeItsPredecessor_WhenCommitted_ThenTheFixedMessageNamesNoIdentifierAndTheContribution()
    {
        (_, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        await CommitAsync(store, Tenant, TestWrites.NewEhr(ehrId, Guid.NewGuid(), null, TestRm.At(0)));
        await CommitAsync(store, Tenant, TestWrites.CreateComposition(ehrId, compositionUid, TestRm.At(2)));

        ArgumentException failure = await Should.ThrowAsync<ArgumentException>(() => store.CommitAsync(
            Tenant, TestWrites.UpdateComposition(ehrId, compositionUid, 2, TestRm.At(1)), null, CancellationToken.None));

        ShouldBeFixed(failure, "A version is committed earlier than the version it follows.", ehrId, compositionUid);
        failure.ParamName.ShouldBe("contribution");
    }

    [SqlServerFact]
    public async Task GivenTimeBeforeEhrCreationAndMismatchedSubject_WhenCommitted_ThenSubjectLinkMismatchWins()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        await CommitAsync(store, Tenant, TestWrites.NewEhr(ehrId, Guid.NewGuid(), new SubjectKey("test-ns", "actual"), TestRm.At(2)));
        IReadOnlyList<(string Table, int Rows)> before = await CountRowsAsync(database, Tenant);
        ContributionWrite write = TestWrites.CreateComposition(ehrId, compositionUid, TestRm.At(1)) with
        {
            ExpectedSubject = new SubjectKey("test-ns", "unexpected"),
        };

        CommitResult result = await store.CommitAsync(
            Tenant, write, TestWrites.Ingestion(TestWrites.SourceVersion()), CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectLinkMismatch(ehrId));
        (await CountRowsAsync(database, Tenant)).ShouldBe(before);
    }

    [SqlServerFact]
    public async Task GivenEhrWhoseStoredStatusHasNoData_WhenACompositionIsCommitted_ThenTheMessageNamesNoIdentifier()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        var ehrId = Guid.NewGuid();
        var statusUid = Guid.NewGuid();
        await CommitAsync(store, Tenant, TestWrites.NewEhr(ehrId, statusUid, null, TestRm.At(0)));
        await TestSql.ExecuteAsync(
            database, "UPDATE dbo.ObjectVersion SET DataJson = NULL WHERE ObjectUid = @statusUid;", ("@statusUid", statusUid));

        InvalidOperationException failure = await Should.ThrowAsync<InvalidOperationException>(() => store.CommitAsync(
            Tenant, TestWrites.CreateComposition(ehrId, Guid.NewGuid(), TestRm.At(1)), null, CancellationToken.None));

        ShouldBeFixed(failure, "The EHR has no stored EHR_STATUS data.", ehrId, statusUid);
    }

    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenLatestStatusWithMissingJson_WhenACommitExpectsTheIndexedSubject_ThenItFailsClosedWithoutWrites(
        bool expectFullIdentity)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        var ehrId = Guid.NewGuid();
        var statusUid = Guid.NewGuid();
        var subject = new SubjectKey("test-ns", "test-subject");
        await CommitAsync(store, Tenant, TestWrites.NewEhr(ehrId, statusUid, subject, TestRm.At(0)));
        await CommitAsync(store, Tenant, TestWrites.UpdateEhrStatus(ehrId, statusUid, 2, subject, TestRm.At(1)));
        await TestSql.ExecuteAsync(
            database,
            "UPDATE dbo.ObjectVersion SET DataJson = NULL WHERE TenantId = 1 AND ObjectUid = @statusUid AND IsLatest = 1;",
            ("@statusUid", statusUid));
        IReadOnlyList<(string Table, int Rows)> before = await CountRowsAsync(database, Tenant);
        (await store.FindEhrIdAsync(Tenant, subject, CancellationToken.None)).ShouldBe(ehrId);
        ContributionWrite write = TestWrites.UpdateEhrStatus(ehrId, statusUid, 3, subject, TestRm.At(2)) with
        {
            ExpectedSubject = subject,
            ExpectedSubjectLink = expectFullIdentity ? TestRm.LinkOf(subject) : null,
        };

        CommitResult result = await store.CommitAsync(
            Tenant, write, TestWrites.Ingestion(TestWrites.SourceVersion()), CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectLinkMismatch(ehrId));
        (await CountRowsAsync(database, Tenant)).ShouldBe(before);
    }

    [SqlServerFact]
    public async Task GivenAnUnreadableLatestStatus_WhenACommitExpectsTheIndexedSubject_ThenItFailsClosed()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        var ehrId = Guid.NewGuid();
        var statusUid = Guid.NewGuid();
        var subject = new SubjectKey("test-ns", "test-subject");
        await CommitAsync(store, Tenant, TestWrites.NewEhr(ehrId, statusUid, subject, TestRm.At(0)));
        await TestSql.ExecuteAsync(
            database, "UPDATE dbo.ObjectVersion SET DataJson = N'{}' WHERE ObjectUid = @statusUid;", ("@statusUid", statusUid));
        ContributionWrite write = TestWrites.UpdateEhrStatus(ehrId, statusUid, 2, subject, TestRm.At(1)) with
        {
            ExpectedSubject = subject,
        };

        CommitResult result = await store.CommitAsync(Tenant, write, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectLinkMismatch(ehrId));
        (await store.GetAsync(Tenant, ehrId, write.Uid, CancellationToken.None)).ShouldBeNull();
    }

    [SqlServerFact]
    public async Task GivenStoredObjectOfAnUnknownKind_WhenRead_ThenTheFixedMessageNamesNoIdentifier()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        await CommitAsync(store, Tenant, TestWrites.NewEhr(ehrId, Guid.NewGuid(), null, TestRm.At(0)));
        await CommitAsync(store, Tenant, TestWrites.CreateComposition(ehrId, compositionUid, TestRm.At(1)));

        // The test's own database only: the kind constraint is lifted to plant a row no write can produce.
        await TestSql.ExecuteAsync(
            database,
            """
            ALTER TABLE dbo.VersionedObject NOCHECK CONSTRAINT CK_VersionedObject_Kind;
            UPDATE dbo.VersionedObject SET Kind = 99 WHERE ObjectUid = @objectUid;
            """,
            ("@objectUid", compositionUid));

        InvalidOperationException failure = await Should.ThrowAsync<InvalidOperationException>(
            () => store.GetLatestVersionAsync(Tenant, ehrId, compositionUid, CancellationToken.None));

        ShouldBeFixed(failure, "Unknown versioned object kind.", ehrId, compositionUid);
    }

    private static void ShouldBeFixed(Exception failure, string message, params Guid[] identifiers)
    {
        failure.Message.ShouldStartWith(message, caseSensitivity: Case.Sensitive);
        foreach (Guid identifier in identifiers)
        {
            failure.Message.ShouldNotContain(identifier.ToString("N"), Case.Insensitive);
            failure.Message.ShouldNotContain(identifier.ToString("D"), Case.Insensitive);
        }
    }

    private static async Task CommitAsync(
        SqlServerOpenEhrStore store, TenantId tenant, ContributionWrite write, IngestionWrite? ingestion = null) =>
        (await store.CommitAsync(tenant, write, ingestion, CancellationToken.None)).ShouldBeOfType<CommitResult.Committed>();

    /// <summary>Gives the composition of <paramref name="version"/> one OBSERVATION with one quantity.</summary>
    private static VersionWrite WithQuantity(VersionWrite version, double magnitude)
    {
        var element = new Element
        {
            Name = new DvText { Value = "Value" },
            ArchetypeNodeId = "at0004",
            Value = new DvQuantity { Magnitude = magnitude, Units = "mm[Hg]" },
        };
        var tree = new ItemTree { Name = new DvText { Value = "Tree" }, ArchetypeNodeId = "at0003", Items = [element] };
        var pointEvent = new PointEvent<ItemStructure> { Name = new DvText { Value = "Event" }, ArchetypeNodeId = "at0002", Data = tree };
        var history = new History<ItemStructure> { Name = new DvText { Value = "History" }, ArchetypeNodeId = "at0001", Events = [pointEvent] };
        version.Data.ShouldBeOfType<Composition>().Content =
            [new Observation { Name = new DvText { Value = "Observation" }, ArchetypeNodeId = "openEHR-EHR-OBSERVATION.test.v1", Data = history }];
        return version;
    }

    // The checkpoint is the commit's last write, so failing it fails the commit after every other row was written.
    // The trigger exists only in the test's own database.
    private static Task FailCheckpointWritesAsync(string database) =>
        TestSql.ExecuteAsync(
            database,
            """
            CREATE TRIGGER dbo.TR_IngestionCheckpoint_InjectedFailure ON dbo.IngestionCheckpoint AFTER INSERT, UPDATE
            AS THROW 50901, N'Injected checkpoint failure.', 1;
            """);

    private static Task<IReadOnlyList<(string Table, int Rows)>> CountRowsAsync(string database, TenantId tenant) =>
        TestSql.QueryAsync(
            database,
            """
            SELECT 'Ehr', COUNT(*) FROM dbo.Ehr WHERE TenantId = @tenantId
            UNION ALL SELECT 'SubjectLink', COUNT(*) FROM dbo.SubjectLink WHERE TenantId = @tenantId
            UNION ALL SELECT 'VersionedObject', COUNT(*) FROM dbo.VersionedObject WHERE TenantId = @tenantId
            UNION ALL SELECT 'Contribution', COUNT(*) FROM dbo.Contribution WHERE TenantId = @tenantId
            UNION ALL SELECT 'ObjectVersion', COUNT(*) FROM dbo.ObjectVersion WHERE TenantId = @tenantId
            UNION ALL SELECT 'Node', COUNT(*) FROM dbo.Node WHERE TenantId = @tenantId
            UNION ALL SELECT 'NumericFact', COUNT(*) FROM dbo.NumericFact WHERE TenantId = @tenantId
            UNION ALL SELECT 'NumericPath', COUNT(*) FROM dbo.NumericPath WHERE TenantId = @tenantId
            UNION ALL SELECT 'IngestionReceipt', COUNT(*) FROM dbo.IngestionReceipt WHERE TenantId = @tenantId
            UNION ALL SELECT 'IngestionAssociation', COUNT(*) FROM dbo.IngestionAssociation WHERE TenantId = @tenantId
            UNION ALL SELECT 'IngestionCheckpoint', COUNT(*) FROM dbo.IngestionCheckpoint WHERE TenantId = @tenantId;
            """,
            reader => (reader.GetString(0), reader.GetInt32(1)),
            ("@tenantId", tenant.Value));

    private async Task<(string Database, SqlServerOpenEhrStore Store)> CreateStoreAsync()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        return (database, new SqlServerOpenEhrStore(_ => database));
    }
}
