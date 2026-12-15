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
    private readonly IReadOnlySet<SecurityLabel> _carried;
    private readonly Dictionary<SourceResource, bool> _labelled = new(ReferenceEqualityComparer.Instance);

    /// <summary>Creates the policy of one conversion.</summary>
    /// <param name="carried">The labels the destination carries (<see cref="ToOpenEhrSettings.CarriedSecurityLabels"/>), already an immutable snapshot.</param>
    public SourceProtection(IReadOnlySet<SecurityLabel> carried) => _carried = carried;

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
    /// its resource from conversion. This is the policy's single admission point. A label is carried only when it is an
    /// object with a string <c>system</c> and a string <c>code</c> that exactly match an allowed label (ordinally), and
    /// neither has a primitive extension (<c>_system</c>, <c>_code</c>) nor does the Coding have an extension of its own:
    /// an extension may qualify the label's meaning, so such a label fails closed. Anything else, including a shape the
    /// reader would already have refused, is not carried.
    /// </summary>
    private bool IsCarried(JsonNode? label) =>
        label is JsonObject coding
        && !coding.ContainsKey("_system") && !coding.ContainsKey("_code") && !coding.ContainsKey("extension")
        && StringMember(coding, "system") is { } system
        && StringMember(coding, "code") is { } code
        && _carried.Contains(new SecurityLabel(system, code));

    private static string? StringMember(JsonObject coding, string name) =>
        coding[name] is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) ? text : null;

    // Its own uncarried label, or one of a resource it contains (contained nesting is bounded by the source depth). A
    // security member that is not an array cannot be read as labels, so it protects the resource.
    private bool Labelled(SourceResource resource)
    {
        if (!_labelled.TryGetValue(resource, out var labelled))
        {
            labelled = resource.Json["meta"]?["security"] switch
            {
                null => false,
                JsonArray labels => labels.Any(label => !IsCarried(label)),
                _ => true,
            } || resource.Contained.Any(Labelled);
            _labelled[resource] = labelled;
        }

        return labelled;
    }
}
