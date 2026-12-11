// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;
using Ignixa.OpenEhr.FhirConnect.Resolution;
using Ignixa.OpenEhr.FhirConnect.Writing;
using Site = Ignixa.OpenEhr.FhirConnect.Loading.ForwardTargetPath.Site;
using Target = Ignixa.OpenEhr.FhirConnect.Loading.ForwardTargetPath.Target;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

internal static class ForwardTargetValidator
{
    private const string Message = "invalid forward FHIR target: expected $resource, $fhirRoot or a relative path of ASCII identifiers; only as(), ofType() and where() are supported, a cast at a resource root must name a concrete R4 resource type, and metadata targets must be canonical plain steps through R4 Meta elements";
    private const string ResourceTypeMessage = "reference.resourceType must name a concrete R4 resource type: the reference creates a Bundle entry or a contained resource of that type";

    /// <summary>Reports a fatal issue at <paramref name="suffix"/> below the mapping at <paramref name="pointer"/>.</summary>
    private delegate void Reporter(Mapping mapping, string pointer, string suffix, string code, string message);

    public static void CheckDocument(ModelDocument model, SourcePositions positions, IssueCollector issues)
    {
        if (model.Spec.Unidirectional != MappingDirection.FhirToOpenEhr)
        {
            if (model.Preprocessor?.Hierarchy is { } hierarchy)
            {
                CheckHierarchy(hierarchy, model.Spec.Unidirectional == MappingDirection.OpenEhrToFhir, positions, issues);
            }

            Walk(model.Mappings, "/mappings", Site.Root, Site.Root,
                (_, pointer, suffix, code, message) => issues.Fatal(code, Field(positions, pointer, suffix), message), null);
        }
    }

    // Merging an extension or entering a model through a slot can put an otherwise ordinary relative
    // path under meta. Validate those bindings before publishing the context; recursive slots are finite
    // because only the finite canonical prefixes, not arbitrary path strings, are carried across slots.
    // A root context's start model is the one model whose root type the engine fixes from its structure
    // definition; a sub-context start is only typed by the slot that enters it.
    public static void CheckContext(ResolvedContext context, DocumentRegistry registry, List<FhirConnectIssue> issues)
    {
        Target start = context.Document.Scope == ContextScope.Root ? ForwardTargetPath.StartOf(context.Start.Spec) : Site.Root;
        Stack<(ResolvedContext Context, EffectiveModel Model, Target Site)> pending = new([(context, context.Start, start)]);
        HashSet<(ResolvedContext, EffectiveModel, Target)> seen = [];
        while (pending.TryPop(out var frame))
        {
            if (frame.Model.Spec.Unidirectional != MappingDirection.FhirToOpenEhr && seen.Add(frame))
            {
                Walk(frame.Model.Mappings, "", frame.Site, frame.Site, Report, EnterSlot);
            }

            void EnterSlot(Mapping mapping, Target site)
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

        void Report(Mapping mapping, string _, string suffix, string code, string message)
        {
            var origin = registry.Origins.Find(mapping);
            issues.Add(origin.File.Fatal(code, Field(origin.File.Positions, origin.Pointer, suffix), message));
        }
    }

    // The engine splits resources only at the resource root, with no split FHIR path, and never writes a hierarchy
    // constant (ToFhirRun's SplitOccurrences); a forward hierarchy that selects below the root, names a split path or
    // carries with.value would be reported and not applied on every run. A bidirectional hierarchy without split.fhir
    // is the inbound side's (its with.fhir a FHIR read): forward runs it unsplit, so only a declared forward split or
    // an openehr->fhir model is held to these rules. None of this depends on where a slot binds the model, so it is
    // checked per document.
    private static void CheckHierarchy(HierarchyPreprocessor hierarchy, bool forwardOnly, SourcePositions positions, IssueCollector issues)
    {
        if (hierarchy.Fhir is null && !forwardOnly)
        {
            return;
        }

        if (hierarchy.With.Fhir is not (null or "$resource"))
        {
            issues.Fatal(FhirConnectIssueCodes.FhirPath, "/preprocessor/hierarchy/with/fhir",
                "a forward hierarchy splits resources only at the resource root: with.fhir must be $resource or omitted");
        }

        if (hierarchy.With.Value is not null)
        {
            issues.Fatal(FhirConnectIssueCodes.UnsupportedFeature, "/preprocessor/hierarchy/with/value",
                "with.value in a hierarchy is not supported: the engine never writes the constant", FhirConnectFeatures.WithValueCombination);
        }

        if (hierarchy.Fhir?.Path is not null)
        {
            issues.Fatal(FhirConnectIssueCodes.FhirPath, "/preprocessor/hierarchy/split/fhir/path",
                "a forward hierarchy split creates one resource per occurrence at the resource root: split.fhir.path is not supported");
        }

        // A declared forward split, or any split of an openehr->fhir model, must be the one the engine runs: create resource
        // (any case, as SplitOccurrences compares).
        const string Create = "a forward hierarchy split must declare create: resource, the only split the engine applies";
        if (hierarchy.Fhir is { Create: var create })
        {
            if (create is null)
            {
                issues.Fatal(FhirConnectIssueCodes.MissingKey, "/preprocessor/hierarchy/split/fhir", Create);
            }
            else if (!string.Equals(create, "resource", StringComparison.OrdinalIgnoreCase))
            {
                issues.Fatal(FhirConnectIssueCodes.InvalidValue, "/preprocessor/hierarchy/split/fhir/create", Create);
            }
        }
        else if (forwardOnly)
        {
            issues.Fatal(FhirConnectIssueCodes.MissingKey, positions.Find("/preprocessor/hierarchy/split") is null ? "/preprocessor/hierarchy" : "/preprocessor/hierarchy/split",
                "an openehr->fhir hierarchy must declare split.fhir with create: resource");
        }
    }

    private static bool InvalidLeaf(Target target, bool requireMetadata) => target.Site is Site.Invalid or Site.Meta
        || (requireMetadata && target.Site is not (Site.Element or Site.Subelement));

    private static string Field(SourcePositions positions, string pointer, string suffix)
    {
        var field = pointer + suffix;
        // A manual `fhir` can be a single path/value object instead of an array.
        return positions.Find(field) is null && field.EndsWith("/0/path", StringComparison.Ordinal) ? field[..^7] + "/path" : field;
    }

    private static void Walk(IReadOnlyList<Mapping> mappings, string list, Target resource, Target root,
        Reporter report, Action<Mapping, Target>? slot, bool requireMetadata = false)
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
            var site = ForwardTargetPath.Resolve(mapping.With.Fhir, resource, root);
            var structural = mapping.With.Value is null && mapping.Type is null or MappingType.None
                && mapping.Reference is null && mapping.SlotArchetype is null && mapping.SlotContext is null
                && (mapping.Manual.Count != 0 || mapping.FollowedBy.Count != 0);
            if (site.Site == Site.Invalid || (site.Site == Site.Meta && !structural)
                || (requireMetadata && site.Site is not (Site.Meta or Site.Element or Site.Subelement)))
            {
                report(mapping, pointer, "/with/fhir", FhirConnectIssueCodes.FhirPath, Message);
            }

            var canonicalChildren = requireMetadata || site.Site == Site.Meta;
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
                    var target = ForwardTargetPath.Resolve(entries[e].Path, resource, site);
                    if (InvalidLeaf(target, canonicalChildren))
                    {
                        report(mapping, pointer, $"/manual/{m}/fhir/{e}/path", FhirConnectIssueCodes.FhirPath, Message);
                    }
                }
            }

            Walk(mapping.FollowedBy, pointer + "/followedBy/mappings", resource, site, report, slot, canonicalChildren);
            if (mapping.Reference is { } reference)
            {
                // A reference adds a Bundle entry or a contained resource of this type, which the writers only create
                // for a concrete R4 resource; anything else would load and then write nothing on every run.
                if (!R4Schema.IsConcreteResource(reference.ResourceType))
                {
                    report(mapping, pointer, "/reference/resourceType", FhirConnectIssueCodes.InvalidValue, ResourceTypeMessage);
                }

                // `$fhirRoot` of reference.mappings is the concrete resource the reference creates.
                Walk(reference.Mappings, pointer + "/reference/mappings", resource, Site.Resource, report, slot);
            }

            slot?.Invoke(mapping, site);
        }
    }
}
