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
    private static readonly FrozenSet<string> PartyTypes =
        FrozenSet.Create(StringComparer.Ordinal, "PERSON", "ORGANISATION", "GROUP", "AGENT", "ROLE", "PARTY", "ACTOR");

    // Field initializers run in textual order: the catalogue first, then the indexes built from it. Both key types are sealed
    // and keep reference equality, and every registered type and attribute is a distinct instance.
    private static readonly RmInvariant[] Catalogue = [.. Temporal(), .. Identifiers(), .. DataValues()];

    private static readonly FrozenDictionary<RmTypeInfo, RmInvariant[]> ByType = RmTypeRegistry.All
        .Select(type => (type, rules: Catalogue.Where(rule => rule.IsObjectInvariant && rule.AppliesTo(type, null)).ToArray()))
        .Where(entry => entry.rules.Length > 0)
        .ToFrozenDictionary(entry => entry.type, entry => entry.rules);

    private static readonly FrozenDictionary<RmAttributeInfo, RmInvariant[]> ByAttribute = IndexAttributes(contextual: false);

    private static readonly FrozenDictionary<RmAttributeInfo, RmInvariant[]> ByContextAttribute = IndexAttributes(contextual: true);

    /// <summary>The object invariants of <paramref name="type"/>, in catalogue order.</summary>
    public static IReadOnlyList<RmInvariant> Of(RmTypeInfo type) => ByType.GetValueOrDefault(type, []);

    /// <summary>The value rules of <paramref name="attribute"/> (an attribute of a registered type), in catalogue order.</summary>
    public static IReadOnlyList<RmInvariant> Of(RmAttributeInfo attribute) => ByAttribute.GetValueOrDefault(attribute, []);

    /// <summary>
    /// The contextual rules that <paramref name="attribute"/> imposes on the attributes of its value, in catalogue order;
    /// see <see cref="RmInvariant.ContextualAttribute"/>.
    /// </summary>
    public static IReadOnlyList<RmInvariant> ContextOf(RmAttributeInfo attribute) => ByContextAttribute.GetValueOrDefault(attribute, []);

    private static FrozenDictionary<RmAttributeInfo, RmInvariant[]> IndexAttributes(bool contextual) => RmTypeRegistry.All
        .SelectMany(type => type.Attributes.Select(attribute =>
            (attribute, rules: Catalogue
                .Where(rule => !rule.IsObjectInvariant && (rule.ContextualAttribute is not null) == contextual && rule.AppliesTo(type, attribute))
                .ToArray())))
        .Where(entry => entry.rules.Length > 0)
        .ToFrozenDictionary(entry => entry.attribute, entry => entry.rules);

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

    // BASE lexical forms, all from IdentifierSyntax. The ObjectVersionId and HierObjectId parsers are not used: a
    // server-issued id has a stricter canonical form than the lexical rules data must meet.
    private static IEnumerable<RmInvariant> Identifiers()
    {
        yield return RmInvariant.OnValue(
            RmValidationRules.ObjectVersionIdValue, "OBJECT_VERSION_ID", "value",
            "is not a valid OBJECT_VERSION_ID (object_id::creating_system_id::version_tree_id)", Text(IdentifierSyntax.IsObjectVersionId));
        yield return RmInvariant.OnValue(
            RmValidationRules.HierObjectIdValue, "HIER_OBJECT_ID", "value",
            "is not a valid HIER_OBJECT_ID (root[::extension])", Text(IdentifierSyntax.IsHierObjectId));
        yield return RmInvariant.OnValue(
            RmValidationRules.VersionTreeIdValue, "VERSION_TREE_ID", "value",
            "is not a valid VERSION_TREE_ID (trunk[.branch.version] of positive integers)", Text(IdentifierSyntax.IsVersionTreeId));
        yield return RmInvariant.OnValue(
            RmValidationRules.UuidValue, "UUID", "value", "is not a valid UUID (8-4-4-4-12 hexadecimal digits)", Text(IdentifierSyntax.IsUuid));
        yield return RmInvariant.OnValue(
            RmValidationRules.IsoOidValue, "ISO_OID", "value", "is not a valid ISO_OID (digits(.digits)+)", Text(IdentifierSyntax.IsIsoOid));
        yield return RmInvariant.OnValue(
            RmValidationRules.InternetIdValue, "INTERNET_ID", "value", "is not a valid INTERNET_ID", Text(IdentifierSyntax.IsInternetId));
        yield return RmInvariant.OnValue(
            RmValidationRules.ArchetypeIdValue, "ARCHETYPE_ID", "value",
            "is not a valid ARCHETYPE_ID ([namespace::]publisher-package-class.concept{-specialisation}.vN[.minor.patch][-qualifier])",
            Text(IdentifierSyntax.IsArchetypeId));

        yield return NotEmpty(RmValidationRules.TerminologyIdValue, "TERMINOLOGY_ID", "value");
        yield return NotEmpty(RmValidationRules.TemplateIdValue, "TEMPLATE_ID", "value");
        yield return NotEmpty(RmValidationRules.GenericIdValue, "GENERIC_ID", "value");
        yield return NotEmpty(RmValidationRules.GenericIdScheme, "GENERIC_ID", "scheme");
        yield return NotEmpty(RmValidationRules.ObjectRefNamespace, "OBJECT_REF", "namespace");
        yield return NotEmpty(RmValidationRules.ObjectRefType, "OBJECT_REF", "type");

        // A blank type already violates object_ref.type; reporting it again here would say nothing new.
        yield return RmInvariant.OnValue(
            RmValidationRules.PartyRefType, "PARTY_REF", "type", "must be PERSON, ORGANISATION, GROUP, AGENT, ROLE, PARTY or ACTOR",
            Text(s => string.IsNullOrWhiteSpace(s) || PartyTypes.Contains(s)));

        yield return NotEmpty(RmValidationRules.LocatableArchetypeNodeId, "LOCATABLE", "archetype_node_id");
        yield return NotEmpty(RmValidationRules.ArchetypedRmVersion, "ARCHETYPED", "rm_version");
        yield return NotEmpty(RmValidationRules.AuditDetailsSystemId, "AUDIT_DETAILS", "system_id");
        yield return NotEmpty(RmValidationRules.FeederAuditDetailsSystemId, "FEEDER_AUDIT_DETAILS", "system_id");

        // BMM PARTY_IDENTIFIED.Basic_validity: name /= Void or identifiers /= Void or external_ref /= Void. An empty
        // identifiers list is a container non-emptiness question, which is out of scope.
        yield return RmInvariant.OnObject<PartyIdentified>(
            RmValidationRules.PartyIdentifiedBasicValidity, "PARTY_IDENTIFIED", "must have a name, identifiers or an external_ref",
            party => party.Name is not null || party.Identifiers is not null || party.ExternalRef is not null);
        yield return NotEmpty(RmValidationRules.PartyIdentifiedName, "PARTY_IDENTIFIED", "name");

        yield return NotEmpty(RmValidationRules.ActivityActionArchetypeId, "ACTIVITY", "action_archetype_id");
        yield return NotEmpty(RmValidationRules.InstructionDetailsActivityId, "INSTRUCTION_DETAILS", "activity_id");
    }

    private static IEnumerable<RmInvariant> DataValues()
    {
        yield return NotEmpty(RmValidationRules.DvTextValue, "DV_TEXT", "value");
        yield return NotEmpty(RmValidationRules.CodePhraseCodeString, "CODE_PHRASE", "code_string");

        yield return RmInvariant.OnValue(
            RmValidationRules.DvUriValue, "DV_URI", "value", "is not an absolute RFC 3986 URI", Text(UriSyntax.IsAbsoluteUri));
        yield return RmInvariant.OnValue(
            RmValidationRules.DvEhrUriScheme, "DV_EHR_URI", "value", "must use the ehr scheme",
            Text(s => !UriSyntax.IsAbsoluteUri(s) || UriSyntax.Scheme(s).Equals("ehr", StringComparison.OrdinalIgnoreCase)));

        yield return NotEmpty(RmValidationRules.DvIdentifierId, "DV_IDENTIFIER", "id");
        yield return NotEmpty(RmValidationRules.DvParsableFormalism, "DV_PARSABLE", "formalism");

        yield return RmInvariant.OnValue(
            RmValidationRules.DvMultimediaSize, "DV_MULTIMEDIA", "size", "must not be negative", value => value is not int size || size >= 0);
        yield return RmInvariant.OnObject<DvMultimedia>(
            RmValidationRules.DvMultimediaNotEmpty, "DV_MULTIMEDIA", "must have data or a uri", media => media.Data is not null || media.Uri is not null);

        foreach (var rule in Proportion())
        {
            yield return rule;
        }

        yield return RmInvariant.OnValue(
            RmValidationRules.DvQuantityPrecision, "DV_QUANTITY", "precision", "must be -1 or greater", value => value is not int precision || precision >= -1);

        // DV_AMOUNT.accuracy is declared Any in the CLR (DV_TEMPORAL redefines it as DV_DURATION); for amounts it is a Real, so
        // a non-null value the canonical writer cannot emit as a Real (see Real) is as invalid as an out-of-range percentage,
        // whatever accuracy_is_percent says. Real values are exact, so the range is checked on the value as held.
        yield return RmInvariant.OnValue<DvAmount>(
            RmValidationRules.DvAmountAccuracy, "DV_AMOUNT", "accuracy",
            "must be a finite Real (a double, an int, or a long a double holds exactly), between 0 and 100 when accuracy_is_percent is true",
            (amount, value) => Real(value) is { } accuracy && (amount.AccuracyIsPercent != true || accuracy is >= 0 and <= 100));
        yield return RmInvariant.OnValue<DvAmount>(
            RmValidationRules.DvAmountAccuracyIsPercent, "DV_AMOUNT", "accuracy_is_percent", "must not be true when accuracy is 0",
            (amount, value) => value is not true || Real(amount.Accuracy) != 0);

        // A blank formalism already violates dv_parsable.formalism, reported at the same attribute just before.
        yield return RmInvariant.InContext(
            RmValidationRules.DvPeriodicTimeSpecificationFormalism, "DV_PERIODIC_TIME_SPECIFICATION", "value", "formalism",
            "must be HL7:PIVL or HL7:EIVL in a DV_PERIODIC_TIME_SPECIFICATION",
            Text(formalism => string.IsNullOrWhiteSpace(formalism) || formalism is "HL7:PIVL" or "HL7:EIVL"));
    }

    // BMM DV_PROPORTION invariants. Within one attribute, issues come in this order.
    private static IEnumerable<RmInvariant> Proportion()
    {
        yield return RmInvariant.OnValue<DvProportion>(
            RmValidationRules.DvProportionType, "DV_PROPORTION", "type", "must be a PROPORTION_KIND (0 to 4)",
            (proportion, _) => proportion.Type is >= (int)ProportionKind.PkRatio and <= (int)ProportionKind.PkIntegerFraction);
        yield return RmInvariant.OnValue<DvProportion>(
            RmValidationRules.DvProportionDenominator, "DV_PROPORTION", "denominator", "must not be zero", (proportion, _) => proportion.Denominator != 0);
        yield return RmInvariant.OnValue<DvProportion>(
            RmValidationRules.DvProportionUnitary, "DV_PROPORTION", "denominator", "must be 1 when type is pk_unitary",
            (proportion, _) => proportion.Type != (int)ProportionKind.PkUnitary || proportion.Denominator == 1);
        yield return RmInvariant.OnValue<DvProportion>(
            RmValidationRules.DvProportionPercent, "DV_PROPORTION", "denominator", "must be 100 when type is pk_percent",
            (proportion, _) => proportion.Type != (int)ProportionKind.PkPercent || proportion.Denominator == 100);

        foreach (var part in (string[])["numerator", "denominator"])
        {
            yield return RmInvariant.OnValue<DvProportion>(
                RmValidationRules.DvProportionFractionIntegral, "DV_PROPORTION", part, "must be integral when type is pk_fraction or pk_integer_fraction",
                (proportion, value) => proportion.Type is not ((int)ProportionKind.PkFraction or (int)ProportionKind.PkIntegerFraction) || IsIntegral(value));
        }

        foreach (var part in (string[])["numerator", "denominator"])
        {
            yield return RmInvariant.OnValue<DvProportion>(
                RmValidationRules.DvProportionPrecisionIntegral, "DV_PROPORTION", part, "must be integral when precision is 0",
                (proportion, value) => proportion.Precision != 0 || IsIntegral(value));
        }
    }

    private static bool IsIntegral(object value) => value is not double real || double.IsInteger(real);

    // A Real held in an Any-typed CLR property, read exactly as the canonical JSON writer accepts one there (RmJsonWriter):
    // a finite double, an int, or a long that a double holds exactly. float and decimal are not Real representations the
    // writer emits, and NaN and the infinities have no JSON form. Every accepted value converts to double without rounding.
    private static double? Real(object? value) => value switch
    {
        double real when double.IsFinite(real) => real,
        int integer => integer,
        long integer when IsExactDouble(integer) => integer,
        _ => null,
    };

    // The same test the writer applies: 2^63 itself is not a long, and below it the round trip must be exact.
    private static bool IsExactDouble(long value)
    {
        var real = (double)value;
        return real < 9223372036854775808.0 && (long)real == value;
    }

    private static RmInvariant NotEmpty(string rule, string ownerRmType, string attribute) =>
        RmInvariant.OnValue(rule, ownerRmType, attribute, "must not be empty or whitespace", Text(s => !string.IsNullOrWhiteSpace(s)));

    // String-typed attributes always hold strings; anything else cannot come from the generated setters.
    private static Func<object, bool> Text(Func<string, bool> isValid) => value => value is not string text || isValid(text);
}
