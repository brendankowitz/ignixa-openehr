// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Fhir.DataTypes.Tests.ConversionAssertions;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests;

/// <summary>
/// DV_PROPORTION to FHIR Ratio (IG mapping <c>dv-proportion-to-ratio</c>), outbound only. The literal pair
/// mirrors the RI fixture <c>dv-proportion-to-ratio/01-percent</c> (toFhir only).
/// </summary>
public class DataTypeConverterProportionTests
{
    private const string Row = "dv-proportion-to-ratio#dv-proportion.";

    private readonly DataTypeConverter _converter = new();

    [Fact]
    public void GivenPercentFixture01_WhenToFhirRatio_ThenRatioProducedAndKindDropReported()
    {
        var source = new DvProportion { Numerator = 45, Denominator = 100, Type = 2, Precision = 0 };

        var result = _converter.ToFhir(source, "Ratio", ConversionOptions.Default);

        result.ShouldBeLossy("Ratio", $$$"""{"numerator":{"value":45,"extension":[{"url":"{{{PrecisionUrl}}}","valueInteger":0}]},"denominator":{"value":100}}""");
        result.ShouldHaveIssues(Warning("DV_PROPORTION.type", Row + "type"));
    }

    [Theory]
    [InlineData(3, 1, 2)]
    [InlineData(4, 3, 2)]
    [InlineData(4, 1, 2)]
    [InlineData(4, 4, 2)]
    [InlineData(4, -3, 2)]
    public void GivenFraction_WhenToFhirRatio_ThenNoRenderingAndFractionKindDropReported(int type, double numerator, double denominator)
    {
        // The IG gives the fraction display directive no FHIR home, so only the ratio itself is carried.
        var source = new DvProportion { Numerator = numerator, Denominator = denominator, Type = type };

        var result = _converter.ToFhir(source, "Ratio", ConversionOptions.Default);

        var n = numerator.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var d = denominator.ToString(System.Globalization.CultureInfo.InvariantCulture);
        result.ShouldBeLossy("Ratio", $$$"""{"numerator":{"value":{{{n}}}},"denominator":{"value":{{{d}}}}}""");
        result.ShouldHaveIssues(Warning("DV_PROPORTION.type", Row + "type"));
    }

    [Theory]
    [InlineData(5, 0, "DV_PROPORTION.type", "type")]
    [InlineData(0, 0, "DV_PROPORTION.denominator", "denominator")]
    public void GivenInvalidProportion_WhenToFhirRatio_ThenUnmapped(int type, double denominator, string path, string row)
    {
        var result = _converter.ToFhir(new DvProportion { Numerator = 1, Denominator = denominator == 0 && type == 5 ? 1 : denominator, Type = type }, "Ratio", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.Issues.ShouldContain(i => i.Path == path && i.Severity == ConversionIssueSeverity.Fatal && i.LedgerRow == Row + row);
    }

    [Fact]
    public void GivenNonIntegralFraction_WhenToFhirRatio_ThenUnmappedAtTypeRow()
    {
        var result = _converter.ToFhir(new DvProportion { Numerator = 1.5, Denominator = 2, Type = 3 }, "Ratio", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Warning("DV_PROPORTION.type", Row + "type"), Fatal("DV_PROPORTION.type[fraction]", Row + "type"));
    }

    [Fact]
    public void GivenNonFiniteNumerator_WhenToFhirRatio_ThenUnmappedAtNumeratorRow()
    {
        var result = _converter.ToFhir(new DvProportion { Numerator = double.NaN, Denominator = 1, Type = 0 }, "Ratio", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.Issues.ShouldContain(i => i.Path == "DV_PROPORTION.numerator" && i.LedgerRow == Row + "numerator");
    }

    [Fact]
    public void GivenInheritedFields_WhenToFhirRatio_ThenEachDropReportedWithoutRow()
    {
        var source = new DvProportion
        {
            Numerator = 1,
            Denominator = 1,
            Type = 1,
            MagnitudeStatus = "<",
            Accuracy = 0.1,
            NormalRange = new DvInterval<DvOrdered> { LowerUnbounded = true, UpperUnbounded = true },
            OtherReferenceRanges = [new ReferenceRange<DvOrdered>()],
            NormalStatus = new CodePhrase { CodeString = "N" },
        };

        var result = _converter.ToFhir(source, "Ratio", ConversionOptions.Default);

        result.ShouldBeLossy("Ratio", """{"numerator":{"value":1},"denominator":{"value":1}}""");
        result.ShouldHaveIssues(
            Warning("DV_PROPORTION.type", Row + "type"),
            Warning("DV_PROPORTION.magnitude_status", null),
            Warning("DV_PROPORTION.accuracy", null),
            Warning("DV_PROPORTION.normal_range", null),
            Warning("DV_PROPORTION.other_reference_ranges", null),
            Warning("DV_PROPORTION.normal_status", null));
    }

    [Fact]
    public void GivenPrecisionBelowMinusOne_WhenToFhirRatio_ThenUnmappedAtPrecisionRow()
    {
        var result = _converter.ToFhir(new DvProportion { Numerator = 1, Denominator = 1, Type = 1, Precision = -3 }, "Ratio", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.Issues.ShouldContain(i => i.Path == "DV_PROPORTION.precision" && i.LedgerRow == Row + "precision");
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 50)]
    public void GivenKindDenominatorViolated_WhenToFhirRatio_ThenUnmappedAtDenominatorRow(int type, double denominator)
    {
        var result = _converter.ToFhir(new DvProportion { Numerator = 1, Denominator = denominator, Type = type }, "Ratio", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.Issues.ShouldContain(i => i.Path == "DV_PROPORTION.denominator" && i.Severity == ConversionIssueSeverity.Fatal && i.LedgerRow == Row + "denominator");
    }

    [Fact]
    public void GivenAnyRatio_WhenToOpenEhrDvProportion_ThenUnmappedBecauseTypeIsUnsourceable()
    {
        var source = FhirOf("Ratio", $$$"""{"numerator":{"value":45},"denominator":{"value":100}}""");

        var result = _converter.ToOpenEhr(source, "DV_PROPORTION", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Ratio", Row + "type"));
    }
}
