// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;

namespace Ignixa.OpenEhr.Api.Headers;

/// <summary>
/// Splits HTTP header field values (RFC 9110 section 5.6) on a separator outside quoted strings, and unquotes quoted
/// strings. Nothing is trimmed or validated beyond the quoting.
/// </summary>
internal static class HeaderValueText
{
    /// <summary>
    /// Splits <paramref name="text"/> on <paramref name="separator"/> where it is outside a quoted string. Returns null when
    /// a quoted string is not terminated (a backslash inside one escapes the next character).
    /// </summary>
    public static List<string>? Split(string text, char separator)
    {
        List<string> parts = SplitComplete(text, separator, out bool complete);
        return complete ? parts : null;
    }

    /// <summary>
    /// Splits on separators outside quoted strings, keeping complete parts before an unterminated quoted tail.
    /// </summary>
    public static List<string> SplitComplete(string text, char separator) => SplitComplete(text, separator, out _);

    private static List<string> SplitComplete(string text, char separator, out bool complete)
    {
        List<string> parts = [];
        int start = 0;
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted && c == '\\')
            {
                i++;
            }
            else if (c == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted && c == separator)
            {
                parts.Add(text[start..i]);
                start = i + 1;
            }
        }

        complete = !quoted;
        if (complete)
        {
            parts.Add(text[start..]);
        }

        return parts;
    }

    /// <summary>
    /// Returns the content of a quoted string (<c>"..."</c> with <c>\x</c> escapes), or null when <paramref name="text"/> is
    /// not exactly one quoted string.
    /// </summary>
    public static string? Unquote(string text)
    {
        if (text.Length < 2 || text[0] != '"' || text[^1] != '"')
        {
            return null;
        }

        var value = new StringBuilder(text.Length - 2);
        for (int i = 1; i < text.Length - 1; i++)
        {
            char c = text[i];
            if (c == '"')
            {
                return null;
            }

            if (c == '\\')
            {
                if (++i == text.Length - 1)
                {
                    return null;
                }

                c = text[i];
            }

            value.Append(c);
        }

        return value.ToString();
    }
}
