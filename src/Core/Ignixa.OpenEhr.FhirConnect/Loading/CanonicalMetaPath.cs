// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.FhirConnect.Engine;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>Finite prefixes of the composed grammar: [entry.resource.]meta.element[.subelement].</summary>
internal static partial class CanonicalMetaPath
{
    internal enum Site { Root, Entry, EntryResource, Other, Meta, Element, Subelement, Invalid }

    public static Site Resolve(string? raw, Site resource, Site root)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return root;
        }

        var path = raw.AsSpan();
        // Check the identifiers before recognizing the anchor or the meta step: a Unicode lookalike
        // must not turn a metadata target into an unchecked ordinary path. Never normalize mapping text.
        if (!Ascii.IsValid(path) && HasNonAsciiOutsideLiteral(path))
        {
            return Site.Invalid;
        }

        var site = root;
        var first = true;
        while (true)
        {
            var length = FhirPathSpec.SegmentLength(path);
            var step = path[..length];
            site = first && step.Equals("$resource", StringComparison.OrdinalIgnoreCase) ? resource
                : first && step.Equals("$fhirRoot", StringComparison.OrdinalIgnoreCase) ? root
                : Advance(site, step);
            if (site == Site.Invalid || length == path.Length)
            {
                return site;
            }

            first = false;
            path = path[(length + 1)..];
        }
    }

    private static bool HasNonAsciiOutsideLiteral(ReadOnlySpan<char> path)
    {
        var quoted = false;
        for (var i = 0; i < path.Length; i++)
        {
            if (quoted && path[i] == '\\')
            {
                i++;
            }
            else if (path[i] == '\'')
            {
                quoted = !quoted;
            }
            else if (!quoted && !char.IsAscii(path[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static Site Advance(Site site, ReadOnlySpan<char> step)
    {
        if (step is "meta")
        {
            return site is Site.Root or Site.EntryResource ? Site.Meta : Site.Invalid;
        }

        if (site is Site.Invalid or Site.Subelement)
        {
            return Site.Invalid;
        }

        if (site is Site.Meta or Site.Element)
        {
            if (!IsPlainElement(step) || step.StartsWith("value", StringComparison.OrdinalIgnoreCase)
                || step.Equals("extension", StringComparison.OrdinalIgnoreCase) || step.Equals("modifierExtension", StringComparison.OrdinalIgnoreCase)
                || step.Equals("meta", StringComparison.OrdinalIgnoreCase)
                || (step.Equals("security", StringComparison.OrdinalIgnoreCase) && step is not "security"))
            {
                return Site.Invalid;
            }

            return site == Site.Meta ? Site.Element : Site.Subelement;
        }

        // A malformed selection such as meta[0] still addresses metadata, as does a meta step
        // in a predicate. A quoted literal or the type argument of an extension cast does not.
        if (!IsPlainElement(step) || step.Equals("meta", StringComparison.OrdinalIgnoreCase))
        {
            foreach (Match match in MetaToken().Matches(step.ToString()))
            {
                if (match.Groups["member"].Success)
                {
                    return Site.Invalid;
                }
            }
        }

        return site == Site.Root && step is "entry" ? Site.Entry :
            site == Site.Entry && step is "resource" ? Site.EntryResource : Site.Other;
    }

    private static bool IsPlainElement(ReadOnlySpan<char> step)
    {
        if (step.IsEmpty || !char.IsAsciiLetterLower(step[0]))
        {
            return false;
        }

        foreach (var c in step)
        {
            if (!char.IsAsciiLetterOrDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    [GeneratedRegex(@"'(?:\\.|[^'\\])*(?:'|$)|\b(?:as|ofType)\(\s*(?:FHIR\.)?Meta\s*\)|(?<member>\bm\s*e\s*t\s*a\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex MetaToken();
}
