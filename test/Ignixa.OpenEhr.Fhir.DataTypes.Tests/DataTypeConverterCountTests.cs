// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Fhir.DataTypes.Tests.ConversionAssertions;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests;

/// <summary>
/// DV_COUNT and FHIR Count (IG mapping <c>dv-count-to-count</c>) and Foundation Integer and FHIR integer
/// (IG mapping <c>integer-to-integer</c>). Literal pairs mirror the RI fixtures <c>dv-count-to-count/01..02</c>
/// and <c>integer-to-integer/01</c>.
/// </summary>
public class DataTypeConverterCountTests
{
    private const string CountRow = "dv-count-to-count#";
    private const string IntegerRow = "integer-to-integer#";

    private readonly DataTypeConverter _converter = new();

    [Fact]
    public void GivenPregnanciesFixture01_WhenToFhirCount_ThenLosslessWithFixedUcumConstants()
    {
        _converter.ToFhir(new DvCount { Magnitude = 3 }, "Count", ConversionOptions.Default)
            .ShouldBeLossless("Count", $$$"""{"value":3,"system":"{{{Ucum}}}","code":"1"}""");
    }

    [Fact]
    public void GivenComparatorFixture02_WhenToFhirCount_ThenComparatorCarried()
    {
        _converter.ToFhir(new DvCount { Magnitude = 10, MagnitudeStatus = ">=" }, "Count", ConversionOptions.Default)
            .ShouldBeLossless("Count", $$$"""{"value":10,"comparator":">=","system":"{{{Ucum}}}","code":"1"}""");
    }

    [Fact]
    public void GivenMagnitudeBeyond32Bits_WhenToFhirCount_ThenCarriedExactly()
    {
        _converter.ToFhir(new DvCount { Magnitude = 4294967296 }, "Count", ConversionOptions.Default)
            .ShouldBeLossless("Count", $$$"""{"value":4294967296,"system":"{{{Ucum}}}","code":"1"}""");
    }

    [Fact]
    public void GivenApproximateStatus_WhenToFhirCount_ThenDroppedAtStatusRow()
    {
        var result = _converter.ToFhir(new DvCount { Magnitude = 3, MagnitudeStatus = "~" }, "Count", ConversionOptions.Default);

        result.ShouldBeLossy("Count", $$$"""{"value":3,"system":"{{{Ucum}}}","code":"1"}""");
        result.ShouldHaveIssues(Warning("DV_COUNT.magnitude_status[~]", CountRow + "dv-count.magnitude_status"));
    }

    [Fact]
    public void GivenAccuracyRangesAndStatus_WhenToFhirCount_ThenEachDropReported()
    {
        var source = new DvCount
        {
            Magnitude = 3,
            Accuracy = 1.0,
            AccuracyIsPercent = false,
            NormalRange = new DvInterval<DvOrdered> { LowerUnbounded = true, UpperUnbounded = true },
            OtherReferenceRanges = [new ReferenceRange<DvOrdered>()],
            NormalStatus = new CodePhrase { CodeString = "N" },
        };

        var result = _converter.ToFhir(source, "Count", ConversionOptions.Default);

        result.ShouldBeLossy("Count", $$$"""{"value":3,"system":"{{{Ucum}}}","code":"1"}""");
        result.ShouldHaveIssues(
            Warning("DV_COUNT.accuracy", null),
            Warning("DV_COUNT.normal_range", CountRow + "dv-count.dv-amount-inherited"),
            Warning("DV_COUNT.other_reference_ranges", CountRow + "dv-count.dv-amount-inherited"),
            Warning("DV_COUNT.normal_status", CountRow + "dv-count.normal_status"));
    }

    [Theory]
    [InlineData("""{"value":7}""", 7L, null)]
    [InlineData("""{"value":10,"comparator":">="}""", 10L, ">=")]
    [InlineData("""{"value":4294967296}""", 4294967296L, null)]
    [InlineData("""{"value":1e2}""", 100L, null)]
    [InlineData("""{"value":250E-1}""", 25L, null)]
    [InlineData("""{"value":-4.000}""", -4L, null)]
    [InlineData("""{"value":0.0}""", 0L, null)]
    public void GivenCount_WhenToOpenEhr_ThenLosslessDvCount(string json, long magnitude, string? status)
    {
        var result = _converter.ToOpenEhr(FhirOf("Count", json), "DV_COUNT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        var dv = result.Value.ShouldBeOfType<DvCount>();
        dv.Magnitude.ShouldBe(magnitude);
        dv.MagnitudeStatus.ShouldBe(status);
    }

    [Theory]
    [InlineData("""{"value":3,"system":"http://unitsofmeasure.org","code":"1"}""", 3L, null, true, true)]
    [InlineData("""{"value":10,"comparator":">=","system":"http://unitsofmeasure.org","code":"1"}""", 10L, ">=", true, true)]
    [InlineData("""{"value":3.0,"code":"1"}""", 3L, null, false, true)]
    public void GivenCountWithCnt3Constants_WhenToOpenEhr_ThenMagnitudeCarriedAndConstantsReported(string json, long magnitude, string? status, bool system, bool code)
    {
        // IG rows fhir:count.system / fhir:count.code are unmapped/unmapped: DV_COUNT has nowhere to hold them,
        // even when they are the cnt-3 constants. The RI (dv-count-to-count/01 fhir-to-openehr) reports both.
        var result = _converter.ToOpenEhr(FhirOf("Count", json), "DV_COUNT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        var dv = result.Value.ShouldBeOfType<DvCount>();
        dv.Magnitude.ShouldBe(magnitude);
        dv.MagnitudeStatus.ShouldBe(status);
        var expected = new List<(string, ConversionIssueSeverity, string?)>();
        if (system)
        {
            expected.Add(Warning("Count.system", CountRow + "fhir:count.system"));
        }

        if (code)
        {
            expected.Add(Warning("Count.code", CountRow + "fhir:count.code"));
        }

        result.ShouldHaveIssues([.. expected]);
    }

    [Fact]
    public void GivenCountWithForeignUnit_WhenToOpenEhr_ThenSystemCodeAndUnitDropsReported()
    {
        var result = _converter.ToOpenEhr(FhirOf("Count", """{"value":2,"unit":"tablets","system":"http://example.org","code":"tab"}"""), "DV_COUNT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.Value.ShouldBeOfType<DvCount>().Magnitude.ShouldBe(2);
        result.ShouldHaveIssues(
            Warning("Count.unit", null),
            Warning("Count.system", CountRow + "fhir:count.system"),
            Warning("Count.code", CountRow + "fhir:count.code"));
    }

    [Fact]
    public void GivenCountComparatorAd_WhenToOpenEhr_ThenStatusDroppedAndReported()
    {
        var result = _converter.ToOpenEhr(FhirOf("Count", """{"value":2,"comparator":"ad"}"""), "DV_COUNT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.Value.ShouldBeOfType<DvCount>().MagnitudeStatus.ShouldBeNull();
        result.ShouldHaveIssues(Warning("Count.comparator[ad]", CountRow + "dv-count.magnitude_status"));
    }

    [Theory]
    [InlineData("""{}""", "Count.value[absent]")]
    [InlineData("""{"value":2.5}""", "Count.value")]
    [InlineData("""{"value":1e30}""", "Count.value")]
    [InlineData("""{"value":1e-30}""", "Count.value")]
    [InlineData("""{"value":0.00000000000000000000000000001}""", "Count.value")]
    [InlineData("""{"value":9223372036854775807.0000000000001}""", "Count.value")]
    [InlineData("""{"value":1.00000000000000000000000000001}""", "Count.value")]
    [InlineData("""{"value":"2"}""", "Count.value")]
    [InlineData("2", "Count")]
    public void GivenInvalidCount_WhenToOpenEhr_ThenUnmappedAtMagnitudeRow(string json, string path)
    {
        var result = _converter.ToOpenEhr(FhirOf("Count", json), "DV_COUNT", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal(path, CountRow + "dv-count.magnitude"));
    }

    [Fact]
    public void GivenCountWithCodeButNoValue_WhenToOpenEhr_ThenUnmappedAndCodeStillReported()
    {
        var result = _converter.ToOpenEhr(FhirOf("Count", """{"code":"1"}"""), "DV_COUNT", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Count.value[absent]", CountRow + "dv-count.magnitude"), Warning("Count.code", CountRow + "fhir:count.code"));
    }

    [Fact]
    public void GivenCountWithPrecisionExtension_WhenToOpenEhr_ThenExtensionDropReported()
    {
        var result = _converter.ToOpenEhr(FhirOf("Count", $$$"""{"value":2,"extension":[{"url":"{{{PrecisionUrl}}}","valueInteger":0}]}"""), "DV_COUNT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("Count.extension[quantity-precision]", null));
    }

    [Theory]
    [InlineData(42)]
    [InlineData(0)]
    [InlineData(int.MinValue)]
    public void GivenInteger_WhenToFhirInteger_ThenLosslessJsonNumber(int value)
    {
        var result = _converter.ToFhir(value, "integer", ConversionOptions.Default);

        result.ShouldBeLossless("integer", value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        result.Value!.PrimitiveElement.ShouldBeNull();
    }

    [Theory]
    [InlineData(-1, "unsignedInt", "Integer[negative]", "integer.value")]
    [InlineData(0, "positiveInt", "Integer[non-positive]", "integer.value")]
    public void GivenOutOfRangeInteger_WhenToFhirConstrainedInteger_ThenUnmappedAtSubCaseRow(int value, string target, string path, string row)
    {
        var result = _converter.ToFhir(value, target, ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal(path, IntegerRow + row));
    }

    [Theory]
    [InlineData(0, "unsignedInt")]
    [InlineData(1, "positiveInt")]
    public void GivenInRangeInteger_WhenToFhirConstrainedInteger_ThenLossless(int value, string target)
    {
        _converter.ToFhir(value, target, ConversionOptions.Default).ShouldBeLossless(target, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("integer", "42", 42)]
    [InlineData("integer", "-2147483648", int.MinValue)]
    [InlineData("unsignedInt", "0", 0)]
    [InlineData("positiveInt", "7", 7)]
    public void GivenFhirInteger_WhenToOpenEhrInteger_ThenLosslessInt(string type, string json, int expected)
    {
        var result = _converter.ToOpenEhr(FhirOf(type, json, FhirVersion.R5), "Integer", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Value.ShouldBeOfType<int>().ShouldBe(expected);
    }

    [Theory]
    [InlineData("integer", "2147483648", "integer", "integer.value")]
    [InlineData("integer", "1.5", "integer", "integer.value")]
    [InlineData("integer", "\"42\"", "integer", "integer.value")]
    [InlineData("unsignedInt", "-1", "unsignedInt", "integer.value")]
    [InlineData("positiveInt", "0", "positiveInt", "integer.value")]
    public void GivenInvalidFhirInteger_WhenToOpenEhrInteger_ThenUnmapped(string type, string json, string path, string row)
    {
        var result = _converter.ToOpenEhr(FhirOf(type, json), "Integer", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal(path, IntegerRow + row));
    }

    [Fact]
    public void GivenFhirIntegerWithPrimitiveElement_WhenToOpenEhrInteger_ThenElementDropReported()
    {
        var source = new FhirValue("integer", FhirVersion.R4, JsonValue.Create(42), JsonNode.Parse("""{"id":"i"}""")!.AsObject());

        var result = _converter.ToOpenEhr(source, "Integer", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("integer.id", null));
    }
}
