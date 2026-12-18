// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Client;

/// <summary>Identifiers as single, escaped URI path segments.</summary>
internal static class PathSegment
{
    /// <summary>
    /// <paramref name="value"/> escaped as one path segment. Dot segments survive escaping and would be collapsed by URI
    /// normalisation, silently addressing a different resource, so they are refused. So is an unpaired surrogate, which escaping
    /// would send as U+FFFD, naming a different identifier (and, for a DELETE, deleting a different resource).
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="value"/> is empty, a dot segment, or not valid Unicode. The message is fixed: the value can carry patient
    /// identifiers and is not quoted.
    /// </exception>
    public static string Escape(string value, string paramName)
    {
        ArgumentNullException.ThrowIfNull(value, paramName);
        if (value.Length == 0 || value is "." or "..")
        {
            throw new ArgumentException("The value cannot be empty or a dot segment.", paramName);
        }

        return Uri.EscapeDataString(Utf8Text.RequireValid(value, paramName));
    }

    /// <summary>As <see cref="Escape"/>, and also refuses a value that is only white space.</summary>
    /// <exception cref="ArgumentException"><paramref name="value"/> is blank, a dot segment, or not valid Unicode.</exception>
    public static string EscapeNonBlank(string value, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, paramName);
        return Escape(value, paramName);
    }
}
