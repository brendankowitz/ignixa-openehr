// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using NSubstitute;
using static Ignixa.OpenEhr.Application.Tests.FhirSync.FhirSyncRunHarness;

namespace Ignixa.OpenEhr.Application.Tests.FhirSync;

public sealed class FhirWalkVersionsTests
{
    private static readonly SourceResourceKey Bp = new(Base, "Observation", "bp");

    [Fact]
    public async Task GivenAWalkOfTenThousandVersionsOfOneResource_WhenIndexed_ThenItsMemoryIsLinearInTheWalk()
    {
        SourceVersionKey[] keys = Versions(Bp, 10_000);
        IIngestionStore ingestion = Substitute.For<IIngestionStore>();

        // The constructor is synchronous, so the current thread's allocations are exactly the index's.
        long before = GC.GetAllocatedBytesForCurrentThread();
        var index = new FhirWalkVersions(ingestion, Tenant, keys);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // A copy of the later versions per entry would be n(n-1)/2 references (about 400 MB here); the keys held once and
        // an offset per entry stay well under 64 bytes per entry.
        allocated.ShouldBeLessThan(64L * keys.Length);
        (await index.IsSupersededAsync(0, CancellationToken.None)).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenTheNewestVersionCommitted_WhenEveryOlderVersionAsksInTurn_ThenOneReceiptIsReadForAllOfThem()
    {
        SourceVersionKey[] keys = Versions(Bp, 1_000);
        IIngestionStore ingestion = Substitute.For<IIngestionStore>();
        ingestion.GetReceiptAsync(Tenant, keys[^1], Arg.Any<CancellationToken>())
            .Returns(new SourceReceipt(keys[^1], ReceiptState.Committed, 0, null, Guid.NewGuid()));
        var index = new FhirWalkVersions(ingestion, Tenant, keys);

        for (int entry = 0; entry < keys.Length - 1; entry++)
        {
            (await index.IsSupersededAsync(entry, CancellationToken.None)).ShouldBeTrue();
        }

        // Read newest first, the committed newest answers for every older version of the resource.
        ingestion.ReceivedCalls().Count().ShouldBe(1);
        (await index.IsSupersededAsync(keys.Length - 1, CancellationToken.None)).ShouldBeFalse();
        ingestion.ReceivedCalls().Count().ShouldBe(1);
    }

    [Fact]
    public async Task GivenANewerEntryIndexedWithoutAKeyWhoseVersionIsCommitted_WhenAnOlderVersionAsks_ThenItIsNotSupersededAndThatReceiptIsNotRead()
    {
        // A foreign entry is indexed without a key: its claimed version, though committed, is no evidence.
        SourceVersionKey[] keys = Versions(Bp, 2);
        IIngestionStore ingestion = Substitute.For<IIngestionStore>();
        ingestion.GetReceiptAsync(Tenant, keys[1], Arg.Any<CancellationToken>())
            .Returns(new SourceReceipt(keys[1], ReceiptState.Committed, 0, null, Guid.NewGuid()));
        var index = new FhirWalkVersions(ingestion, Tenant, [keys[0], null]);

        (await index.IsSupersededAsync(0, CancellationToken.None)).ShouldBeFalse();

        await ingestion.DidNotReceive().GetReceiptAsync(Tenant, keys[1], Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GivenFiveThousandVersionsNoneCommitted_WhenEveryVersionAsksInTurn_ThenEachReceiptIsReadOnceForTheRun()
    {
        SourceVersionKey[] keys = Versions(Bp, 5_000);
        IIngestionStore ingestion = Substitute.For<IIngestionStore>();
        var index = new FhirWalkVersions(ingestion, Tenant, keys);

        for (int entry = 0; entry < keys.Length; entry++)
        {
            (await index.IsSupersededAsync(entry, CancellationToken.None)).ShouldBeFalse();
        }

        ingestion.ReceivedCalls().Count().ShouldBe(keys.Length);
    }

    [Fact]
    public async Task GivenNoNewerVersionCommittedWhenFirstAsked_WhenOneIsCommittedLater_ThenTheAnswerStandsWithoutAnotherRead()
    {
        SourceVersionKey[] keys = Versions(Bp, 3);
        IIngestionStore ingestion = Substitute.For<IIngestionStore>();
        var index = new FhirWalkVersions(ingestion, Tenant, keys);

        (await index.IsSupersededAsync(0, CancellationToken.None)).ShouldBeFalse();
        ingestion.ReceivedCalls().Count().ShouldBe(3);

        // Another writer ($commit) commits the middle version: the pre-filter is not refreshed (the committer's ordering
        // against the stored composition catches it, atomically with its write).
        ingestion.GetReceiptAsync(Tenant, keys[1], Arg.Any<CancellationToken>())
            .Returns(new SourceReceipt(keys[1], ReceiptState.Committed, 0, null, Guid.NewGuid()));

        (await index.IsSupersededAsync(0, CancellationToken.None)).ShouldBeFalse();
        (await index.IsSupersededAsync(1, CancellationToken.None)).ShouldBeFalse();
        ingestion.ReceivedCalls().Count().ShouldBe(3);
    }

    [Fact]
    public async Task GivenVersionsOfTwoResourcesInterleaved_WhenOneResourcesNewerVersionIsCommitted_ThenOnlyItsOlderVersionsAreSuperseded()
    {
        var hr = new SourceResourceKey(Base, "Observation", "hr");
        SourceVersionKey[] keys = [new(Bp, "1"), new(hr, "1"), new(Bp, "2"), new(hr, "2")];
        IIngestionStore ingestion = Substitute.For<IIngestionStore>();
        ingestion.GetReceiptAsync(Tenant, keys[2], Arg.Any<CancellationToken>())
            .Returns(new SourceReceipt(keys[2], ReceiptState.Committed, 0, null, Guid.NewGuid()));
        var index = new FhirWalkVersions(ingestion, Tenant, keys);

        (await index.IsSupersededAsync(0, CancellationToken.None)).ShouldBeTrue();
        (await index.IsSupersededAsync(1, CancellationToken.None)).ShouldBeFalse();
        (await index.IsSupersededAsync(2, CancellationToken.None)).ShouldBeFalse();
        (await index.IsSupersededAsync(3, CancellationToken.None)).ShouldBeFalse();
    }
    private static SourceVersionKey[] Versions(SourceResourceKey resource, int count) =>
        [.. Enumerable.Range(1, count).Select(v => new SourceVersionKey(resource, v.ToString(CultureInfo.InvariantCulture)))];
}
