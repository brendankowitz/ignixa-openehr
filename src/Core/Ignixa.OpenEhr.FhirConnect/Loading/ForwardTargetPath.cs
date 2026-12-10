// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Engine;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>Validate the writer grammar, then carry only the canonical metadata prefix across binding boundaries.</summary>
internal static class ForwardTargetPath
{
    internal enum Site { Root, Entry, EntryResource, Other, Cast, Meta, Element, Subelement, Invalid }

    public static Site Resolve(string? raw, Site resource, Site root)
    {
        if (FhirPathSpec.Parse(raw, out _) is not { } spec)
        {
            return Site.Invalid;
        }

        var site = spec.Anchor == FhirAnchor.Resource ? resource : root;
        foreach (var step in spec.Steps)
        {
            site = Advance(site, step);
            if (site == Site.Invalid)
            {
                return site;
            }
        }

        return site;
    }

    private static Site Advance(Site site, PathStep step)
    {
        if (step.Kind != PathStepKind.Element)
        {
            if (site is Site.Meta or Site.Element or Site.Subelement or Site.Invalid || step.WherePath.Any(IsMeta))
            {
                return Site.Invalid;
            }

            return step.Kind == PathStepKind.Type ? (site == Site.Cast ? Site.Invalid : Site.Cast)
                : site == Site.Cast ? Site.Cast : Site.Other;
        }

        var name = step.Name;
        if (IsMeta(name))
        {
            return name == "meta" && site is Site.Root or Site.EntryResource ? Site.Meta : Site.Invalid;
        }

        if (site is Site.Invalid or Site.Subelement)
        {
            return Site.Invalid;
        }

        if (site is Site.Meta or Site.Element)
        {
            if (!char.IsAsciiLetterLower(name[0]) || name.Contains('_', StringComparison.Ordinal) || name.StartsWith("value", StringComparison.OrdinalIgnoreCase)
                || name.Equals("extension", StringComparison.OrdinalIgnoreCase) || name.Equals("modifierExtension", StringComparison.OrdinalIgnoreCase)
                || (name.Equals("security", StringComparison.OrdinalIgnoreCase) && name != "security"))
            {
                return Site.Invalid;
            }

            return site == Site.Meta ? Site.Element : Site.Subelement;
        }

        return (site, name) switch
        {
            (Site.Root, "entry") => Site.Entry,
            (Site.Entry, "resource") => Site.EntryResource,
            _ => Site.Other,
        };
    }

    private static bool IsMeta(string name) => name.Equals("meta", StringComparison.OrdinalIgnoreCase);
}
