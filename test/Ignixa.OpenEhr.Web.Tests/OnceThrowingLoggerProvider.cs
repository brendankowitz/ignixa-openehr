// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.Extensions.Logging;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// A log sink that fails: it throws, with <see cref="Marker"/> in its message, the first time an entry of
/// <paramref name="level"/> is logged in <paramref name="category"/>, and accepts every other entry.
/// </summary>
internal sealed class OnceThrowingLoggerProvider(string category, LogLevel level) : ILoggerProvider
{
    public const string Marker = "Zq7Sink";

    private int _thrown;

    public ILogger CreateLogger(string categoryName) => new Logger(categoryName == category ? level : null, this);

    public void Dispose()
    {
    }

    private bool ShouldThrow() => Interlocked.Exchange(ref _thrown, 1) == 0;

    private sealed class Logger(LogLevel? throwsAt, OnceThrowingLoggerProvider provider) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel == throwsAt;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel) && provider.ShouldThrow())
            {
                throw new InvalidOperationException($"The log sink failed ({Marker}).");
            }
        }
    }
}
