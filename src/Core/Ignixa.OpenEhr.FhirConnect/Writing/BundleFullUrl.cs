// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>The original spelling for FHIR output and equality, and the parsed URI for resource identity checks.</summary>
internal sealed partial record BundleFullUrl(string Text, Uri Parsed)
{
    public static BundleFullUrl? Parse(string text)
    {
        if (!UriSpellingPattern().IsMatch(text))
        {
            return null;
        }

        // RFC 8089 allows the authority to be absent. System.Uri expects an empty authority for local files;
        // supply it only to the parser, never to the Bundle or its duplicate check.
        var parserText = text.StartsWith("file:/", StringComparison.OrdinalIgnoreCase) && !text.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
            ? text.Insert("file:".Length, "//")
            : text;
        if (!Uri.TryCreate(parserText, UriKind.Absolute, out var uri)
            || (uri.IsFile && !text.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            || !uri.IsWellFormedOriginalString())
        {
            return null;
        }

        return new BundleFullUrl(text, uri);
    }

    // RFC 3986: an explicit scheme, then only unreserved characters, reserved delimiters and %HH octets.
    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9+.-]*:(?:[A-Za-z0-9._~:/?#\[\]@!$&'()*+,;=-]|%[0-9A-Fa-f]{2})*\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex UriSpellingPattern();
}
