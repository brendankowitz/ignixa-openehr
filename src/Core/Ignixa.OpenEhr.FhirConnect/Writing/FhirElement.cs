// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>One element of a FHIR R4 type definition, as the writer needs it.</summary>
/// <param name="Name">The element name without a choice suffix, for example <c>value</c>.</param>
/// <param name="IsCollection">Whether the element repeats (JSON array).</param>
/// <param name="IsChoice">Whether the element is a choice (<c>value[x]</c>); its JSON key carries the chosen type.</param>
/// <param name="Types">The allowed type codes in schema order; <c>BackboneElement</c> for a content reference.</param>
/// <param name="ContentReference">For an element defined elsewhere (<c>#Questionnaire.item</c>), the definition path it reuses.</param>
internal sealed record FhirElement(string Name, bool IsCollection, bool IsChoice, IReadOnlyList<string> Types, string? ContentReference)
{
    /// <summary>Gets a value indicating whether the element holds whole resources (<c>contained</c>, <c>Bundle.entry.resource</c>).</summary>
    public bool HoldsResources => Types.Contains("Resource", StringComparer.Ordinal);

    /// <summary>Returns the JSON key of an occurrence of type <paramref name="type"/>: the name, plus the upper-camel type for a choice.</summary>
    public string JsonKey(string type) => IsChoice ? Name + char.ToUpperInvariant(type[0]) + type[1..] : Name;
}
