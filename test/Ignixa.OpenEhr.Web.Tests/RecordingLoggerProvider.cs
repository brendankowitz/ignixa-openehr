// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// Records every log entry of the host (<see cref="RecordedLogEntry"/>: message, exception text, event id and each
/// structured state value) and the text and values of every scope it opens, whatever the configured levels say.
/// </summary>
internal sealed class RecordingLoggerProvider : ILoggerProvider
{
    public ConcurrentQueue<RecordedLogEntry> Entries { get; } = new();

    /// <summary>Each scope's text followed by each of its structured values.</summary>
    public ConcurrentQueue<string> Scopes { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Logger(categoryName, this);

    /// <summary>
    /// Waits, up to <paramref name="timeout"/>, until at least <paramref name="count"/> entries match
    /// <paramref name="predicate"/>, and returns how many do. The host can write an entry after the client already has its
    /// response (the hosting "request finished" event is logged as the request context is disposed), so a test that counts
    /// such entries waits for them instead of reading too early.
    /// </summary>
    public async Task<int> WaitForAsync(Func<RecordedLogEntry, bool> predicate, int count, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        long deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        int matching = Entries.Count(predicate);
        while (matching < count && Environment.TickCount64 < deadline)
        {
            await Task.Delay(10);
            matching = Entries.Count(predicate);
        }

        return matching;
    }

    public void Dispose()
    {
    }

    private static List<KeyValuePair<string, string?>> StateValues(object? state) =>
        state is IEnumerable<KeyValuePair<string, object?>> properties
            ? [.. properties.Select(property => new KeyValuePair<string, string?>(property.Key, property.Value?.ToString()))]
            : [];

    private sealed class Logger(string category, RecordingLoggerProvider provider) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            provider.Scopes.Enqueue(state.ToString() ?? string.Empty);
            foreach (KeyValuePair<string, string?> value in StateValues(state))
            {
                provider.Scopes.Enqueue(value.Value ?? string.Empty);
            }

            return null;
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            provider.Entries.Enqueue(new RecordedLogEntry(
                category, logLevel, eventId, formatter(state, exception), exception?.ToString(), StateValues(state)));
    }
}