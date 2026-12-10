// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Ignixa.OpenEhr.Api.Headers;

/// <summary>
/// The <c>return</c> preference of a request's <c>Prefer</c> header (RFC 7240; ITS-REST 1.1.0 overview,
/// "Representation details negotiation"). Other preferences, parameters and whitespace are tolerated; names and the
/// three values compare case-insensitively, and a value may be quoted. Only the first <c>return</c> preference is
/// considered (RFC 7240 section 2); when it is absent or not one of the three values, the answer is
/// <see cref="OpenEhrReturnPreference.Minimal"/>, the spec's default, and nothing was requested.
/// </summary>
/// <param name="Return">The preference to honour.</param>
/// <param name="IsRequested">Whether the request asked for <paramref name="Return"/> (so the response confirms it).</param>
public readonly record struct OpenEhrPrefer(OpenEhrReturnPreference Return, bool IsRequested)
{
    /// <summary>The request header name.</summary>
    public const string HeaderName = "Prefer";

    /// <summary>The response header that confirms an honoured preference.</summary>
    public const string AppliedHeaderName = "Preference-Applied";

    private const string ReturnPreference = "return";

    /// <summary>Reads the <c>Prefer</c> header of <paramref name="request"/>.</summary>
    public static OpenEhrPrefer From(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return Parse(request.Headers[HeaderName]);
    }

    /// <summary>Parses every line of a <c>Prefer</c> header.</summary>
    public static OpenEhrPrefer Parse(StringValues values)
    {
        foreach (string? line in values)
        {
            foreach (string preference in HeaderValueText.Split(line ?? string.Empty, ',') ?? [])
            {
                // Parameters follow the first ';' outside a quoted string; they never change the return value.
                string head = (HeaderValueText.Split(preference, ';') ?? [preference])[0];
                int equals = head.IndexOf('=', StringComparison.Ordinal);
                string name = (equals < 0 ? head : head[..equals]).Trim();
                if (!name.Equals(ReturnPreference, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string value = equals < 0 ? string.Empty : head[(equals + 1)..].Trim();
                return ReturnOf(HeaderValueText.Unquote(value) ?? value) is { } preferred
                    ? new OpenEhrPrefer(preferred, IsRequested: true)
                    : default;
            }
        }

        return default;
    }

    /// <summary>Sets <c>Preference-Applied</c> when the request asked for the preference that is being honoured.</summary>
    public void SetPreferenceApplied(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        if (IsRequested)
        {
            response.Headers[AppliedHeaderName] = $"{ReturnPreference}={Token(Return)}";
        }
    }

    private static OpenEhrReturnPreference? ReturnOf(string value) => value.ToUpperInvariant() switch
    {
        "MINIMAL" => OpenEhrReturnPreference.Minimal,
        "IDENTIFIER" => OpenEhrReturnPreference.Identifier,
        "REPRESENTATION" => OpenEhrReturnPreference.Representation,
        _ => null,
    };

    private static string Token(OpenEhrReturnPreference preference) => preference switch
    {
        OpenEhrReturnPreference.Minimal => "minimal",
        OpenEhrReturnPreference.Identifier => "identifier",
        OpenEhrReturnPreference.Representation => "representation",
        _ => throw new ArgumentOutOfRangeException(nameof(preference), preference, "Unknown return preference."),
    };
}
