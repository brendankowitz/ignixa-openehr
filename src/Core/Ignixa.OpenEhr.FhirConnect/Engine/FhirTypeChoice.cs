// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;
using Ignixa.OpenEhr.FhirConnect.Writing;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// Chooses the FHIR type a value is converted to: the one type the target allows (fixed by the schema or by an explicit
/// <c>ofType</c>/<c>as</c>), else the mapping's <c>type</c> hint, else the first type of the RM type's preference list
/// that the choice allows. The table is the v0.1 RM to FHIR preference order (feature matrix, "openEHR to FHIR engine").
/// </summary>
internal static class FhirTypeChoice
{
    private static readonly Dictionary<string, string[]> Preferences = new(StringComparer.Ordinal)
    {
        ["DV_QUANTITY"] = ["Quantity"],
        ["DV_CODED_TEXT"] = ["CodeableConcept", "Coding", "code"],
        ["DV_TEXT"] = ["string", "markdown"],
        ["DV_DATE_TIME"] = ["dateTime", "instant"],
        ["DV_DATE"] = ["date", "dateTime"],
        ["DV_TIME"] = ["time"],
        ["DV_BOOLEAN"] = ["boolean"],
        ["DV_COUNT"] = ["Count", "integer"],
        ["DV_PROPORTION"] = ["Ratio"],
        ["DV_DURATION"] = ["Duration"],
        ["DV_IDENTIFIER"] = ["Identifier"],
        ["DV_URI"] = ["uri", "url", "canonical"],
        ["DV_EHR_URI"] = ["uri"],
        ["DV_MULTIMEDIA"] = ["Attachment"],
        ["DV_PARSABLE"] = ["string"],
        ["DV_ORDINAL"] = ["CodeableConcept", "Coding"],
        ["DV_SCALE"] = ["CodeableConcept", "Coding"],
        ["DV_INTERVAL<DV_QUANTITY>"] = ["Range"],
        ["DV_INTERVAL<DV_COUNT>"] = ["Range"],
        ["DV_INTERVAL<DV_DATE_TIME>"] = ["Period"],
        ["DV_INTERVAL<DV_DATE>"] = ["Period"],
        ["CODE_PHRASE"] = ["Coding", "code"],
        ["Integer"] = ["integer", "unsignedInt", "positiveInt"],
    };

    /// <summary>Returns the FHIR type to convert <paramref name="value"/> to, or null when no type can be chosen.</summary>
    /// <param name="value">The RM value (a DV, CODE_PHRASE or integer).</param>
    /// <param name="allowed">The types the target allows (<see cref="FhirTargetWriter.ElementTypes"/>).</param>
    /// <param name="hint">The mapping's <c>type</c>.</param>
    public static string? Choose(object value, IReadOnlyList<FhirElementType> allowed, MappingType? hint)
    {
        if (allowed.Count == 1)
        {
            // A profiled type is passed by its profile name, which both the converter and the writer accept (SimpleQuantity).
            return allowed[0].Profile is { } profile ? profile[(profile.LastIndexOf('/', StringComparison.Ordinal) + 1)..] : allowed[0].Code;
        }

        if (HintType(hint) is { } hinted)
        {
            return hinted;
        }

        return PreferencesOf(value).FirstOrDefault(preferred => allowed.Any(type => type.Code == preferred));
    }

    /// <summary>Returns the RM type name used by the preference table (the integer of a DV attribute is <c>Integer</c>).</summary>
    public static string RmTypeOf(object value) =>
        value is int ? "Integer"
        : RmTypeRegistry.TryGetByClrType(value.GetType(), out var info) ? info.RmName
        : value.GetType().Name;

    private static IReadOnlyList<string> PreferencesOf(object value) =>
        Preferences.TryGetValue(RmTypeOf(value), out var preferred) ? preferred : [];

    private static string? HintType(MappingType? hint) => hint switch
    {
        MappingType.Quantity => "Quantity",
        MappingType.DateTime => "dateTime",
        MappingType.CodeableConcept => "CodeableConcept",
        MappingType.Coding => "Coding",
        MappingType.String => "string",
        MappingType.Id => "id",
        MappingType.Identifier => "Identifier",
        MappingType.Proportion => "Ratio",
        _ => null,
    };
}
