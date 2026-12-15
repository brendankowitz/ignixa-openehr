// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Application;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Ignixa.OpenEhr.Api.Headers;

/// <summary>
/// Parses the <c>version_at_time</c> query parameter: an extended ISO 8601 date-time, as the ITS-REST EHR API examples
/// give it (<c>2015-01-20T19:30:22.765+01:00</c>). Seconds and their fraction are optional (digits beyond the seventh
/// are dropped, .NET's tick precision); the offset is <c>Z</c>, <c>+hh:mm</c>, <c>+hhmm</c> or <c>+hh</c>. ITS-REST asks
/// only for "a given time in the extended ISO 8601 format", which permits a local time with no offset; the server has
/// no client zone to read it in, so a time without an offset is read as UTC (never the server's own zone, which would
/// make the selected version depend on where the server runs). The basic format (<c>20150120T193022</c>) is rejected.
/// A space in place of the offset's <c>+</c> is read as <c>+</c>: it is what an unencoded <c>+</c> in a query string
/// decodes to, and cannot mean anything else there. The handlers take the parsed <see cref="DateTimeOffset"/>, so this
/// is where malformed text becomes a 400.
/// </summary>
public static partial class OpenEhrVersionAtTime
{
    /// <summary>The query parameter name.</summary>
    public const string ParameterName = "version_at_time";

    private const int MaxFractionDigits = 7;

    /// <summary>Gets the problem for a malformed value (or the parameter given more than once).</summary>
    public static OpenEhrProblem.Invalid Invalid { get; } =
        new(["version_at_time is not an extended ISO 8601 date-time."]);

    /// <summary>Reads the parameter from <paramref name="request"/>'s query string.</summary>
    public static bool TryParse(HttpRequest request, out DateTimeOffset? versionAtTime)
    {
        ArgumentNullException.ThrowIfNull(request);

        return TryParse(request.Query[ParameterName], out versionAtTime);
    }

    /// <summary>
    /// Parses the parameter's values: true with null when it is absent, true with the time when it is one valid value,
    /// false otherwise.
    /// </summary>
    public static bool TryParse(StringValues values, out DateTimeOffset? versionAtTime)
    {
        versionAtTime = null;
        if (values.Count == 0)
        {
            return true;
        }

        Match match = values.Count == 1 ? DateTime().Match(values[0] ?? string.Empty) : Match.Empty;
        if (!match.Success)
        {
            return false;
        }

        string seconds = match.Groups["seconds"].Success ? match.Groups["seconds"].Value : "00";
        string fraction = match.Groups["fraction"].Value.PadRight(MaxFractionDigits, '0')[..MaxFractionDigits];
        string normalized = $"{match.Groups["date"].Value}T{match.Groups["hm"].Value}:{seconds}.{fraction}{Offset(match)}";
        if (!DateTimeOffset.TryParseExact(normalized, "yyyy-MM-dd'T'HH:mm:ss.fffffffzzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset parsed))
        {
            return false;
        }

        versionAtTime = parsed;

        return true;
    }

    private static string Offset(Match match)
    {
        if (match.Groups["utc"].Success || !match.Groups["sign"].Success)
        {
            return "+00:00";
        }

        string sign = match.Groups["sign"].Value == "-" ? "-" : "+";
        string minutes = match.Groups["offsetMinutes"].Success ? match.Groups["offsetMinutes"].Value : "00";

        return $"{sign}{match.Groups["offsetHours"].Value}:{minutes}";
    }

    [GeneratedRegex(
        @"\A(?<date>[0-9]{4}-[0-9]{2}-[0-9]{2})T(?<hm>[0-9]{2}:[0-9]{2})(?::(?<seconds>[0-9]{2})(?:\.(?<fraction>[0-9]+))?)?(?:(?<utc>Z)|(?<sign>[+ -])(?<offsetHours>[0-9]{2})(?::?(?<offsetMinutes>[0-9]{2}))?)?\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex DateTime();
}
