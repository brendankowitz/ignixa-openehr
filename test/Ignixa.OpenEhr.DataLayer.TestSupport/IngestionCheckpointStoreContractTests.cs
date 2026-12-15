// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>
/// Contract of the optional <see cref="IIngestionCheckpointStore"/> port: compare-and-set of a source endpoint's
/// checkpoint, never backwards, tenant-scoped, and exactly one winner among concurrent advancers that read the same
/// checkpoint. A DataLayer subscribes (subclasses this suite) once its ingestion store implements the port, and every
/// test then fails if it does not (<see cref="OpenEhrStoreSet.Checkpoints"/> is null). A DataLayer whose store does not
/// implement it yet does not subclass it, so it runs none of these tests rather than passing them vacuously: this
/// repository uses xUnit 2, which has no runtime skip. The SQL Server store subscribes when it implements the port (p24b).
/// </summary>
public abstract class IngestionCheckpointStoreContractTests : OpenEhrStoreContractTestBase
{
    private const string OtherEndpoint = "https://other.example.org/fhir";

    /// <summary>Gets the number of independent races (at least 1); a slower store may run fewer.</summary>
    protected virtual int Rounds => 20;

    /// <summary>Gets the number of advancers racing in each round (at least 2).</summary>
    protected virtual int ParallelAdvances => 16;

    [Fact]
    public async Task GivenAStoreThatSubscribes_WhenItsIngestionStoreIsInspected_ThenItImplementsThePort()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();

        stores.Checkpoints.ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenNoCheckpoint_WhenAdvancedExpectingNone_ThenItIsSet()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();

        bool advanced = await AdvanceAsync(stores, Tenant1, expected: null, TestRm.At(10));

        advanced.ShouldBeTrue();
        (await CheckpointAsync(stores, Tenant1)).ShouldBe(TestRm.At(10));
    }

    [Fact]
    public async Task GivenACheckpoint_WhenAdvancedExpectingItToALaterInstant_ThenItIsSet()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        (await AdvanceAsync(stores, Tenant1, expected: null, TestRm.At(10))).ShouldBeTrue();

        bool advanced = await AdvanceAsync(stores, Tenant1, TestRm.At(10), TestRm.At(20));

        advanced.ShouldBeTrue();
        (await CheckpointAsync(stores, Tenant1)).ShouldBe(TestRm.At(20));
    }

    [Fact]
    public async Task GivenACheckpointAnIngestionWriteSet_WhenAdvancedExpectingIt_ThenItIsSet()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(1)),
            TestWrites.Ingestion(TestWrites.SourceVersion(), checkpoint: TestRm.At(10)));

        bool advanced = await AdvanceAsync(stores, Tenant1, TestRm.At(10), TestRm.At(20));

        advanced.ShouldBeTrue();
        (await CheckpointAsync(stores, Tenant1)).ShouldBe(TestRm.At(20));
    }

    [Fact]
    public async Task GivenACheckpointAnotherWriterMoved_WhenAdvancedExpectingTheOldOne_ThenFalseAndUnchanged()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        (await AdvanceAsync(stores, Tenant1, expected: null, TestRm.At(10))).ShouldBeTrue();
        (await AdvanceAsync(stores, Tenant1, TestRm.At(10), TestRm.At(20))).ShouldBeTrue();

        bool advanced = await AdvanceAsync(stores, Tenant1, TestRm.At(10), TestRm.At(30));

        advanced.ShouldBeFalse();
        (await CheckpointAsync(stores, Tenant1)).ShouldBe(TestRm.At(20));
    }

    [Fact]
    public async Task GivenACheckpoint_WhenAdvancedExpectingNone_ThenFalseAndUnchanged()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        (await AdvanceAsync(stores, Tenant1, expected: null, TestRm.At(10))).ShouldBeTrue();

        bool advanced = await AdvanceAsync(stores, Tenant1, expected: null, TestRm.At(30));

        advanced.ShouldBeFalse();
        (await CheckpointAsync(stores, Tenant1)).ShouldBe(TestRm.At(10));
    }

    [Fact]
    public async Task GivenNoCheckpoint_WhenAdvancedExpectingOne_ThenFalseAndStillUnset()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();

        bool advanced = await AdvanceAsync(stores, Tenant1, TestRm.At(10), TestRm.At(20));

        advanced.ShouldBeFalse();
        (await CheckpointAsync(stores, Tenant1)).ShouldBeNull();
    }

    [Theory]
    [InlineData(10)]
    [InlineData(5)]
    public async Task GivenACheckpoint_WhenAdvancedExpectingItToTheSameOrAnEarlierInstant_ThenFalseAndUnchanged(int minutes)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        (await AdvanceAsync(stores, Tenant1, expected: null, TestRm.At(10))).ShouldBeTrue();

        bool advanced = await AdvanceAsync(stores, Tenant1, TestRm.At(10), TestRm.At(minutes));

        advanced.ShouldBeFalse();
        (await CheckpointAsync(stores, Tenant1)).ShouldBe(TestRm.At(10));
    }

    [Fact]
    public async Task GivenACheckpointInAnotherOffset_WhenAdvancedExpectingTheSameInstant_ThenItIsSet()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        (await AdvanceAsync(stores, Tenant1, expected: null, TestRm.At(10))).ShouldBeTrue();

        bool advanced = await AdvanceAsync(stores, Tenant1, TestRm.At(10).ToOffset(TimeSpan.FromHours(2)), TestRm.At(20));

        advanced.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenACheckpointInOneTenant_WhenTheOtherTenantIsReadAndAdvanced_ThenEachTenantHasItsOwn()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        (await AdvanceAsync(stores, Tenant1, expected: null, TestRm.At(10))).ShouldBeTrue();

        (await CheckpointAsync(stores, Tenant2)).ShouldBeNull();
        (await AdvanceAsync(stores, Tenant2, TestRm.At(10), TestRm.At(20))).ShouldBeFalse();
        (await AdvanceAsync(stores, Tenant2, expected: null, TestRm.At(5))).ShouldBeTrue();

        (await CheckpointAsync(stores, Tenant1)).ShouldBe(TestRm.At(10));
        (await CheckpointAsync(stores, Tenant2)).ShouldBe(TestRm.At(5));
    }

    [Fact]
    public async Task GivenACheckpointOfOneEndpoint_WhenAnotherEndpointIsAdvanced_ThenEachEndpointHasItsOwn()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        (await AdvanceAsync(stores, Tenant1, expected: null, TestRm.At(10))).ShouldBeTrue();

        bool advanced = await stores.Checkpoints!.TryAdvanceCheckpointAsync(Tenant1, OtherEndpoint, null, TestRm.At(5), CancellationToken.None);

        advanced.ShouldBeTrue();
        (await stores.Ingestion.GetCheckpointAsync(Tenant1, OtherEndpoint, CancellationToken.None)).ShouldBe(TestRm.At(5));
        (await CheckpointAsync(stores, Tenant1)).ShouldBe(TestRm.At(10));
    }

    [Fact]
    public async Task GivenConcurrentAdvancersThatReadTheSameCheckpoint_WhenTheyAdvance_ThenExactlyOneWinsAndItsCheckpointIsStored()
    {
        Rounds.ShouldBeGreaterThanOrEqualTo(1, "a race needs at least one round");
        ParallelAdvances.ShouldBeGreaterThanOrEqualTo(2, "a race needs at least two contenders");
        OpenEhrStoreSet stores = await CreateStoresAsync();
        IIngestionCheckpointStore checkpoints = stores.Checkpoints.ShouldNotBeNull();
        for (int round = 0; round < Rounds; round++)
        {
            string endpoint = $"{TestWrites.SourceEndpoint}/race-{round}";
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<bool>[] racers = [.. Enumerable.Range(1, ParallelAdvances).Select(i => Task.Run(
                async () =>
                {
                    await start.Task;
                    return await checkpoints.TryAdvanceCheckpointAsync(Tenant1, endpoint, null, TestRm.At(i), CancellationToken.None);
                }))];
            start.SetResult();
            bool[] results = await Task.WhenAll(racers);

            results.Count(won => won).ShouldBe(1);
            int winner = Array.IndexOf(results, true) + 1;
            (await stores.Ingestion.GetCheckpointAsync(Tenant1, endpoint, CancellationToken.None)).ShouldBe(TestRm.At(winner));
        }
    }

    [Fact]
    public async Task GivenTheDefaultTenant_WhenAdvanced_ThenArgumentException()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();

        await Should.ThrowAsync<ArgumentException>(
            () => stores.Checkpoints!.TryAdvanceCheckpointAsync(default, TestWrites.SourceEndpoint, null, TestRm.At(1), CancellationToken.None));
    }

    [Fact]
    public async Task GivenANullEndpoint_WhenAdvanced_ThenArgumentNullException()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();

        await Should.ThrowAsync<ArgumentNullException>(
            () => stores.Checkpoints!.TryAdvanceCheckpointAsync(Tenant1, null!, null, TestRm.At(1), CancellationToken.None));
    }

    private static Task<bool> AdvanceAsync(OpenEhrStoreSet stores, TenantId tenantId, DateTimeOffset? expected, DateTimeOffset next) =>
        stores.Checkpoints.ShouldNotBeNull().TryAdvanceCheckpointAsync(tenantId, TestWrites.SourceEndpoint, expected, next, CancellationToken.None);

    private static Task<DateTimeOffset?> CheckpointAsync(OpenEhrStoreSet stores, TenantId tenantId) =>
        stores.Ingestion.GetCheckpointAsync(tenantId, TestWrites.SourceEndpoint, CancellationToken.None);
}
