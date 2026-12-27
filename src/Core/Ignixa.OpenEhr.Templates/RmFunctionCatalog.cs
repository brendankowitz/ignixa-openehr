// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// The names of the functions that RM 1.1.0 and BASE 1.2.0 declare for each registered RM type, inherited ones
/// included. An OPT may constrain a function as if it were an attribute, but <see cref="RmTypeInfo"/> describes only
/// stored attributes. A name can be both: a subtype may store what its ancestor computes (<c>DV_QUANTITY.magnitude</c>),
/// so look for a stored attribute first.
/// </summary>
/// <remarks>
/// The table is transcribed from the vendored BMM, which is not read at run time; a test compares the two. The registry
/// omits BASE ancestors such as <c>Iso8601_date</c>, so their functions are listed with the RM class that inherits them.
/// </remarks>
internal static class RmFunctionCatalog
{
    private static readonly string[] Any =
    [
        "is_equal", "equal", "instance_of", "type_of", "not_equal",
    ];

    private static readonly string[] Ordered =
    [
        "less_than", "less_than_or_equal", "greater_than", "greater_than_or_equal",
    ];

    private static readonly string[] Numeric =
    [
        "add", "subtract", "multiply", "divide", "exponent", "negative",
    ];

    private static readonly string[] Integer =
    [
        "add", "subtract", "multiply", "divide", "exponent", "modulo", "less_than", "negative", "is_equal", "equal",
    ];

    private static readonly string[] String =
    [
        "is_empty", "is_integer", "as_integer", "append", "less_than", "contains",
    ];

    private static readonly string[] Interval =
    [
        "has", "intersects", "contains", "is_equal",
    ];

    private static readonly string[] TimeDefinitions =
    [
        "valid_year", "valid_month", "valid_day", "valid_hour", "valid_minute", "valid_second", "valid_fractional_second",
        "valid_iso8601_date", "valid_iso8601_time", "valid_iso8601_date_time", "valid_iso8601_duration",
    ];

    private static readonly string[] Iso8601Type =
    [
        "is_partial", "is_extended",
    ];

    private static readonly string[] Iso8601Date =
    [
        "year", "month", "day", "timezone", "month_unknown", "day_unknown", "is_partial", "is_extended", "as_string",
        "add", "subtract", "diff", "add_nominal", "subtract_nominal",
    ];

    private static readonly string[] Iso8601Time =
    [
        "hour", "minute", "second", "fractional_second", "timezone", "minute_unknown", "second_unknown",
        "is_decimal_sign_comma", "is_partial", "is_extended", "has_fractional_second", "as_string", "add", "subtract",
        "diff",
    ];

    private static readonly string[] Iso8601DateTime =
    [
        "year", "month", "day", "hour", "minute", "second", "fractional_second", "timezone", "month_unknown",
        "day_unknown", "minute_unknown", "second_unknown", "is_decimal_sign_comma", "is_partial", "is_extended",
        "has_fractional_second", "as_string", "add", "subtract", "diff", "add_nominal", "subtract_nominal",
    ];

    private static readonly string[] Iso8601Duration =
    [
        "is_extended", "is_partial", "years", "months", "days", "hours", "minutes", "seconds", "fractional_seconds",
        "weeks", "is_decimal_sign_comma", "to_seconds", "as_string", "add", "subtract", "multiply", "divide", "negative",
    ];

    // RM classes that declare functions, or inherit them from the BASE classes above.
    private static readonly KeyValuePair<string, string[]>[] ByClass =
    [
        new("ARCHETYPE_ID",
        [
            "qualified_rm_entity", "domain_concept", "rm_originator", "rm_name", "rm_entity", "specialisation",
            "version_id",
        ]),
        new("AUTHORED_RESOURCE", ["languages_available", "current_revision"]),
        new("CODE_SET_ACCESS", ["id", "all_codes", "has_lang", "has_code"]),
        new("COMPOSITION", ["is_persistent"]),
        new("DATA_STRUCTURE", ["as_hierarchy"]),
        new("DV_ABSOLUTE_QUANTITY", ["add", "subtract", "diff"]),
        new("DV_AMOUNT", ["valid_percentage", "add", "subtract", "is_equal", "multiply", "negative", "less_than"]),
        new("DV_COUNT", ["add", "subtract", "multiply", "less_than", "is_strictly_comparable_to"]),
        new("DV_DATE",
        [
            .. Iso8601Date, .. Iso8601Type, .. TimeDefinitions, "magnitude", "is_equal", "add", "subtract", "diff",
            "less_than", "is_strictly_comparable_to",
        ]),
        new("DV_DATE_TIME",
        [
            .. Iso8601DateTime, .. Iso8601Type, .. TimeDefinitions, "magnitude", "add", "subtract", "diff",
            "less_than", "is_strictly_comparable_to",
        ]),
        new("DV_DURATION",
        [
            .. Iso8601Duration, .. Iso8601Type, .. TimeDefinitions, "add", "subtract", "multiply", "less_than",
            "is_strictly_comparable_to", "negative", "magnitude",
        ]),
        new("DV_GENERAL_TIME_SPECIFICATION", ["calendar_alignment", "event_alignment", "institution_specified"]),
        new("DV_INTERVAL", [.. Interval]),
        new("DV_MULTIMEDIA", ["is_external", "is_inline", "is_compressed", "has_integrity_check"]),
        new("DV_ORDERED", [.. Ordered, "is_strictly_comparable_to", "is_simple", "is_normal", "less_than"]),
        new("DV_ORDINAL", ["less_than", "is_strictly_comparable_to"]),
        new("DV_PARSABLE", ["size"]),
        new("DV_PERIODIC_TIME_SPECIFICATION", ["period", "calendar_alignment", "event_alignment", "institution_specified"]),
        new("DV_PROPORTION",
        [
            "magnitude", "is_integral", "add", "subtract", "is_equal", "multiply", "less_than",
            "is_strictly_comparable_to",
        ]),
        new("DV_QUANTIFIED", ["valid_magnitude_status", "magnitude", "accuracy_unknown", "is_equal", "less_than"]),
        new("DV_QUANTITY", ["add", "subtract", "multiply", "less_than", "is_integral", "is_strictly_comparable_to"]),
        new("DV_SCALE", ["is_strictly_comparable_to", "less_than"]),
        new("DV_TEMPORAL", ["add", "subtract", "diff"]),
        new("DV_TIME",
        [
            .. Iso8601Time, .. Iso8601Type, .. TimeDefinitions, "magnitude", "add", "subtract", "diff", "less_than",
            "is_strictly_comparable_to",
        ]),
        new("DV_TIME_SPECIFICATION", ["calendar_alignment", "event_alignment", "institution_specified"]),
        new("DV_URI", ["scheme", "path", "fragment_id", "query"]),
        new("EHR_ACCESS", ["scheme"]),
        new("ELEMENT", ["is_null"]),
        new("ENTRY", ["subject_is_self"]),
        new("EVENT", ["offset"]),
        new("HISTORY", ["is_periodic"]),
        new("IMPORTED_VERSION", ["uid", "preceding_version_uid", "lifecycle_state", "data"]),
        new("INTERVAL_EVENT", ["interval_start_time"]),
        new("ITEM_LIST", ["item_count", "names", "named_item", "ith_item", "as_hierarchy"]),
        new("ITEM_SINGLE", ["as_hierarchy"]),
        new("ITEM_TABLE",
        [
            "row_count", "column_count", "row_names", "column_names", "ith_row", "has_row_with_name",
            "has_column_with_name", "named_row", "has_row_with_key", "row_with_key", "element_at_cell_ij",
            "as_hierarchy",
        ]),
        new("ITEM_TREE", ["has_element_path", "element_at_path", "as_hierarchy"]),
        new("LOCATABLE", ["concept", "is_archetype_root"]),
        new("LOCATABLE_REF", ["as_uri"]),
        new("MEASUREMENT_SERVICE", ["is_valid_units_string", "units_equivalent"]),
        new("OBJECT_VERSION_ID", ["object_id", "creating_system_id", "version_tree_id", "is_branch"]),
        new("OPENEHR_CODE_SET_IDENTIFIERS", ["valid_code_set_id"]),
        new("OPENEHR_TERMINOLOGY_GROUP_IDENTIFIERS", ["valid_terminology_group_id"]),
        new("ORIGINAL_VERSION", ["is_merged"]),
        new("PATHABLE", ["parent", "item_at_path", "items_at_path", "path_exists", "path_unique", "path_of_item"]),
        new("PROPORTION_KIND", [.. Integer, .. Numeric, .. Ordered, "valid_proportion_kind"]),
        new("REFERENCE_RANGE", ["is_in_range"]),
        new("REVISION_HISTORY", ["most_recent_version", "most_recent_version_time_committed"]),
        new("TERMINOLOGY_ACCESS",
        [
            "id", "all_codes", "codes_for_group_id", "codes_for_group_name", "has_code_for_group_id",
            "rubric_for_code",
        ]),
        new("TERMINOLOGY_ID", ["name", "version_id"]),
        new("TERMINOLOGY_SERVICE",
        [
            "terminology", "code_set", "code_set_for_id", "has_terminology", "has_code_set",
            "terminology_identifiers", "openehr_code_sets", "code_set_identifiers",
        ]),
        new("TERM_MAPPING", ["narrower", "broader", "equivalent", "unknown", "is_valid_match_code"]),
        new("UID_BASED_ID", ["root", "extension", "has_extension"]),
        new("VERSION", ["uid", "preceding_version_uid", "data", "lifecycle_state", "canonical_form", "owner_id", "is_branch"]),
        new("VERSIONED_COMPOSITION", ["is_persistent"]),
        new("VERSIONED_OBJECT",
        [
            "version_count", "all_version_ids", "all_versions", "has_version_at_time", "has_version_id",
            "version_with_id", "is_original_version", "version_at_time", "revision_history", "latest_version",
            "latest_trunk_version", "trunk_lifecycle_state", "commit_original_version",
            "commit_original_merged_version", "commit_imported_version", "commit_attestation",
        ]),
        new("VERSION_TREE_ID", ["trunk_version", "is_branch", "branch_number", "branch_version"]),
        new("VIEW_STATUS", [.. String, .. Ordered]),
    ];

    private static readonly FrozenDictionary<RmTypeInfo, FrozenSet<string>> ByType = RmTypeRegistry.All.ToFrozenDictionary(
        type => type,
        type => ByClass.Where(entry => type.Conforms(entry.Key)).SelectMany(entry => entry.Value).Concat(Any)
            .ToFrozenSet(StringComparer.Ordinal));

    /// <summary>Gets every function name in the catalog.</summary>
    public static IEnumerable<string> Names => ByType.Values.SelectMany(names => names).Distinct(StringComparer.Ordinal);

    /// <summary>Returns whether <paramref name="type"/> declares or inherits a function named <paramref name="name"/>.</summary>
    public static bool Contains(RmTypeInfo type, string name) => ByType[type].Contains(name);
}
