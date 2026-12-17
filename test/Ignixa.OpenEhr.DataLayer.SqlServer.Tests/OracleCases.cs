// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// The decision for every capture in <c>vendor/ehrbase-oracle/captures/aql/results</c>. A guard test requires this table
/// to name every capture exactly once and nothing else, so a capture added by a corpus refresh fails the build of the
/// suite until someone decides it here. Reasons describe Ignixa's current behaviour; they are not specification claims,
/// and the oracle is evidence of EHRbase's behaviour, not of what is correct.
/// </summary>
internal static class OracleCases
{
    private const string Mixing = "Mixing an aggregate with a path or function column";
    private const string BareObject = "bare object";
    private const string AbstractType = "abstract RM type";

    // The EHRbase 2.39.0 error messages that categorize the newer HTTP 400 probes.
    private const string DeprecatedTop = "Deprecated keyword 'TOP' not implemented";
    private const string TemplateIdOperators = "only support =,!= and MATCHES";
    private const string VersionPredicate = "Only VERSION queries without predicate or on LATEST_VERSION supported";

    // EHR_STATUS scalars are lowered; the status as a whole and its archetyped other_details are not.
    private const string StatusOutsideScalars = "EHR_STATUS";

    /// <summary>Gets every case.</summary>
    public static IReadOnlyList<OracleCase> All { get; } =
    [
        .. Refused(),
        .. Compared(),
        .. Derived(),
        .. KnownDifferences(),
        .. NotSupported(),
    ];

    /// <summary>Gets the ids, for the theory's data.</summary>
    public static TheoryData<string> Ids
    {
        get
        {
            var ids = new TheoryData<string>();
            foreach (OracleCase oracleCase in All)
            {
                ids.Add(oracleCase.Id);
            }

            return ids;
        }
    }

    /// <summary>Gets the case with <paramref name="id"/>.</summary>
    public static OracleCase Get(string id) => All.Single(c => c.Id == id);

    // EHRbase answered HTTP 400. These are probes of EHRbase's error handling or of syntax EHRbase 2.39.0 rejects
    // (functions, top, version metadata paths, ...), so they carry no result set. Ignixa's own behaviour for the same
    // syntax is covered by its parser and compiler tests, not by this oracle.
    private static OracleCase[] Refused()
    {
        string[] ids =
        [
            "agg-order-by-aggregate-probe", "comp-name-max-probe", "contains-and-not-probe", "contains-ehr-versioned-object-probe",
            "contains-element-unarchetyped-probe", "contains-folder-probe", "contains-not-probe", "contains-versioned-object-probe",
            "ehr-order-by-unselected",
            "fn-abs", "fn-ceil-floor", "fn-concat", "fn-contains", "fn-current-date-time-where", "fn-current-date-time",
            "fn-current-date", "fn-current-time-timezone", "fn-length-where", "fn-length", "fn-mod-where", "fn-position",
            "fn-round", "fn-substring",
            "matches-regex-probe", "offset-without-limit-probe", "op-add-where", "op-multiply",
            "top-backward-probe", "top-probe",
            "version-all-versions-ehr-probe", "version-all-versions-probe", "version-committer-probe", "version-lifecycle-probe",
            "version-object", "version-order-by-probe", "version-preceding-probe", "version-where-time",
            "where-angle-not-equal-probe", "where-exists-and-probe", "where-exists-probe", "where-not-exists-probe",
            "where-parameter-probe", "where-temporal-unquoted", "where-terminology-probe",
        ];
        return
        [
            .. ids.Select(id => OracleCase.Refused(id, "EHRbase 2.39.0 answered HTTP 400; the capture is an error probe, not a result.")),
            .. CategorizedRefusals(),
        ];
    }

    // Refusals whose EHRbase error is pinned, so each is a named category of EHRbase limitation rather than just "HTTP 400".
    // They are error probes only: what Ignixa does with the same syntax is covered by its parser and compiler tests.
    private static OracleCase[] CategorizedRefusals() =>
    [
        // TOP is a deprecated keyword that EHRbase 2.39.0 rejects at parse time, with or without FORWARD/BACKWARD.
        OracleCase.Refused("top-backward-magnitude-probe", "EHRbase rejects TOP ... BACKWARD at parse time and points to LIMIT.", DeprecatedTop),
        OracleCase.Refused("top-forward-desc-probe", "EHRbase rejects TOP ... FORWARD at parse time and points to LIMIT.", DeprecatedTop),

        // EHRbase supports only =, != and MATCHES on a template id.
        OracleCase.Refused("like-not-template-count-probe", "EHRbase refuses NOT ... LIKE on archetype_details/template_id/value.", TemplateIdOperators),
        OracleCase.Refused("like-template-pattern-probe", "EHRbase refuses LIKE on archetype_details/template_id/value.", TemplateIdOperators),

        // EHRbase supports VERSION only without a predicate or with LATEST_VERSION.
        OracleCase.Refused("version-all-versions-count-probe", "EHRbase refuses VERSION[ALL_VERSIONS] under COUNT.", VersionPredicate),
        OracleCase.Refused("version-all-versions-ehr-status-probe", "EHRbase refuses VERSION[ALL_VERSIONS] over EHR_STATUS.", VersionPredicate),
    ];

    // Plain comparisons. Order keys, instant columns and aliases are listed only where the capture needs them.
    private static OracleCase[] Compared() =>
    [
        // Aggregates.
        OracleCase.Compare("agg-count-distinct-magnitude"),
        OracleCase.Compare("agg-count-version"),
        OracleCase.Compare("agg-min-text-probe"),
        OracleCase.Compare("agg-ordinal-all"),
        OracleCase.Compare("agg-over-no-rows"),
        OracleCase.Compare("agg-proportion"),
        OracleCase.Compare("comp-count"),
        OracleCase.Compare("comp-count-distinct-name"),
        OracleCase.Compare("comp-count-star"),
        OracleCase.Compare("comp-start-time-min-max", instants: [0, 1]),
        OracleCase.Compare("ehr-count"),
        OracleCase.Compare("ehr-observation-ehr-count"),
        OracleCase.Compare("like-case"),
        OracleCase.Compare("like-exact"),
        OracleCase.Compare("like-percent-literal"),
        OracleCase.Compare("matches-template-ids"),
        OracleCase.Compare("where-not-equal-op"),

        // Composition paths.
        OracleCase.Compare("comp-composer-distinct"),
        OracleCase.Compare("comp-distinct-name-template"),
        OracleCase.Compare("comp-distinct-names"),
        OracleCase.Compare("comp-distinct-start-desc", instants: [0]),
        OracleCase.Compare("comp-end-time-null"),
        OracleCase.Compare("comp-header"),
        OracleCase.Compare("comp-names-start", instants: [1]),
        OracleCase.Compare("comp-template-where"),
        OracleCase.Compare("comp-uid-old-version"),
        OracleCase.Compare("comp-uid-where"),

        // CONTAINS.
        OracleCase.Compare("contains-action", orderKeys: [0]),
        OracleCase.Compare("contains-admin", orderKeys: [0]),
        OracleCase.Compare("contains-and-empty"),
        OracleCase.Compare("contains-eval", orderKeys: [0]),
        OracleCase.Compare("contains-obs"),
        OracleCase.Compare("contains-observation-times", instants: [0, 1]),
        OracleCase.Compare("contains-or-nested-and"),
        OracleCase.Compare("contains-or"),
        OracleCase.Compare("contains-section-empty"),

        // EHR.
        OracleCase.Compare("ehr-predicate-by-id"),
        OracleCase.Compare("ehr-system-id", instants: [2]),
        OracleCase.Compare("ehr-where-id"),

        // EHR_STATUS: the current status under EHR or as the FROM type, and a version's own status under VERSION.
        OracleCase.Compare("comp-uid-for-ehr"),
        OracleCase.Compare("contains-ehr-and-or"),
        OracleCase.Compare("contains-ehr-and"),
        OracleCase.Compare("contains-nested-where"),
        OracleCase.Compare("ehr-empty-subject"),
        OracleCase.Compare("ehr-status-fields"),
        OracleCase.Compare("ehr-status-subject-matches"),
        OracleCase.Compare("ehr-subjects"),
        OracleCase.Compare("ehr-time-created-order", instants: [1]),
        OracleCase.Compare("limit-subjects"),
        OracleCase.Compare("select-date-literals"),
        OracleCase.Compare("select-null-literals"),
        OracleCase.Compare("select-null-only"),
        OracleCase.Compare("version-ehr-status"),
        OracleCase.Compare("where-boolean-false"),
        OracleCase.Compare("where-boolean"),

        // LIKE and MATCHES.
        OracleCase.Compare("like-multi-wildcard"),
        OracleCase.Compare("like-on-element-text"),
        OracleCase.Compare("like-single-char"),
        OracleCase.Compare("matches-integers"),
        OracleCase.Compare("matches-not"),
        OracleCase.Compare("matches-reals"),
        OracleCase.Compare("matches-strings"),

        // Whole values (objects).
        OracleCase.Compare("comp-composer-object"),
        OracleCase.Compare("comp-context-object"),
        OracleCase.Compare("comp-feeder-audit-null"),
        OracleCase.Compare("select-dv-ordinal-object"),
        OracleCase.Compare("select-dv-proportion-object"),
        OracleCase.Compare("select-dv-quantity-object"),
        OracleCase.Compare("where-and-range"),

        // Paging.
        OracleCase.Compare("limit-desc"),
        OracleCase.Compare("limit-distinct"),
        OracleCase.Compare("limit-multi-order", instants: [0]),
        OracleCase.Compare("limit-offset-beyond"),
        OracleCase.Compare("limit-offset"),
        OracleCase.Compare("limit-page-1"),
        OracleCase.Compare("limit-page-3"),
        OracleCase.Compare("limit-page-last"),

        // Aliases keep their names: the one place a column name is a shared contract.
        OracleCase.Compare("select-literal-alias", columnNames: ["tag", "name"]),

        // VERSION.
        OracleCase.Compare("version-commit-audit"),
        OracleCase.Compare("version-latest-eval", instants: [1]),
        OracleCase.Compare("version-latest-predicate"),
        OracleCase.Compare("version-updated-record", instants: [1, 4]),

        // WHERE.
        OracleCase.Compare("where-and-or-precedence", orderKeys: [1], instants: [1]),
        OracleCase.Compare("where-integer-vs-real-numerator"),
        OracleCase.Compare("where-not-and-or"),
        OracleCase.Compare("where-not-equals"),
        OracleCase.Compare("where-not-like"),
        OracleCase.Compare("where-numeric-gt"),
        OracleCase.Compare("where-or-without-parens"),
        OracleCase.Compare("where-or"),
        OracleCase.Compare("where-ordinal-equals"),
        OracleCase.Compare("where-parameter-bound"),
        OracleCase.Compare("where-real-equals"),
        OracleCase.Compare("where-temporal-gt", instants: [1]),
        OracleCase.Compare("where-temporal-range", instants: [0]),
        OracleCase.Compare("where-text-equals"),
        OracleCase.Compare("where-text-no-match"),

        // Corpus extension (31 captures, six of them refusals above): DV_QUANTITY magnitude aggregates and paging, metadata
        // and EHR_STATUS scalar filters, NOT with MATCHES and LIKE, typed literals, and VERSION over EHR_STATUS. The
        // capture's own query is compared with its literal rows; whether each matches is decided only by running it.
        OracleCase.Compare("agg-magnitude-count-min-max"),
        OracleCase.Compare("agg-magnitude-one-ehr"),
        OracleCase.Compare("agg-magnitude-real-range"),
        OracleCase.Compare("agg-magnitude-sum-filtered"),
        OracleCase.Compare("comp-distinct-composer-prefix-page"),
        OracleCase.Compare("comp-metadata-codes-distinct"),
        OracleCase.Compare("comp-metadata-mixed-predicate"),
        OracleCase.Compare("comp-min-max-ordinal-exclusion"),
        OracleCase.Compare("comp-temporal-aggregate-for-composer", instants: [0, 1]),
        OracleCase.Compare("ehr-id-not-equal-count"),
        OracleCase.Compare("ehr-status-distinct-scalars"),
        OracleCase.Compare("ehr-status-not-matches-count"),
        OracleCase.Compare("ehr-status-scalar-filter"),
        OracleCase.Compare("eval-count-distinct-ehrs-by-units"),
        OracleCase.Compare("like-name-suffix-and-not"),
        OracleCase.Compare("like-observation-text-not"),
        OracleCase.Compare("matches-not-template"),
        OracleCase.Compare("order-magnitude-desc-limit"),
        OracleCase.Compare("order-magnitude-desc-offset"),
        OracleCase.Compare("order-template-desc-name-asc"),

        // Column 4 is a date-time literal: the capture renders it in the server zone, not as written, so it is compared as an instant.
        OracleCase.Compare("select-typed-literals-with-path", instants: [4]),

        // Column 2 is the version's commit time.
        OracleCase.Compare("version-ehr-status-audit", instants: [2]),
        OracleCase.Compare("version-latest-ehr-status-count"),
        OracleCase.Compare("where-datetime-same-offset"),
        OracleCase.Compare("where-integer-ordinal-distinct"),
    ];

    // A shared result that the capture reaches through syntax Ignixa does not support. The test also asserts the capture's
    // own query is refused, so a derivation cannot silently outlive the gap.
    private static OracleCase[] Derived() =>
    [
        OracleCase.Derived(
            "select-negative-literals",
            "The parser refuses exponent notation, so 1.5E2 is written out as 150.0; the query is otherwise the capture's.",
            "SELECT -1, -2.5, 150.0 FROM EHR e WHERE e/ehr_status/subject/external_ref/id/value = '11111111-1111-1111-1111-111111111111'"),
    ];

    private static OracleCase[] KnownDifferences() =>
    [
        OracleCase.KnownDifference(
            "select-literals-limit",
            "EHRbase 2.39.0 ignores LIMIT 1 here and returns one row per EHR (10); Ignixa applies LIMIT to the row stream.",
            """[[null,1,"x",true,2.5]]"""),
        OracleCase.KnownDifference(
            "select-dv-duration-object",
            "EHRbase canonicalizes a stored DV_DURATION (PT60M is returned as PT1H); Ignixa returns the stored text. The other seven rows agree.",
            """[[{"_type":"DV_DURATION","value":"PT30M"}],[{"_type":"DV_DURATION","value":"PT30M"}],[{"_type":"DV_DURATION","value":"PT30M"}],[{"_type":"DV_DURATION","value":"PT40M"}],[{"_type":"DV_DURATION","value":"PT40M"}],[{"_type":"DV_DURATION","value":"PT50M"}],[{"_type":"DV_DURATION","value":"PT50M"}],[{"_type":"DV_DURATION","value":"PT60M"}],[{"_type":"DV_DURATION","value":"PT60M"}]]"""),
        OracleCase.KnownDifference(
            "where-duration-string-compare",
            "EHRbase canonicalizes stored DV_DURATION text (PT60M is returned as PT1H) and compares that text lexically, so 'PT1H' > 'PT45M' is false "
            + "and the 60-minute value is lost; Ignixa returns the stored text and PT60M is longer than PT45M, so the two PT60M rows match as well.",
            """[["PT50M"],["PT50M"],["PT60M"],["PT60M"]]"""),
        OracleCase.KnownDifference(
            "where-temporal-utc-equivalent",
            "EHRbase compares date-time text lexically, so a Z literal never equals a stored -03:00 value; Ignixa compares "
            + "instants, so the three A_Minimal compositions started at 2021-10-16T10:16:16.166-03:00 (13:16:16.166Z) match.",
            """[["A_Minimal","2021-10-16T10:16:16.166-03:00"],["A_Minimal","2021-10-16T10:16:16.166-03:00"],["A_Minimal","2021-10-16T10:16:16.166-03:00"]]"""),
    ];

    // Ignixa refuses these. The fragment pins the reason, so a query moving from unsupported to supported (or to a different
    // refusal) fails here and has to be moved to Compared deliberately.
    private static OracleCase[] NotSupported() =>
    [
        OracleCase.NotSupported("agg-avg-duration-probe", "EHRbase answers NULL; Ignixa refuses an AVG over a path that also holds non-numeric values.", "AVG is only defined over numbers"),
        OracleCase.NotSupported("agg-avg-sum-quantity", "EHRbase rounds the mean to a double (80.0333...); Ignixa computes it exactly, refuses a mean with more than 18 decimal places and never rounds it.", "the exact mean has more than 18 decimal places"),

        // An aggregate next to a path column needs GROUP BY semantics Ignixa does not implement.
        OracleCase.NotSupported("agg-grouped-by-subject", "Aggregate beside an e/ehr_status path column.", Mixing),
        OracleCase.NotSupported("agg-grouped-by-unit", "Aggregate beside a path column.", Mixing),
        OracleCase.NotSupported("agg-max-start-per-template", "Aggregate beside a path column.", Mixing),
        OracleCase.NotSupported("comp-name-counts", "Aggregate beside a path column.", Mixing),
        OracleCase.NotSupported("comp-template-counts", "Aggregate beside a path column.", Mixing),
        OracleCase.NotSupported("contains-entry-generic", "ENTRY is abstract and the aggregate sits beside a path column; either refusal applies.", AbstractType, Mixing),
        OracleCase.NotSupported("ehr-composition-counts", "Aggregate beside an e/ehr_status path column.", Mixing),
        OracleCase.NotSupported("ehr-status-modifiable-count", "Aggregate beside an e/ehr_status path column.", Mixing),
        OracleCase.NotSupported("limit-aggregate-grouped", "Aggregate beside a path column.", Mixing),
        OracleCase.NotSupported("version-count-per-template", "Aggregate beside a path column.", Mixing),

        // Selecting a whole node or a repeated/locatable attribute is a bare object Ignixa does not return.
        OracleCase.NotSupported("comp-participations", "Repeated attribute selected whole.", BareObject),
        OracleCase.NotSupported("comp-unknown-archetype", "Whole node selected.", BareObject),
        OracleCase.NotSupported("comp-whole", "Whole COMPOSITION selected.", BareObject),
        OracleCase.NotSupported("contains-cluster-empty", "Whole node selected.", BareObject),
        OracleCase.NotSupported("contains-observation-object", "Whole OBSERVATION selected.", BareObject),

        OracleCase.NotSupported("contains-care-entry", "CARE_ENTRY is abstract; Ignixa requires a concrete RM type.", AbstractType),
        OracleCase.NotSupported("contains-event-type", "EVENT is abstract; Ignixa requires a concrete RM type.", AbstractType),

        // Syntax and values the AQL parser or compiler deliberately refuses rather than approximates.
        OracleCase.NotSupported("limit-zero", "LIMIT 0 is refused by the parser (a limit is at least 1); EHRbase answers an empty result.", "LIMIT takes an integer of at least 1"),
        OracleCase.NotSupported("comp-archetype-predicate-name", "A FROM class predicate with a name constraint is refused by the parser.", "A FROM class supports only an archetype id or parameter predicate"),
        OracleCase.NotSupported("contains-element-node", "A CONTAINS class predicate on a node id alone is refused by the parser.", "A FROM class supports only an archetype id or parameter predicate"),
        OracleCase.NotSupported("contains-instruction", "ORDER BY over DV_DURATION is refused: a relative value has no chronological order to apply exactly.", "ORDER BY and MIN/MAX over DV_DATE, DV_TIME and DV_DURATION values are not supported"),
        OracleCase.NotSupported("where-temporal-date-only", "A date-only literal is refused: a date has no instant to compare.", "a date has no instant to compare"),

        // EHR_STATUS scalars are lowered; the status object and its archetyped other_details are not.
        OracleCase.NotSupported("ehr-status-object", "e/ehr_status selected whole.", StatusOutsideScalars),
        OracleCase.NotSupported("ehr-status-other-details", "s/other_details is an archetyped structure, not an EHR_STATUS scalar.", StatusOutsideScalars),
    ];
}
