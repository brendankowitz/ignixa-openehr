// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;

namespace Ignixa.OpenEhr.Rm;

/// <summary>
/// The catalogue of <see cref="RmInvariant"/>s and their index by registered type and attribute, built once from
/// <see cref="RmTypeRegistry.All"/> and immutable afterwards (safe for concurrent use).
/// </summary>
/// <remarks>
/// Only rules that hold for every RM instance, whatever template constrains it, belong here; see the README for what is
/// deliberately out of scope. Within one attribute, rules run in catalogue order.
/// </remarks>
internal static class RmInvariants
{
    // Field initializers run in textual order: the catalogue first, then the indexes built from it. Both key types are sealed
    // and keep reference equality, and every registered type and attribute is a distinct instance.
    private static readonly RmInvariant[] Catalogue = [.. Temporal()];

    private static readonly FrozenDictionary<RmTypeInfo, RmInvariant[]> ByType = RmTypeRegistry.All
        .Select(type => (type, rules: Catalogue.Where(rule => rule.IsObjectInvariant && rule.AppliesTo(type, null)).ToArray()))
        .Where(entry => entry.rules.Length > 0)
        .ToFrozenDictionary(entry => entry.type, entry => entry.rules);

    private static readonly FrozenDictionary<RmAttributeInfo, RmInvariant[]> ByAttribute = RmTypeRegistry.All
        .SelectMany(type => type.Attributes.Select(attribute =>
            (attribute, rules: Catalogue.Where(rule => !rule.IsObjectInvariant && rule.AppliesTo(type, attribute)).ToArray())))
        .Where(entry => entry.rules.Length > 0)
        .ToFrozenDictionary(entry => entry.attribute, entry => entry.rules);

    /// <summary>The object invariants of <paramref name="type"/>, in catalogue order.</summary>
    public static IReadOnlyList<RmInvariant> Of(RmTypeInfo type) => ByType.GetValueOrDefault(type, []);

    /// <summary>The value rules of <paramref name="attribute"/> (an attribute of a registered type), in catalogue order.</summary>
    public static IReadOnlyList<RmInvariant> Of(RmAttributeInfo attribute) => ByAttribute.GetValueOrDefault(attribute, []);

    // DV_* temporal values hold their text in a String-typed 'value'; other attributes are declared with the Iso8601_*
    // types directly (GENERIC_CONTENT_ITEM.creation_time, SERVICE_USE.start_time, ...).
    private static IEnumerable<RmInvariant> Temporal()
    {
        (string Rule, string DvType, string Iso8601Type, string Violation, Func<string, bool> IsValid)[] kinds =
        [
            (RmValidationRules.Iso8601Date, "DV_DATE", "Iso8601_date", "is not a valid ISO 8601 date", s => Iso8601Date.TryParse(s, out _)),
            (RmValidationRules.Iso8601Time, "DV_TIME", "Iso8601_time", "is not a valid ISO 8601 time", s => Iso8601Time.TryParse(s, out _)),
            (RmValidationRules.Iso8601DateTime, "DV_DATE_TIME", "Iso8601_date_time", "is not a valid ISO 8601 date-time", s => Iso8601DateTime.TryParse(s, out _)),
            (RmValidationRules.Iso8601Duration, "DV_DURATION", "Iso8601_duration", "is not a valid ISO 8601 duration", s => Iso8601Duration.TryParse(s, out _)),
        ];

        foreach (var kind in kinds)
        {
            yield return RmInvariant.OnValue(kind.Rule, kind.DvType, "value", kind.Violation, Text(kind.IsValid));
            yield return RmInvariant.OnValueOfType(kind.Rule, kind.Iso8601Type, kind.Violation, Text(kind.IsValid));
        }
    }

    // String-typed attributes always hold strings; anything else cannot come from the generated setters.
    private static Func<object, bool> Text(Func<string, bool> isValid) => value => value is not string text || isValid(text);
}
