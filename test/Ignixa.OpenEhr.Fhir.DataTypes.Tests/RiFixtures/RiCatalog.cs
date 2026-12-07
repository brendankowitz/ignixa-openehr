// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests.RiFixtures;

/// <summary>
/// The static half of the RI golden runner: which vendored mapping folders this converter implements, which it
/// deliberately does not, the fidelity the RI (048cb61) produces for every fixture pair in each direction, the
/// cases the newer IG (f2e891a) decides differently, and every value difference a case is expected to show.
/// The dynamic half (which directions a pair claims, and the fixture bytes) is read from
/// <c>vendor/hl7-openehr-datatype-ri/fixtures</c> at test time, so the two cannot drift silently: the inventory
/// test fails when a folder, pair or sidecar is not accounted for here.
/// </summary>
internal static class RiCatalog
{
    /// <summary>Vendored fixture counts, measured at RI 048cb61: 71 pairs (142 files) plus 32 pairing sidecars.</summary>
    public const int MappingFolders = 25;

    public const int Pairs = 71;

    public const int PairingSidecars = 32;

    public const int FixtureFiles = 174;

    /// <summary>
    /// In-scope directions the pairing sidecar leaves unclaimed that still yield a value (expected fidelity not
    /// unmapped, not a reader rejection). Each is pinned in <see cref="ExpectedDifferences"/>.
    /// </summary>
    public const int UnclaimedValueDirections = 27;

    /// <summary>The mapping folders the converter implements, keyed by RI mapping id.</summary>
    public static IReadOnlyDictionary<string, RiMapping> InScope { get; } = new RiMapping[]
    {
        new("code-phrase-to-coding", "CODE_PHRASE", "Coding", false),
        new("dv-boolean-to-boolean", "DV_BOOLEAN", "boolean", false),
        new("dv-coded-text-to-codeable-concept", "DV_CODED_TEXT", "CodeableConcept", false),
        new("dv-count-to-count", "DV_COUNT", "Count", false),
        new("dv-date-time-to-date-time", "DV_DATE_TIME", "dateTime", false),
        new("dv-date-to-date", "DV_DATE", "date", false),
        new("dv-duration-to-duration", "DV_DURATION", "Duration", false),
        new("dv-identifier-to-identifier", "DV_IDENTIFIER", "Identifier", false),
        new("dv-interval-to-range", "DV_INTERVAL<DV_QUANTITY>", "Range", false),
        new("dv-multimedia-to-attachment", "DV_MULTIMEDIA", "Attachment", false),
        new("dv-parsable-to-string", "DV_PARSABLE", "string", true),
        new("dv-proportion-to-ratio", "DV_PROPORTION", "Ratio", false),
        new("dv-quantity-to-money", "DV_QUANTITY", "Money", false),
        new("dv-quantity-to-quantity", "DV_QUANTITY", "Quantity", false),
        new("dv-quantity-to-simple-quantity", "DV_QUANTITY", "SimpleQuantity", false),
        new("dv-text-to-string", "DV_TEXT", "string", true),
        new("dv-time-to-time", "DV_TIME", "time", true),
        new("dv-uri-to-uri", "DV_URI", "uri", false),
        new("integer-to-integer", "Integer", "integer", false),
        new("null-flavour-to-data-absent-reason", "NULL_FLAVOUR", "CodeableConcept", false),
        new("term-mapping-to-coding", "TERM_MAPPING", "Coding", false),
    }.ToDictionary(m => m.Id, StringComparer.Ordinal);

    /// <summary>
    /// The vendored mapping folders this converter does not implement, and why. Their fixtures are vendored and
    /// inventoried, and the runner asserts the converter reports them unmapped rather than producing anything.
    /// </summary>
    public static IReadOnlyDictionary<string, string> OutOfScope { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["dv-state-to-codeable-concept"] = "DV_STATE is not in the C-DT@1 assignment; the converter has no DV_STATE dispatch.",
        ["integer64-to-integer64"] = "FHIR integer64 is R5-only and Integer64 is not in the C-DT@1 assignment.",
        ["link-to-reference"] = "LINK is a LOCATABLE support class, not a data value; the C-DT@1 assignment covers DV_* data values only.",
        ["real-to-decimal"] = "RM Real/Double to FHIR decimal is not in the C-DT@1 assignment (decimal appears only inside the families' own types).",
    };

    /// <summary>
    /// The fidelity the RI produces for each pair as (toFhir, toOpenehr), read from the RI converters at 048cb61
    /// (lossless: a value and no issues; lossy: a value and issues; unmapped: no value). This is asserted for every
    /// direction, claimed or not, unless <see cref="IgSupersessions"/> records that the newer IG decides otherwise.
    /// </summary>
    public static IReadOnlyDictionary<string, (Fidelity ToFhir, Fidelity ToOpenEhr)> RiFidelity { get; } = new Dictionary<string, (Fidelity, Fidelity)>(StringComparer.Ordinal)
    {
        ["code-phrase-to-coding/01-snomed-concept"] = (Fidelity.Lossless, Fidelity.Lossless),
        ["code-phrase-to-coding/02-versioned-system"] = (Fidelity.Lossless, Fidelity.Lossy),
        ["code-phrase-to-coding/03-no-system"] = (Fidelity.Lossless, Fidelity.Lossy),
        ["code-phrase-to-coding/04-whitespace-code"] = (Fidelity.Unmapped, Fidelity.Lossless),
        ["dv-boolean-to-boolean/01-smoker"] = (Fidelity.Lossless, Fidelity.Lossless),
        ["dv-boolean-to-boolean/02-false"] = (Fidelity.Lossless, Fidelity.Lossless),
        ["dv-coded-text-to-codeable-concept/01-simple-concept"] = (Fidelity.Lossless, Fidelity.Lossless),
        ["dv-coded-text-to-codeable-concept/02-with-term-mappings"] = (Fidelity.Lossy, Fidelity.Lossy),
        ["dv-coded-text-to-codeable-concept/03-user-selected"] = (Fidelity.Lossy, Fidelity.Lossy),
        ["dv-coded-text-to-codeable-concept/04-versioned-coding"] = (Fidelity.Lossless, Fidelity.Lossy),
        ["dv-count-to-count/01-pregnancies"] = (Fidelity.Lossless, Fidelity.Lossy),
        ["dv-count-to-count/02-with-comparator"] = (Fidelity.Lossless, Fidelity.Lossy),
        ["dv-date-time-to-date-time/01-observation-time"] = (Fidelity.Lossless, Fidelity.Lossless),
        ["dv-date-time-to-date-time/02-with-accuracy"] = (Fidelity.Lossy, Fidelity.Lossless),
        ["dv-date-time-to-date-time/03-minute-precision"] = (Fidelity.Lossy, Fidelity.Lossless),
        ["dv-date-time-to-date-time/04-no-offset"] = (Fidelity.Unmapped, Fidelity.Lossless),
        ["dv-date-time-to-date-time/05-hour-precision"] = (Fidelity.Unmapped, Fidelity.Lossless),
        ["dv-date-to-date/01-birth-date"] = (Fidelity.Lossless, Fidelity.Lossless),
        ["dv-date-to-date/02-partial-date"] = (Fidelity.Lossless, Fidelity.Lossless),
        ["dv-duration-to-duration/01-six-months"] = (Fidelity.Lossless, Fidelity.Lossy),
        ["dv-duration-to-duration/02-multi-component"] = (Fidelity.Unmapped, Fidelity.Lossy),
        ["dv-duration-to-duration/03-negative"] = (Fidelity.Lossless, Fidelity.Lossy),
        ["dv-duration-to-duration/04-milliseconds"] = (Fidelity.Lossless, Fidelity.Lossy),
        ["dv-identifier-to-identifier/01-medical-record-number"] = (Fidelity.Lossless, Fidelity.Lossy),
        ["dv-identifier-to-identifier/02-plain-issuer"] = (Fidelity.Lossless, Fidelity.Lossless),
        ["dv-interval-to-range/01-reference-range"] = (Fidelity.Lossy, Fidelity.Lossless),
        ["dv-interval-to-range/02-upper-unbounded"] = (Fidelity.Lossless, Fidelity.Lossless),
        ["dv-multimedia-to-attachment/01-chest-xray"] = (Fidelity.Lossless, Fidelity.Lossless),
        ["dv-multimedia-to-attachment/02-gaps"] = (Fidelity.Lossy, Fidelity.Lossy),
        ["dv-multimedia-to-attachment/03-oversize"] = (Fidelity.Lossless, Fidelity.Unmapped),
        ["dv-multimedia-to-attachment/04-media-details"] = (Fidelity.Lossy, Fidelity.Lossy),
        ["dv-multimedia-to-attachment/05-language-region-subtag"] = (Fidelity.Lossy, Fidelity.Lossy),
        ["dv-multimedia-to-attachment/06-language-outside-code-set"] = (Fidelity.Lossless, Fidelity.Lossy),
        ["dv-parsable-to-string/01-hgvs"] = (Fidelity.Lossy, Fidelity.Unmapped),
        ["dv-proportion-to-ratio/01-percent"] = (Fidelity.Lossy, Fidelity.Unmapped),
        ["dv-proportion-to-ratio/02-with-units"] = (Fidelity.Lossy, Fidelity.Unmapped),
        ["dv-quantity-to-money/01-consultation-fee"] = (Fidelity.Lossy, Fidelity.Lossless),
        ["dv-quantity-to-quantity/01-body-weight"] = (Fidelity.Lossless, Fidelity.Lossless),
        ["dv-quantity-to-quantity/02-comparator-and-accuracy"] = (Fidelity.Lossless, Fidelity.Lossless),
        ["dv-quantity-to-quantity/03-approximate-and-percent-accuracy"] = (Fidelity.Lossy, Fidelity.Lossless),
        ["dv-quantity-to-quantity/04-comparator-ad"] = (Fidelity.Lossless, Fidelity.Lossy),
        ["dv-quantity-to-quantity/05-percent-unit-accuracy"] = (Fidelity.Lossy, Fidelity.Lossy),
        ["dv-quantity-to-simple-quantity/01-dose"] = (Fidelity.Lossless, Fidelity.Lossless),
        ["dv-quantity-to-simple-quantity/02-modelling-error"] = (Fidelity.Lossy, Fidelity.Lossless),
        ["dv-state-to-codeable-concept/01-completed"] = (Fidelity.Lossy, Fidelity.Lossless),
        ["dv-state-to-codeable-concept/02-versioned-and-user-selected"] = (Fidelity.Lossy, Fidelity.Lossy),
        ["dv-text-to-string/01-plain-note"] = (Fidelity.Lossless, Fidelity.Lossless),
        ["dv-text-to-string/02-markdown-with-language"] = (Fidelity.Lossy, Fidelity.Lossless),
        ["dv-text-to-string/03-encoded-and-linked"] = (Fidelity.Lossy, Fidelity.Lossless),
        ["dv-text-to-string/04-language-region-subtag"] = (Fidelity.Lossy, Fidelity.Lossy),
        ["dv-text-to-string/05-language-outside-code-set"] = (Fidelity.Lossless, Fidelity.Lossy),
        ["dv-text-to-string/06-rendering-xhtml"] = (Fidelity.Lossless, Fidelity.Lossy),
        ["dv-time-to-time/01-collection-time"] = (Fidelity.Lossy, Fidelity.Lossless),
        ["dv-time-to-time/02-high-precision"] = (Fidelity.Lossless, Fidelity.Lossy),
        ["dv-time-to-time/03-minute-precision"] = (Fidelity.Lossy, Fidelity.Lossless),
        ["dv-time-to-time/04-hour-precision"] = (Fidelity.Lossy, Fidelity.Lossless),
        ["dv-uri-to-uri/01-web-address"] = (Fidelity.Lossless, Fidelity.Lossy),
        ["dv-uri-to-uri/02-ehr-uri"] = (Fidelity.Lossless, Fidelity.Lossless),
        ["integer-to-integer/01-count"] = (Fidelity.Lossless, Fidelity.Lossless),
        ["integer64-to-integer64/01-in-range"] = (Fidelity.Lossless, Fidelity.Lossless),
        ["integer64-to-integer64/02-beyond-32-bit"] = (Fidelity.Unmapped, Fidelity.Lossless),
        ["integer64-to-integer64/03-int32-max"] = (Fidelity.Lossless, Fidelity.Lossless),
        ["integer64-to-integer64/04-int32-min"] = (Fidelity.Lossless, Fidelity.Lossless),
        ["link-to-reference/01-problem-link"] = (Fidelity.Lossy, Fidelity.Unmapped),
        ["null-flavour-to-data-absent-reason/01-masked"] = (Fidelity.Lossy, Fidelity.Lossy),
        ["null-flavour-to-data-absent-reason/02-no-information"] = (Fidelity.Lossy, Fidelity.Lossy),
        ["null-flavour-to-data-absent-reason/03-asked-unknown"] = (Fidelity.Lossy, Fidelity.Lossy),
        ["real-to-decimal/01-magnitude"] = (Fidelity.Lossless, Fidelity.Lossy),
        ["term-mapping-to-coding/01-icd10-equivalent"] = (Fidelity.Lossy, Fidelity.Lossy),
        ["term-mapping-to-coding/02-with-purpose"] = (Fidelity.Lossy, Fidelity.Lossy),
        ["term-mapping-to-coding/03-versioned-target"] = (Fidelity.Lossy, Fidelity.Lossy),
    };

    /// <summary>
    /// The cases where the IG at f2e891a supersedes what the RI at 048cb61 produces, keyed by
    /// <c>mapping/stem/direction</c>. The runner asserts the IG-defined value and fidelity instead of the RI's.
    /// </summary>
    public static IReadOnlyDictionary<string, IgSupersession> IgSupersessions { get; } = new Dictionary<string, IgSupersession>(StringComparer.Ordinal)
    {
        // IG f2e891a replaced the unmapped row dv-duration-units, which the RI 048cb61 reports at Duration.code for
        // every incoming Duration, with the settled lossless/lossless row DV_DURATION.value[designator] ↔
        // Duration.code: the UCUM code is folded back into the ISO 8601 designator. 04-milliseconds stays lossy
        // through Duration.value[ms], as the RI says, and is not superseded.
        ["dv-duration-to-duration/01-six-months/ToOpenEhr"] = new(
            "row-dv-duration-to-duration--dv-duration-value-designator",
            "Duration.code folds back into the ISO 8601 designator (lossless/lossless, settled); the RI reports it under the removed dv-duration-units row.",
            Fidelity.Lossless,
            ExpectedJson: null,
            IssuePaths: []),
        ["dv-duration-to-duration/02-multi-component/ToOpenEhr"] = new(
            "row-dv-duration-to-duration--dv-duration-value-designator",
            "As 01-six-months. The direction stays unclaimed by the pairing sidecar: 18 mo reads back as P18M, not the partner's multi-component P1Y6M, and that exact value is pinned in ExpectedDifferences.",
            Fidelity.Lossless,
            ExpectedJson: null,
            IssuePaths: []),
        ["dv-duration-to-duration/03-negative/ToOpenEhr"] = new(
            "row-dv-duration-to-duration--dv-duration-value-designator",
            "As 01-six-months.",
            Fidelity.Lossless,
            ExpectedJson: null,
            IssuePaths: []),

        // IG f2e891a added the not-decompressible sub-case: inline data that does not decompress as the stated
        // algorithm produces nothing. The fixture states gzip over data that is a bare PNG signature, not a gzip
        // stream. The same revision also made integrity_check_algorithm, thumbnail and charset lossless, so the RI's
        // lossy value with those four drops no longer describes the IG.
        ["dv-multimedia-to-attachment/02-gaps/ToFhir"] = new(
            "row-dv-multimedia-to-attachment--dv-multimedia-compression-algorithm-not-decompressible",
            "compression_algorithm gzip over data that is not a gzip stream: the IG says nothing is produced.",
            Fidelity.Unmapped,
            ExpectedJson: null,
            IssuePaths: ["DV_MULTIMEDIA.compression_algorithm[not-decompressible]"]),

        // IG f2e891a: DV_QUANTITY.units_system ↔ Money.currency is lossless/lossless. Money has no system element,
        // but currency's required binding entails ISO 4217 and reading Money supplies the same constant back. The
        // RI 048cb61 warns that the constant is not carried.
        ["dv-quantity-to-money/01-consultation-fee/ToFhir"] = new(
            "row-dv-quantity-to-money--dv-quantity-money-units-system",
            "An ISO 4217 units_system is carried by currency's required binding and supplied back on read; the RI's warning no longer describes the IG.",
            Fidelity.Lossless,
            ExpectedJson: null,
            IssuePaths: []),

        // IG f2e891a: DV_URI.value ↔ uri is lossless/lossless. The RI 048cb61 reports every non-ehr: uri at
        // Reference.reference ("cannot be turned into an ehr: URI"), a drop of the IG 361566d DV_EHR_URI.value row
        // (lossless, lossy); f2e891a retargeted that row to uri, lossless/lossless, so the drop no longer exists.
        ["dv-uri-to-uri/01-web-address/ToOpenEhr"] = new(
            "row-dv-uri-to-uri--dv-uri-value",
            "A FHIR uri reads back as DV_URI.value directly; the DV_EHR_URI drop the RI reports was removed by the IG.",
            Fidelity.Lossless,
            ExpectedJson: null,
            IssuePaths: []),

        // IG f2e891a replaced the row ELEMENT.null_flavour ↔ Element.extension[iso21090-nullFlavor] (unmapped/lossy),
        // whose drops the RI 048cb61 reports on every conversion, with a FHIR-only inventory row: no openEHR value
        // produces the v3 extension, and an incoming one is reported as not consumed. These fixtures carry no v3
        // extension, so the only loss left is the code collapse the code_string row reports (02 toFhir, 03 toOpenEhr),
        // which stays lossy as the RI says.
        ["null-flavour-to-data-absent-reason/01-masked/ToFhir"] = new(
            "row-null-flavour-to-data-absent-reason--fhir-iso21090-nullflavor",
            "272 masked ↔ masked is exact and no row now reports ELEMENT.null_flavour for the v3 extension.",
            Fidelity.Lossless,
            ExpectedJson: null,
            IssuePaths: []),
        ["null-flavour-to-data-absent-reason/01-masked/ToOpenEhr"] = new(
            "row-null-flavour-to-data-absent-reason--fhir-iso21090-nullflavor",
            "No v3 extension arrives, so none is reported as not consumed; masked ↔ 272 is exact.",
            Fidelity.Lossless,
            ExpectedJson: null,
            IssuePaths: []),
        ["null-flavour-to-data-absent-reason/02-no-information/ToOpenEhr"] = new(
            "row-null-flavour-to-data-absent-reason--fhir-iso21090-nullflavor",
            "No v3 extension arrives; unknown ↔ 253 is exact.",
            Fidelity.Lossless,
            ExpectedJson: null,
            IssuePaths: []),
        ["null-flavour-to-data-absent-reason/03-asked-unknown/ToFhir"] = new(
            "row-null-flavour-to-data-absent-reason--fhir-iso21090-nullflavor",
            "253 unknown ↔ unknown is exact and no row now reports ELEMENT.null_flavour for the v3 extension.",
            Fidelity.Lossless,
            ExpectedJson: null,
            IssuePaths: []),
    };

    /// <summary>
    /// Every difference a case's produced value is expected to show against its partner fixture (or its
    /// supersession's value), keyed by <c>mapping/stem/direction</c>. A case not listed must reproduce its partner
    /// exactly. See <see cref="RiExpectedDifference"/> for how each entry is matched and what it must cite.
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<RiExpectedDifference>> ExpectedDifferences { get; } =
        new Dictionary<string, IReadOnlyList<RiExpectedDifference>>(StringComparer.Ordinal)
        {
            ["code-phrase-to-coding/02-versioned-system/ToFhir"] =
            [
                PartnerOnly("$.version", "\"2.77\"", "row-code-phrase-to-coding--fhir-coding-version", "Coding.version"),
            ],
            ["dv-date-time-to-date-time/02-with-accuracy/ToOpenEhr"] =
            [
                PartnerOnly("$.accuracy", "\"PT5M\"", "row-dv-date-time-to-date-time--dv-temporal-accuracy", "DV_DATE_TIME.accuracy"),
            ],
            ["dv-identifier-to-identifier/01-medical-record-number/ToFhir"] =
            [
                PartnerOnly("$.use", "\"usual\"", "row-dv-identifier-to-identifier--fhir-identifier-use", "Identifier.use"),
                PartnerOnly("$.period", """{"start":"2020-01-01"}""", "row-dv-identifier-to-identifier--fhir-identifier-period", "Identifier.period"),
            ],
            ["dv-interval-to-range/02-upper-unbounded/ToOpenEhr"] =
            [
                new("$.lower_included", JsonDifferenceKind.Added, expected: null, actual: "true", issuePath: null,
                    "IG f2e891a row-dv-interval-to-range--dv-interval-lower-included, → openEHR: a FHIR bound never says it is exclusive, so the flag is set to the FHIR default, inclusive. The RI fixture omits it and the RI pair gate drops DV_INTERVAL.lower_included."),
                new("$.upper_included", JsonDifferenceKind.Added, expected: null, actual: "false", issuePath: null,
                    "The upper bound is unbounded, and the RM invariant Upper_included_valid (upper_unbounded implies not upper_included) leaves false as the only value; IG f2e891a row-dv-interval-to-range--dv-interval-upper-included states no default. The RI fixture omits it and the RI pair gate drops DV_INTERVAL.upper_included."),
            ],
            ["dv-multimedia-to-attachment/02-gaps/ToOpenEhr"] =
            [
                new("$.integrity_check_algorithm.code_string", JsonDifferenceKind.Changed, "\"SHA-256\"", "\"SHA-1\"", issuePath: null,
                    "IG f2e891a row-dv-multimedia-to-attachment--dv-multimedia-integrity-check-algorithm (lossless/lossless): Attachment.hash is defined as SHA-1, so a hash read from it states SHA-1. The fixture, written for the other direction, states SHA-256 beside a 20-byte (SHA-1 sized) digest, and the RI's own output states no algorithm (pair-gate drop DV_MULTIMEDIA.integrity_check_algorithm)."),
                PartnerOnly("$.compression_algorithm", """{"_type":"CODE_PHRASE","terminology_id":{"value":"openehr"},"code_string":"gzip"}""", "row-dv-multimedia-to-attachment--dv-multimedia-compression-algorithm", "DV_MULTIMEDIA.compression_algorithm"),
                PartnerOnly("$.charset", """{"_type":"CODE_PHRASE","terminology_id":{"value":"IANA_character-sets"},"code_string":"UTF-8"}""", "row-dv-multimedia-to-attachment--dv-multimedia-charset", "DV_MULTIMEDIA.charset"),
                PartnerOnly("$.thumbnail", """{"_type":"DV_MULTIMEDIA","media_type":{"_type":"CODE_PHRASE","terminology_id":{"value":"IANA_media-types"},"code_string":"image/png"},"size":512}""", "row-dv-multimedia-to-attachment--dv-multimedia-thumbnail", "DV_MULTIMEDIA.thumbnail"),
            ],
            ["dv-multimedia-to-attachment/04-media-details/ToFhir"] =
            [
                PartnerOnly("$.creation", "\"2026-03-01T09:00:00Z\"", "row-dv-multimedia-to-attachment--fhir-attachment-creation", "Attachment.creation"),
                PartnerOnly("$.height", "1080", "row-dv-multimedia-to-attachment--fhir-attachment-height", "Attachment.height"),
                PartnerOnly("$.width", "1920", "row-dv-multimedia-to-attachment--fhir-attachment-width", "Attachment.width"),
                PartnerOnly("$.frames", "300", "row-dv-multimedia-to-attachment--fhir-attachment-frames", "Attachment.frames"),
                PartnerOnly("$.duration", "12.5", "row-dv-multimedia-to-attachment--fhir-attachment-duration", "Attachment.duration"),
                PartnerOnly("$.pages", "1", "row-dv-multimedia-to-attachment--fhir-attachment-pages", "Attachment.pages"),
            ],
            ["dv-quantity-to-simple-quantity/02-modelling-error/ToOpenEhr"] =
            [
                PartnerOnly("$.magnitude_status", "\">\"", "row-dv-quantity-to-simple-quantity--dv-quantity-simple-magnitude-status", "DV_QUANTITY.magnitude_status"),
            ],
            ["dv-text-to-string/06-rendering-xhtml/ToFhir"] =
            [
                PartnerOnly("$.extension", """[{"url":"http://hl7.org/fhir/StructureDefinition/rendering-xhtml","valueString":"<p><b>Allergy:</b> penicillin</p>"}]""", "row-dv-text-to-string--dv-text-formatting-xhtml", "string.extension[rendering-xhtml]"),
            ],
            ["term-mapping-to-coding/01-icd10-equivalent/ToOpenEhr"] = [MatchUnknown],
            ["term-mapping-to-coding/02-with-purpose/ToOpenEhr"] =
            [
                MatchUnknown,
                PartnerOnly("$.purpose", """{"_type":"DV_CODED_TEXT","value":"reimbursement","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"value":"openehr"},"code_string":"670"}}""", "row-term-mapping-to-coding--term-mapping-purpose", "TERM_MAPPING.purpose"),
            ],
            ["term-mapping-to-coding/03-versioned-target/ToOpenEhr"] = [MatchUnknown],

            // The directions the pairing sidecars leave unclaimed that still yield a value (UnclaimedValueDirections).
            // Each output is the IG row applied to this direction's source, so every difference from the partner is
            // pinned exactly; none is accepted merely for differing.
            ["code-phrase-to-coding/03-no-system/ToFhir"] =
            [
                new("$.system", JsonDifferenceKind.Added, expected: null, actual: "\"unknown\"", issuePath: null,
                    Unclaimed("row-code-phrase-to-coding--code-phrase-terminology-id", "terminology_id is carried verbatim, so terminology_id unknown becomes system unknown. Sidecar: terminology_id is mandatory, so no CODE_PHRASE can produce a Coding with no system.")),
            ],
            ["code-phrase-to-coding/04-whitespace-code/ToOpenEhr"] =
            [
                new("$.code_string", JsonDifferenceKind.Changed, "\" PROC  123 \"", "\"PROC 123\"", issuePath: null,
                    Unclaimed("row-code-phrase-to-coding--code-phrase-code-string", "a FHIR code is carried verbatim, so the legal code PROC 123 is the code_string. Sidecar: the FHIR side is the nearest legal form, which reads back as a different code_string (row code-phrase-code-string-whitespace).")),
            ],
            ["dv-coded-text-to-codeable-concept/02-with-term-mappings/ToOpenEhr"] =
            [
                new("$.mappings[0].match", JsonDifferenceKind.Changed, "\"=\"", "\"?\"", issuePath: "TERM_MAPPING.match",
                    Unclaimed("row-term-mapping-to-coding--term-mapping-match", "a Coding carries no degree of equivalence, so the additional coding's mapping is written ? and the drop reported.")),
                new("$.mappings[0].purpose", JsonDifferenceKind.Missing, """{"_type":"DV_CODED_TEXT","value":"reimbursement","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"value":"openehr"},"code_string":"670"}}""", actual: null, issuePath: null,
                    Unclaimed("row-term-mapping-to-coding--term-mapping-purpose", "nothing is emitted toward FHIR, so nothing arrives back. Sidecar: TERM_MAPPING.purpose has no FHIR representation, so a CodeableConcept cannot carry it back.")),
            ],
            ["dv-coded-text-to-codeable-concept/03-user-selected/ToFhir"] =
            [
                Reordered("$.coding[0].system", "\"http://snomed.info/sct\"", "\"http://hl7.org/fhir/sid/icd-10\""),
                Reordered("$.coding[0].code", "\"271737000\"", "\"D64.9\""),
                Reordered("$.coding[0].display", "\"Anemia\"", "\"Anaemia, unspecified\""),
                Reordered("$.coding[1].system", "\"http://hl7.org/fhir/sid/icd-10\"", "\"http://snomed.info/sct\""),
                Reordered("$.coding[1].code", "\"D64.9\"", "\"271737000\""),
                Reordered("$.coding[1].display", "\"Anaemia, unspecified\"", "\"Anemia\""),
                new("$.coding[1].userSelected", JsonDifferenceKind.Missing, "true", actual: null, issuePath: "DV_CODED_TEXT.defining_code[with-mappings]",
                    Unclaimed("row-dv-coded-text-to-codeable-concept--dv-coded-text-defining-code-with-mappings", "setting userSelected would claim a user chose the code, so no coding carries it and the position-only marking is reported.")),
            ],
            ["dv-coded-text-to-codeable-concept/04-versioned-coding/ToFhir"] =
            [
                new("$.coding[0].version", JsonDifferenceKind.Missing, "\"2.77\"", actual: null, issuePath: null,
                    Unclaimed("row-code-phrase-to-coding--fhir-coding-version", "nothing is emitted toward FHIR. Sidecar: no openEHR value produces a Coding.version.")),
                new("$.coding[0].userSelected", JsonDifferenceKind.Missing, "true", actual: null, issuePath: null,
                    Unclaimed("row-dv-coded-text-to-codeable-concept--dv-coded-text-defining-code", "openEHR has no field marking which coding a user chose, and the dv-coded-text-defining-code-with-mappings row never sets userSelected outbound. Sidecar: the inbound direction holds both drops, the version and the userSelected flag.")),
            ],
            ["dv-date-time-to-date-time/03-minute-precision/ToOpenEhr"] =
            [
                new("$.value", JsonDifferenceKind.Changed, "\"2026-03-01T14:30+01:00\"", "\"2026-03-01T14:30:00+01:00\"", issuePath: null,
                    Unclaimed("row-dv-date-time-to-date-time--dv-date-time-value-minute-precision", "a completed T14:30:00 is indistinguishable from one stated in full, so the FHIR value reads back with its seconds. Sidecar: completing 14:30 to 14:30:00 is not reversible.")),
            ],
            ["dv-date-time-to-date-time/04-no-offset/ToOpenEhr"] =
            [
                new("$.value", JsonDifferenceKind.Changed, "\"2026-03-01T14:30:00\"", "\"2026-03-01T14:30:00+01:00\"", issuePath: null,
                    Unclaimed("row-dv-date-time-to-date-time--dv-date-time-value", "a dateTime carries its UTC offset directly, so the offset is read back. Sidecar: the FHIR side carries the offset that the source does not, and reading it back gives a different DV_DATE_TIME.")),
            ],
            ["dv-date-time-to-date-time/05-hour-precision/ToOpenEhr"] =
            [
                new("$.value", JsonDifferenceKind.Changed, "\"2026-03-01T14\"", "\"2026-03-01T14:00:00+01:00\"", issuePath: null,
                    Unclaimed("row-dv-date-time-to-date-time--dv-date-time-value-hour-precision", "a completed T14:00:00 is indistinguishable from one stated in full, and a dateTime carries its offset directly. Sidecar: the FHIR side carries the offset the source does not, and reading it back gives a different DV_DATE_TIME.")),
            ],
            ["dv-duration-to-duration/02-multi-component/ToOpenEhr"] =
            [
                new("$.value", JsonDifferenceKind.Changed, "\"P1Y6M\"", "\"P18M\"", issuePath: null,
                    Unclaimed("row-dv-duration-to-duration--dv-duration-value", "mo maps to P{n}M, so 18 mo is P18M. Sidecar: the nearest single-unit approximation reads back as P18M rather than P1Y6M.")),
            ],
            ["dv-duration-to-duration/04-milliseconds/ToFhir"] =
            [
                new("$.value", JsonDifferenceKind.Changed, "5", "0.005", issuePath: null,
                    Unclaimed("row-dv-duration-to-duration--fhir-duration-value-ms", "PT0.005S reads back as {value: 0.005, code: s}. Sidecar: no DV_DURATION produces a millisecond-coded Duration.")),
                new("$.code", JsonDifferenceKind.Changed, "\"ms\"", "\"s\"", issuePath: null,
                    Unclaimed("row-dv-duration-to-duration--fhir-duration-value-ms", "with no ms designator to parse, an ISO 8601 duration always reads back as seconds. Sidecar: PT0.005S reads back as 0.005 seconds rather than 5 milliseconds.")),
            ],
            ["dv-multimedia-to-attachment/03-oversize/ToFhir"] =
            [
                new("$.size", JsonDifferenceKind.Changed, "\"4294967296\"", "\"2147483647\"", issuePath: null,
                    Unclaimed("row-dv-multimedia-to-attachment--dv-multimedia-size", "the size is carried exactly, as an integer64 string. Sidecar: the openEHR side carries the largest size openEHR can express, which is a different attachment.")),
            ],
            ["dv-multimedia-to-attachment/05-language-region-subtag/ToFhir"] =
            [
                new("$.language", JsonDifferenceKind.Changed, "\"pt-BR\"", "\"pt\"", issuePath: null,
                    Unclaimed("row-dv-multimedia-to-attachment--dv-encapsulated-language", "the tag is carried alone. Sidecar: converting the openEHR side back gives Attachment.language pt, not pt-BR.")),
            ],
            ["dv-multimedia-to-attachment/06-language-outside-code-set/ToFhir"] =
            [
                new("$.language", JsonDifferenceKind.Missing, "\"gla\"", actual: null, issuePath: null,
                    Unclaimed("row-dv-multimedia-to-attachment--dv-encapsulated-language", "the source states no language, so none is emitted. Sidecar: converting the openEHR side back therefore carries no Attachment.language.")),
            ],
            ["dv-proportion-to-ratio/02-with-units/ToFhir"] =
            [
                RatioUnit("$.numerator.system", "\"http://unitsofmeasure.org\""),
                RatioUnit("$.numerator.code", "\"mg\""),
                RatioUnit("$.denominator.system", "\"http://unitsofmeasure.org\""),
                RatioUnit("$.denominator.code", "\"mL\""),
            ],
            ["dv-quantity-to-quantity/03-approximate-and-percent-accuracy/ToOpenEhr"] =
            [
                new("$.magnitude_status", JsonDifferenceKind.Missing, "\"~\"", actual: null, issuePath: null,
                    Unclaimed("row-dv-quantity-to-quantity--dv-quantity-magnitude-status-approximate", "nothing in an R5 instance carries the approximate marker back, and an absent comparator is the point value. Sidecar: magnitude_status = ~ cannot be reconstructed on the way back.")),
            ],
            ["dv-quantity-to-quantity/04-comparator-ad/ToFhir"] =
            [
                new("$.comparator", JsonDifferenceKind.Missing, "\"ad\"", actual: null, issuePath: null,
                    Unclaimed("row-dv-quantity-to-quantity--fhir-quantity-comparator-ad", "no openEHR value produces ad. Sidecar: no DV_QUANTITY can produce it.")),
            ],
            ["dv-quantity-to-quantity/05-percent-unit-accuracy/ToOpenEhr"] =
            [
                new("$.accuracy_is_percent", JsonDifferenceKind.Missing, "false", actual: null, issuePath: "Quantity.extension[quantity-accuracy][percent-unit]",
                    Unclaimed("row-dv-quantity-to-quantity--dv-quantity-accuracy-is-percent-percent-unit", "the accuracy's unit is % whichever way the flag reads. Sidecar: accuracy_is_percent is therefore left absent rather than inverted.")),
            ],
            ["dv-text-to-string/03-encoded-and-linked/ToOpenEhr"] =
            [
                new("$.formatting", JsonDifferenceKind.Missing, "\"plain_no_newlines\"", actual: null, issuePath: null,
                    Unclaimed("row-dv-text-to-string--dv-text-formatting", "FHIR has no element recording plain_no_newlines, and a plain string states no formatting. Sidecar: a plain string cannot carry them back.")),
                new("$.encoding", JsonDifferenceKind.Missing, """{"_type":"CODE_PHRASE","terminology_id":{"value":"IANA_character-sets"},"code_string":"UTF-8"}""", actual: null, issuePath: null,
                    Unclaimed("row-dv-text-to-string--dv-text-encoding", "nothing arrives; setting UTF-8 would be an inference, not a carried value. Sidecar: DV_TEXT.encoding has no FHIR home.")),
                new("$.hyperlink", JsonDifferenceKind.Missing, """{"_type":"DV_URI","value":"https://example.org/guideline"}""", actual: null, issuePath: null,
                    Unclaimed("row-dv-text-to-string--dv-text-hyperlink", "nothing arrives, and nothing should: the field is deprecated. Sidecar: the deprecated DV_TEXT.hyperlink has no FHIR home.")),
                new("$.mappings", JsonDifferenceKind.Missing, """[{"_type":"TERM_MAPPING","match":"=","target":{"_type":"CODE_PHRASE","terminology_id":{"value":"http://snomed.info/sct"},"code_string":"25064002"}}]""", actual: null, issuePath: null,
                    Unclaimed("row-dv-text-to-string--dv-text-mappings", "a plain string carries no codings, so nothing arrives.")),
            ],
            ["dv-text-to-string/04-language-region-subtag/ToFhir"] =
            [
                new("$.extension[0].valueCode", JsonDifferenceKind.Changed, "\"en-GB\"", "\"en\"", issuePath: null,
                    Unclaimed("row-dv-text-to-string--dv-text-language", "the tag is carried alone. Sidecar: converting the openEHR side back gives the tag en, not en-GB.")),
            ],
            ["dv-text-to-string/05-language-outside-code-set/ToFhir"] =
            [
                new("$.extension", JsonDifferenceKind.Missing, """[{"url":"http://hl7.org/fhir/StructureDefinition/language","valueCode":"gla"}]""", actual: null, issuePath: null,
                    Unclaimed("row-dv-text-to-string--dv-text-language", "the source states no language, so no extension is emitted. Sidecar: converting the openEHR side back therefore carries no language extension.")),
            ],
            ["dv-time-to-time/01-collection-time/ToOpenEhr"] =
            [
                new("$.value", JsonDifferenceKind.Changed, "\"14:30:00+01:00\"", "\"14:30:00\"", issuePath: null,
                    Unclaimed("row-dv-time-to-time--dv-time-timezone", "an incoming FHIR time states no offset. Sidecar: reading the FHIR value back gives a DV_TIME with no offset.")),
            ],
            ["dv-time-to-time/02-high-precision/ToFhir"] =
            [
                new("$.value", JsonDifferenceKind.Changed, "\"14:30:00.123456789\"", "\"14:30:00.123\"", issuePath: null,
                    Unclaimed("row-dv-time-to-time--dv-time-value", "the time is carried exactly toward FHIR, and openEHR holds at most three fractional digits. Sidecar: a DV_TIME cannot produce the nine-digit FHIR value.")),
            ],
            ["dv-time-to-time/03-minute-precision/ToOpenEhr"] =
            [
                new("$.value", JsonDifferenceKind.Changed, "\"14:30\"", "\"14:30:00\"", issuePath: null,
                    Unclaimed("row-dv-time-to-time--dv-time-value-minute-precision", "a completed 14:30:00 is indistinguishable from one stated in full. Sidecar: reading it back gives 14:30:00, not 14:30.")),
            ],
            ["dv-time-to-time/04-hour-precision/ToOpenEhr"] =
            [
                new("$.value", JsonDifferenceKind.Changed, "\"14\"", "\"14:00:00\"", issuePath: null,
                    Unclaimed("row-dv-time-to-time--dv-time-value-hour-precision", "a completed 14:00:00 is indistinguishable from one stated in full. Sidecar: reading it back gives 14:00:00, not 14.")),
            ],
            ["null-flavour-to-data-absent-reason/02-no-information/ToOpenEhr"] =
            [
                new("$.defining_code.code_string", JsonDifferenceKind.Changed, "\"271\"", "\"253\"", issuePath: null,
                    Unclaimed("row-null-flavour-to-data-absent-reason--null-flavour-code-string", "unknown is the one data-absent-reason code that maps exactly, to 253. Sidecar: 271 falls back to unknown, which reads back as 253.")),
            ],
            ["null-flavour-to-data-absent-reason/03-asked-unknown/ToFhir"] =
            [
                new("$.coding[0].code", JsonDifferenceKind.Changed, "\"asked-unknown\"", "\"unknown\"", issuePath: null,
                    Unclaimed("row-null-flavour-to-data-absent-reason--null-flavour-code-string", "253 maps to unknown. Sidecar: converting 253 back yields the L1 code unknown, not asked-unknown.")),
            ],
            ["term-mapping-to-coding/03-versioned-target/ToFhir"] =
            [
                new("$.version", JsonDifferenceKind.Missing, "\"2.77\"", actual: null, issuePath: null,
                    Unclaimed("row-code-phrase-to-coding--fhir-coding-version", "nothing is emitted toward FHIR. Sidecar: no TERM_MAPPING produces a Coding.version.")),
            ],
        };

    /// <summary>
    /// The basis of a declaration on a direction its pairing sidecar leaves unclaimed: the partner fixture was written
    /// for the other direction, so the output is pinned from the IG row and the sidecar's own account of the reading.
    /// </summary>
    private static string Unclaimed(string igRow, string reading) =>
        $"Unclaimed direction. IG f2e891a {igRow}: {reading}";

    /// <summary>
    /// A coding member of dv-coded-text 03 that differs only by position: the defining code is emitted first, where the
    /// fixture (written for the inbound direction) lists the mapping target first.
    /// </summary>
    private static RiExpectedDifference Reordered(string path, string fixtureValue, string producedValue) => new(
        path, JsonDifferenceKind.Changed, fixtureValue, producedValue, issuePath: null,
        Unclaimed("row-dv-coded-text-to-codeable-concept--dv-coded-text-defining-code-with-mappings", "the defining code is emitted first. Sidecar: converting the openEHR side back reorders the coding array."));

    /// <summary>A unit member of a dv-proportion 02 Ratio term, which no DV_PROPORTION produces.</summary>
    private static RiExpectedDifference RatioUnit(string path, string fixtureValue) => new(
        path, JsonDifferenceKind.Missing, fixtureValue, actual: null, issuePath: null,
        Unclaimed("row-dv-proportion-to-ratio--fhir-ratio-units", "no DV_PROPORTION field produces a unit. Sidecar: DV_PROPORTION carries bare decimals and no units."));

    /// <summary>
    /// TERM_MAPPING.match is unmapped toward FHIR and lossy back (IG f2e891a row-term-mapping-to-coding--term-mapping-match):
    /// a Coding carries no degree of equivalence, so reading one writes <c>?</c> and reports the drop, as the RI does.
    /// </summary>
    private static RiExpectedDifference MatchUnknown => new(
        "$.match", JsonDifferenceKind.Changed, "\"=\"", "\"?\"", issuePath: "TERM_MAPPING.match",
        "IG f2e891a row-term-mapping-to-coding--term-mapping-match (unmapped/lossy): Coding carries no degree of equivalence; the RI writes ? and reports TERM_MAPPING.match too.");

    /// <summary>
    /// A member only the partner fixture holds: the RI wrote the pair for the other direction, the IG row leaves the
    /// member unproduced from this direction's source, and the RI's own output omits it under the named pair-gate drop.
    /// </summary>
    private static RiExpectedDifference PartnerOnly(string path, string fixtureValue, string igRow, string riDrop) => new(
        path, JsonDifferenceKind.Missing, fixtureValue, actual: null, issuePath: null,
        $"IG f2e891a {igRow}: this direction's source has no field that produces it. The fixture holds it for the other direction; the RI's own output omits it (pair-gate drop {riDrop}).");

    /// <summary>
    /// The openEHR fixtures the canonical reader (<c>Ignixa.OpenEhr.Serialization.OpenEhrJson</c>) rejects, keyed by
    /// <c>mapping/stem/ToFhir</c>. The fixture is not valid input for this converter, so the runner asserts the
    /// rejection rather than converting a repaired copy. Each entry states whether the case is still exercised through
    /// typed RM construction; where it is not, the RI's expected output is <b>not</b> verified.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ReaderRejections { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["dv-date-time-to-date-time/02-with-accuracy/ToFhir"] =
            "accuracy is the JSON string \"PT5M\"; the RM types DV_TEMPORAL.accuracy as a DV_DURATION object, so the fixture is not canonical openEHR JSON. The string is exactly a DV_DURATION.value, so the conversion itself is exercised by building that DV_DURATION (GivenTheReaderRejectedAccuracyFixtureBuiltAsTypedRm_WhenConvertedToFhir_ThenItMatchesTheRiCase).",
        ["dv-interval-to-range/02-upper-unbounded/ToFhir"] =
            "lower_included and upper_included are absent; the generated RM (Ignixa.OpenEhr.Rm) types them as mandatory Booleans, so the reader rejects the instance. Not exercised through typed construction: the RI's lossless result rests on the flags being absent, which the typed RM cannot represent. The invariant fixes upper_included to false, but lower_included would have to be invented, and any value built for it is a stated flag this converter reports (see the DataTypeConverter interval remarks), so the construction would change the case rather than test it.",
    };

    public static string Key(string mapping, string stem, RiDirection direction) => $"{mapping}/{stem}/{direction}";
}
