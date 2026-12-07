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
    private static readonly RmInvariant[] Catalogue = [.. Temporal(), .. Identifiers()];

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

    private static IEnumerable<RmInvariant> Identifiers()
    {
        yield return RmInvariant.OnValue(
            RmValidationRules.ObjectVersionIdValue, "OBJECT_VERSION_ID", "value",
            "is not a valid OBJECT_VERSION_ID (object_id::creating_system_id::version_tree_id)", Text(s => ObjectVersionId.TryParse(s, out _)));
        yield return RmInvariant.OnValue(
            RmValidationRules.HierObjectIdValue, "HIER_OBJECT_ID", "value",
            "is not a valid HIER_OBJECT_ID (root[::extension])", Text(s => HierObjectId.TryParse(s, out _)));
        yield return RmInvariant.OnValue(
            RmValidationRules.VersionTreeIdValue, "VERSION_TREE_ID", "value",
            "is not a valid VERSION_TREE_ID (trunk[.branch.version] of positive integers)", Text(ObjectVersionId.IsValidVersionTreeId));
        yield return RmInvariant.OnValue(
            RmValidationRules.UuidValue, "UUID", "value", "is not a valid UUID (8-4-4-4-12 hexadecimal digits)", Text(IdentifierSyntax.IsUuid));
        yield return RmInvariant.OnValue(
            RmValidationRules.IsoOidValue, "ISO_OID", "value", "is not a valid ISO_OID (digits(.digits)+)", Text(IdentifierSyntax.IsIsoOid));
        yield return RmInvariant.OnValue(
            RmValidationRules.InternetIdValue, "INTERNET_ID", "value", "is not a valid INTERNET_ID", Text(UidSyntax.IsValid));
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

    private static RmInvariant NotEmpty(string rule, string ownerRmType, string attribute) =>
        RmInvariant.OnValue(rule, ownerRmType, attribute, "must not be empty or whitespace", Text(s => !string.IsNullOrWhiteSpace(s)));

    // String-typed attributes always hold strings; anything else cannot come from the generated setters.
    private static Func<object, bool> Text(Func<string, bool> isValid) => value => value is not string text || isValid(text);
}
