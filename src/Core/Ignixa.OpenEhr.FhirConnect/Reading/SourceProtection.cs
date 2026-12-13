// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>
/// Which resources of a source are protected by a security label the destination does not carry. A composition has no
/// place for a FHIR security label, so a protected resource's content must not reach the conversion, directly or by
/// influencing a read: a resource is protected when it, or a resource it is part of (the Bundle of an entry, the
/// container of a contained resource, the owner of an embedded one), carries such a label in <c>meta.security</c>, or
/// contains a resource that does (dom-5 lifts contained labels to their container).
/// </summary>
/// <remarks>Owned by one conversion; not thread-safe. Results are memoized per resource.</remarks>
internal sealed class SourceProtection
{
    private readonly Dictionary<SourceResource, bool> _labelled = new(ReferenceEqualityComparer.Instance);

    /// <summary>Returns the resource whose label protects <paramref name="resource"/> (itself or one it is part of), or null.</summary>
    public SourceResource? Protecting(SourceResource? resource)
    {
        for (var candidate = resource; candidate is not null; candidate = candidate.Parent)
        {
            if (Labelled(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether the destination carries <paramref name="label"/> (one <c>meta.security</c> Coding), so it does not protect
    /// its resource from conversion. This is the policy's single admission point: in v0.1 no label is carried.
    /// </summary>
    private static bool IsCarried(JsonNode? label)
    {
        _ = label;
        return false;
    }

    // Its own uncarried label, or one of a resource it contains (contained nesting is bounded by the source depth).
    private bool Labelled(SourceResource resource)
    {
        if (!_labelled.TryGetValue(resource, out var labelled))
        {
            labelled = (resource.Json["meta"]?["security"] is JsonArray labels && labels.Any(label => !IsCarried(label)))
                || resource.Contained.Any(Labelled);
            _labelled[resource] = labelled;
        }

        return labelled;
    }
}
