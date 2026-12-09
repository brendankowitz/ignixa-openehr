// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;
using Ignixa.OpenEhr.FhirConnect.Resolution;
using Site = Ignixa.OpenEhr.FhirConnect.Loading.CanonicalMetaPath.Site;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

internal static class MetaTargetValidator
{
    private const string Message = "FHIR write path identifiers must be ASCII; metadata writes require [entry.resource.]meta.element[.subelement] with plain, non-extension, non-value steps; bare meta is only a structural binding for canonical children";

    public static void CheckDocument(ModelDocument model, SourcePositions positions, IssueCollector issues)
    {
        if (model.Spec.Unidirectional != MappingDirection.FhirToOpenEhr)
        {
            Walk(model.Mappings, "/mappings", Site.Root, Site.Root,
                (_, pointer, suffix) => issues.Fatal(FhirConnectIssueCodes.FhirPath, Field(positions, pointer, suffix), Message), null);
        }
    }

    // Merging an extension or entering a model through a slot can put an otherwise ordinary relative
    // path under meta. Validate those bindings before publishing the context; recursive slots are finite
    // because only the finite canonical prefixes, not arbitrary path strings, are carried across slots.
    public static void CheckContext(ResolvedContext context, MappingOrigins origins, List<FhirConnectIssue> issues)
    {
        Stack<(ResolvedContext Context, EffectiveModel Model, Site Site)> pending = new([(context, context.Start, Site.Root)]);
        HashSet<(ResolvedContext, EffectiveModel, Site)> seen = [];
        while (pending.TryPop(out var frame))
        {
            if (frame.Model.Spec.Unidirectional != MappingDirection.FhirToOpenEhr && seen.Add(frame))
            {
                Walk(frame.Model.Mappings, "", frame.Site, frame.Site, Report, EnterSlot);
            }

            void EnterSlot(Mapping mapping, Site site)
            {
                if (mapping.SlotArchetype is { } name)
                {
                    pending.Push((frame.Context, frame.Context.Models[name], site));
                }
                else if (mapping.SlotContext is { } sub)
                {
                    var target = frame.Context.SubContexts[sub];
                    pending.Push((target, target.Start, site));
                }
            }
        }

        void Report(Mapping mapping, string _, string suffix)
        {
            var origin = origins.Find(mapping);
            issues.Add(origin.File.Fatal(FhirConnectIssueCodes.FhirPath, Field(origin.File.Positions, origin.Pointer, suffix), Message));
        }
    }

    private static string Field(SourcePositions positions, string pointer, string suffix)
    {
        var field = pointer + suffix;
        // A manual `fhir` can be a single path/value object instead of an array.
        return positions.Find(field) is null && field.EndsWith("/0/path", StringComparison.Ordinal) ? field[..^7] + "/path" : field;
    }

    private static void Walk(IReadOnlyList<Mapping> mappings, string list, Site resource, Site root,
        Action<Mapping, string, string> report, Action<Mapping, Site>? slot, bool requireMetadata = false)
    {
        for (var i = 0; i < mappings.Count; i++)
        {
            var mapping = mappings[i];
            // In the reverse direction `fhir` is a read path, not a target for this writer.
            if (mapping.Unidirectional == MappingDirection.FhirToOpenEhr)
            {
                continue;
            }

            var pointer = $"{list}/{i}";
            var site = CanonicalMetaPath.Resolve(mapping.With.Fhir, resource, root);
            var structural = mapping.With.Value is null && mapping.Type is null or MappingType.None
                && mapping.Reference is null && mapping.SlotArchetype is null && mapping.SlotContext is null
                && (mapping.Manual.Count != 0 || mapping.FollowedBy.Count != 0);
            if (site == Site.Invalid || (site == Site.Meta && !structural)
                || (requireMetadata && site is not (Site.Meta or Site.Element or Site.Subelement)))
            {
                report(mapping, pointer, "/with/fhir");
            }

            var canonicalChildren = requireMetadata || site == Site.Meta;
            for (var m = 0; m < mapping.Manual.Count; m++)
            {
                var manual = mapping.Manual[m];
                if (manual.Unidirectional == MappingDirection.FhirToOpenEhr)
                {
                    continue;
                }

                var entries = manual.Fhir;
                for (var e = 0; e < entries.Count; e++)
                {
                    var target = CanonicalMetaPath.Resolve(entries[e].Path, resource, site);
                    if (target is Site.Invalid or Site.Meta || (canonicalChildren && target is not (Site.Element or Site.Subelement)))
                    {
                        report(mapping, pointer, $"/manual/{m}/fhir/{e}/path");
                    }
                }
            }

            Walk(mapping.FollowedBy, pointer + "/followedBy/mappings", resource, site, report, slot, canonicalChildren);
            if (mapping.Reference is { } reference)
            {
                Walk(reference.Mappings, pointer + "/reference/mappings", resource, Site.Root, report, slot);
            }

            slot?.Invoke(mapping, site);

        }
    }
}
