// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Web.Composition;
using Microsoft.Extensions.Logging;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// <see cref="StartupFailure.Surface"/> hands the host a start's outcome: a cancellation only when the host asked the
/// start to stop; any other ending that is not a returned outcome fails with the fixed text and is logged as its types.
/// </summary>
public sealed class StartupFailureTests : IDisposable
{
    private const string Fixed = "The service failed; the host will not start.";

    private readonly RecordingLoggerProvider _logs = new();
    private readonly ILoggerFactory _loggerFactory;

    public StartupFailureTests() => _loggerFactory = LoggerFactory.Create(logging => logging.AddProvider(_logs));

    // A start that ends canceled although the host did not ask it to stop (a cancellation of another token escaped it)
    // is a fault of the start, logged as such.
    [Fact]
    public async Task GivenAStartCanceledWithoutAStopRequest_WhenSurfaced_ThenItFailsWithTheFixedTextAndItsTypesAreLogged()
    {
        Task<string?> start = CanceledByAnotherTokenAsync();

        Task surfaced = StartupFailure.Surface(start, Fixed, _loggerFactory.CreateLogger("Service"), CancellationToken.None);

        (await Should.ThrowAsync<InvalidOperationException>(surfaced)).Message.ShouldBe(Fixed);
        RecordedLogEntry logged = _logs.Entries.ShouldHaveSingleItem();
        logged.Category.ShouldBe("Service");
        logged.Level.ShouldBe(LogLevel.Error);
        logged.EventId.Id.ShouldBe(5);
        logged.Exception.ShouldBeNull();
        logged.Message.ShouldBe(
            "Starting was canceled although the host did not ask it to stop; the host will not start. Exception types: System.OperationCanceledException.");
    }

    [Fact]
    public async Task GivenAStartCanceledByTheStartToken_WhenSurfaced_ThenItIsCanceledWithThatTokenAndNothingIsLogged()
    {
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();

        Task surfaced = StartupFailure.Surface(Task.FromCanceled<string?>(stop.Token), Fixed, _loggerFactory.CreateLogger("Service"), stop.Token);

        (await Should.ThrowAsync<OperationCanceledException>(surfaced)).CancellationToken.ShouldBe(stop.Token);
        _logs.Entries.ShouldBeEmpty();
    }

    public void Dispose()
    {
        _loggerFactory.Dispose();
        _logs.Dispose();
    }

    private static async Task<string?> CanceledByAnotherTokenAsync()
    {
        await Task.Yield();
        throw new OperationCanceledException("Zq7", new CancellationToken(canceled: true));
    }
}
