// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Api.Headers;

/// <summary>Formats the weak entity tags the openEHR REST API uses for resource identifiers (ITS-REST 1.1.0 overview).</summary>
public static class OpenEhrETag
{
    /// <summary>Returns <c>W/"identifier"</c>.</summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="identifier"/> is empty or has a character an entity tag cannot carry (RFC 9110 <c>etagc</c>
    /// restricted to visible ASCII: no space, quote, control or non-ASCII character). Identifiers come from the server
    /// (version uids, EHR ids), so this is a programmer error, never a client one.
    /// </exception>
    public static string Weak(string identifier)
    {
        ArgumentException.ThrowIfNullOrEmpty(identifier);
        if (!identifier.All(IsEntityTagCharacter))
        {
            throw new ArgumentException("The identifier has a character an entity tag cannot carry.", nameof(identifier));
        }

        return $"W/\"{identifier}\"";
    }

    private static bool IsEntityTagCharacter(char c) => c is '!' or (>= '#' and <= '~');
}
