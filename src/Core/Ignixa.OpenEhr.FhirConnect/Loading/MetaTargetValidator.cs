// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Engine;
using Ignixa.OpenEhr.FhirConnect.Model;
using Ignixa.OpenEhr.FhirConnect.Resolution;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

internal static class MetaTargetValidator
{
    private const string Message = "a target below resource metadata does not parse as a supported FHIR write path";

    public static void CheckDocument(ModelDocument model, SourcePositions positions, IssueCollector issues)
    {
        if (model.Spec.Unidirectional != MappingDirection.FhirToOpenEhr)
        {
            Walk(model.Mappings, "/mappings", SecuritySite.Resource, SecuritySite.Resource,
                (_, pointer, suffix) => issues.Fatal(FhirConnectIssueCodes.FhirPath, Field(positions, pointer, suffix), Message), null);
        }
    }

    // Merging an extension or entering a model through a slot can put an otherwise ordinary relative
    // path under meta. Validate those bindings before publishing the context; recursive slots are finite
    // because a model can be entered at only three kinds of site.
    public static void CheckContext(ResolvedContext context, MappingOrigins origins, List<FhirConnectIssue> issues)
    {
        Stack<(ResolvedContext Context, EffectiveModel Model, SecuritySite Site)> pending = new([(context, context.Start, SecuritySite.Resource)]);
        HashSet<(ResolvedContext, EffectiveModel, SecuritySite)> seen = [];
        while (pending.TryPop(out var frame))
        {
            if (frame.Model.Spec.Unidirectional != MappingDirection.FhirToOpenEhr && seen.Add(frame))
            {
                Walk(frame.Model.Mappings, "", frame.Site, frame.Site, Report, EnterSlot);
            }

            void EnterSlot(Mapping mapping, SecuritySite site)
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

    private static void Walk(IReadOnlyList<Mapping> mappings, string list, SecuritySite resource, SecuritySite root,
        Action<Mapping, string, string> report, Action<Mapping, SecuritySite>? slot)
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
            var site = Check(mapping.With.Fhir, root, "/with/fhir");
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
                    Check(entries[e].Path, site, $"/manual/{m}/fhir/{e}/path");
                }
            }

            Walk(mapping.FollowedBy, pointer + "/followedBy/mappings", resource, site, report, slot);
            if (mapping.Reference is { } reference)
            {
                Walk(reference.Mappings, pointer + "/reference/mappings", resource, SecuritySite.Resource, report, slot);
            }

            slot?.Invoke(mapping, site);

            SecuritySite Check(string? raw, SecuritySite anchor, string suffix)
            {
                if (raw is null)
                {
                    return anchor;
                }

                var target = new SecurityTarget(raw).SyntaxSite(resource, anchor);
                if (target == SecuritySite.Meta && (FhirPathSpec.Parse(raw, out _) is not { } parsed
                    || parsed.Chunks.Any(chunk => !FhirPathParser.TryParse(chunk.Text, out _, out _))))
                {
                    report(mapping, pointer, suffix);
                }

                return target;
            }
        }
    }
}
