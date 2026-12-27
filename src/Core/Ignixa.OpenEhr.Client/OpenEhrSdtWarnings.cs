// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// The warning counts of the non-standard <c>OpenEhr-Sdt-Warnings</c> response header (<c>code=count</c> pairs separated by
/// commas), which the server sends on a successful simplified-format write, a FLAT or STRUCTURED read, a Web Template read or a
/// template example when it met warnings. The header carries counts only, never warning text or input.
/// </summary>
/// <remarks>
/// The header is advisory, so it is read tolerantly and never fails a response: a pair without <c>=</c>, with an empty or
/// non-token code, or with a count that is not a non-negative decimal integer fitting in a <see cref="long"/> is skipped. The
/// parser looks only at the first 4,096 characters of the value, and a pair that does not end within them is skipped rather than
/// cut short; at most 64 pairs are kept. These are parsing bounds, not limits on what is held: repeated header lines are joined
/// into one comma-separated value, as HTTP defines them, before parsing, and that joined value is bounded by the HTTP handler's
/// response-header limit (<see cref="System.Net.Http.SocketsHttpHandler.MaxResponseHeadersLength"/>, 64 KiB by default for
/// <see cref="System.Net.Http.SocketsHttpHandler"/>).
/// </remarks>
public sealed class OpenEhrSdtWarnings
{
    private const int MaxHeaderLength = 4096;

    private const int MaxPairs = 64;

    private const string TokenSymbols = "!#$%&'*+-.^_`|~";

    private OpenEhrSdtWarnings(List<OpenEhrSdtWarning> warnings) => Warnings = warnings.AsReadOnly();

    /// <summary>The pairs that could be read, in the order received; empty when the header held none.</summary>
    public IReadOnlyList<OpenEhrSdtWarning> Warnings { get; }

    /// <summary>
    /// The count for <paramref name="code"/>, compared ordinally: 0 when it is absent, the sum (at most <see cref="long.MaxValue"/>)
    /// when the server listed it more than once.
    /// </summary>
    public long GetCount(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        long total = 0;
        foreach (OpenEhrSdtWarning warning in Warnings)
        {
            if (string.Equals(warning.Code, code, StringComparison.Ordinal))
            {
                total = total > long.MaxValue - warning.Count ? long.MaxValue : total + warning.Count;
            }
        }

        return total;
    }

    /// <summary>The warnings of <paramref name="header"/>, or null when the response had no such header.</summary>
    internal static OpenEhrSdtWarnings? Parse(string? header)
    {
        if (header is null)
        {
            return null;
        }

        // One character past the limit is looked at, so that a pair ending exactly at the limit is seen to end there.
        ReadOnlySpan<char> window = header.AsSpan(0, Math.Min(header.Length, MaxHeaderLength + 1));
        var warnings = new List<OpenEhrSdtWarning>();
        int start = 0;
        while (warnings.Count < MaxPairs)
        {
            int comma = window[start..].IndexOf(',');
            if (comma < 0)
            {
                if (header.Length <= MaxHeaderLength)
                {
                    TryAdd(warnings, window[start..]);
                }

                break;
            }

            TryAdd(warnings, window.Slice(start, comma));
            start += comma + 1;
        }

        return new OpenEhrSdtWarnings(warnings);
    }

    private static void TryAdd(List<OpenEhrSdtWarning> warnings, ReadOnlySpan<char> element)
    {
        int equals = element.IndexOf('=');
        if (equals < 0)
        {
            return;
        }

        ReadOnlySpan<char> code = element[..equals].Trim(" \t");
        ReadOnlySpan<char> count = element[(equals + 1)..].Trim(" \t");
        if (IsToken(code) && long.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out long value))
        {
            warnings.Add(new OpenEhrSdtWarning(code.ToString(), value));
        }
    }

    // An RFC 9110 token: one or more of ALPHA, DIGIT and the listed symbols.
    private static bool IsToken(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty)
        {
            return false;
        }

        foreach (char c in value)
        {
            if (!char.IsAsciiLetterOrDigit(c) && !TokenSymbols.Contains(c, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
