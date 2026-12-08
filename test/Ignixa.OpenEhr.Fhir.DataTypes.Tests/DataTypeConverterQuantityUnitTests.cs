// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Fhir.DataTypes.Tests.ConversionAssertions;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests;

/// <summary>
/// <see cref="ConversionOptions.QuantityUnit"/>: whether <c>Quantity.unit</c> may fall back to the UCUM
/// <c>units</c> when <c>units_display_name</c> is missing (the KDS Laborbericht results carry only units such
/// as <c>/nL</c>). A display name always wins. Quantity, SimpleQuantity and Range bounds share one writer.
/// </summary>
public class DataTypeConverterQuantityUnitTests
{
    private const string Iso4217 = "urn:iso:std:iso:4217";
    private const string LeukocytesJson = $$"""{"value":6.2,"unit":"/nL","system":"{{Ucum}}","code":"/nL"}""";
    private const string IntervalRow = "dv-interval-to-range#dv-interval.";

    private static readonly ConversionOptions Fallback = ConversionOptions.Default with { QuantityUnit = QuantityUnitPolicy.FallbackToUnits };

    private readonly DataTypeConverter _converter = new();

    [Fact]
    public void GivenKdsLeukocytesWithoutDisplayName_WhenToFhirQuantityWithFallback_ThenUnitsAreTheUnitLosslessly()
    {
        _converter.ToFhir(Leukocytes(6.2, displayName: null), "Quantity", Fallback).ShouldBeLossless("Quantity", LeukocytesJson);
    }

    [Fact]
    public void GivenKdsLeukocytesWithoutDisplayName_WhenToFhirQuantityByDefault_ThenNoUnitIsWritten()
    {
        _converter.ToFhir(Leukocytes(6.2, displayName: null), "Quantity", ConversionOptions.Default)
            .ShouldBeLossless("Quantity", $$"""{"value":6.2,"system":"{{Ucum}}","code":"/nL"}""");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void GivenBlankDisplayName_WhenToFhirQuantityWithFallback_ThenItCountsAsMissing(string displayName)
    {
        _converter.ToFhir(Leukocytes(6.2, displayName), "Quantity", Fallback).ShouldBeLossless("Quantity", LeukocytesJson);
    }

    [Fact]
    public void GivenDisplayName_WhenToFhirQuantityWithFallback_ThenTheDisplayNameWins()
    {
        _converter.ToFhir(Leukocytes(6.2, "Gpt/L"), "Quantity", Fallback)
            .ShouldBeLossless("Quantity", $$"""{"value":6.2,"unit":"Gpt/L","system":"{{Ucum}}","code":"/nL"}""");
    }

    [Fact]
    public void GivenKdsLeukocytesWithoutDisplayName_WhenToFhirSimpleQuantityWithFallback_ThenUnitsAreTheUnit()
    {
        _converter.ToFhir(Leukocytes(6.2, displayName: null), "SimpleQuantity", Fallback).ShouldBeLossless("SimpleQuantity", LeukocytesJson);
    }

    [Fact]
    public void GivenBoundsWithoutDisplayName_WhenToFhirRangeWithFallback_ThenEachBoundUnitIsTheUnits()
    {
        var source = new DvInterval<DvQuantity> { Lower = Leukocytes(3.9, null), Upper = Leukocytes(10.5, null), LowerIncluded = true, UpperIncluded = true };

        var result = _converter.ToFhir(source, "Range", Fallback);

        result.ShouldBeLossy(
            "Range",
            $$$"""{"low":{"value":3.9,"unit":"/nL","system":"{{{Ucum}}}","code":"/nL"},"high":{"value":10.5,"unit":"/nL","system":"{{{Ucum}}}","code":"/nL"}}""");
        result.ShouldHaveIssues(
            Warning("DV_INTERVAL.lower_included", IntervalRow + "lower_included"),
            Warning("DV_INTERVAL.upper_included", IntervalRow + "upper_included"));
    }

    [Fact]
    public void GivenBoundsWithoutDisplayName_WhenToFhirRangeByDefault_ThenNoBoundHasAUnit()
    {
        var source = new DvInterval<DvQuantity> { Lower = Leukocytes(3.9, null), Upper = Leukocytes(10.5, null), LowerIncluded = true, UpperIncluded = true };

        _converter.ToFhir(source, "Range", ConversionOptions.Default).ShouldBeLossy(
            "Range",
            $$$"""{"low":{"value":3.9,"system":"{{{Ucum}}}","code":"/nL"},"high":{"value":10.5,"system":"{{{Ucum}}}","code":"/nL"}}""");
    }

    [Fact]
    public void GivenMoneyWithoutDisplayName_WhenToFhirMoneyWithFallback_ThenNoRenderedCurrencyIsInvented()
    {
        var source = new DvQuantity { Magnitude = 125, Units = "EUR", UnitsSystem = Iso4217 };

        _converter.ToFhir(source, "Money", Fallback).ShouldBeLossless("Money", """{"value":125,"currency":"EUR"}""");
    }

    private static DvQuantity Leukocytes(double magnitude, string? displayName) =>
        new() { Magnitude = magnitude, Units = "/nL", UnitsSystem = Ucum, UnitsDisplayName = displayName };
}
