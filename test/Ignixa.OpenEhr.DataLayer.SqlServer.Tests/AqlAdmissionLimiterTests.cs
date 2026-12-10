// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

public sealed class AqlAdmissionLimiterTests
{
    [Theory]
    [InlineData(0, 1, 1, "globalLimit")]
    [InlineData(-1, 1, 1, "globalLimit")]
    [InlineData(1, 0, 1, "perTenantLimit")]
    [InlineData(1, -1, 1, "perTenantLimit")]
    [InlineData(1, 1, 0, "waitTimeout")]
    [InlineData(1, 1, -1, "waitTimeout")]
    public void GivenNonPositiveConfiguration_WhenConstructing_ThenTheInvalidArgumentIsRejected(
        int globalLimit, int perTenantLimit, int waitMilliseconds, string parameter)
    {
        Should.Throw<ArgumentOutOfRangeException>(
            () => new AqlAdmissionLimiter(globalLimit, perTenantLimit, TimeSpan.FromMilliseconds(waitMilliseconds)))
            .ParamName.ShouldBe(parameter);
    }

    [Fact]
    public async Task GivenASaturatedTenant_WhenItQueuesAgain_ThenAnotherTenantCanUseTheFreeGlobalSlot()
    {
        var limiter = new AqlAdmissionLimiter(2, 1, TimeSpan.FromSeconds(5));
        using IDisposable first = (await limiter.TryAcquireAsync(1, CancellationToken.None)).ShouldNotBeNull();
        using var cancellation = new CancellationTokenSource();

        Task<IDisposable?> sameTenant = limiter.TryAcquireAsync(1, cancellation.Token).AsTask();
        sameTenant.IsCompleted.ShouldBeFalse();
        using IDisposable otherTenant = (await limiter.TryAcquireAsync(2, CancellationToken.None)).ShouldNotBeNull();

        await cancellation.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => sameTenant);
    }

    [Fact]
    public async Task GivenAGloballyFullLimiter_WhenAnotherTenantWaits_ThenItTimesOutWithoutConsumingCapacity()
    {
        var limiter = new AqlAdmissionLimiter(1, 2, TimeSpan.FromMilliseconds(30));
        using IDisposable first = (await limiter.TryAcquireAsync(1, CancellationToken.None)).ShouldNotBeNull();

        using IDisposable? timedOut = await limiter.TryAcquireAsync(2, CancellationToken.None);
        timedOut.ShouldBeNull();

        first.Dispose();
        using IDisposable recovered = (await limiter.TryAcquireAsync(2, CancellationToken.None)).ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenAWaitingTenant_WhenItsLeaseIsReleased_ThenTheWaiterAcquires()
    {
        var limiter = new AqlAdmissionLimiter(2, 1, TimeSpan.FromSeconds(5));
        using IDisposable first = (await limiter.TryAcquireAsync(1, CancellationToken.None)).ShouldNotBeNull();
        Task<IDisposable?> waiting = limiter.TryAcquireAsync(1, CancellationToken.None).AsTask();

        first.Dispose();

        using IDisposable next = (await waiting).ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenAReleasedLease_WhenItIsDisposedAgain_ThenItDoesNotReleaseItsReplacement()
    {
        var limiter = new AqlAdmissionLimiter(1, 1, TimeSpan.FromMilliseconds(30));
        using IDisposable first = (await limiter.TryAcquireAsync(1, CancellationToken.None)).ShouldNotBeNull();
        first.Dispose();
        using IDisposable replacement = (await limiter.TryAcquireAsync(1, CancellationToken.None)).ShouldNotBeNull();

        first.Dispose();

        using IDisposable? blocked = await limiter.TryAcquireAsync(2, CancellationToken.None);
        blocked.ShouldBeNull();
    }

    [Fact]
    public async Task GivenFreeCapacity_WhenTheCallerIsAlreadyCanceled_ThenNoLeaseIsGranted()
    {
        var limiter = new AqlAdmissionLimiter(1, 1, TimeSpan.FromSeconds(5));
        var canceled = new CancellationToken(canceled: true);

        OperationCanceledException error = await Should.ThrowAsync<OperationCanceledException>(
            () => limiter.TryAcquireAsync(1, canceled).AsTask());

        error.CancellationToken.ShouldBe(canceled);
        using IDisposable recovered = (await limiter.TryAcquireAsync(1, CancellationToken.None)).ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenAWaitingCaller_WhenCanceledBeforeCapacityFrees_ThenBothPermitsRemainUsable()
    {
        var limiter = new AqlAdmissionLimiter(1, 1, TimeSpan.FromSeconds(5));
        using IDisposable first = (await limiter.TryAcquireAsync(1, CancellationToken.None)).ShouldNotBeNull();
        using var cancellation = new CancellationTokenSource();
        Task<IDisposable?> waiting = limiter.TryAcquireAsync(1, cancellation.Token).AsTask();
        waiting.IsCompleted.ShouldBeFalse();

        await cancellation.CancelAsync();
        first.Dispose();

        OperationCanceledException error = await Should.ThrowAsync<OperationCanceledException>(() => waiting);
        error.CancellationToken.ShouldBe(cancellation.Token);
        using IDisposable recovered = (await limiter.TryAcquireAsync(1, CancellationToken.None)).ShouldNotBeNull();
    }
}
