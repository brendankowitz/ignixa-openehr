// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Web.Logging;

/// <summary>
/// A logger of a category with a <see cref="LogRedaction"/>: every event reaches the inner logger, and through it the
/// level filters and every provider, with its structured state and message redacted. An event whose state is not
/// structured cannot be redacted and is replaced by a fixed message.
/// </summary>
internal sealed class RedactingLogger(ILogger inner, LogRedaction redaction) : ILogger
{
    private const string UnstructuredMessage = $"{LogRedaction.Marker} (the event's state is not structured, so it was withheld)";

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => inner.BeginScope(state);

    public bool IsEnabled(LogLevel logLevel) => inner.IsEnabled(logLevel);

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (!inner.IsEnabled(logLevel))
        {
            return;
        }

        Exception? kept = redaction.Redact(exception);
        if (state is not IReadOnlyList<KeyValuePair<string, object?>> properties)
        {
            inner.Log(logLevel, eventId, UnstructuredMessage, kept, static (message, _) => message);
        }
        else if (RedactedLogState.Redact(properties, redaction) is { } redacted)
        {
            inner.Log(logLevel, eventId, redacted, kept, static (redactedState, _) => redactedState.ToString());
        }
        else
        {
            inner.Log(logLevel, eventId, state, kept, formatter);
        }
    }
}
