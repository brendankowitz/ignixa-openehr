// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>One element of a FHIR R4 type definition, as the writer needs it.</summary>
/// <param name="Name">The element name without a choice suffix, for example <c>value</c>.</param>
/// <param name="IsCollection">Whether the element repeats (JSON array).</param>
/// <param name="IsChoice">Whether the element is a choice (<c>value[x]</c>); its JSON key carries the chosen type.</param>
/// <param name="TypeRefs">The allowed types in schema order, one per wire code; <c>BackboneElement</c> for a content reference.</param>
/// <param name="ContentReference">For an element defined elsewhere (<c>#Questionnaire.item</c>), the definition path it reuses.</param>
internal sealed record FhirElement(string Name, bool IsCollection, bool IsChoice, IReadOnlyList<FhirElementType> TypeRefs, string? ContentReference)
{
    /// <summary>Gets the allowed wire type codes in schema order.</summary>
    public IReadOnlyList<string> Types { get; } = [.. TypeRefs.Select(type => type.Code)];

    /// <summary>The containers opened to reach this field's value: the parent object and, for a list, its array.</summary>
    public int ContainerCost => IsCollection ? 2 : 1;

    /// <summary>Returns the type entry of wire code <paramref name="code"/>.</summary>
    public FhirElementType TypeRef(string code) => TypeRefs.First(type => type.Code == code);

    /// <summary>Gets a value indicating whether the element holds whole resources (<c>contained</c>, <c>Bundle.entry.resource</c>).</summary>
    public bool HoldsResources => Types.Contains("Resource", StringComparer.Ordinal);

    /// <summary>Returns the JSON key of an occurrence of type <paramref name="type"/>: the name, plus the upper-camel type for a choice.</summary>
    public string JsonKey(string type) => IsChoice ? Name + char.ToUpperInvariant(type[0]) + type[1..] : Name;
}
