// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Engine;
using Ignixa.OpenEhr.FhirConnect.Model;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>Validate the writer grammar, then carry only the canonical metadata prefix across binding boundaries.</summary>
/// <remarks>
/// Three root sites differ in what the loader knows of them. <see cref="Site.Root"/> is a root of unknown type: a file read
/// on its own, or a sub-context start before a slot binds it. <see cref="Site.Resource"/> is a concrete resource the engine
/// writes through a writer: a resource start model, or the resource a <c>reference</c> creates. <see cref="Site.Collection"/>
/// is the result Bundle of a Bundle start model. A cast at a known resource root must name a concrete R4 resource type.
/// </remarks>
internal static class ForwardTargetPath
{
    internal enum Site { Root, Resource, Collection, Entry, EntryResource, Other, Cast, Meta, Element, Subelement, Invalid }

    /// <summary>The site of <c>$resource</c> of a root context's start model, from the type its structure definition names.</summary>
    public static Site StartOf(MappingSpec spec)
    {
        var definition = spec.FhirStructureDefinition;
        var type = definition?[(definition.LastIndexOf('/') + 1)..];
        return type == "Bundle" ? Site.Collection
            : type is not null && R4Schema.IsConcreteResource(type) ? Site.Resource
            : Site.Root;
    }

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

            if (step.Kind == PathStepKind.Type)
            {
                // At a resource root the writer only matches the resource's own type, so a datatype cast (as(Meta)) would
                // address nothing and drop the write, including a metadata write the canonical rule cannot then see.
                return site == Site.Cast || (site is Site.Resource or Site.Collection or Site.EntryResource && !NamesResource(step.Name))
                    ? Site.Invalid
                    : Site.Cast;
            }

            return site == Site.Cast ? Site.Cast : Site.Other;
        }

        var name = step.Name;
        if (IsMeta(name))
        {
            return name == "meta" && site is Site.Root or Site.Resource or Site.Collection or Site.EntryResource ? Site.Meta : Site.Invalid;
        }

        if (site is Site.Invalid or Site.Subelement)
        {
            return Site.Invalid;
        }

        if (site is Site.Meta or Site.Element)
        {
            if (!char.IsAsciiLetterLower(name[0]) || name.Contains('_', StringComparison.Ordinal) || name.StartsWith("value", StringComparison.OrdinalIgnoreCase)
                || name.Equals("extension", StringComparison.OrdinalIgnoreCase) || name.Equals("modifierExtension", StringComparison.OrdinalIgnoreCase)
                || (name.Equals("security", StringComparison.OrdinalIgnoreCase) && name != "security")
                || (site == Site.Meta && R4Schema.Element("Meta", name) is null))
            {
                return Site.Invalid;
            }

            return site == Site.Meta ? Site.Element : Site.Subelement;
        }

        // Only the result Bundle has entries the engine adds and labels as resources. A writer-backed Bundle (an inline
        // Bundle entry or contained Bundle) refuses a whole resource at entry.resource, and its entry is no label owner,
        // so entry.resource.meta there would bypass the canonical rule: it is an ordinary element path.
        return (site, name) switch
        {
            (Site.Root or Site.Collection, "entry") => Site.Entry,
            (Site.Entry, "resource") => Site.EntryResource,
            _ => Site.Other,
        };
    }

    private static bool IsMeta(string name) => name.Equals("meta", StringComparison.OrdinalIgnoreCase);

    // The writer's own cast matching (any case, an optional FHIR. prefix and trailing Type), so a cast the writer executes loads.
    private static bool NamesResource(string type) => R4Schema.MatchResourceType(type) is not null;
}
