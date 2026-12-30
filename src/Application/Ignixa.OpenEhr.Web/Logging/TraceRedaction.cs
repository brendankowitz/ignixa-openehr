// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Web.Logging;

/// <summary>
/// Keeps query values out of traces. OpenTelemetry's server and client instrumentation redact them by default, and each
/// has a setting that turns that off. Query strings here carry patient data, so the host refuses to start with one of
/// them on. The project file keeps the redaction of .NET's own HTTP client on, which does not read the configuration.
/// </summary>
internal static class TraceRedaction
{
    private static readonly string[] _disablingSettings =
    [
        "OTEL_DOTNET_EXPERIMENTAL_ASPNETCORE_DISABLE_URL_QUERY_REDACTION",
        "OTEL_DOTNET_EXPERIMENTAL_HTTPCLIENT_DISABLE_URL_QUERY_REDACTION",
    ];

    /// <exception cref="InvalidOperationException">A setting turns the redaction off.</exception>
    public static void RequireOn(IConfiguration configuration)
    {
        foreach (string setting in _disablingSettings)
        {
            // Parsed as the instrumentation parses it: bool.TryParse also trims null characters, which Trim does not.
            if (bool.TryParse(configuration[setting], out bool disabled) && disabled)
            {
                throw new InvalidOperationException($"{setting} must not be set: it turns off the redaction of query values in traces, which carry patient data.");
            }
        }
    }
}
