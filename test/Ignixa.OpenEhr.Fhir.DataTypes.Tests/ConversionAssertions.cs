// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.Abstractions;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests;

/// <summary>Assertions shared by the family tests: exact JSON, issue sets and result shapes.</summary>
internal static class ConversionAssertions
{
    public const string Ucum = "http://unitsofmeasure.org";
    public const string PrecisionUrl = "http://hl7.org/fhir/StructureDefinition/quantity-precision";
    public const string AccuracyUrl = "http://hl7.org/fhir/StructureDefinition/quantity-accuracy";
    public const string RenderedValueUrl = "http://hl7.org/fhir/StructureDefinition/rendered-value";

    // Relaxed escaping keeps "<" and "€" literal, so expected JSON reads as written.
    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// Every row of the quantity, temporal, numeric, coded, textual, reference and other mappings these
    /// families cite, copied from the pinned RI ledgers (<c>ledger/quantity.ts</c>, <c>temporal.ts</c>,
    /// <c>numeric.ts</c>, <c>coded.ts</c>, <c>textual.ts</c>, <c>reference-types.ts</c>, <c>other.ts</c> at
    /// 048cb61), plus rows from the IG's <c>input/pagecontent/mapping-*.md</c> at
    /// <c>f2e891a38982466b2142f223017418a7223636a2</c>. Both upstream sources are recorded in
    /// <c>vendor/hl7-openehr-datatype-ri/SOURCE.md</c>. Newer IG rows include
    /// <c>dv-coded-text.defining_code[with-mappings]</c> and <c>dv-multimedia.integrity_check[no-algorithm]</c>
    /// (spelled with a dot: <c>dv-multimedia.integrity_check.no-algorithm</c>). An issue
    /// citing any other row of these mappings names a row the IG does not have.
    /// </summary>
    private static readonly HashSet<string> PinnedRows =
    [
        "dv-quantity-to-quantity#dv-quantity.magnitude",
        "dv-quantity-to-quantity#dv-quantity.units",
        "dv-quantity-to-quantity#dv-quantity.units_system",
        "dv-quantity-to-quantity#dv-quantity.units_display_name",
        "dv-quantity-to-quantity#dv-quantity.precision",
        "dv-quantity-to-quantity#dv-quantity.magnitude_status",
        "dv-quantity-to-quantity#dv-quantity.magnitude_status.approximate",
        "dv-quantity-to-quantity#dv-quantity.accuracy",
        "dv-quantity-to-quantity#dv-quantity.accuracy-is-percent.percent-unit",
        "dv-quantity-to-quantity#fhir:quantity.comparator.ad",
        "dv-quantity-to-quantity#dv-quantity.normal_range",
        "dv-quantity-to-quantity#dv-quantity.other_reference_ranges",
        "dv-quantity-to-quantity#dv-quantity.normal_status",
        "dv-count-to-count#dv-count.magnitude",
        "dv-count-to-count#dv-count.magnitude_status",
        "dv-count-to-count#fhir:count.system",
        "dv-count-to-count#fhir:count.code",
        "dv-count-to-count#dv-count.dv-amount-inherited",
        "dv-count-to-count#dv-count.normal_status",
        "dv-proportion-to-ratio#dv-proportion.numerator",
        "dv-proportion-to-ratio#dv-proportion.denominator",
        "dv-proportion-to-ratio#dv-proportion.type",
        "dv-proportion-to-ratio#dv-proportion.precision",
        "dv-proportion-to-ratio#fhir:ratio.units",
        "dv-interval-to-range#dv-interval.lower",
        "dv-interval-to-range#dv-interval.upper",
        "dv-interval-to-range#dv-interval.lower_unbounded",
        "dv-interval-to-range#dv-interval.upper_unbounded",
        "dv-interval-to-range#dv-interval.lower_included",
        "dv-interval-to-range#dv-interval.upper_included",
        "dv-quantity-to-money#dv-quantity.money.magnitude",
        "dv-quantity-to-money#dv-quantity.money.units",
        "dv-quantity-to-money#dv-quantity.money.units_system",
        "dv-quantity-to-money#dv-quantity.money.units_system.not-iso-4217",
        "dv-quantity-to-money#dv-quantity.money.units_display_name",
        "dv-quantity-to-money#dv-quantity.money.precision",
        "dv-quantity-to-money#dv-quantity.money.magnitude_status",
        "dv-quantity-to-money#dv-quantity.money.accuracy",
        "dv-quantity-to-money#dv-quantity.money.normal_range",
        "dv-quantity-to-money#dv-quantity.money.other_reference_ranges",
        "dv-quantity-to-money#dv-quantity.money.normal_status",
        "dv-quantity-to-simple-quantity#dv-quantity.simple.value",
        "dv-quantity-to-simple-quantity#dv-quantity.simple.magnitude_status",
        "dv-date-to-date#dv-date.value",
        "dv-time-to-time#dv-time.value",
        "dv-time-to-time#dv-time.value.minute-precision",
        "dv-time-to-time#dv-time.value.hour-precision",
        "dv-time-to-time#dv-time.timezone",
        "dv-date-time-to-date-time#dv-date-time.value",
        "dv-date-time-to-date-time#dv-date-time.value.minute-precision",
        "dv-date-time-to-date-time#dv-date-time.value.hour-precision",
        "dv-date-time-to-date-time#dv-date-time.value.no-offset",
        "dv-date-time-to-date-time#dv-temporal.accuracy",
        "dv-duration-to-duration#dv-duration.value",
        "dv-duration-to-duration#fhir:duration.value.ms",
        "dv-duration-to-duration#dv-duration.value.multi-component",
        "dv-duration-to-duration#dv-duration.units",
        "dv-duration-to-duration#dv-duration.timing",
        "integer-to-integer#integer.value",
        "code-phrase-to-coding#code-phrase.terminology_id",
        "code-phrase-to-coding#code-phrase.code_string",
        "code-phrase-to-coding#code-phrase.code_string.whitespace",
        "code-phrase-to-coding#code-phrase.preferred_term",
        "code-phrase-to-coding#fhir:coding.version",
        "code-phrase-to-coding#fhir:coding.system.absent",
        "dv-coded-text-to-codeable-concept#dv-coded-text.value",
        "dv-coded-text-to-codeable-concept#dv-coded-text.defining_code",
        "dv-coded-text-to-codeable-concept#dv-coded-text.defining_code.with-mappings",
        "dv-coded-text-to-codeable-concept#dv-coded-text.mappings",
        "term-mapping-to-coding#term-mapping.target",
        "term-mapping-to-coding#term-mapping.match",
        "term-mapping-to-coding#term-mapping.purpose",
        "null-flavour-to-data-absent-reason#null-flavour.terminology_id",
        "null-flavour-to-data-absent-reason#null-flavour.code_string",
        "null-flavour-to-data-absent-reason#null-flavour.value",
        "null-flavour-to-data-absent-reason#null-flavour.observation-data-absent-reason",
        "null-flavour-to-data-absent-reason#fhir:iso21090-nullflavor",
        "dv-text-to-string#dv-text.value",
        "dv-text-to-string#dv-text.formatting",
        "dv-text-to-string#dv-text.formatting.xhtml",
        "dv-text-to-string#dv-text.language",
        "dv-text-to-string#dv-text.encoding",
        "dv-text-to-string#dv-text.hyperlink",
        "dv-text-to-string#dv-text.mappings",
        "dv-identifier-to-identifier#dv-identifier.id",
        "dv-identifier-to-identifier#dv-identifier.issuer",
        "dv-identifier-to-identifier#dv-identifier.type",
        "dv-identifier-to-identifier#dv-identifier.assigner",
        "dv-identifier-to-identifier#fhir:identifier.use",
        "dv-identifier-to-identifier#fhir:identifier.period",
        "dv-uri-to-uri#dv-uri.value",
        "dv-uri-to-uri#dv-uri.value.plain-text",
        "dv-uri-to-uri#dv-uri.value.not-oid",
        "dv-uri-to-uri#dv-uri.value.not-uuid",
        "dv-uri-to-uri#dv-ehr-uri.value",
        "dv-multimedia-to-attachment#dv-multimedia.data",
        "dv-multimedia-to-attachment#dv-multimedia.uri",
        "dv-multimedia-to-attachment#dv-multimedia.uri.plain-text",
        "dv-multimedia-to-attachment#dv-multimedia.media_type",
        "dv-multimedia-to-attachment#dv-multimedia.size",
        "dv-multimedia-to-attachment#fhir:attachment.size.overflow",
        "dv-multimedia-to-attachment#dv-multimedia.alternate_text",
        "dv-multimedia-to-attachment#dv-multimedia.integrity_check",
        "dv-multimedia-to-attachment#dv-multimedia.integrity_check.no-algorithm",
        "dv-multimedia-to-attachment#dv-multimedia.integrity_check_algorithm",
        "dv-multimedia-to-attachment#fhir:attachment.hash.with-alternate",
        "dv-multimedia-to-attachment#dv-multimedia.compression_algorithm",
        "dv-multimedia-to-attachment#dv-multimedia.compression_algorithm.not-decompressible",
        "dv-multimedia-to-attachment#dv-multimedia.data.compressed",
        "dv-multimedia-to-attachment#dv-multimedia.size.decompressed",
        "dv-multimedia-to-attachment#dv-multimedia.integrity_check.decompressed",
        "dv-multimedia-to-attachment#dv-multimedia.integrity_check_algorithm.decompressed",
        "dv-multimedia-to-attachment#dv-multimedia.thumbnail",
        "dv-multimedia-to-attachment#dv-multimedia.thumbnail.not-convertible",
        "dv-multimedia-to-attachment#fhir:attachment.thumbnail.additional",
        "dv-multimedia-to-attachment#fhir:attachment.thumbnail.not-convertible",
        "dv-multimedia-to-attachment#fhir:attachment.isthumbnail",
        "dv-multimedia-to-attachment#fhir:attachment.creation",
        "dv-multimedia-to-attachment#fhir:attachment.height",
        "dv-multimedia-to-attachment#fhir:attachment.width",
        "dv-multimedia-to-attachment#fhir:attachment.frames",
        "dv-multimedia-to-attachment#fhir:attachment.duration",
        "dv-multimedia-to-attachment#fhir:attachment.pages",
        "dv-multimedia-to-attachment#dv-encapsulated.language",
        "dv-multimedia-to-attachment#dv-multimedia.charset",
        "dv-parsable-to-string#dv-parsable.value",
        "dv-parsable-to-string#dv-parsable.value.empty",
        "dv-parsable-to-string#dv-parsable.formalism",
        "dv-parsable-to-string#dv-parsable.language",
        "dv-parsable-to-string#dv-parsable.charset",
    ];

    public static FhirValue FhirOf(string fhirType, string json, FhirVersion version = FhirVersion.R4) =>
        new(fhirType, version, JsonNode.Parse(json)!, primitiveElement: null);

    /// <summary>Exact JSON equality, member order and number lexical form included.</summary>
    public static void ShouldBeJson(this JsonNode? actual, string expected) =>
        actual.ShouldNotBeNull().ToJsonString(Relaxed).ShouldBe(JsonNode.Parse(expected)!.ToJsonString(Relaxed));

    public static FhirValue ShouldBeLossless(this ConversionResult<FhirValue> result, string fhirType, string expectedJson)
    {
        result.Issues.ShouldBeEmpty();
        result.Fidelity.ShouldBe(Fidelity.Lossless);
        var value = result.Value.ShouldNotBeNull();
        value.FhirType.ShouldBe(fhirType);
        value.Value.ShouldBeJson(expectedJson);
        return value;
    }

    public static FhirValue ShouldBeLossy(this ConversionResult<FhirValue> result, string fhirType, string expectedJson)
    {
        result.ShouldCiteOnlyPinnedRows();
        result.Fidelity.ShouldBe(Fidelity.Lossy);
        var value = result.Value.ShouldNotBeNull();
        value.FhirType.ShouldBe(fhirType);
        value.Value.ShouldBeJson(expectedJson);
        return value;
    }

    public static void ShouldBeUnmapped<T>(this ConversionResult<T> result)
        where T : class
    {
        result.ShouldCiteOnlyPinnedRows();
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        result.Value.ShouldBeNull();
    }

    /// <summary>The result's issues, ignoring order, as (path, severity, ledger row) triples.</summary>
    public static void ShouldHaveIssues<T>(this ConversionResult<T> result, params (string Path, ConversionIssueSeverity Severity, string? Row)[] expected)
        where T : class
    {
        result.ShouldCiteOnlyPinnedRows();
        result.Issues.Select(i => (i.Path, i.Severity, i.LedgerRow)).ShouldBe(expected, ignoreOrder: true);
    }

    /// <summary>Every ledger row an issue cites is a real row of the pinned IG ledger.</summary>
    private static void ShouldCiteOnlyPinnedRows<T>(this ConversionResult<T> result)
        where T : class =>
        result.Issues.Select(i => i.LedgerRow).OfType<string>().Where(row => !PinnedRows.Contains(row)).ShouldBeEmpty("issues cite ledger rows the pinned IG does not have");

    public static (string, ConversionIssueSeverity, string?) Warning(string path, string? row) => (path, ConversionIssueSeverity.Warning, row);

    public static (string, ConversionIssueSeverity, string?) Fatal(string path, string? row) => (path, ConversionIssueSeverity.Fatal, row);
}
