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
    /// <c>YYYY-MM</c>, <c>YYYY-MM-DD</c>, <c>YYYYMM</c>, <c>YYYYMMDD</c>, years <c>0000</c> to <c>9999</c>) of a real
    /// proleptic Gregorian day; see <see cref="Iso8601Date"/>.
    /// </summary>
    public const string Iso8601Date = "iso8601_date";

    /// <summary>
    /// <c>DV_TIME.value</c> or an <c>Iso8601_time</c> attribute is not an openEHR ISO 8601 time (hours 00 to 23, so never
    /// <c>24:00:00</c>; seconds 00 to 60, so a leap second is valid) with an optional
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

    /// <summary>
    /// <c>OBJECT_VERSION_ID.value</c> is not the BASE lexical form <c>object_id::creating_system_id::version_tree_id</c>:
    /// two UIDs (see <see cref="InternetIdValue"/>) and a <see cref="VersionTreeIdValue">VERSION_TREE_ID</see>.
    /// <see cref="ObjectVersionId.Parse"/> additionally requires a canonical version tree id.
    /// </summary>
    public const string ObjectVersionIdValue = "object_version_id.value";

    /// <summary>
    /// <c>HIER_OBJECT_ID.value</c> is not <c>root[::extension]</c> with a UID root and, after <c>::</c>, a non-empty extension.
    /// </summary>
    public const string HierObjectIdValue = "hier_object_id.value";

    /// <summary>
    /// <c>VERSION_TREE_ID.value</c> is not the BASE lexical form <c>trunk</c> or <c>trunk.branch.version</c>: runs of ASCII
    /// digits, each with a value of at least 1. Leading zeros and values beyond <see cref="int"/> are lexically valid here,
    /// although <see cref="ObjectVersionId.Parse"/>, which reads server-issued ids, rejects them.
    /// </summary>
    public const string VersionTreeIdValue = "version_tree_id.value";

    /// <summary><c>UUID.value</c> is not 8-4-4-4-12 hexadecimal digits.</summary>
    public const string UuidValue = "uuid.value";

    /// <summary><c>ISO_OID.value</c> is not at least two dot-separated runs of digits (<c>digits(.digits)+</c>).</summary>
    public const string IsoOidValue = "iso_oid.value";

    /// <summary>
    /// <c>INTERNET_ID.value</c> is not a reverse domain name: dot-separated labels that start and end with a letter or digit,
    /// with hyphens (and, as real system ids use them, underscores) inside. This is also the UID rule, since UUIDs and ISO
    /// OIDs are such names.
    /// </summary>
    public const string InternetIdValue = "internet_id.value";

    /// <summary>
    /// <c>ARCHETYPE_ID.value</c> does not match
    /// <c>[namespace::]publisher-package-class.concept{-specialisation}.vN[.minor.patch][-qualifier[.N]]</c>, where the
    /// namespace is a reverse domain name whose labels start and end with a letter or digit (hyphens and underscores inside).
    /// As a regular expression, with <c>L</c> = <c>[A-Za-z0-9](?:[A-Za-z0-9_-]*[A-Za-z0-9])?</c>:
    /// <c>^(?:L(?:\.L)*::)?[A-Za-z][A-Za-z0-9_]*-[A-Za-z][A-Za-z0-9_]*-[A-Za-z][A-Za-z0-9_]*\.[A-Za-z0-9_]+(?:-[A-Za-z0-9_]+)*\.v[0-9]+(?:\.[0-9]+\.[0-9]+)?(?:-[A-Za-z]+(?:\.[0-9]+)?)?\z</c>
    /// (for example <c>openEHR-EHR-OBSERVATION.blood_pressure.v2</c> or
    /// <c>org.example-health::openEHR-EHR-OBSERVATION.lab_test-glucose.v1.0.0-rc.1</c>).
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

    /// <summary><c>DV_TEXT.value</c> (also of <c>DV_CODED_TEXT</c>) is empty or whitespace.</summary>
    public const string DvTextValue = "dv_text.value";

    /// <summary><c>CODE_PHRASE.code_string</c> is empty or whitespace.</summary>
    public const string CodePhraseCodeString = "code_phrase.code_string";

    /// <summary>
    /// <c>DV_URI.value</c> (also of <c>DV_EHR_URI</c>) is not an absolute URI with RFC 3986 structure: a scheme and
    /// <c>:</c>, and when <c>//</c> follows, an authority whose host is a registered name, an IPv4 address or a bracketed
    /// IPv6 / IPvFuture literal, with an optional numeric port. As the BMM permits plain-text URIs, the path, query and
    /// fragment may hold characters RFC 3986 forbids (spaces, non-ASCII), and a registered name may hold non-ASCII letters,
    /// marks and digits (an internationalized name such as <c>例え.jp</c>), the UTS #46 full-stop variants (<c>例え。jp</c>)
    /// and a Catalan middle dot between two <c>l</c>s (<c>paral·lel.cat</c>); this is a host-independent approximation of
    /// IDNA, not full IDNA2008 processing. Control characters are never allowed. Relative references are rejected; the
    /// value is never rewritten.
    /// </summary>
    public const string DvUriValue = "dv_uri.value";

    /// <summary>
    /// The scheme of an absolute <c>DV_EHR_URI.value</c> is not <c>ehr</c> (compared case-insensitively, as RFC 3986
    /// schemes are). A value that is not an absolute URI is reported as <see cref="DvUriValue"/> only.
    /// </summary>
    public const string DvEhrUriScheme = "dv_ehr_uri.scheme";

    /// <summary><c>DV_IDENTIFIER.id</c> is empty or whitespace.</summary>
    public const string DvIdentifierId = "dv_identifier.id";

    /// <summary>
    /// <c>DV_PARSABLE.formalism</c> is empty or whitespace. (<c>DV_PARSABLE.size</c> is derived from <c>value</c> in RM
    /// 1.1.0, so it cannot be negative and has no rule.)
    /// </summary>
    public const string DvParsableFormalism = "dv_parsable.formalism";

    /// <summary><c>DV_MULTIMEDIA.size</c> is negative.</summary>
    public const string DvMultimediaSize = "dv_multimedia.size";

    /// <summary>
    /// A <c>DV_MULTIMEDIA</c> has neither <c>data</c> nor <c>uri</c>. Reported at the object's path with an empty attribute
    /// name.
    /// </summary>
    public const string DvMultimediaNotEmpty = "dv_multimedia.not_empty";

    /// <summary><c>DV_PROPORTION.type</c> is not a <see cref="ProportionKind"/> value (0 to 4).</summary>
    public const string DvProportionType = "dv_proportion.type";

    /// <summary><c>DV_PROPORTION.denominator</c> is zero.</summary>
    public const string DvProportionDenominator = "dv_proportion.denominator";

    /// <summary><c>DV_PROPORTION.denominator</c> is not 1 although <c>type</c> is <c>pk_unitary</c>.</summary>
    public const string DvProportionUnitary = "dv_proportion.unitary";

    /// <summary><c>DV_PROPORTION.denominator</c> is not 100 although <c>type</c> is <c>pk_percent</c>.</summary>
    public const string DvProportionPercent = "dv_proportion.percent";

    /// <summary>
    /// <c>DV_PROPORTION.numerator</c> or <c>denominator</c> (each reported at its own path) is not integral although
    /// <c>type</c> is <c>pk_fraction</c> or <c>pk_integer_fraction</c>.
    /// </summary>
    public const string DvProportionFractionIntegral = "dv_proportion.fraction_integral";

    /// <summary>
    /// <c>DV_PROPORTION.numerator</c> or <c>denominator</c> (each reported at its own path) is not integral although
    /// <c>precision</c> is 0.
    /// </summary>
    public const string DvProportionPrecisionIntegral = "dv_proportion.precision_integral";

    /// <summary><c>DV_QUANTITY.precision</c> is less than -1.</summary>
    public const string DvQuantityPrecision = "dv_quantity.precision";

    /// <summary>
    /// A non-null <c>DV_AMOUNT.accuracy</c> (of every amount: <c>DV_QUANTITY</c>, <c>DV_COUNT</c>, <c>DV_PROPORTION</c>,
    /// <c>DV_DURATION</c>) is not a Real the canonical JSON writer can emit (a finite <see cref="double"/>, an
    /// <see cref="int"/>, or a <see cref="long"/> a double holds exactly; never <see cref="float"/>, <see cref="decimal"/>,
    /// NaN or an infinity), whatever <c>accuracy_is_percent</c> says; or it is outside 0 to 100 although
    /// <c>accuracy_is_percent</c> is true.
    /// </summary>
    public const string DvAmountAccuracy = "dv_amount.accuracy";

    /// <summary><c>DV_AMOUNT.accuracy_is_percent</c> is true although <c>accuracy</c> is 0.</summary>
    public const string DvAmountAccuracyIsPercent = "dv_amount.accuracy_is_percent";

    /// <summary>
    /// The <c>formalism</c> of a <c>DV_PERIODIC_TIME_SPECIFICATION.value</c> is not <c>HL7:PIVL</c> or <c>HL7:EIVL</c>;
    /// reported at <c>.../value/formalism</c>, owned by <c>DV_PARSABLE</c>. A blank formalism is reported as
    /// <see cref="DvParsableFormalism"/> only.
    /// </summary>
    public const string DvPeriodicTimeSpecificationFormalism = "dv_periodic_time_specification.formalism";
}
