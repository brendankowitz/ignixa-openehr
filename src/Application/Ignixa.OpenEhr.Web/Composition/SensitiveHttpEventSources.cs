// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.Tracing;
using System.Net.Quic;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.CompilerServices;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// The process-wide EventSources that would record the FHIR sync job's requests, which no HTTP client can opt out of:
/// <c>System.Net.Http</c> (its <c>RequestStart</c> carries the request path, so a Patient id; the query is redacted),
/// <c>Private.InternalDiagnostics.System.Net.Http</c> (the full URL and headers, the bearer token included),
/// <c>Private.InternalDiagnostics.System.Net.Sockets</c> (the raw bytes sent) and
/// <c>Private.InternalDiagnostics.System.Net.Security</c> (the plaintext of every TLS record: the request line, headers
/// and bodies) and, as defence in depth since the sync client cannot reach HTTP/3, <c>Private.InternalDiagnostics.System.Net.Quic</c>,
/// each sensitive whenever it is enabled at
/// all. <see cref="EventSource.IsEnabled()"/> reflects every session: an in-process <see cref="EventListener"/>, EventPipe
/// (<c>dotnet-trace</c>, <c>dotnet-counters</c>) and ETW.
/// </summary>
/// <remarks>
/// The runtime creates these sources lazily, on the first request, and a session configured for a source that does not
/// exist yet (an EventPipe session started before it) enables it as it is created. So each check first creates them, by
/// running the class constructors of the runtime's types that own them; a source that cannot be found that way cannot be
/// shown to be disabled and fails the check. The check is best-effort: the job makes it once per run, before the run, so
/// a session attached while a run is in progress sees the rest of that run. The other <c>System.Net</c> sources the
/// client drives write host names, addresses and ports only (the Api README lists what was surveyed).
/// </remarks>
internal static class SensitiveHttpEventSources
{
    private static readonly Source[] Sources =
    [
        // Not only at Informational: EventSource merges its sessions into one level, the larger number, and LogAlways is
        // 0, so a LogAlways session (which receives RequestStart) beside a Warning one reads as not enabled at
        // Informational. No public API reports each session's level, so any session is taken to receive RequestStart.
        new("System.Net.Http", typeof(HttpClient), "System.Net.Http.HttpTelemetry", source => source.IsEnabled()),
        new("Private.InternalDiagnostics.System.Net.Http", typeof(HttpClient), "System.Net.NetEventSource", source => source.IsEnabled()),
        new("Private.InternalDiagnostics.System.Net.Sockets", typeof(Socket), "System.Net.NetEventSource", source => source.IsEnabled()),

        // SslStream dumps the plaintext of every record it encrypts or decrypts (NetEventSource.DumpBuffer, up to 1024
        // bytes, at Verbose with the Debug keyword): over https the request line, the bearer token and a token request's
        // client_secret, which the Sockets source above sees only as ciphertext.
        new("Private.InternalDiagnostics.System.Net.Security", typeof(SslStream), "System.Net.NetEventSource", source => source.IsEnabled()),

        // Defence in depth: the sync client cannot reach HTTP/3 (its requests are HTTP/1.1 with RequestVersionOrLower,
        // and SocketsHttpHandler tries QUIC only for a request of version 3 or with RequestVersionOrHigher), but QUIC's
        // diagnostics would see what TLS protects if it ever did.
        new("Private.InternalDiagnostics.System.Net.Quic", typeof(QuicException), "System.Net.NetEventSource", source => source.IsEnabled()),
    ];

    /// <summary>
    /// The name of the first of the sources that is enabled, or that cannot be found to check (<paramref name="missing"/>
    /// true); null when every one is found and disabled.
    /// </summary>
    public static string? FirstEnabled(out bool missing)
    {
        foreach (Source source in Sources)
        {
            if (Find(source) is not { } eventSource)
            {
                missing = true;
                return source.Name;
            }

            if (source.IsSensitive(eventSource))
            {
                missing = false;
                return source.Name;
            }
        }

        missing = false;
        return null;
    }

    private static EventSource? Find(Source source)
    {
        if (source.Anchor.Assembly.GetType(source.OwnerType) is not { } owner)
        {
            return null;
        }

        RuntimeHelpers.RunClassConstructor(owner.TypeHandle);
        return EventSource.GetSources().FirstOrDefault(eventSource => string.Equals(eventSource.Name, source.Name, StringComparison.Ordinal));
    }

    // Name: the EventSource's; Anchor: a public type of the assembly that defines it; OwnerType: the internal type whose
    // static constructor creates it.
    private sealed record Source(string Name, Type Anchor, string OwnerType, Func<EventSource, bool> IsSensitive);
}
