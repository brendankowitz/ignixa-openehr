// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>What failed first is what the caller sees; a failure to clean up after it stays visible by its type alone.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The code under test disposes them, which the tests count.")]
public sealed class FirstFailureTests : IDisposable
{
    private readonly Activity _activity = new Activity("test").Start();

    [Fact]
    public async Task GivenWorkThatFails_WhenClosingFailsToo_ThenTheFirstFailureIsThrownAndTheSecondIsRecordedByType()
    {
        var resource = new Resource(new NotSupportedException("server.example is busy"));

        TimeoutException failure = await Should.ThrowAsync<TimeoutException>(
            () => FirstFailure.UseAsync<int>(resource, () => throw new TimeoutException("first")));

        failure.Message.ShouldBe("first");
        resource.Closed.ShouldBe(1);
        ActivityEvent recorded = _activity.Events.ShouldHaveSingleItem();
        recorded.Name.ShouldBe("ignixa.openehr.sql.cleanup_failed");
        recorded.Tags.ShouldBe([new("exception.type", "System.NotSupportedException")]);
    }

    [Fact]
    public async Task GivenNestedResources_WhenEveryCloseFails_ThenTheWorkDecidesAndEachIsRecorded()
    {
        var outer = new Resource(new InvalidOperationException());
        var inner = new Resource(new NotSupportedException());

        await Should.ThrowAsync<TimeoutException>(
            () => FirstFailure.UseAsync(outer, () => FirstFailure.UseAsync<int>(inner, () => throw new TimeoutException())));

        outer.Closed.ShouldBe(1);
        _activity.Events.Select(e => e.Tags.Single().Value).ShouldBe(["System.NotSupportedException", "System.InvalidOperationException"]);
    }

    [Fact]
    public async Task GivenWorkThatSucceeds_WhenClosingFails_ThenThatFailureIsThrown()
    {
        var resource = new Resource(new NotSupportedException());

        await Should.ThrowAsync<NotSupportedException>(() => FirstFailure.UseAsync(resource, () => Task.FromResult(1)));

        resource.Closed.ShouldBe(1);
        _activity.Events.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenAResourceThatCloses_WhenUsingIt_ThenItIsClosedOnceAndTheWorkDecides(bool succeeds)
    {
        var resource = new Resource(null);
        Task<int> Use() => FirstFailure.UseAsync(resource, () => succeeds ? Task.FromResult(1) : throw new TimeoutException());

        if (succeeds)
        {
            (await Use()).ShouldBe(1);
        }
        else
        {
            await Should.ThrowAsync<TimeoutException>(Use);
        }

        resource.Closed.ShouldBe(1);
        _activity.Events.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAStepThatFails_WhenAttemptingIt_ThenItIsOnlyRecorded()
    {
        FirstFailure.Attempt(() => throw new InvalidOperationException());

        _activity.Events.ShouldHaveSingleItem().Tags.ShouldBe([new("exception.type", "System.InvalidOperationException")]);
    }

    [Fact]
    public async Task GivenNoActivity_WhenClosingFails_ThenTheFirstFailureIsStillThrown()
    {
        Activity.Current = null;

        await Should.ThrowAsync<TimeoutException>(
            () => FirstFailure.UseAsync<int>(new Resource(new NotSupportedException()), () => throw new TimeoutException()));
    }

    public void Dispose() => _activity.Dispose();

    private sealed class Resource(Exception? failure) : IAsyncDisposable
    {
        public int Closed { get; private set; }

        public ValueTask DisposeAsync()
        {
            Closed++;
            return failure is null ? ValueTask.CompletedTask : throw failure;
        }
    }
}
