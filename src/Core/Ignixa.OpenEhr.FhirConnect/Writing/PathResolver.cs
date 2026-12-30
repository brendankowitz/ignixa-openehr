// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// Walks parsed path steps from an occurrence to the occurrence they address, validating each step against the R4
/// schema. An element step reuses the first occurrence (populated ones first) and creates a pending one when there is
/// none; only the last element step of a <c>createNewOccurrence</c> resolve always creates. <c>where()</c> selects the
/// first occurrence that matches, or creates one that carries its literal, in either case.
/// </summary>
internal static class PathResolver
{
    public static WriteNode? Resolve(WriteNode start, IReadOnlyList<PathStep> steps, bool createNew, out WriteFailure failure)
    {
        failure = default;
        var node = start;
        var remaining = FhirTargetWriter.MaxJsonContainers - start.EnclosingContainers;
        var index = 0;
        for (; index < steps.Count && steps[index].Kind == PathStepKind.Type; index++)
        {
            if (!TryTypeOccurrence(node, steps[index].Name, out failure))
            {
                return null;
            }
        }

        while (index < steps.Count)
        {
            var name = steps[index++].Name;
            string? requestedType = null;
            List<PathStep> wheres = [];
            for (; index < steps.Count && steps[index].Kind != PathStepKind.Element; index++)
            {
                if (steps[index].Kind == PathStepKind.Where)
                {
                    wheres.Add(steps[index]);
                }
                else
                {
                    requestedType = steps[index].Name;
                }
            }

            node = Step(node, name, requestedType, wheres, createNew && index == steps.Count, ref remaining, out failure);
            if (node is null)
            {
                return null;
            }
        }

        return node;
    }

    private static WriteNode? Step(WriteNode node, string name, string? requestedType, List<PathStep> wheres, bool createNew, ref int remaining, out WriteFailure failure)
    {
        if (!TryElement(node, name, out var definitionPath, out var element, out failure))
        {
            return null;
        }

        remaining -= element.ContainerCost;
        if (remaining < 0)
        {
            failure = WriteFailure.TooDeep;
            return null;
        }

        var type = element.IsChoice ? null : element.Types[0];
        if (requestedType is not null && (type = R4Schema.MatchType(element.Types, requestedType)) is null)
        {
            failure = WriteFailure.Schema($"'{requestedType}' is not a type of '{name}' (allowed: {string.Join(", ", element.Types)})");
            return null;
        }

        List<Discriminator> discriminators = [];
        foreach (var where in wheres)
        {
            // Each literal branches from this occurrence; it does not consume depth on the main path or other branches.
            if (!TryDiscriminator(definitionPath, element, type, where, remaining, out var discriminator, out failure))
            {
                return null;
            }

            discriminators.Add(discriminator);
        }

        if (createNew && discriminators.Count == 0)
        {
            if (!element.IsCollection && node.ChildrenOf(name).Any(child => child.Populated))
            {
                failure = WriteFailure.Conflict($"'{name}' does not repeat and already has a value, so no new occurrence is created");
                return null;
            }

            return node.AddChild(element, type, [], isReserved: true);
        }

        var existing = node.FirstChild(element, child => (type is null || child.Type is null || child.Type == type) && discriminators.TrueForAll(d => Matches(child, d)));
        if (existing is null)
        {
            return node.AddChild(element, type, discriminators);
        }

        // A pending occurrence of an unresolved choice takes the requested type.
        existing.Type ??= type;
        return existing;
    }

    private static bool TryElement(WriteNode node, string name, out string definitionPath, out FhirElement element, out WriteFailure failure)
    {
        element = null!;
        failure = default;
        if (node.DefinitionPath is not { } ownerPath)
        {
            definitionPath = string.Empty;
            failure = WriteFailure.Schema(node.Type is null
                ? $"'{node.Element!.Name}' is a choice element; select its type with ofType() or as() before navigating to '{name}'"
                : $"'{node.Element!.Name}' is a primitive ({node.Type}), so '{name}' cannot be written below it");
            return false;
        }

        definitionPath = ownerPath;
        if (R4Schema.Element(definitionPath, name) is not { } found)
        {
            failure = WriteFailure.Schema($"'{name}' is not an element of {definitionPath}");
            return false;
        }

        if (node.Profile is { } profile && R4Schema.ProfileExcludes(profile, name))
        {
            failure = WriteFailure.Schema($"'{name}' is not allowed by the {profile[(profile.LastIndexOf('/', StringComparison.Ordinal) + 1)..]} profile of '{node.Element!.Name}'");
            return false;
        }

        if (found.HoldsResources)
        {
            failure = WriteFailure.Schema($"'{name}' holds whole resources; create them with CreateContained or as Bundle entries");
            return false;
        }

        element = found;
        return true;
    }

    private static bool TryTypeOccurrence(WriteNode node, string requestedType, out WriteFailure failure)
    {
        failure = default;
        IReadOnlyList<string> allowed = node.Element?.Types ?? [node.Type!];
        var type = R4Schema.MatchType(allowed, requestedType);
        if (type is null || (node.Type is not null && node.Type != type))
        {
            failure = WriteFailure.Schema($"'{requestedType}' is not the type of this occurrence (allowed: {(node.Type is null ? string.Join(", ", allowed) : node.Type)})");
            return false;
        }

        node.Type = type;
        return true;
    }

    private static bool TryDiscriminator(string ownerDefinitionPath, FhirElement element, string? type, PathStep where, int remaining, out Discriminator discriminator, out WriteFailure failure)
    {
        discriminator = null!;
        failure = default;
        // Even singleton steps cost one. Reject a branch that cannot fit before constructing its diagnostic text.
        if (where.WherePath.Count > remaining)
        {
            failure = WriteFailure.TooDeep;
            return false;
        }

        var text = string.Join('.', where.WherePath);
        if (type is null || R4Schema.IsPrimitive(type))
        {
            failure = WriteFailure.Schema($"where({text}=...) needs a complex element; '{element.Name}' is {(type is null ? "an untyped choice" : "a primitive")}");
            return false;
        }

        var definitionPath = R4Schema.ChildDefinitionPath(ownerDefinitionPath, element, type);
        var profile = element.TypeRef(type).Profile;
        List<FhirElement> path = [];
        foreach (var name in where.WherePath)
        {
            // The same profile rules as dotted and object writes, at every step (SimpleQuantity has no comparator).
            if (profile is not null && R4Schema.ProfileExcludes(profile, name))
            {
                failure = WriteFailure.Schema($"where({text}=...): '{name}' is not allowed by the {profile[(profile.LastIndexOf('/', StringComparison.Ordinal) + 1)..]} profile");
                return false;
            }

            if (path.Count > 0 && R4Schema.IsPrimitive(path[^1].Types[0]))
            {
                failure = WriteFailure.Schema($"where({text}=...): '{path[^1].Name}' is a primitive, so '{name}' cannot follow it");
                return false;
            }

            var step = R4Schema.Element(definitionPath, name);
            if (step is null || step.IsChoice || step.HoldsResources)
            {
                failure = WriteFailure.Schema($"where({text}=...): '{name}' is not a non-choice element of {definitionPath}");
                return false;
            }

            remaining -= step.ContainerCost;
            if (remaining < 0)
            {
                failure = WriteFailure.TooDeep;
                return false;
            }

            path.Add(step);
            profile = step.TypeRefs[0].Profile;
            definitionPath = R4Schema.ChildDefinitionPath(definitionPath, step, step.Types[0]);
        }

        var leafType = path[^1].Types[0];
        if (!R4Schema.IsPrimitive(leafType))
        {
            failure = WriteFailure.Schema($"where({text}=...) must compare a primitive element; '{path[^1].Name}' is a {leafType}");
            return false;
        }

        if (leafType == "xhtml")
        {
            failure = WriteFailure.Schema(WriteFailure.NarrativeUnsupportedMessage);
            return false;
        }

        if (!PrimitiveText.TryConvert(leafType, where.Literal!, out var value, out var reason))
        {
            failure = WriteFailure.InvalidValue($"where({text}=...): {reason}");
            return false;
        }

        discriminator = new Discriminator(path, text, value);
        return true;
    }

    /// <summary>A pending occurrence matches its selector; once populated, its current content decides.</summary>
    public static bool Matches(WriteNode occurrence, Discriminator discriminator) =>
        occurrence.Populated ? MatchesContent(occurrence, discriminator)
            : occurrence.Discriminators.Any(own => own.PathText == discriminator.PathText && JsonNode.DeepEquals(own.Value, discriminator.Value));

    /// <summary>Returns whether any populated value at the discriminator's path below <paramref name="occurrence"/> equals its literal.</summary>
    public static bool MatchesContent(WriteNode occurrence, Discriminator discriminator)
    {
        IEnumerable<WriteNode> current = [occurrence];
        foreach (var element in discriminator.Path)
        {
            current = current.SelectMany(node => node.ChildrenOf(element.Name)).Where(node => node.Populated);
        }

        return current.Any(node => node.Value is not null && JsonNode.DeepEquals(node.Value, discriminator.Value));
    }
}
