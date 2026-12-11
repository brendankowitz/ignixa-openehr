// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.CompilerServices;
using Ignixa.Abstractions;
using Ignixa.Specification.Generated;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// The FHIR R4 type definitions from <c>Ignixa.Specification</c>, looked up by definition path: a type name
/// (<c>CodeableConcept</c>, <c>Observation</c>) or a backbone path (<c>Observation.component</c>).
/// </summary>
/// <remarks>The generated provider keeps its definitions in static read-only dictionaries, so one shared instance is safe across threads.</remarks>
internal static class R4Schema
{
    /// <summary>The canonical URL prefix of the core R4 definitions.</summary>
    public const string CoreDefinitions = "http://hl7.org/fhir/StructureDefinition/";

    /// <summary>The R4 SimpleQuantity profile of Quantity (no comparator), the one profile the R4 core element types use.</summary>
    public const string SimpleQuantityProfile = CoreDefinitions + "SimpleQuantity";

    private static readonly R4CoreSchemaProvider Provider = new();
    private static readonly ConditionalWeakTable<IType, Dictionary<string, (FhirElement Element, string Type)>> WireFields = new();
    private static readonly string[] ConcreteResources = [.. Provider.ResourceTypeNames.Where(IsConcreteResource).Order(StringComparer.Ordinal)];

    /// <summary>Gets the R4 schema that types a source resource's elements (<c>ResourceJsonNode.ToElement</c>).</summary>
    public static ISchema Schema => Provider;

    /// <summary>Returns whether <paramref name="name"/> is a concrete (non-abstract) R4 resource type.</summary>
    public static bool IsConcreteResource(string name) =>
        Provider.GetTypeDefinition(name) is { Info: { IsResource: true, IsAbstract: false } info } && info.Name == name;

    /// <summary>Returns the concrete R4 resource type that a cast names under <see cref="MatchType(IReadOnlyList{string}, string)"/>, or null.</summary>
    public static string? MatchResourceType(string requested) => MatchType(ConcreteResources, requested);

    /// <summary>Returns the elements of a definition in schema order.</summary>
    public static IEnumerable<FhirElement> Elements(string definitionPath) =>
        (Provider.GetTypeDefinition(definitionPath)?.Children ?? []).OrderBy(child => child.Order).Select(ToElement);

    /// <summary>Returns the element <paramref name="name"/> of a definition, or null when it has none.</summary>
    public static FhirElement? Element(string definitionPath, string name) =>
        Provider.GetTypeDefinition(definitionPath)?.Children.FirstOrDefault(child => child.Info.Name == name) is { } child ? ToElement(child) : null;

    /// <summary>
    /// Returns the element a JSON key names and the type it carries: an exact non-choice name, or a choice name
    /// followed by an allowed type in upper camel case (<c>valueQuantity</c>).
    /// </summary>
    public static (FhirElement Element, string Type)? ElementForJsonKey(string definitionPath, string key)
    {
        if (definitionPath.Length == 0 || Provider.GetTypeDefinition(definitionPath) is not { } definition)
        {
            return null;
        }

        // Cache only schema definitions and their wire names, never a caller's unknown keys.
        var fields = WireFields.GetValue(definition, static schema =>
        {
            Dictionary<string, (FhirElement, string)> result = new(StringComparer.Ordinal);
            foreach (var field in schema.Children.OrderBy(child => child.Order).Select(ToElement))
            {
                foreach (var type in field.Types)
                {
                    result.TryAdd(field.JsonKey(type), (field, type));
                }
            }

            return result;
        });
        return fields.TryGetValue(key, out var match) ? match : null;
    }

    /// <summary>Returns whether values of <paramref name="type"/> are JSON primitives (<c>xhtml</c> included).</summary>
    public static bool IsPrimitive(string type) => type == "xhtml" || Provider.GetTypeDefinition(type)?.Info.IsPrimitive == true;

    /// <summary>Returns the primitive kind of <paramref name="type"/>; <see cref="FhirPrimitive.None"/> for other types.</summary>
    public static FhirPrimitive PrimitiveOf(string type) => Provider.GetTypeDefinition(type)?.Info.Primitive ?? FhirPrimitive.None;

    /// <summary>Returns the definition path of an occurrence of <paramref name="element"/> with type <paramref name="type"/>.</summary>
    public static string ChildDefinitionPath(string parentDefinitionPath, FhirElement element, string type)
    {
        if (element.ContentReference is { } reference)
        {
            return reference.TrimStart('#');
        }

        return type is "BackboneElement" or "Element" ? parentDefinitionPath + "." + element.Name : type;
    }

    /// <summary>
    /// Returns the type of <paramref name="allowed"/> that <paramref name="requested"/> names, or null. Besides the exact
    /// FHIR name it accepts an optional <c>FHIR.</c> namespace, any letter case and a trailing <c>Type</c>, because
    /// openFHIR mappings use HAPI class names such as <c>as(DateTime)</c> and <c>as(DateTimeType)</c>.
    /// </summary>
    public static string? MatchType(IReadOnlyList<string> allowed, string requested)
    {
        var name = requested.StartsWith("FHIR.", StringComparison.Ordinal) ? requested[5..] : requested;
        return allowed.FirstOrDefault(type => type == name)
            ?? allowed.FirstOrDefault(type => string.Equals(type, name, StringComparison.OrdinalIgnoreCase))
            ?? (name.Length > 4 && name.EndsWith("Type", StringComparison.Ordinal)
                ? allowed.FirstOrDefault(type => string.Equals(type, name[..^4], StringComparison.OrdinalIgnoreCase))
                : null);
    }

    /// <summary>
    /// Returns the R4 type a FHIRPath cast (<c>ofType</c>, <c>as</c>, <c>is</c>) names, by the alias rules of
    /// <see cref="MatchType(IReadOnlyList{string}, string)"/> (so <c>as(DateTimeType)</c> names <c>dateTime</c>), or null.
    /// A backbone path such as <c>Observation.component</c> is not a type.
    /// </summary>
    public static string? CastTypeName(string requested)
    {
        var name = requested.StartsWith("FHIR.", StringComparison.Ordinal) ? requested[5..] : requested;
        if (name.Length == 0 || name.Contains('.', StringComparison.Ordinal))
        {
            return null;
        }

        string?[] spellings = [name, name.Length > 4 && name.EndsWith("Type", StringComparison.OrdinalIgnoreCase) ? name[..^4] : null];
        IReadOnlyList<string> known = [.. spellings.OfType<string>().Select(spelling => Provider.GetTypeDefinition(spelling)?.Info.Name).OfType<string>().Distinct(StringComparer.Ordinal)];
        return MatchType(known, requested);
    }

    /// <summary>Returns the type of <paramref name="allowed"/> that <paramref name="requested"/> names by wire code (see above) or by profile name or URL, as a converter type such as <c>SimpleQuantity</c>.</summary>
    public static string? MatchType(IReadOnlyList<FhirElementType> allowed, string requested) =>
        MatchType([.. allowed.Select(type => type.Code)], requested)
        ?? allowed.FirstOrDefault(type => type.Profile is { } profile
            && (profile == requested || profile.EndsWith("/" + requested, StringComparison.OrdinalIgnoreCase)))?.Code;

    /// <summary>Returns whether <paramref name="profile"/> forbids element <paramref name="elementName"/>: SimpleQuantity has no comparator.</summary>
    public static bool ProfileExcludes(string? profile, string elementName) => profile == SimpleQuantityProfile && elementName == "comparator";

    /// <summary>Returns whether a Reference of type <paramref name="reference"/> may point at a <paramref name="resourceType"/>; no targets or Resource allow any.</summary>
    public static bool AllowsTarget(FhirElementType reference, string resourceType) =>
        reference.TargetProfiles.Count == 0
        || reference.TargetProfiles.Contains(CoreDefinitions + "Resource", StringComparer.Ordinal)
        || reference.TargetProfiles.Contains(CoreDefinitions + resourceType, StringComparer.Ordinal);

    private static FhirElement ToElement(IType child)
    {
        var extended = (ITypeExtended)child;
        var reference = string.IsNullOrEmpty(extended.ContentReference) ? null : extended.ContentReference;
        IReadOnlyList<string> targets = [.. (extended.ReferenceTargets ?? []).Select(target => CoreDefinitions + target)];
        IReadOnlyList<FhirElementType> types = reference is null
            ? [.. extended.Types.DistinctBy(type => type.Code, StringComparer.Ordinal).Select(type =>
                new FhirElementType(type.Code, string.IsNullOrEmpty(type.Profile) ? null : type.Profile, type.Code == "Reference" ? targets : []))]
            : [new FhirElementType("BackboneElement", null, [])];
        return new FhirElement(child.Info.Name, child.IsCollection, child.Info.IsChoiceElement, types, reference);
    }
}
