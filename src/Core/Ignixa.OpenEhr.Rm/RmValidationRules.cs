// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm;

/// <summary>
/// The stable ids carried in <see cref="RmValidationIssue.Rule"/>. Ids never change meaning; new rules get new ids.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="RmValidator.CheckMandatory"/> reports only <see cref="Mandatory"/>, <see cref="Cardinality"/> and
/// <see cref="NullElement"/>; <see cref="RmValidator.Validate"/> reports every id. Rules other than the structural ones are
/// checked only on non-null values (a null mandatory value is a <see cref="Mandatory"/> issue only).
/// </para>
/// <para>
/// "Empty" means the empty string or a string of only white-space characters (<see cref="string.IsNullOrWhiteSpace"/>),
/// which is stricter than the BMM <c>is_empty</c>.
/// </para>
/// </remarks>
public static class RmValidationRules
{
    /// <summary>A mandatory attribute is null.</summary>
    public const string Mandatory = "mandatory";

    /// <summary>A container holds fewer non-null elements than its BMM cardinality lower bound.</summary>
    public const string Cardinality = "cardinality";

    /// <summary>A container element (or dictionary value) is null.</summary>
    public const string NullElement = "null_element";

    /// <summary>
    /// <c>DV_DATE.value</c> or an <c>Iso8601_date</c> attribute is not an openEHR ISO 8601 date (<c>YYYY</c>,
    /// <c>YYYY-MM</c>, <c>YYYY-MM-DD</c>, <c>YYYYMMDD</c>) of a real calendar day; see <see cref="Iso8601Date"/>.
    /// </summary>
    public const string Iso8601Date = "iso8601_date";

    /// <summary>
    /// <c>DV_TIME.value</c> or an <c>Iso8601_time</c> attribute is not an openEHR ISO 8601 time with an optional
    /// <c>Z</c>, <c>±hh</c>, <c>±hh:mm</c> or <c>±hhmm</c> zone; see <see cref="Iso8601Time"/>.
    /// </summary>
    public const string Iso8601Time = "iso8601_time";

    /// <summary>
    /// <c>DV_DATE_TIME.value</c> or an <c>Iso8601_date_time</c> attribute (<c>EVENT.time</c>'s value,
    /// <c>SERVICE_USE.start_time</c>, ...) is not an openEHR ISO 8601 date-time; see <see cref="Iso8601DateTime"/>.
    /// </summary>
    public const string Iso8601DateTime = "iso8601_date_time";

    /// <summary>
    /// <c>DV_DURATION.value</c> or an <c>Iso8601_duration</c> attribute is not an openEHR ISO 8601 duration; see
    /// <see cref="Iso8601Duration"/>.
    /// </summary>
    public const string Iso8601Duration = "iso8601_duration";

    /// <summary><c>OBJECT_VERSION_ID.value</c> is not <c>object_id::creating_system_id::version_tree_id</c>; see <see cref="ObjectVersionId.Parse"/>.</summary>
    public const string ObjectVersionIdValue = "object_version_id.value";

    /// <summary><c>HIER_OBJECT_ID.value</c> is not <c>root[::extension]</c> with a UID root; see <see cref="HierObjectId.Parse"/>.</summary>
    public const string HierObjectIdValue = "hier_object_id.value";

    /// <summary><c>VERSION_TREE_ID.value</c> is not <c>trunk</c> or <c>trunk.branch.version</c> of positive integers without leading zeros.</summary>
    public const string VersionTreeIdValue = "version_tree_id.value";

    /// <summary><c>UUID.value</c> is not 8-4-4-4-12 hexadecimal digits.</summary>
    public const string UuidValue = "uuid.value";

    /// <summary><c>ISO_OID.value</c> is not at least two dot-separated runs of digits (<c>digits(.digits)+</c>).</summary>
    public const string IsoOidValue = "iso_oid.value";

    /// <summary>
    /// <c>INTERNET_ID.value</c> is not dot-separated labels of letters, digits, <c>_</c> or <c>-</c> starting with a
    /// letter or digit (the UID rule of <see cref="HierObjectId"/>).
    /// </summary>
    public const string InternetIdValue = "internet_id.value";

    /// <summary>
    /// <c>ARCHETYPE_ID.value</c> does not match
    /// <c>[namespace::]publisher-package-class.concept{-specialisation}.vN[.minor.patch][-qualifier[.N]]</c>, as the regular
    /// expression
    /// <c>^(?:[A-Za-z][A-Za-z0-9_]*(?:\.[A-Za-z][A-Za-z0-9_]*)*::)?[A-Za-z][A-Za-z0-9_]*-[A-Za-z][A-Za-z0-9_]*-[A-Za-z][A-Za-z0-9_]*\.[A-Za-z0-9_]+(?:-[A-Za-z0-9_]+)*\.v[0-9]+(?:\.[0-9]+\.[0-9]+)?(?:-[A-Za-z]+(?:\.[0-9]+)?)?\z</c>
    /// (for example <c>openEHR-EHR-OBSERVATION.blood_pressure.v2</c> or <c>openEHR-EHR-OBSERVATION.lab_test-glucose.v1.0.0-rc.1</c>).
    /// </summary>
    public const string ArchetypeIdValue = "archetype_id.value";

    /// <summary><c>TERMINOLOGY_ID.value</c> is empty or whitespace.</summary>
    public const string TerminologyIdValue = "terminology_id.value";

    /// <summary><c>TEMPLATE_ID.value</c> is empty or whitespace.</summary>
    public const string TemplateIdValue = "template_id.value";

    /// <summary><c>GENERIC_ID.value</c> is empty or whitespace.</summary>
    public const string GenericIdValue = "generic_id.value";

    /// <summary><c>GENERIC_ID.scheme</c> is empty or whitespace.</summary>
    public const string GenericIdScheme = "generic_id.scheme";

    /// <summary><c>OBJECT_REF.namespace</c> (also of <c>PARTY_REF</c>, <c>LOCATABLE_REF</c>, ...) is empty or whitespace.</summary>
    public const string ObjectRefNamespace = "object_ref.namespace";

    /// <summary><c>OBJECT_REF.type</c> (also of <c>PARTY_REF</c>, <c>LOCATABLE_REF</c>, ...) is empty or whitespace.</summary>
    public const string ObjectRefType = "object_ref.type";

    /// <summary>
    /// A non-blank <c>PARTY_REF.type</c> is not one of <c>PERSON</c>, <c>ORGANISATION</c>, <c>GROUP</c>, <c>AGENT</c>,
    /// <c>ROLE</c>, <c>PARTY</c> or <c>ACTOR</c> (case-sensitive). A blank one is reported as <see cref="ObjectRefType"/> only.
    /// </summary>
    public const string PartyRefType = "party_ref.type";

    /// <summary><c>LOCATABLE.archetype_node_id</c> (of every locatable) is empty or whitespace.</summary>
    public const string LocatableArchetypeNodeId = "locatable.archetype_node_id";

    /// <summary><c>ARCHETYPED.rm_version</c> is empty or whitespace.</summary>
    public const string ArchetypedRmVersion = "archetyped.rm_version";

    /// <summary><c>AUDIT_DETAILS.system_id</c> (also of <c>ATTESTATION</c>) is empty or whitespace.</summary>
    public const string AuditDetailsSystemId = "audit_details.system_id";

    /// <summary><c>FEEDER_AUDIT_DETAILS.system_id</c> is empty or whitespace.</summary>
    public const string FeederAuditDetailsSystemId = "feeder_audit_details.system_id";

    /// <summary>
    /// A <c>PARTY_IDENTIFIED</c> (or <c>PARTY_RELATED</c>) has none of <c>name</c>, <c>identifiers</c> and
    /// <c>external_ref</c>. Reported at the object's path with an empty attribute name.
    /// </summary>
    public const string PartyIdentifiedBasicValidity = "party_identified.basic_validity";

    /// <summary>A non-null <c>PARTY_IDENTIFIED.name</c> is empty or whitespace.</summary>
    public const string PartyIdentifiedName = "party_identified.name";

    /// <summary><c>ACTIVITY.action_archetype_id</c> is empty or whitespace.</summary>
    public const string ActivityActionArchetypeId = "activity.action_archetype_id";

    /// <summary><c>INSTRUCTION_DETAILS.activity_id</c> is empty or whitespace.</summary>
    public const string InstructionDetailsActivityId = "instruction_details.activity_id";
}
