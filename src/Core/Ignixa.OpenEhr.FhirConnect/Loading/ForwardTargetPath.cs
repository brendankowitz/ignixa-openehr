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
        var type = definition?[(definition.LastIndexOf('/', StringComparison.Ordinal) + 1)..];
        return type == "Bundle" ? Site.Collection
            : type is not null && R4Schema.IsConcreteResource(type) ? Site.Resource
            : Site.Root;
    }

    public static Target Resolve(string? raw, Target resource, Target root)
    {
        if (FhirPathSpec.Parse(raw, out _) is not { } spec)
        {
            return Site.Invalid;
        }

        var target = spec.Anchor == FhirAnchor.Resource ? resource : root;
        foreach (var step in spec.Steps)
        {
            target = Advance(target, step);
            if (target.Site == Site.Invalid)
            {
                return target;
            }
        }

        return target;
    }

    private static Target Advance(Target target, PathStep step)
    {
        var site = target.Site;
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
            // Only a writer-backed resource carries meta. The result Bundle and its entry.resource are placeholders the
            // engine fills by references (BundlePosition knows only entry and entry.resource), so metadata written there
            // would be refused on every run; the referenced writer ($fhirRoot of reference.mappings) owns the entry's meta.
            return name == "meta" && site is Site.Root or Site.Resource ? Site.Meta : Site.Invalid;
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

            // The member keeps its R4 type, so its sub-element is checked against that type even when a followedBy
            // child, a manual entry or a slotted model names it relative to the member.
            return R4Schema.Element(site == Site.Meta ? "Meta" : target.MemberType!, name) is not { } element ? Site.Invalid
                : site == Site.Meta ? new Target(Site.Element, element.Types[0])
                : Site.Subelement;
        }

        // Only the result Bundle has entries, which the engine adds through references at entry.resource. A writer-backed
        // Bundle (an inline Bundle entry or contained Bundle) refuses a whole resource at entry.resource, so there entry is
        // an ordinary element path. An untyped root may still turn out to be the result Bundle, so it keeps the route.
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

    /// <summary>A resolved forward target: its site and, at a member of Meta (<see cref="Site.Element"/>), that member's R4 type.</summary>
    internal readonly record struct Target(Site Site, string? MemberType = null)
    {
        public static implicit operator Target(Site site) => new(site);
    }
}