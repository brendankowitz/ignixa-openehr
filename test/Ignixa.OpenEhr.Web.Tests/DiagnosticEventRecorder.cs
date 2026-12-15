// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Reflection;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// Observes a <see cref="System.Diagnostics.DiagnosticListener"/> and records each exception an event carries: the
/// payload itself, or a payload property typed as an exception, as the hosting and developer exception page events
/// (<c>Microsoft.AspNetCore.Hosting.UnhandledException</c>, <c>Microsoft.AspNetCore.Diagnostics.UnhandledException</c>)
/// carry theirs. A subscriber such as a telemetry exporter can record what it is given, stack included.
/// </summary>
internal sealed class DiagnosticEventRecorder : IObserver<KeyValuePair<string, object?>>
{
    /// <summary>Each exception received, with the name of the event that carried it.</summary>
    public ConcurrentQueue<(string Event, Exception Exception)> Exceptions { get; } = new();

    public void OnCompleted()
    {
    }

    public void OnError(Exception error)
    {
    }

    public void OnNext(KeyValuePair<string, object?> value)
    {
        foreach (Exception exception in ExceptionsOf(value.Value))
        {
            Exceptions.Enqueue((value.Key, exception));
        }
    }

    private static IEnumerable<Exception> ExceptionsOf(object? payload) =>
        payload switch
        {
            null => [],
            Exception exception => [exception],
            _ => payload.GetType()
                .GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .Where(property => property.GetIndexParameters().Length == 0 && typeof(Exception).IsAssignableFrom(property.PropertyType))
                .Select(property => property.GetValue(payload))
                .OfType<Exception>(),
        };
}
