// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.Extensions.Logging;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// One log entry as every logger provider receives it: the formatted message, the text of the exception logged with it,
/// and each structured state value (what a structured exporter such as OpenTelemetry's records) as its key and text.
/// </summary>
internal sealed record RecordedLogEntry(
    string Category,
    LogLevel Level,
    EventId EventId,
    string Message,
    string? Exception,
    IReadOnlyList<KeyValuePair<string, string?>> State)
{
    /// <summary>The message, the exception text and every state value, for asserting that none carries a value.</summary>
    public IEnumerable<string> Texts =>
        new[] { Message, Exception }.Concat(State.Select(property => property.Value)).OfType<string>();

    public string? StateValue(string key) => State.Single(property => property.Key == key).Value;
}
