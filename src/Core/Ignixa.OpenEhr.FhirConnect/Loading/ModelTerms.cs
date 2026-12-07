// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>Parses the FHIR Connect keyword values into model enums; each returns false for an unknown term.</summary>
internal static class ModelTerms
{
    private static readonly Dictionary<string, MappingType> MappingTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["NONE"] = MappingType.None,
        ["QUANTITY"] = MappingType.Quantity,
        ["DATETIME"] = MappingType.DateTime,
        ["CODEABLECONCEPT"] = MappingType.CodeableConcept,
        ["CODING"] = MappingType.Coding,
        ["STRING"] = MappingType.String,
        ["DOSAGE"] = MappingType.Dosage,
        ["ID"] = MappingType.Id,
        ["IDENTIFIER"] = MappingType.Identifier,
        ["PROPORTION"] = MappingType.Proportion,
    };

    private static readonly Dictionary<string, MappingDirection> Directions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["fhir->openehr"] = MappingDirection.FhirToOpenEhr,
        ["openehr->fhir"] = MappingDirection.OpenEhrToFhir,
    };

    private static readonly Dictionary<string, ConditionOperator> Operators = new(StringComparer.OrdinalIgnoreCase)
    {
        ["one of"] = ConditionOperator.OneOf,
        ["not of"] = ConditionOperator.NotOf,
        ["empty"] = ConditionOperator.Empty,
        ["not empty"] = ConditionOperator.NotEmpty,
        ["type"] = ConditionOperator.Type,
    };

    private static readonly Dictionary<string, ExtensionMethod> ExtensionMethods = new(StringComparer.Ordinal)
    {
        ["add"] = ExtensionMethod.Add,
        ["append"] = ExtensionMethod.Append,
        ["overwrite"] = ExtensionMethod.Overwrite,
    };

    private static readonly Dictionary<string, ContextScope> Scopes = new(StringComparer.Ordinal)
    {
        ["root"] = ContextScope.Root,
        ["sub"] = ContextScope.Sub,
    };

    public static bool TryMappingType(string text, out MappingType value) => MappingTypes.TryGetValue(text, out value);

    public static bool TryDirection(string text, out MappingDirection value) => Directions.TryGetValue(text, out value);

    public static bool TryOperator(string text, out ConditionOperator value) => Operators.TryGetValue(text, out value);

    public static bool TryExtensionMethod(string text, out ExtensionMethod value) => ExtensionMethods.TryGetValue(text, out value);

    public static bool TryScope(string text, out ContextScope value) => Scopes.TryGetValue(text, out value);
}
