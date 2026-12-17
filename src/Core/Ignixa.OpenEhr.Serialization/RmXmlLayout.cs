// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// The ITS-XML element order of every registered RM type that has an XSD complexType (openEHR ITS-XML Release-2.0.0 for
/// RM 1.1.0, vendored in <c>vendor/openehr-its-xml</c>), keyed by bare RM type name (<c>DV_INTERVAL</c> for every closure).
/// </summary>
/// <remarks>
/// <para>
/// Each sequence is the XSD's flattened content model, base type first, composed here the way the XSD composes it
/// (LOCATABLE, ENTRY, CARE_ENTRY, DV_ORDERED, DV_QUANTIFIED, DV_AMOUNT, ... are shared prefixes). The XSD order differs from
/// RM order for most types (LOCATABLE puts <c>name</c> before <c>uid</c>; OBJECT_REF puts <c>id</c> first), which is why the
/// table exists. <c>LOCATABLE.archetype_node_id</c> is an XML attribute, so it is in no sequence.
/// </para>
/// <para>
/// Hand-written, not derived from the schemas at run time: the library does not load or compile XSDs. The guard test
/// <c>RmXmlLayoutGuardTests</c> compares every entry with the compiled schemas, so drift on either side fails the build's tests.
/// Types without a complexType (<c>ITEM_TAG</c>, <c>RESOURCE_DESCRIPTION</c>, <c>TRANSLATION_DETAILS</c>, ...) are absent and
/// are written in RM order.
/// </para>
/// </remarks>
internal static class RmXmlLayout
{
    // Static fields initialize in textual order: every shared prefix is declared before the sequences that use it.
    private static readonly RmXmlElement[] ObjectId = [E("value")];

    private static readonly RmXmlElement[] ObjectRef = [E("id", "OBJECT_ID"), E("namespace"), E("type")];

    private static readonly RmXmlElement[] Locatable =
        [E("name", "DV_TEXT"), E("uid", "UID_BASED_ID"), E("links", "LINK"), E("archetype_details", "ARCHETYPED"), E("feeder_audit", "FEEDER_AUDIT")];

    private static readonly RmXmlElement[] Entry =
    [
        .. Locatable,
        E("language", "CODE_PHRASE"), E("encoding", "CODE_PHRASE"), E("subject", "PARTY_PROXY"), E("provider", "PARTY_PROXY"),
        E("other_participations", "PARTICIPATION"), E("workflow_id", "OBJECT_REF"),
    ];

    private static readonly RmXmlElement[] CareEntry = [.. Entry, E("protocol", "ITEM_STRUCTURE"), E("guideline_id", "OBJECT_REF")];

    private static readonly RmXmlElement[] Event = [.. Locatable, E("time", "DV_DATE_TIME"), E("data", "ITEM_STRUCTURE"), E("state", "ITEM_STRUCTURE")];

    private static readonly RmXmlElement[] ExtractContentItem = [.. Locatable, E("is_primary"), E("is_changed"), E("is_masked")];

    private static readonly RmXmlElement[] DvText =
        [E("value"), E("hyperlink", "DV_URI"), E("formatting"), E("mappings", "TERM_MAPPING"), E("language", "CODE_PHRASE"), E("encoding", "CODE_PHRASE")];

    private static readonly RmXmlElement[] DvEncapsulated = [E("charset", "CODE_PHRASE"), E("language", "CODE_PHRASE")];

    private static readonly RmXmlElement[] DvOrdered =
        [E("normal_range", "DV_INTERVAL"), E("other_reference_ranges", "REFERENCE_RANGE"), E("normal_status", "CODE_PHRASE")];

    private static readonly RmXmlElement[] DvQuantified = [.. DvOrdered, E("magnitude_status")];

    private static readonly RmXmlElement[] DvAmount = [.. DvQuantified, E("accuracy"), E("accuracy_is_percent")];

    private static readonly RmXmlElement[] DvTemporal = [.. DvQuantified, E("accuracy", "DV_DURATION")];

    private static readonly RmXmlElement[] DvTimeSpecification = [E("value", "DV_PARSABLE")];

    private static readonly RmXmlElement[] PartyProxy = [E("external_ref", "PARTY_REF")];

    private static readonly RmXmlElement[] PartyIdentified = [.. PartyProxy, E("name"), E("identifiers", "DV_IDENTIFIER")];

    private static readonly RmXmlElement[] AuditDetails =
        [E("system_id"), E("committer", "PARTY_PROXY"), E("time_committed", "DV_DATE_TIME"), E("change_type", "DV_CODED_TEXT"), E("description", "DV_TEXT")];

    private static readonly RmXmlElement[] Version = [E("contribution", "OBJECT_REF"), E("commit_audit", "AUDIT_DETAILS"), E("signature")];

    // VERSIONED_OBJECT.versions is in the XSD only: RM 1.1.0 reaches versions through functions, not an attribute.
    private static readonly RmXmlElement[] VersionedObject =
        [E("uid", "HIER_OBJECT_ID"), E("owner_id", "OBJECT_REF"), E("time_created", "DV_DATE_TIME"), XsdOnly("versions", "VERSION")];

    private static readonly RmXmlElement[] XVersionedObject =
    [
        E("uid", "HIER_OBJECT_ID"), E("owner_id", "OBJECT_REF"), E("time_created", "DV_DATE_TIME"), E("total_version_count"),
        E("extract_version_count"), E("revision_history", "REVISION_HISTORY"), E("versions", "ORIGINAL_VERSION"),
    ];

    /// <summary>Bare RM type name to its XSD element sequence.</summary>
    public static FrozenDictionary<string, RmXmlElement[]> XsdSequences { get; } = new Dictionary<string, RmXmlElement[]>(StringComparer.Ordinal)
    {
        // BASE identification
        ["OBJECT_ID"] = ObjectId,
        ["UID_BASED_ID"] = ObjectId,
        ["HIER_OBJECT_ID"] = ObjectId,
        ["OBJECT_VERSION_ID"] = ObjectId,
        ["ARCHETYPE_ID"] = ObjectId,
        ["TEMPLATE_ID"] = ObjectId,
        ["TERMINOLOGY_ID"] = ObjectId,
        ["GENERIC_ID"] = [.. ObjectId, E("scheme")],
        ["UID"] = [E("value")],
        ["UUID"] = [E("value")],
        ["VERSION_TREE_ID"] = [E("value")],
        ["OBJECT_REF"] = ObjectRef,
        ["PARTY_REF"] = ObjectRef,
        ["ACCESS_GROUP_REF"] = ObjectRef,
        ["LOCATABLE_REF"] = [.. ObjectRef, E("path")],
        ["ACCESS_CONTROL_SETTINGS"] = [],

        // Data types
        ["DATA_VALUE"] = [],
        ["DV_BOOLEAN"] = [E("value")],
        ["DV_IDENTIFIER"] = [E("issuer"), E("assigner"), E("id"), E("type")],
        ["DV_STATE"] = [E("value", "DV_CODED_TEXT"), E("is_terminal")],
        ["DV_ORDERED"] = DvOrdered,
        ["DV_INTERVAL"] =
        [
            E("lower", "DV_ORDERED"), E("upper", "DV_ORDERED"), E("lower_included"), E("upper_included"), E("lower_unbounded"), E("upper_unbounded"),
        ],
        ["REFERENCE_RANGE"] = [E("meaning", "DV_TEXT"), E("range", "DV_INTERVAL")],
        ["DV_QUANTIFIED"] = DvQuantified,
        ["DV_AMOUNT"] = DvAmount,
        ["DV_ABSOLUTE_QUANTITY"] = DvQuantified,
        ["DV_COUNT"] = [.. DvAmount, E("magnitude")],
        ["DV_QUANTITY"] = [.. DvAmount, E("magnitude"), E("units"), E("precision"), E("units_system"), E("units_display_name")],
        ["DV_PROPORTION"] = [.. DvAmount, E("numerator"), E("denominator"), E("type"), E("precision")],
        ["DV_ORDINAL"] = [.. DvOrdered, E("value"), E("symbol", "DV_CODED_TEXT")],
        ["DV_SCALE"] = [.. DvOrdered, E("value"), E("symbol", "DV_CODED_TEXT")],
        ["DV_TEMPORAL"] = DvTemporal,
        ["DV_DATE"] = [.. DvTemporal, E("value")],
        ["DV_TIME"] = [.. DvTemporal, E("value")],
        ["DV_DATE_TIME"] = [.. DvTemporal, E("value")],
        ["DV_DURATION"] = [.. DvAmount, E("value")],
        ["DV_TEXT"] = DvText,
        ["DV_CODED_TEXT"] = [.. DvText, E("defining_code", "CODE_PHRASE")],
        ["DV_PARAGRAPH"] = [E("items", "DV_TEXT")],
        ["CODE_PHRASE"] = [E("terminology_id", "TERMINOLOGY_ID"), E("code_string"), E("preferred_term")],
        ["TERM_MAPPING"] = [E("match"), E("purpose", "DV_CODED_TEXT"), E("target", "CODE_PHRASE")],
        ["DV_ENCAPSULATED"] = DvEncapsulated,
        ["DV_MULTIMEDIA"] =
        [
            .. DvEncapsulated,
            E("alternate_text"), E("uri", "DV_URI"), E("data"), E("media_type", "CODE_PHRASE"), E("compression_algorithm", "CODE_PHRASE"),
            E("integrity_check"), E("integrity_check_algorithm", "CODE_PHRASE"), E("size"), E("thumbnail", "DV_MULTIMEDIA"),
        ],

        // DV_PARSABLE.size is in the XSD only, for legacy instances; RM 1.1.0 has no such attribute.
        ["DV_PARSABLE"] = [.. DvEncapsulated, E("value"), E("formalism"), XsdOnly("size", null)],
        ["DV_URI"] = [E("value")],
        ["DV_EHR_URI"] = [E("value")],
        ["DV_TIME_SPECIFICATION"] = DvTimeSpecification,
        ["DV_GENERAL_TIME_SPECIFICATION"] = DvTimeSpecification,
        ["DV_PERIODIC_TIME_SPECIFICATION"] = DvTimeSpecification,

        // Common: archetyped, generic, change control, directory
        ["PATHABLE"] = [],
        ["LOCATABLE"] = Locatable,
        ["ARCHETYPED"] = [E("archetype_id", "ARCHETYPE_ID"), E("template_id", "TEMPLATE_ID"), E("rm_version")],
        ["LINK"] = [E("meaning", "DV_TEXT"), E("type", "DV_TEXT"), E("target", "DV_EHR_URI")],
        ["FEEDER_AUDIT"] =
        [
            E("originating_system_item_ids", "DV_IDENTIFIER"), E("feeder_system_item_ids", "DV_IDENTIFIER"), E("original_content", "DV_ENCAPSULATED"),
            E("originating_system_audit", "FEEDER_AUDIT_DETAILS"), E("feeder_system_audit", "FEEDER_AUDIT_DETAILS"),
        ],
        ["FEEDER_AUDIT_DETAILS"] =
        [
            E("system_id"), E("location", "PARTY_IDENTIFIED"), E("provider", "PARTY_IDENTIFIED"), E("subject", "PARTY_PROXY"),
            E("time", "DV_DATE_TIME"), E("version_id"), E("other_details", "ITEM_STRUCTURE"),
        ],
        ["REVISION_HISTORY"] = [E("items", "REVISION_HISTORY_ITEM")],
        ["REVISION_HISTORY_ITEM"] = [E("version_id", "OBJECT_VERSION_ID"), E("audits", "AUDIT_DETAILS")],
        ["AUDIT_DETAILS"] = AuditDetails,
        ["ATTESTATION"] =
        [
            .. AuditDetails,
            E("attested_view", "DV_MULTIMEDIA"), E("proof"), E("items", "DV_EHR_URI"), E("reason", "DV_TEXT"), E("is_pending"),
        ],
        ["PARTY_PROXY"] = PartyProxy,
        ["PARTY_SELF"] = PartyProxy,
        ["PARTY_IDENTIFIED"] = PartyIdentified,
        ["PARTY_RELATED"] = [.. PartyIdentified, E("relationship", "DV_CODED_TEXT")],
        ["PARTICIPATION"] = [E("function", "DV_TEXT"), E("performer", "PARTY_PROXY"), E("time", "DV_INTERVAL"), E("mode", "DV_CODED_TEXT")],
        ["VERSION"] = Version,
        ["ORIGINAL_VERSION"] =
        [
            .. Version,
            E("uid", "OBJECT_VERSION_ID"), E("data", null), E("preceding_version_uid", "OBJECT_VERSION_ID"),
            E("other_input_version_uids", "OBJECT_VERSION_ID"), E("attestations", "ATTESTATION"), E("lifecycle_state", "DV_CODED_TEXT"),
        ],
        ["IMPORTED_VERSION"] = [.. Version, E("item", "ORIGINAL_VERSION")],
        ["VERSIONED_OBJECT"] = VersionedObject,
        ["VERSIONED_FOLDER"] = VersionedObject,
        ["VERSIONED_COMPOSITION"] = VersionedObject,
        ["VERSIONED_EHR_ACCESS"] = VersionedObject,
        ["VERSIONED_EHR_STATUS"] = VersionedObject,
        ["CONTRIBUTION"] = [E("uid", "HIER_OBJECT_ID"), E("versions", "OBJECT_REF"), E("audit", "AUDIT_DETAILS")],
        ["FOLDER"] = [.. Locatable, E("folders", "FOLDER"), E("items", "OBJECT_REF"), E("details", "ITEM_STRUCTURE")],

        // Data structures
        ["DATA_STRUCTURE"] = Locatable,
        ["ITEM_STRUCTURE"] = Locatable,
        ["ITEM_SINGLE"] = [.. Locatable, E("item", "ELEMENT")],
        ["ITEM_LIST"] = [.. Locatable, E("items", "ELEMENT")],
        ["ITEM_TABLE"] = [.. Locatable, E("rows", "CLUSTER")],
        ["ITEM_TREE"] = [.. Locatable, E("items", "ITEM")],
        ["ITEM"] = Locatable,
        ["CLUSTER"] = [.. Locatable, E("items", "ITEM")],

        // ELEMENT is a choice: value | (null_flavour, null_reason).
        ["ELEMENT"] = [.. Locatable, E("value", "DATA_VALUE"), E("null_flavour", "DV_CODED_TEXT"), E("null_reason", "DV_TEXT")],
        ["HISTORY"] =
        [
            .. Locatable,
            E("origin", "DV_DATE_TIME"), E("period", "DV_DURATION"), E("duration", "DV_DURATION"), E("events", "EVENT"), E("summary", "ITEM_STRUCTURE"),
        ],
        ["EVENT"] = Event,
        ["POINT_EVENT"] = Event,
        ["INTERVAL_EVENT"] = [.. Event, E("width", "DV_DURATION"), E("sample_count"), E("math_function", "DV_CODED_TEXT")],

        // EHR, composition, content
        ["EHR"] =
        [
            E("system_id", "HIER_OBJECT_ID"), E("ehr_id", "HIER_OBJECT_ID"), E("time_created", "DV_DATE_TIME"), E("contributions", "OBJECT_REF"),
            E("ehr_access", "OBJECT_REF"), E("ehr_status", "OBJECT_REF"), E("directory", "OBJECT_REF"), E("folders", "OBJECT_REF"),
            E("compositions", "OBJECT_REF"),
        ],
        ["EHR_ACCESS"] = [.. Locatable, E("settings", "ACCESS_CONTROL_SETTINGS")],
        ["EHR_STATUS"] =
            [.. Locatable, E("subject", "PARTY_SELF"), E("is_queryable"), E("is_modifiable"), E("other_details", "ITEM_STRUCTURE")],
        ["COMPOSITION"] =
        [
            .. Locatable,
            E("language", "CODE_PHRASE"), E("territory", "CODE_PHRASE"), E("category", "DV_CODED_TEXT"), E("composer", "PARTY_PROXY"),
            E("context", "EVENT_CONTEXT"), E("content", "CONTENT_ITEM"),
        ],
        ["EVENT_CONTEXT"] =
        [
            E("start_time", "DV_DATE_TIME"), E("end_time", "DV_DATE_TIME"), E("location"), E("setting", "DV_CODED_TEXT"),
            E("other_context", "ITEM_STRUCTURE"), E("health_care_facility", "PARTY_IDENTIFIED"), E("participations", "PARTICIPATION"),
        ],
        ["CONTENT_ITEM"] = Locatable,
        ["SECTION"] = [.. Locatable, E("items", "CONTENT_ITEM")],
        ["ENTRY"] = Entry,
        ["ADMIN_ENTRY"] = [.. Entry, E("data", "ITEM_STRUCTURE")],
        ["CARE_ENTRY"] = CareEntry,
        ["OBSERVATION"] = [.. CareEntry, E("data", "HISTORY"), E("state", "HISTORY")],
        ["EVALUATION"] = [.. CareEntry, E("data", "ITEM_STRUCTURE")],
        ["INSTRUCTION"] =
        [
            .. CareEntry,
            E("narrative", "DV_TEXT"), E("expiry_time", "DV_DATE_TIME"), E("wf_definition", "DV_PARSABLE"), E("activities", "ACTIVITY"),
        ],
        ["ACTIVITY"] = [.. Locatable, E("description", "ITEM_STRUCTURE"), E("timing", "DV_PARSABLE"), E("action_archetype_id")],
        ["ACTION"] =
        [
            .. CareEntry,
            E("time", "DV_DATE_TIME"), E("description", "ITEM_STRUCTURE"), E("ism_transition", "ISM_TRANSITION"),
            E("instruction_details", "INSTRUCTION_DETAILS"),
        ],
        ["INSTRUCTION_DETAILS"] = [E("instruction_id", "LOCATABLE_REF"), E("activity_id"), E("wf_details", "ITEM_STRUCTURE")],
        ["ISM_TRANSITION"] =
            [E("current_state", "DV_CODED_TEXT"), E("transition", "DV_CODED_TEXT"), E("careflow_step", "DV_CODED_TEXT"), E("reason", "DV_TEXT")],
        ["GENERIC_ENTRY"] = [.. Locatable, E("data", "ITEM_TREE")],

        // EHR extract and messaging
        ["EXTRACT"] =
        [
            .. Locatable,
            E("request_id", "HIER_OBJECT_ID"), E("time_created", "DV_DATE_TIME"), E("system_id", "HIER_OBJECT_ID"), E("participations", "PARTICIPATION"),
            E("sequence_nr"), E("chapters", "EXTRACT_CHAPTER"), E("specification", "EXTRACT_SPEC"),
        ],
        ["EXTRACT_REQUEST"] = [.. Locatable, E("extract_spec", "EXTRACT_SPEC"), E("update_spec", "EXTRACT_UPDATE_SPEC")],
        ["EXTRACT_ACTION_REQUEST"] = [.. Locatable, E("request_id", "OBJECT_REF"), E("action", "DV_CODED_TEXT")],
        ["EXTRACT_CHAPTER"] = [.. Locatable, E("items", "EXTRACT_ITEM")],
        ["EXTRACT_ENTITY_CHAPTER"] = [.. Locatable, E("items", "EXTRACT_ITEM"), E("extract_id_key")],
        ["EXTRACT_FOLDER"] = [.. Locatable, E("items", "EXTRACT_ITEM")],
        ["EXTRACT_ITEM"] = Locatable,
        ["EXTRACT_CONTENT_ITEM"] = ExtractContentItem,
        ["GENERIC_CONTENT_ITEM"] =
        [
            .. ExtractContentItem,
            E("item_type", "DV_CODED_TEXT"), E("item_type_version"), E("author"), E("creation_time"), E("authoriser"), E("authorisation_time"),
            E("item_status", "DV_CODED_TEXT"), E("version_id"), E("version_set_id"), E("system_id"), E("other_details", "StringDictionaryItem"),
            E("item", "LOCATABLE"),
        ],
        ["OPENEHR_CONTENT_ITEM"] = [.. ExtractContentItem, E("item", "X_VERSIONED_OBJECT")],
        ["EXTRACT_SPEC"] =
        [
            E("extract_type", "DV_CODED_TEXT"), Renamed("include_multimedia", "includes_multimedia"), E("link_depth"), E("criteria", "DV_PARSABLE"),
            E("other_details", "ITEM_STRUCTURE"), E("version_spec", "EXTRACT_VERSION_SPEC"), E("manifest", "EXTRACT_MANIFEST"), E("priority"),
        ],
        ["EXTRACT_VERSION_SPEC"] =
        [
            E("include_all_versions"), E("commit_time_interval", "DV_INTERVAL"), Renamed("include_revision_history", "includes_revision_history"),
            Renamed("include_data", "includes_data"),
        ],
        ["EXTRACT_UPDATE_SPEC"] =
            [E("persist_in_server"), E("repeat_period", "DV_DURATION"), E("trigger_events", "DV_CODED_TEXT"), E("update_method", "CODE_PHRASE")],
        ["EXTRACT_MANIFEST"] = [E("entities", "EXTRACT_ENTITY_MANIFEST")],
        ["EXTRACT_ENTITY_MANIFEST"] = [E("extract_id_key"), E("ehr_id"), E("subject_id"), E("other_ids"), E("item_list", "OBJECT_REF")],
        ["EXTRACT_PARTICIPATION"] = [E("time", "DV_INTERVAL"), E("function", "DV_TEXT"), E("mode", "DV_CODED_TEXT"), E("performer")],
        ["X_VERSIONED_OBJECT"] = XVersionedObject,
        ["X_VERSIONED_COMPOSITION"] = XVersionedObject,
        ["X_VERSIONED_EHR_ACCESS"] = XVersionedObject,
        ["X_VERSIONED_EHR_STATUS"] = XVersionedObject,
        ["X_VERSIONED_FOLDER"] = XVersionedObject,
        ["X_VERSIONED_PARTY"] = XVersionedObject,
        ["X_CONTRIBUTION"] = [E("uid", "HIER_OBJECT_ID"), E("audit", "AUDIT_DETAILS"), E("versions", "VERSION")],
        ["SYNC_EXTRACT"] = [E("specification", "SYNC_EXTRACT_SPEC"), E("items", "X_CONTRIBUTION")],
        ["SYNC_EXTRACT_REQUEST"] = [E("specification", "SYNC_EXTRACT_SPEC")],
        ["SYNC_EXTRACT_SPEC"] =
            [E("includes_versions"), E("contribution_list", "HIER_OBJECT_ID"), E("contributions_since", "DV_DATE_TIME"), E("all_contributions")],
        ["MESSAGE"] = [E("author", "PARTY_PROXY"), E("audit", "AUDIT_DETAILS"), E("content", "MESSAGE_CONTENT"), E("signature")],
        ["MESSAGE_CONTENT"] = [],
        ["ADDRESSED_MESSAGE"] = [E("sender"), E("sender_reference"), E("addressees"), E("urgency"), E("message", "MESSAGE")],
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>An element named like its RM attribute; <paramref name="xsdTypeName"/> is null for simple types.</summary>
    private static RmXmlElement E(string name, string? xsdTypeName = null) => new(name, name, xsdTypeName);

    /// <summary>A simple-typed element whose XSD name differs from the RM attribute name.</summary>
    private static RmXmlElement Renamed(string rmName, string xmlName) => new(rmName, xmlName, null);

    private static RmXmlElement XsdOnly(string xmlName, string? xsdTypeName) => new(null, xmlName, xsdTypeName);
}
