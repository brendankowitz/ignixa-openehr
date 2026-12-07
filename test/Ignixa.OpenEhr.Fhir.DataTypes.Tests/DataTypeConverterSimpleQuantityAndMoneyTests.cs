// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.Abstractions;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Fhir.DataTypes.Tests.ConversionAssertions;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests;

/// <summary>
/// DV_QUANTITY to FHIR SimpleQuantity (IG mapping <c>dv-quantity-to-simple-quantity</c>) and Money (IG
/// mapping <c>dv-quantity-to-money</c>). Literal pairs mirror the RI fixtures <c>dv-quantity-to-simple-quantity/01..02</c>
/// and <c>dv-quantity-to-money/01</c>.
/// </summary>
public class DataTypeConverterSimpleQuantityAndMoneyTests
{
    private const string SimpleRow = "dv-quantity-to-simple-quantity#dv-quantity.simple.";
    private const string QuantityRow = "dv-quantity-to-quantity#dv-quantity.";
    private const string MoneyRow = "dv-quantity-to-money#dv-quantity.money.";
    private const string Iso4217 = "urn:iso:std:iso:4217";

    private readonly DataTypeConverter _converter = new();

    private static DvQuantity Dose(string? status = null) =>
        new() { Magnitude = 500, Units = "mg", UnitsSystem = Ucum, UnitsDisplayName = "mg", MagnitudeStatus = status };

    [Fact]
    public void GivenDoseFixture01_WhenToFhirSimpleQuantity_ThenLossless()
    {
        _converter.ToFhir(Dose(), "SimpleQuantity", ConversionOptions.Default)
            .ShouldBeLossless("SimpleQuantity", $$$"""{"value":500,"unit":"mg","system":"{{{Ucum}}}","code":"mg"}""");
    }

    [Theory]
    [InlineData(">")]
    [InlineData("~")]
    public void GivenStatusInSimpleQuantitySlotFixture02_WhenToFhir_ThenProducedWithoutStatusAndLossReported(string status)
    {
        var result = _converter.ToFhir(Dose(status), "SimpleQuantity", ConversionOptions.Default);

        result.ShouldBeLossy("SimpleQuantity", $$$"""{"value":500,"unit":"mg","system":"{{{Ucum}}}","code":"mg"}""");
        result.ShouldHaveIssues(Warning("DV_QUANTITY.magnitude_status", SimpleRow + "magnitude_status"));
    }

    [Fact]
    public void GivenPrecisionAndAccuracy_WhenToFhirSimpleQuantity_ThenBothExtensionsCarried()
    {
        var source = new DvQuantity { Magnitude = 1.5, Units = "g", UnitsSystem = Ucum, Precision = 1, Accuracy = 0.1 };

        _converter.ToFhir(source, "SimpleQuantity", ConversionOptions.Default).ShouldBeLossless(
            "SimpleQuantity",
            $$$"""{"value":1.5,"system":"{{{Ucum}}}","code":"g","extension":[{"url":"{{{PrecisionUrl}}}","valueInteger":1},{"url":"{{{AccuracyUrl}}}","valueQuantity":{"value":0.1,"system":"{{{Ucum}}}","code":"g"}}]}""");
    }

    [Fact]
    public void GivenMissingUnitsSystem_WhenToFhirSimpleQuantity_ThenUcumSuppliedWithIssueAtQuantityRow()
    {
        var result = _converter.ToFhir(new DvQuantity { Magnitude = 2, Units = "g" }, "SimpleQuantity", ConversionOptions.Default);

        result.ShouldBeLossy("SimpleQuantity", $$$"""{"value":2,"system":"{{{Ucum}}}","code":"g"}""");
        result.ShouldHaveIssues(Warning("DV_QUANTITY.units_system", QuantityRow + "units_system"));
    }

    [Fact]
    public void GivenDoseFixture01_WhenSimpleQuantityToOpenEhr_ThenLossless()
    {
        var result = _converter.ToOpenEhr(FhirOf("SimpleQuantity", $$$"""{"value":500,"unit":"mg","system":"{{{Ucum}}}","code":"mg"}"""), "DV_QUANTITY", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        var dv = result.Value.ShouldBeOfType<DvQuantity>();
        dv.Magnitude.ShouldBe(500);
        dv.Units.ShouldBe("mg");
        dv.UnitsDisplayName.ShouldBe("mg");
    }

    [Fact]
    public void GivenSimpleQuantityWithComparator_WhenToOpenEhr_ThenUnmappedAsProfileViolation()
    {
        var result = _converter.ToOpenEhr(FhirOf("SimpleQuantity", """{"value":5,"comparator":"<","code":"mg"}"""), "DV_QUANTITY", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("SimpleQuantity.comparator", SimpleRow + "magnitude_status"));
    }

    [Fact]
    public void GivenSimpleQuantityWithoutValue_WhenToOpenEhr_ThenUnmappedAtSimpleValueRow()
    {
        var result = _converter.ToOpenEhr(FhirOf("SimpleQuantity", """{"code":"mg"}"""), "DV_QUANTITY", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("SimpleQuantity.value[absent]", SimpleRow + "value"));
    }

    [Fact]
    public void GivenAmountWithoutUnitsSystem_WhenToFhirMoney_ThenUnmappedAtNotIso4217Row()
    {
        var source = new DvQuantity { Magnitude = 125.0, Units = "EUR" };

        var result = _converter.ToFhir(source, "Money", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_QUANTITY.units_system", MoneyRow + "units_system.not-iso-4217"));
    }

    [Fact]
    public void GivenConsultationFeeFixture01_WhenToFhirMoney_ThenIso4217SystemCarriedByTheCurrencyBindingLosslessly()
    {
        var source = new DvQuantity { Magnitude = 125.0, Units = "EUR", UnitsSystem = Iso4217 };

        // IG f2e891a row dv-quantity.money.units_system is lossless/lossless: the constant is entailed by
        // currency's required binding and supplied back on read. The RI at 048cb61 still warns here.
        _converter.ToFhir(source, "Money", ConversionOptions.Default).ShouldBeLossless("Money", """{"value":125,"currency":"EUR"}""");
    }

    [Fact]
    public void GivenDisplayNameAndPrecision_WhenToFhirMoney_ThenPrecisionAndRenderedCurrencyCarried()
    {
        var source = new DvQuantity { Magnitude = 12.5, Units = "EUR", UnitsSystem = Iso4217, UnitsDisplayName = "€", Precision = 2 };

        _converter.ToFhir(source, "Money", ConversionOptions.Default).ShouldBeLossless(
            "Money",
            $$$"""{"value":12.5,"_value":{"extension":[{"url":"{{{PrecisionUrl}}}","valueInteger":2}]},"currency":"EUR","_currency":{"extension":[{"url":"{{{RenderedValueUrl}}}","valueString":"€"}]}}""");
    }

    [Theory]
    [InlineData(FhirVersion.R4)]
    [InlineData(FhirVersion.R5)]
    public void GivenDisplayNameAndPrecision_WhenMoneyRoundTripsInEitherFhirVersion_ThenEveryFieldReturnsLosslessly(FhirVersion version)
    {
        var options = ConversionOptions.Default with { FhirVersion = version };
        var source = new DvQuantity { Magnitude = 12.5, Units = "EUR", UnitsSystem = Iso4217, UnitsDisplayName = "€", Precision = 2 };

        var fhir = _converter.ToFhir(source, "Money", options).ShouldBeLossless(
            "Money",
            $$$"""{"value":12.5,"_value":{"extension":[{"url":"{{{PrecisionUrl}}}","valueInteger":2}]},"currency":"EUR","_currency":{"extension":[{"url":"{{{RenderedValueUrl}}}","valueString":"€"}]}}""");
        fhir.FhirVersion.ShouldBe(version);
        var back = _converter.ToOpenEhr(fhir, "DV_QUANTITY", options);

        back.Issues.ShouldBeEmpty();
        back.Fidelity.ShouldBe(Fidelity.Lossless);
        var dv = back.Value.ShouldBeOfType<DvQuantity>();
        dv.Magnitude.ShouldBe(12.5);
        dv.Units.ShouldBe("EUR");
        dv.UnitsSystem.ShouldBe(Iso4217);
        dv.UnitsDisplayName.ShouldBe("€");
        dv.Precision.ShouldBe(2);
    }

    [Theory]
    [InlineData("http://unitsofmeasure.org")]
    [InlineData("urn:iso:std:iso:4217:2015")]
    public void GivenIncompatibleUnitsSystem_WhenToFhirMoney_ThenUnmappedAtNotIso4217Row(string system)
    {
        var result = _converter.ToFhir(new DvQuantity { Magnitude = 1, Units = "EUR", UnitsSystem = system }, "Money", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_QUANTITY.units_system", MoneyRow + "units_system.not-iso-4217"));
    }

    [Theory]
    [InlineData("eur")]
    [InlineData("EURO")]
    [InlineData(null)]
    public void GivenNonCurrencyUnits_WhenToFhirMoney_ThenUnmappedAtMoneyUnitsRow(string? units)
    {
        var result = _converter.ToFhir(new DvQuantity { Magnitude = 1, Units = units, UnitsSystem = Iso4217 }, "Money", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_QUANTITY.units", MoneyRow + "units"));
    }

    [Fact]
    public void GivenStatusAccuracyAndRanges_WhenToFhirMoney_ThenEachDropReportedAtItsUnmappedMoneyRow()
    {
        // IG f2e891a rows dv-quantity.money.magnitude_status, accuracy, normal_range, other_reference_ranges and
        // normal_status: unmapped/unmapped, settled.
        var source = new DvQuantity
        {
            Magnitude = 10,
            Units = "USD",
            UnitsSystem = Iso4217,
            MagnitudeStatus = "<",
            Accuracy = 0.5,
            AccuracyIsPercent = false,
            NormalRange = new DvInterval<DvOrdered> { LowerUnbounded = true, UpperUnbounded = true },
            OtherReferenceRanges = [new ReferenceRange<DvOrdered>()],
            NormalStatus = new CodePhrase { CodeString = "H" },
        };

        var result = _converter.ToFhir(source, "Money", ConversionOptions.Default);

        result.ShouldBeLossy("Money", """{"value":10,"currency":"USD"}""");
        result.ShouldHaveIssues(
            Warning("DV_QUANTITY.magnitude_status", MoneyRow + "magnitude_status"),
            Warning("DV_QUANTITY.accuracy", MoneyRow + "accuracy"),
            Warning("DV_QUANTITY.normal_range", MoneyRow + "normal_range"),
            Warning("DV_QUANTITY.other_reference_ranges", MoneyRow + "other_reference_ranges"),
            Warning("DV_QUANTITY.normal_status", MoneyRow + "normal_status"));
    }

    [Fact]
    public void GivenNegativePrecisionBelowMinusOne_WhenToFhirMoney_ThenUnmappedAtMoneyPrecisionRow()
    {
        var result = _converter.ToFhir(new DvQuantity { Magnitude = 1, Units = "EUR", UnitsSystem = Iso4217, Precision = -2 }, "Money", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_QUANTITY.precision", MoneyRow + "precision"));
    }

    [Fact]
    public void GivenConsultationFeeFixture01_WhenMoneyToOpenEhr_ThenLosslessIso4217Quantity()
    {
        var result = _converter.ToOpenEhr(FhirOf("Money", """{"value":125.0,"currency":"EUR"}"""), "DV_QUANTITY", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        var dv = result.Value.ShouldBeOfType<DvQuantity>();
        dv.Magnitude.ShouldBe(125.0);
        dv.Units.ShouldBe("EUR");
        dv.UnitsSystem.ShouldBe(Iso4217);
        dv.UnitsDisplayName.ShouldBeNull();
        dv.Precision.ShouldBeNull();
    }

    [Fact]
    public void GivenMoneyWithPrecisionExtension_WhenToOpenEhr_ThenPrecisionRestored()
    {
        var json = $$$"""{"value":12.5,"_value":{"extension":[{"url":"{{{PrecisionUrl}}}","valueInteger":2}]},"currency":"EUR"}""";

        var result = _converter.ToOpenEhr(FhirOf("Money", json), "DV_QUANTITY", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Value.ShouldBeOfType<DvQuantity>().Precision.ShouldBe(2);
    }

    [Fact]
    public void GivenMoneyWithInvalidPrecisionExtension_WhenToOpenEhr_ThenUnmappedAtMoneyPrecisionRow()
    {
        var json = $$$"""{"value":12.5,"_value":{"extension":[{"url":"{{{PrecisionUrl}}}","valueInteger":-2}]},"currency":"EUR"}""";

        var result = _converter.ToOpenEhr(FhirOf("Money", json), "DV_QUANTITY", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Money._value.extension[quantity-precision]", MoneyRow + "precision"));
    }

    [Fact]
    public void GivenRenderedCurrency_WhenMoneyToOpenEhr_ThenReadAsUnitsDisplayName()
    {
        // IG f2e891a row dv-quantity.money.units_display_name ↔ Money.currency.extension[rendered-value], lossless/lossless.
        var json = $$$"""{"value":12.5,"currency":"EUR","_currency":{"extension":[{"url":"{{{RenderedValueUrl}}}","valueString":"€"}]}}""";

        var result = _converter.ToOpenEhr(FhirOf("Money", json), "DV_QUANTITY", ConversionOptions.Default);

        result.Issues.ShouldBeEmpty();
        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Value.ShouldBeOfType<DvQuantity>().UnitsDisplayName.ShouldBe("€");
    }

    [Fact]
    public void GivenRenderedCurrencyWithoutValueString_WhenMoneyToOpenEhr_ThenUnmappedAtDisplayNameRow()
    {
        var json = $$$"""{"value":12.5,"currency":"EUR","_currency":{"extension":[{"url":"{{{RenderedValueUrl}}}","valueCode":"€"}]}}""";

        var result = _converter.ToOpenEhr(FhirOf("Money", json), "DV_QUANTITY", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Money._currency.extension[rendered-value]", MoneyRow + "units_display_name"));
    }

    [Theory]
    [InlineData("""{"currency":"EUR"}""", "Money.value[absent]", "magnitude")]
    [InlineData("""{"value":1}""", "Money.currency[absent]", "units")]
    [InlineData("""{"value":1,"currency":"eur"}""", "Money.currency", "units")]
    [InlineData("""{"value":"1","currency":"EUR"}""", "Money.value", "magnitude")]
    [InlineData("\"EUR\"", "Money", "magnitude")]
    public void GivenInvalidMoney_WhenToOpenEhr_ThenUnmappedAtTheOffendingField(string json, string path, string row)
    {
        var result = _converter.ToOpenEhr(FhirOf("Money", json), "DV_QUANTITY", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal(path, MoneyRow + row));
    }

    [Fact]
    public void GivenMoneyWithUnknownMembers_WhenToOpenEhr_ThenEachDropReported()
    {
        var json = """{"id":"m","value":1,"currency":"EUR","_currency":{"id":"c","extension":[{"url":"http://example.org/x","valueString":"y"}]}}""";

        var result = _converter.ToOpenEhr(FhirOf("Money", json), "DV_QUANTITY", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.Value.ShouldBeOfType<DvQuantity>().UnitsDisplayName.ShouldBeNull();
        result.ShouldHaveIssues(
            Warning("Money.id", null),
            Warning("Money._currency.id", null),
            Warning("Money._currency.extension[http://example.org/x]", null));
    }
}
