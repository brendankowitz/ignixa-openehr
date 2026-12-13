// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Web.Logging;

/// <summary>
/// The redaction of one framework log category whose events can carry request data from the URI, which for this server
/// is patient and query data (<c>GET /ehr?subject_id=</c>, <c>/query/aql</c>'s <c>q</c>, parameters and <c>ehr_id</c>).
/// Categories are matched by name, as the framework creates their loggers (ASP.NET Core 10).
/// </summary>
internal sealed class LogRedaction
{
    public const string Marker = "[redacted]";

    // Request starting (event 1) and Request finished (event 2) carry the request's QueryString as a property and in
    // their message. The request scope and the other events of the category carry at most the path.
    private static readonly LogRedaction HostingQueryString = new(RedactQueryString, static _ => false);

    // Kestrel's parser rejects a malformed request line, target or header, and HTTP/2 and HTTP/3 a malformed :path, with
    // an exception that quotes the offending text in single quotes (up to 128 bytes, the query included) whenever
    // Kestrel's own logger is enabled at Information. The bad-request event (BadRequests event 17) repeats that message as
    // a property; the stream-error events log the exception.
    private static readonly LogRedaction KestrelQuotedDetail = new(RedactQuotedDetail, QuotesDetail);

    private readonly Func<string, object?, string?> _redactValue;
    private readonly Func<Exception, bool> _withholdsException;

    private LogRedaction(Func<string, object?, string?> redactValue, Func<Exception, bool> withholdsException)
    {
        _redactValue = redactValue;
        _withholdsException = withholdsException;
    }

    /// <summary>The redaction of the category, or null when its events carry no request data from the URI.</summary>
    public static LogRedaction? ForCategory(string category) => category switch
    {
        "Microsoft.AspNetCore.Hosting.Diagnostics" => HostingQueryString,
        "Microsoft.AspNetCore.Server.Kestrel.BadRequests"
            or "Microsoft.AspNetCore.Server.Kestrel.Http2"
            or "Microsoft.AspNetCore.Server.Kestrel.Http3" => KestrelQuotedDetail,
        _ => null,
    };

    /// <summary>The text that replaces a structured value, or null when the value is kept.</summary>
    public string? RedactValue(string key, object? value) => _redactValue(key, value);

    /// <summary>The exception to log with the event: the one given, or null when its text carries request data.</summary>
    public Exception? Redact(Exception? exception) => exception is not null && _withholdsException(exception) ? null : exception;

    private static string? RedactQueryString(string key, object? value) =>
        key == "QueryString" && value?.ToString() is { Length: > 0 } ? "?" + Marker : null;

    // Everything from the first quote on is the quoted request data, including any quote inside it.
    private static string? RedactQuotedDetail(string key, object? value) =>
        value is string text && text.IndexOf('\'', StringComparison.Ordinal) is var quote and >= 0
            ? $"{text[..quote]}'{Marker}'"
            : null;

    private static bool QuotesDetail(Exception exception) => exception.ToString().Contains('\'', StringComparison.Ordinal);
}
