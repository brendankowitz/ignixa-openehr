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
/// DV_DURATION and FHIR Duration (IG mapping <c>dv-duration-to-duration</c>). Literal pairs mirror the RI
/// fixtures <c>dv-duration-to-duration/01..04</c>.
/// </summary>
public class DataTypeConverterDurationTests
{
    private const string Row = "dv-duration-to-duration#dv-duration.";

    private readonly DataTypeConverter _converter = new();

    [Theory]
    [InlineData("P6M", 6, "mo")]
    [InlineData("-P3M", -3, "mo")]
    [InlineData("P2Y", 2, "a")]
    [InlineData("P3W", 3, "wk")]
    [InlineData("P10D", 10, "d")]
    [InlineData("PT4H", 4, "h")]
    [InlineData("PT30M", 30, "min")]
    [InlineData("PT0S", 0, "s")]
    public void GivenSingleComponentDuration_WhenToFhir_ThenLosslessUcumDuration(string value, int magnitude, string code)
    {
        _converter.ToFhir(new DvDuration { Value = value }, "Duration", ConversionOptions.Default)
            .ShouldBeLossless("Duration", $$$"""{"value":{{{magnitude}}},"system":"{{{Ucum}}}","code":"{{{code}}}"}""");
    }

    [Fact]
    public void GivenFractionalSeconds_WhenToFhir_ThenDecimalCarriedExactly()
    {
        _converter.ToFhir(new DvDuration { Value = "PT0.005S" }, "Duration", ConversionOptions.Default)
            .ShouldBeLossless("Duration", $$$"""{"value":0.005,"system":"{{{Ucum}}}","code":"s"}""");
    }

    [Theory]
    [InlineData("P1Y6M")]
    [InlineData("P1DT2H")]
    public void GivenMultiComponentFixture02_WhenToFhir_ThenUnmappedAtMultiComponentRow(string value)
    {
        var result = _converter.ToFhir(new DvDuration { Value = value }, "Duration", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_DURATION.value[multi-component]", Row + "value.multi-component"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("six months")]
    [InlineData("P-3M")]
    [InlineData("P")]
    public void GivenInvalidDuration_WhenToFhir_ThenUnmappedAtValueRow(string? value)
    {
        var result = _converter.ToFhir(new DvDuration { Value = value }, "Duration", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_DURATION.value", Row + "value"));
    }

    [Fact]
    public void GivenComparatorAndAccuracy_WhenToFhir_ThenBothCarried()
    {
        var source = new DvDuration { Value = "PT30M", MagnitudeStatus = "<=", Accuracy = 5.0, AccuracyIsPercent = false };

        _converter.ToFhir(source, "Duration", ConversionOptions.Default).ShouldBeLossless(
            "Duration",
            $$$"""{"value":30,"comparator":"<=","system":"{{{Ucum}}}","code":"min","extension":[{"url":"{{{AccuracyUrl}}}","valueQuantity":{"value":5,"system":"{{{Ucum}}}","code":"min"}}]}""");
    }

    [Fact]
    public void GivenPercentAccuracy_WhenToFhir_ThenAccuracyUnitIsPercent()
    {
        var source = new DvDuration { Value = "P6M", Accuracy = 10.0, AccuracyIsPercent = true };

        _converter.ToFhir(source, "Duration", ConversionOptions.Default).ShouldBeLossless(
            "Duration",
            $$$"""{"value":6,"system":"{{{Ucum}}}","code":"mo","extension":[{"url":"{{{AccuracyUrl}}}","valueQuantity":{"value":10,"system":"{{{Ucum}}}","code":"%"}}]}""");
    }

    [Fact]
    public void GivenApproximateStatusAndRanges_WhenToFhir_ThenEachDropReported()
    {
        var source = new DvDuration
        {
            Value = "P6M",
            MagnitudeStatus = "~",
            NormalRange = new DvInterval<DvOrdered> { LowerUnbounded = true, UpperUnbounded = true },
            OtherReferenceRanges = [new ReferenceRange<DvOrdered>()],
            NormalStatus = new CodePhrase { CodeString = "N" },
        };

        var result = _converter.ToFhir(source, "Duration", ConversionOptions.Default);

        result.ShouldBeLossy("Duration", $$$"""{"value":6,"system":"{{{Ucum}}}","code":"mo"}""");
        result.ShouldHaveIssues(
            Warning("DV_DURATION.magnitude_status[~]", null),
            Warning("DV_DURATION.normal_range", null),
            Warning("DV_DURATION.other_reference_ranges", null),
            Warning("DV_DURATION.normal_status", null));
    }

    [Theory]
    [InlineData("""{"value":6,"system":"http://unitsofmeasure.org","code":"mo"}""", "P6M")]
    [InlineData("""{"value":-3,"system":"http://unitsofmeasure.org","code":"mo"}""", "-P3M")]
    [InlineData("""{"value":2,"system":"http://unitsofmeasure.org","code":"a"}""", "P2Y")]
    [InlineData("""{"value":3,"system":"http://unitsofmeasure.org","code":"wk"}""", "P3W")]
    [InlineData("""{"value":1.0,"system":"http://unitsofmeasure.org","code":"d"}""", "P1D")]
    [InlineData("""{"value":4,"system":"http://unitsofmeasure.org","code":"h"}""", "PT4H")]
    [InlineData("""{"value":30,"system":"http://unitsofmeasure.org","code":"min"}""", "PT30M")]
    [InlineData("""{"value":1.5,"system":"http://unitsofmeasure.org","code":"s"}""", "PT1.5S")]
    public void GivenDuration_WhenToOpenEhr_ThenLosslessIsoDuration(string json, string expected)
    {
        var result = _converter.ToOpenEhr(FhirOf("Duration", json), "DV_DURATION", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Value.ShouldBeOfType<DvDuration>().Value.ShouldBe(expected);
    }

    [Fact]
    public void GivenMillisecondsFixture04_WhenToOpenEhr_ThenRescaledToSecondsAndBothFoldsReported()
    {
        var result = _converter.ToOpenEhr(FhirOf("Duration", $$$"""{"value":5,"system":"{{{Ucum}}}","code":"ms"}"""), "DV_DURATION", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.Value.ShouldBeOfType<DvDuration>().Value.ShouldBe("PT0.005S");
        result.ShouldHaveIssues(
            Warning("Duration.value[ms]", "dv-duration-to-duration#fhir:duration.value.ms"),
            Warning("Duration.code[ms]", "dv-duration-to-duration#fhir:duration.value.ms"));
    }

    [Fact]
    public void GivenComparatorAndAccuracy_WhenToOpenEhr_ThenStatusAndAccuracyRestored()
    {
        var json = $$$"""{"value":30,"comparator":">","system":"{{{Ucum}}}","code":"min","extension":[{"url":"{{{AccuracyUrl}}}","valueQuantity":{"value":10,"system":"{{{Ucum}}}","code":"%"}}]}""";

        var result = _converter.ToOpenEhr(FhirOf("Duration", json), "DV_DURATION", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        var dv = result.Value.ShouldBeOfType<DvDuration>();
        dv.Value.ShouldBe("PT30M");
        dv.MagnitudeStatus.ShouldBe(">");
        dv.Accuracy.ShouldBe(10.0);
        dv.AccuracyIsPercent.ShouldBe(true);
    }

    [Fact]
    public void GivenMillisecondAccuracy_WhenMillisecondsToOpenEhr_ThenAccuracyDropReportedBecauseItWasNotRescaled()
    {
        var json = $$$"""{"value":5,"system":"{{{Ucum}}}","code":"ms","extension":[{"url":"{{{AccuracyUrl}}}","valueQuantity":{"value":1,"system":"{{{Ucum}}}","code":"ms"}}]}""";

        var result = _converter.ToOpenEhr(FhirOf("Duration", json), "DV_DURATION", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.Value.ShouldBeOfType<DvDuration>().Accuracy.ShouldBeNull();
        result.ShouldHaveIssues(
            Warning("Duration.value[ms]", "dv-duration-to-duration#fhir:duration.value.ms"),
            Warning("Duration.code[ms]", "dv-duration-to-duration#fhir:duration.value.ms"),
            Warning("Duration.extension[quantity-accuracy].code", null));
    }

    [Theory]
    [InlineData("min", ",\"system\":\"urn:local\"")]
    [InlineData("min", "")]
    [InlineData("%", ",\"system\":\"urn:local\"")]
    [InlineData("%", "")]
    public void GivenAccuracyWithoutUcumSystem_WhenToOpenEhr_ThenAccuracyDroppedAndReported(string code, string accuracySystem)
    {
        var json = $$$"""{"value":30,"system":"{{{Ucum}}}","code":"min","extension":[{"url":"{{{AccuracyUrl}}}","valueQuantity":{"value":10,"code":"{{{code}}}"{{{accuracySystem}}}}}]}""";

        var result = _converter.ToOpenEhr(FhirOf("Duration", json), "DV_DURATION", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        var dv = result.Value.ShouldBeOfType<DvDuration>();
        dv.Accuracy.ShouldBeNull();
        dv.AccuracyIsPercent.ShouldBeNull();
        result.ShouldHaveIssues(Warning("Duration.extension[quantity-accuracy].system", null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenCodeBuiltNonFiniteAccuracyWithoutAStringCode_WhenToOpenEhr_ThenUnmapped(bool numericCode)
    {
        var node = JsonNode.Parse($$$"""{"value":30,"system":"{{{Ucum}}}","code":"min","extension":[{"url":"{{{AccuracyUrl}}}","valueQuantity":{"value":0}}]}""")!.AsObject();
        var accuracy = node["extension"]![0]!["valueQuantity"]!.AsObject();
        accuracy["value"] = JsonValue.Create(double.NaN);
        if (numericCode)
        {
            accuracy["code"] = 7;
        }

        var result = _converter.ToOpenEhr(new FhirValue("Duration", FhirVersion.R4, node, primitiveElement: null), "DV_DURATION", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Duration.extension[quantity-accuracy].value", null));
    }

    [Fact]
    public void GivenComparatorAd_WhenToOpenEhr_ThenDroppedAndReported()
    {
        var result = _converter.ToOpenEhr(FhirOf("Duration", $$$"""{"value":3,"comparator":"ad","system":"{{{Ucum}}}","code":"d"}"""), "DV_DURATION", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.Value.ShouldBeOfType<DvDuration>().MagnitudeStatus.ShouldBeNull();
        result.ShouldHaveIssues(Warning("Duration.comparator[ad]", null));
    }

    [Fact]
    public void GivenDisplayUnit_WhenToOpenEhr_ThenUnitDropReported()
    {
        var result = _converter.ToOpenEhr(FhirOf("Duration", $$$"""{"value":3,"unit":"days","system":"{{{Ucum}}}","code":"d"}"""), "DV_DURATION", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.Value.ShouldBeOfType<DvDuration>().Value.ShouldBe("P3D");
        result.ShouldHaveIssues(Warning("Duration.unit", null));
    }

    [Theory]
    [InlineData("""{"system":"http://unitsofmeasure.org","code":"d"}""", "Duration.value[absent]", "value")]
    [InlineData("""{"value":1.5,"system":"http://unitsofmeasure.org","code":"d"}""", "Duration.value", "value")]
    [InlineData("""{"value":3,"system":"http://unitsofmeasure.org"}""", "Duration.code[absent]", "units")]
    [InlineData("""{"value":3,"system":"http://unitsofmeasure.org","code":"fortnight"}""", "Duration.code", "units")]
    [InlineData("""{"value":3,"system":"http://example.org","code":"d"}""", "Duration.system", "units")]
    [InlineData("""{"value":3,"code":"d"}""", "Duration.system", "units")]
    [InlineData("\"P3D\"", "Duration", "value")]
    public void GivenInvalidDuration_WhenToOpenEhr_ThenUnmapped(string json, string path, string row)
    {
        var result = _converter.ToOpenEhr(FhirOf("Duration", json), "DV_DURATION", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal(path, Row + row));
    }
}
