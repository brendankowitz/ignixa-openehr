// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>Ingestion failure recording and ingestion reads against a deployed database.</summary>
[Trait("Category", "Integration")]
public sealed class SqlServerIngestionStoreTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const int TenantValue = 1;
    private static readonly TenantId Tenant = new(TenantValue);
    private static readonly TenantId OtherTenant = new(2);
    private static readonly DateTimeOffset Instant = new(2026, 3, 4, 5, 6, 7, 891, TimeSpan.Zero);

    private static readonly SourceVersionKey Key = new(new SourceResourceKey("https://fhir.test/r4", "Observation", "obs-1"), "v3");

    [SqlServerFact]
    public async Task GivenRepeatedFailures_WhenRecorded_ThenAttemptsCountUpToFailedAndEachReceiptReadsBack()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync();

        SourceReceipt first = await store.RecordFailureAsync(Tenant, Key, "first error", 3, CancellationToken.None);
        SourceReceipt? readFirst = await store.GetReceiptAsync(Tenant, Key, CancellationToken.None);
        SourceReceipt second = await store.RecordFailureAsync(Tenant, Key, "second error", 3, CancellationToken.None);
        SourceReceipt third = await store.RecordFailureAsync(Tenant, Key, "third error", 3, CancellationToken.None);
        SourceReceipt fourth = await store.RecordFailureAsync(Tenant, Key, "fourth error", 3, CancellationToken.None);
        SourceReceipt? readLast = await store.GetReceiptAsync(Tenant, Key, CancellationToken.None);

        first.ShouldBe(new SourceReceipt(Key, ReceiptState.Pending, 1, "first error", null));
        readFirst.ShouldBe(first);
        second.ShouldBe(new SourceReceipt(Key, ReceiptState.Pending, 2, "second error", null));
        third.ShouldBe(new SourceReceipt(Key, ReceiptState.Failed, 3, "third error", null));
        fourth.ShouldBe(new SourceReceipt(Key, ReceiptState.Failed, 4, "fourth error", null));
        readLast.ShouldBe(fourth);
        (await ReceiptRowCountAsync(database)).ShouldBe(1);
    }

    [SqlServerFact]
    public async Task GivenCommittedReceipt_WhenRecordingFailure_ThenItIsReturnedUnchanged()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        var store = new SqlServerOpenEhrStore(_ => database);
        Guid ehrId = Guid.NewGuid();
        Guid contributionUid = Guid.NewGuid();
        await StoreSeedRows.InsertEhrAsync(database, TenantValue, ehrId, StoreTestRm.SystemId, Instant, Guid.NewGuid());
        await StoreSeedRows.InsertContributionAsync(database, TenantValue, ehrId, contributionUid, "{}", Instant);
        await StoreSeedRows.InsertReceiptAsync(
            database, TenantValue, ("https://fhir.test/r4", "Observation", "obs-1", "v3"), 2, 2, "earlier error", contributionUid);
        var committed = new SourceReceipt(Key, ReceiptState.Committed, 2, "earlier error", contributionUid);

        SourceReceipt result = await store.RecordFailureAsync(Tenant, Key, "late error", 1, CancellationToken.None);

        result.ShouldBe(committed);
        (await store.GetReceiptAsync(Tenant, Key, CancellationToken.None)).ShouldBe(committed);
    }

    [SqlServerTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task GivenKeysDifferingInOneComponentByCaseOrTrailingSpace_WhenRecordingFailures_ThenEachKeyHasItsOwnReceipt(int component)
    {
        (_, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        SourceVersionKey trailingSpace = Vary(component, s => s + " ");
        SourceVersionKey upperCase = Vary(component, s => s.ToUpperInvariant());

        await store.RecordFailureAsync(Tenant, Key, "original", 5, CancellationToken.None);
        await store.RecordFailureAsync(Tenant, Key, "original", 5, CancellationToken.None);
        SourceReceipt spaced = await store.RecordFailureAsync(Tenant, trailingSpace, "spaced", 5, CancellationToken.None);
        SourceReceipt upper = await store.RecordFailureAsync(Tenant, upperCase, "upper", 5, CancellationToken.None);

        spaced.Attempts.ShouldBe(1);
        upper.Attempts.ShouldBe(1);
        (await store.GetReceiptAsync(Tenant, Key, CancellationToken.None))!.Attempts.ShouldBe(2);
        (await store.GetReceiptAsync(Tenant, trailingSpace, CancellationToken.None)).ShouldBe(spaced);
        (await store.GetReceiptAsync(Tenant, upperCase, CancellationToken.None)).ShouldBe(upper);
        (await store.GetReceiptAsync(Tenant, Vary(component, s => s + "  "), CancellationToken.None)).ShouldBeNull();
    }

    [SqlServerFact]
    public async Task GivenFailureInOneTenant_WhenReadingAnotherTenant_ThenItIsInvisibleAndCountsSeparately()
    {
        (_, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        await store.RecordFailureAsync(Tenant, Key, "error", 3, CancellationToken.None);

        (await store.GetReceiptAsync(OtherTenant, Key, CancellationToken.None)).ShouldBeNull();
        (await store.RecordFailureAsync(OtherTenant, Key, "error", 3, CancellationToken.None)).Attempts.ShouldBe(1);
    }

    [SqlServerFact]
    public async Task GivenConcurrentFailuresOfOneKey_WhenTheyRace_ThenEveryAttemptIsCountedOnOneReceipt()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        const int Failures = 8;

        SourceReceipt[] results = await Task.WhenAll(
            Enumerable.Range(0, Failures).Select(_ => Task.Run(() => store.RecordFailureAsync(
                Tenant, Key, "error", 100, CancellationToken.None))));

        results.Select(r => r.Attempts).Order().ShouldBe(Enumerable.Range(1, Failures));
        (await store.GetReceiptAsync(Tenant, Key, CancellationToken.None))!.Attempts.ShouldBe(Failures);
        (await ReceiptRowCountAsync(database)).ShouldBe(1);
    }

    [SqlServerFact]
    public async Task GivenSeededAssociation_WhenReading_ThenOnlyTheExactKeyInItsTenantFindsIt()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        var store = new SqlServerOpenEhrStore(_ => database);
        Guid ehrId = Guid.NewGuid();
        Guid objectUid = Guid.NewGuid();
        await StoreSeedRows.InsertEhrAsync(database, TenantValue, ehrId, StoreTestRm.SystemId, Instant, Guid.NewGuid());
        await StoreSeedRows.InsertVersionedObjectAsync(database, TenantValue, ehrId, objectUid, 1, Instant);
        await StoreSeedRows.InsertAssociationAsync(database, TenantValue, ("https://fhir.test/r4", "Observation", "obs-1"), ehrId, objectUid);

        SourceAssociation? found = await store.GetAssociationAsync(Tenant, Key.Resource, CancellationToken.None);

        found.ShouldBe(new SourceAssociation(Key.Resource, ehrId, objectUid));
        (await store.GetAssociationAsync(OtherTenant, Key.Resource, CancellationToken.None)).ShouldBeNull();
        for (int component = 0; component < 3; component++)
        {
            (await store.GetAssociationAsync(Tenant, Vary(component, s => s + " ").Resource, CancellationToken.None)).ShouldBeNull();
            (await store.GetAssociationAsync(Tenant, Vary(component, s => s.ToUpperInvariant()).Resource, CancellationToken.None)).ShouldBeNull();
        }
    }

    [SqlServerFact]
    public async Task GivenSeededCheckpoint_WhenReading_ThenTheExactEndpointReadsTheInstantToTheTick()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        var store = new SqlServerOpenEhrStore(_ => database);
        DateTimeOffset checkpoint = Instant.AddTicks(7).ToOffset(TimeSpan.FromHours(-3));
        await StoreSeedRows.InsertCheckpointAsync(database, TenantValue, "https://fhir.test/r4", checkpoint);

        DateTimeOffset? read = await store.GetCheckpointAsync(Tenant, "https://fhir.test/r4", CancellationToken.None);

        read.ShouldBe(checkpoint);
        read!.Value.Offset.ShouldBe(TimeSpan.Zero);
        (await store.GetCheckpointAsync(Tenant, "https://fhir.test/r4 ", CancellationToken.None)).ShouldBeNull();
        (await store.GetCheckpointAsync(Tenant, "HTTPS://fhir.test/r4", CancellationToken.None)).ShouldBeNull();
        (await store.GetCheckpointAsync(OtherTenant, "https://fhir.test/r4", CancellationToken.None)).ShouldBeNull();
    }

    private static SourceVersionKey Vary(int component, Func<string, string> change)
    {
        SourceResourceKey resource = Key.Resource;
        return component switch
        {
            0 => new(new(change(resource.SourceEndpoint), resource.ResourceType, resource.LogicalId), Key.VersionId),
            1 => new(new(resource.SourceEndpoint, change(resource.ResourceType), resource.LogicalId), Key.VersionId),
            2 => new(new(resource.SourceEndpoint, resource.ResourceType, change(resource.LogicalId)), Key.VersionId),
            3 => new(resource, change(Key.VersionId)),
            _ => throw new ArgumentOutOfRangeException(nameof(component)),
        };
    }

    private static Task<int> ReceiptRowCountAsync(string database) =>
        TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.IngestionReceipt WHERE TenantId = 1;");

    private async Task<(string Database, SqlServerOpenEhrStore Store)> CreateStoreAsync()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        return (database, new SqlServerOpenEhrStore(_ => database));
    }
}
