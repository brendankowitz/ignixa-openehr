// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Web.Logging;

/// <summary>
/// Keeps query values out of traces. The server and client instrumentation and .NET's own HTTP client redact them by
/// default, and each has a setting that turns that off. Query strings here carry patient data, so the host refuses to
/// start with one of them on.
/// </summary>
internal static class TraceRedaction
{
    private static readonly string[] _disablingSettings =
    [
        "OTEL_DOTNET_EXPERIMENTAL_ASPNETCORE_DISABLE_URL_QUERY_REDACTION",
        "OTEL_DOTNET_EXPERIMENTAL_HTTPCLIENT_DISABLE_URL_QUERY_REDACTION",
        "DOTNET_SYSTEM_NET_HTTP_DISABLEURIREDACTION",
    ];

    /// <exception cref="InvalidOperationException">A setting turns the redaction off.</exception>
    public static void RequireOn(IConfiguration configuration)
    {
        foreach (string setting in _disablingSettings)
        {
            // .NET's HTTP client also takes 1 for true.
            string? value = configuration[setting]?.Trim();
            if (value == "1" || string.Equals(value, bool.TrueString, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"{setting} must not be set: it turns off the redaction of query values in traces, which carry patient data.");
            }
        }
    }
}
