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
/// DV_QUANTITY and FHIR Quantity (IG mapping <c>dv-quantity-to-quantity</c>). Literal pairs mirror the RI
/// fixtures <c>dv-quantity-to-quantity/01..05</c> at the pinned RI commit.
/// </summary>
public class DataTypeConverterQuantityTests
{
    private const string Row = "dv-quantity-to-quantity#dv-quantity.";

    private readonly DataTypeConverter _converter = new();

    private static DvQuantity Weight() => new() { Magnitude = 72.5, Units = "kg", UnitsSystem = Ucum, UnitsDisplayName = "kg", Precision = 1 };

    [Fact]
    public void GivenBodyWeightFixture01_WhenToFhirQuantity_ThenLosslessWithPrecisionExtension()
    {
        var result = _converter.ToFhir(Weight(), "Quantity", ConversionOptions.Default);

        var value = result.ShouldBeLossless("Quantity", $$$"""{"value":72.5,"unit":"kg","system":"{{{Ucum}}}","code":"kg","extension":[{"url":"{{{PrecisionUrl}}}","valueInteger":1}]}""");
        value.FhirVersion.ShouldBe(FhirVersion.R4);
        value.PrimitiveElement.ShouldBeNull();
    }

    [Fact]
    public void GivenR5Options_WhenToFhirQuantity_ThenStampedR5WithSameJson()
    {
        var result = _converter.ToFhir(Weight(), "Quantity", ConversionOptions.Default with { FhirVersion = FhirVersion.R5 });

        var value = result.ShouldBeLossless("Quantity", $$$"""{"value":72.5,"unit":"kg","system":"{{{Ucum}}}","code":"kg","extension":[{"url":"{{{PrecisionUrl}}}","valueInteger":1}]}""");
        value.FhirVersion.ShouldBe(FhirVersion.R5);
    }

    [Fact]
    public void GivenComparatorAndAbsoluteAccuracyFixture02_WhenToFhirQuantity_ThenLossless()
    {
        var source = new DvQuantity { Magnitude = 0.5, Units = "mg", UnitsSystem = Ucum, UnitsDisplayName = "mg", MagnitudeStatus = "<", Accuracy = 0.05, AccuracyIsPercent = false };

        var result = _converter.ToFhir(source, "Quantity", ConversionOptions.Default);

        result.ShouldBeLossless("Quantity", $$$"""{"value":0.5,"comparator":"<","unit":"mg","system":"{{{Ucum}}}","code":"mg","extension":[{"url":"{{{AccuracyUrl}}}","valueQuantity":{"value":0.05,"system":"{{{Ucum}}}","code":"mg"}}]}""");
    }

    [Fact]
    public void GivenApproximateStatusAndPercentAccuracyFixture03_WhenToFhirQuantity_ThenLossyWithApproximateRow()
    {
        var source = new DvQuantity { Magnitude = 120, Units = "mm[Hg]", UnitsSystem = Ucum, UnitsDisplayName = "mmHg", MagnitudeStatus = "~", Accuracy = 10.0, AccuracyIsPercent = true };

        var result = _converter.ToFhir(source, "Quantity", ConversionOptions.Default);

        result.ShouldBeLossy("Quantity", $$$"""{"value":120,"unit":"mmHg","system":"{{{Ucum}}}","code":"mm[Hg]","extension":[{"url":"{{{AccuracyUrl}}}","valueQuantity":{"value":10,"system":"{{{Ucum}}}","code":"%"}}]}""");
        result.ShouldHaveIssues(Warning("DV_QUANTITY.magnitude_status[~]", Row + "magnitude_status.approximate"));
    }

    [Fact]
    public void GivenPercentUnitWithAbsoluteAccuracyFixture05_WhenToFhirQuantity_ThenAccuracyEmittedAndFlagLossReported()
    {
        var source = new DvQuantity { Magnitude = 45, Units = "%", UnitsSystem = Ucum, UnitsDisplayName = "%", Accuracy = 2.0, AccuracyIsPercent = false };

        var result = _converter.ToFhir(source, "Quantity", ConversionOptions.Default);

        result.ShouldBeLossy("Quantity", $$$"""{"value":45,"unit":"%","system":"{{{Ucum}}}","code":"%","extension":[{"url":"{{{AccuracyUrl}}}","valueQuantity":{"value":2,"system":"{{{Ucum}}}","code":"%"}}]}""");
        result.ShouldHaveIssues(Warning("DV_QUANTITY.accuracy_is_percent[percent-unit]", Row + "accuracy-is-percent.percent-unit"));
    }

    [Theory]
    [InlineData("<")]
    [InlineData("<=")]
    [InlineData(">")]
    [InlineData(">=")]
    public void GivenBoundStatus_WhenToFhirQuantity_ThenComparatorCarriedLosslessly(string status)
    {
        var source = new DvQuantity { Magnitude = 1, Units = "mg", UnitsSystem = Ucum, MagnitudeStatus = status };

        var result = _converter.ToFhir(source, "Quantity", ConversionOptions.Default);

        result.ShouldBeLossless("Quantity", $$$"""{"value":1,"comparator":"{{{status}}}","system":"{{{Ucum}}}","code":"mg"}""");
    }

    [Fact]
    public void GivenExactStatus_WhenToFhirQuantity_ThenNoComparatorAndLossless()
    {
        var source = new DvQuantity { Magnitude = 1, Units = "mg", UnitsSystem = Ucum, MagnitudeStatus = "=" };

        _converter.ToFhir(source, "Quantity", ConversionOptions.Default).ShouldBeLossless("Quantity", $$$"""{"value":1,"system":"{{{Ucum}}}","code":"mg"}""");
    }

    [Fact]
    public void GivenUnknownStatus_WhenToFhirQuantity_ThenUnmappedAtStatusRow()
    {
        var source = new DvQuantity { Magnitude = 1, Units = "mg", UnitsSystem = Ucum, MagnitudeStatus = "about" };

        var result = _converter.ToFhir(source, "Quantity", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_QUANTITY.magnitude_status", Row + "magnitude_status"));
    }

    [Fact]
    public void GivenMissingUnitsSystem_WhenToFhirQuantity_ThenUcumSuppliedWithIssue()
    {
        var source = new DvQuantity { Magnitude = 5, Units = "mmol/L", Accuracy = 0.1 };

        var result = _converter.ToFhir(source, "Quantity", ConversionOptions.Default);

        result.ShouldBeLossy("Quantity", $$$"""{"value":5,"system":"{{{Ucum}}}","code":"mmol/L","extension":[{"url":"{{{AccuracyUrl}}}","valueQuantity":{"value":0.1,"system":"{{{Ucum}}}","code":"mmol/L"}}]}""");
        result.ShouldHaveIssues(Warning("DV_QUANTITY.units_system", Row + "units_system"));
        result.Issues[0].Message.ShouldContain(Ucum);
    }

    [Fact]
    public void GivenNonUcumSystem_WhenToFhirQuantity_ThenSystemCarriedAndAbsoluteAccuracyUsesIt()
    {
        var source = new DvQuantity { Magnitude = 3, Units = "tab", UnitsSystem = "http://example.org/units", Accuracy = 1.0 };

        var result = _converter.ToFhir(source, "Quantity", ConversionOptions.Default);

        result.ShouldBeLossless("Quantity", $$$"""{"value":3,"system":"http://example.org/units","code":"tab","extension":[{"url":"{{{AccuracyUrl}}}","valueQuantity":{"value":1,"system":"http://example.org/units","code":"tab"}}]}""");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-1)]
    public void GivenUnlimitedPrecision_WhenToFhirQuantity_ThenNoPrecisionExtension(int? precision)
    {
        var source = new DvQuantity { Magnitude = 2, Units = "kg", UnitsSystem = Ucum, Precision = precision };

        _converter.ToFhir(source, "Quantity", ConversionOptions.Default).ShouldBeLossless("Quantity", $$$"""{"value":2,"system":"{{{Ucum}}}","code":"kg"}""");
    }

    [Fact]
    public void GivenZeroPrecision_WhenToFhirQuantity_ThenPrecisionExtensionZero()
    {
        var source = new DvQuantity { Magnitude = 2, Units = "kg", UnitsSystem = Ucum, Precision = 0 };

        _converter.ToFhir(source, "Quantity", ConversionOptions.Default)
            .ShouldBeLossless("Quantity", $$$"""{"value":2,"system":"{{{Ucum}}}","code":"kg","extension":[{"url":"{{{PrecisionUrl}}}","valueInteger":0}]}""");
    }

    [Fact]
    public void GivenPrecisionBelowMinusOne_WhenToFhirQuantity_ThenUnmappedAtPrecisionRow()
    {
        var source = new DvQuantity { Magnitude = 2, Units = "kg", UnitsSystem = Ucum, Precision = -2 };

        var result = _converter.ToFhir(source, "Quantity", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_QUANTITY.precision", Row + "precision"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void GivenMissingUnits_WhenToFhirQuantity_ThenUnmappedAtUnitsRow(string? units)
    {
        var result = _converter.ToFhir(new DvQuantity { Magnitude = 2, Units = units, UnitsSystem = Ucum }, "Quantity", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_QUANTITY.units", Row + "units"));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void GivenNonFiniteMagnitude_WhenToFhirQuantity_ThenUnmappedAtMagnitudeRow(double magnitude)
    {
        var result = _converter.ToFhir(new DvQuantity { Magnitude = magnitude, Units = "kg", UnitsSystem = Ucum }, "Quantity", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_QUANTITY.magnitude", Row + "magnitude"));
    }

    [Fact]
    public void GivenNonRealAccuracy_WhenToFhirQuantity_ThenUnmappedAtAccuracyRow()
    {
        var source = new DvQuantity { Magnitude = 2, Units = "kg", UnitsSystem = Ucum, Accuracy = "0.1" };

        var result = _converter.ToFhir(source, "Quantity", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_QUANTITY.accuracy", Row + "accuracy"));
    }

    [Fact]
    public void GivenPercentFlagWithoutAccuracy_WhenToFhirQuantity_ThenFlagLossReported()
    {
        var source = new DvQuantity { Magnitude = 2, Units = "kg", UnitsSystem = Ucum, AccuracyIsPercent = true };

        var result = _converter.ToFhir(source, "Quantity", ConversionOptions.Default);

        result.ShouldBeLossy("Quantity", $$$"""{"value":2,"system":"{{{Ucum}}}","code":"kg"}""");
        result.ShouldHaveIssues(Warning("DV_QUANTITY.accuracy_is_percent", Row + "accuracy"));
    }

    [Fact]
    public void GivenReferenceRangesAndNormalStatus_WhenToFhirQuantity_ThenEachDropReportedAtItsRow()
    {
        var source = new DvQuantity
        {
            Magnitude = 4,
            Units = "mmol/L",
            UnitsSystem = Ucum,
            NormalStatus = new CodePhrase { CodeString = "N" },
            NormalRange = new DvInterval<DvOrdered> { Lower = new DvQuantity { Magnitude = 3.5, Units = "mmol/L" }, LowerIncluded = true, UpperUnbounded = true },
            OtherReferenceRanges = [new ReferenceRange<DvOrdered>()],
        };

        var result = _converter.ToFhir(source, "Quantity", ConversionOptions.Default);

        result.ShouldBeLossy("Quantity", $$$"""{"value":4,"system":"{{{Ucum}}}","code":"mmol/L"}""");
        result.ShouldHaveIssues(
            Warning("DV_QUANTITY.normal_range", Row + "normal_range"),
            Warning("DV_QUANTITY.other_reference_ranges", Row + "other_reference_ranges"),
            Warning("DV_QUANTITY.normal_status", Row + "normal_status"));
    }

    [Fact]
    public void GivenEmptyOtherReferenceRanges_WhenToFhirQuantity_ThenNothingDroppedAndLossless()
    {
        var source = new DvQuantity { Magnitude = 4, Units = "g", UnitsSystem = Ucum, OtherReferenceRanges = [] };

        _converter.ToFhir(source, "Quantity", ConversionOptions.Default).ShouldBeLossless("Quantity", $$$"""{"value":4,"system":"{{{Ucum}}}","code":"g"}""");
    }

    [Fact]
    public void GivenBodyWeightFixture01_WhenToOpenEhr_ThenLosslessDvQuantity()
    {
        var source = FhirOf("Quantity", $$$"""{"value":72.5,"unit":"kg","system":"{{{Ucum}}}","code":"kg","extension":[{"url":"{{{PrecisionUrl}}}","valueInteger":1}]}""");

        var result = _converter.ToOpenEhr(source, "DV_QUANTITY", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        var dv = result.Value.ShouldBeOfType<DvQuantity>();
        dv.Magnitude.ShouldBe(72.5);
        dv.Units.ShouldBe("kg");
        dv.UnitsSystem.ShouldBe(Ucum);
        dv.UnitsDisplayName.ShouldBe("kg");
        dv.Precision.ShouldBe(1);
        dv.MagnitudeStatus.ShouldBeNull();
        dv.Accuracy.ShouldBeNull();
        dv.AccuracyIsPercent.ShouldBeNull();
    }

    [Fact]
    public void GivenComparatorAndAccuracyFixture02_WhenToOpenEhr_ThenLosslessWithStatusAndAbsoluteAccuracy()
    {
        var source = FhirOf("Quantity", $$$"""{"value":0.5,"comparator":"<","unit":"mg","system":"{{{Ucum}}}","code":"mg","extension":[{"url":"{{{AccuracyUrl}}}","valueQuantity":{"value":0.05,"system":"{{{Ucum}}}","code":"mg"}}]}""", FhirVersion.R5);

        var result = _converter.ToOpenEhr(source, "DV_QUANTITY", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        var dv = result.Value.ShouldBeOfType<DvQuantity>();
        dv.MagnitudeStatus.ShouldBe("<");
        dv.Accuracy.ShouldBe(0.05);
        dv.AccuracyIsPercent.ShouldBe(false);
    }

    [Fact]
    public void GivenPercentAccuracy_WhenToOpenEhr_ThenAccuracyIsPercentTrue()
    {
        var source = FhirOf("Quantity", $$$"""{"value":120,"system":"{{{Ucum}}}","code":"mm[Hg]","extension":[{"url":"{{{AccuracyUrl}}}","valueQuantity":{"value":10,"system":"{{{Ucum}}}","code":"%"}}]}""");

        var result = _converter.ToOpenEhr(source, "DV_QUANTITY", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        var dv = result.Value.ShouldBeOfType<DvQuantity>();
        dv.Accuracy.ShouldBe(10.0);
        dv.AccuracyIsPercent.ShouldBe(true);
    }

    [Fact]
    public void GivenComparatorAdFixture04_WhenToOpenEhr_ThenStatusDroppedAtAdRow()
    {
        var source = FhirOf("Quantity", $$$"""{"value":250,"comparator":"ad","unit":"mL","system":"{{{Ucum}}}","code":"mL"}""");

        var result = _converter.ToOpenEhr(source, "DV_QUANTITY", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        var dv = result.Value.ShouldBeOfType<DvQuantity>();
        dv.Magnitude.ShouldBe(250);
        dv.MagnitudeStatus.ShouldBeNull();
        result.ShouldHaveIssues(Warning("Quantity.comparator[ad]", "dv-quantity-to-quantity#fhir:quantity.comparator.ad"));
    }

    [Fact]
    public void GivenPercentUnitAccuracyFixture05_WhenToOpenEhr_ThenFlagLeftAbsentAndReported()
    {
        var source = FhirOf("Quantity", $$$"""{"value":45,"unit":"%","system":"{{{Ucum}}}","code":"%","extension":[{"url":"{{{AccuracyUrl}}}","valueQuantity":{"value":2,"system":"{{{Ucum}}}","code":"%"}}]}""");

        var result = _converter.ToOpenEhr(source, "DV_QUANTITY", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        var dv = result.Value.ShouldBeOfType<DvQuantity>();
        dv.Accuracy.ShouldBe(2.0);
        dv.AccuracyIsPercent.ShouldBeNull();
        result.ShouldHaveIssues(Warning("Quantity.extension[quantity-accuracy][percent-unit]", Row + "accuracy-is-percent.percent-unit"));
    }

    [Fact]
    public void GivenAccuracyInAnotherUnit_WhenToOpenEhr_ThenAccuracyDroppedAndReported()
    {
        var source = FhirOf("Quantity", $$$"""{"value":5,"system":"{{{Ucum}}}","code":"mg","extension":[{"url":"{{{AccuracyUrl}}}","valueQuantity":{"value":1,"system":"{{{Ucum}}}","code":"g"}}]}""");

        var result = _converter.ToOpenEhr(source, "DV_QUANTITY", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.Value.ShouldBeOfType<DvQuantity>().Accuracy.ShouldBeNull();
        result.ShouldHaveIssues(Warning("Quantity.extension[quantity-accuracy].code", Row + "accuracy"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenCodeBuiltNonFiniteAccuracyWithoutAStringCode_WhenToOpenEhr_ThenUnmapped(bool numericCode)
    {
        var node = JsonNode.Parse($$$"""{"value":5,"system":"{{{Ucum}}}","code":"mg","extension":[{"url":"{{{AccuracyUrl}}}","valueQuantity":{"value":0}}]}""")!.AsObject();
        var accuracy = node["extension"]![0]!["valueQuantity"]!.AsObject();
        accuracy["value"] = JsonValue.Create(double.NaN);
        if (numericCode)
        {
            accuracy["code"] = 7;
        }

        var result = _converter.ToOpenEhr(new FhirValue("Quantity", FhirVersion.R4, node, primitiveElement: null), "DV_QUANTITY", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Quantity.extension[quantity-accuracy].value", Row + "accuracy"));
    }

    [Theory]
    [InlineData("mg")]
    [InlineData("%")]
    public void GivenAccuracyInAnotherSystem_WhenToOpenEhr_ThenAccuracyDroppedAndReported(string code)
    {
        var source = FhirOf("Quantity", $$$"""{"value":5,"system":"{{{Ucum}}}","code":"mg","extension":[{"url":"{{{AccuracyUrl}}}","valueQuantity":{"value":2,"system":"urn:local","code":"{{{code}}}"}}]}""");

        var result = _converter.ToOpenEhr(source, "DV_QUANTITY", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.Value.ShouldBeOfType<DvQuantity>().Accuracy.ShouldBeNull();
        result.ShouldHaveIssues(Warning("Quantity.extension[quantity-accuracy].system", Row + "accuracy"));
    }

    [Fact]
    public void GivenAbsentSystem_WhenToOpenEhr_ThenUnitsSystemStaysAbsentLosslessly()
    {
        var result = _converter.ToOpenEhr(FhirOf("Quantity", """{"value":5,"code":"mg"}"""), "DV_QUANTITY", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Value.ShouldBeOfType<DvQuantity>().UnitsSystem.ShouldBeNull();
    }

    [Theory]
    [InlineData("""{"code":"mg"}""", "Quantity.value[absent]", "magnitude")]
    [InlineData("""{"value":5}""", "Quantity.code[absent]", "units")]
    [InlineData("""{"value":"5","code":"mg"}""", "Quantity.value", "magnitude")]
    [InlineData("""{"value":5,"code":7}""", "Quantity.code", "units")]
    [InlineData("""{"value":5,"code":"mg","comparator":"~"}""", "Quantity.comparator", "magnitude_status")]
    [InlineData("""{"value":1e400,"code":"mg"}""", "Quantity.value", "magnitude")]
    [InlineData("[5]", "Quantity", "magnitude")]
    public void GivenInvalidQuantity_WhenToOpenEhr_ThenUnmappedAtTheOffendingField(string json, string path, string row)
    {
        var result = _converter.ToOpenEhr(FhirOf("Quantity", json), "DV_QUANTITY", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal(path, Row + row));
    }

    [Theory]
    [InlineData("""{"url":"http://hl7.org/fhir/StructureDefinition/quantity-precision","valueInteger":-1}""")]
    [InlineData("""{"url":"http://hl7.org/fhir/StructureDefinition/quantity-precision","valueInteger":1.5}""")]
    [InlineData("""{"url":"http://hl7.org/fhir/StructureDefinition/quantity-precision","valueString":"1"}""")]
    public void GivenMalformedPrecisionExtension_WhenToOpenEhr_ThenUnmappedAtPrecisionRow(string extension)
    {
        var result = _converter.ToOpenEhr(FhirOf("Quantity", $$$"""{"value":5,"code":"mg","extension":[{{{extension}}}]}"""), "DV_QUANTITY", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Quantity.extension[quantity-precision]", Row + "precision"));
    }

    [Fact]
    public void GivenUnknownMembersAndExtensions_WhenToOpenEhr_ThenEachDropReportedWithoutRow()
    {
        var source = FhirOf("Quantity", """{"id":"q1","value":5,"code":"mg","extension":[{"url":"http://example.org/x","valueString":"y"}]}""");

        var result = _converter.ToOpenEhr(source, "DV_QUANTITY", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.Value.ShouldBeOfType<DvQuantity>().Magnitude.ShouldBe(5);
        result.ShouldHaveIssues(Warning("Quantity.id", null), Warning("Quantity.extension[http://example.org/x]", null));
    }

    [Fact]
    public void GivenUnsupportedFhirTarget_WhenToFhirDvQuantity_ThenUnmappedByDispatch()
    {
        var result = _converter.ToFhir(Weight(), "Count", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_QUANTITY", null));
    }
}
