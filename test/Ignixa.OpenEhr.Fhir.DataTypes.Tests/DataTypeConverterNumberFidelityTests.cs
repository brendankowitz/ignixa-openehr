// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Fhir.DataTypes.Tests.ConversionAssertions;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests;

/// <summary>
/// Reading a raw FHIR JSON number into an RM double or decimal: the number's exact decimal value is compared
/// with the decimal the RM value round-trips to. Trailing zeros, scale and exponent form are not changes; a
/// nonzero rounding is a warning; a value that becomes zero, changes sign or leaves the target's range is fatal.
/// </summary>
public class DataTypeConverterNumberFidelityTests
{
    private const string QuantityMagnitudeRow = "dv-quantity-to-quantity#dv-quantity.magnitude";
    private const string QuantityAccuracyRow = "dv-quantity-to-quantity#dv-quantity.accuracy";
    private const string MoneyMagnitudeRow = "dv-quantity-to-money#dv-quantity.money.magnitude";
    private const string DurationValueRow = "dv-duration-to-duration#dv-duration.value";
    private const string DurationMsRow = "dv-duration-to-duration#fhir:duration.value.ms";
    private const string QuantityAccuracyPath = "Quantity.extension[quantity-accuracy]";
    private const string DurationAccuracyPath = "Duration.extension[quantity-accuracy]";

    private readonly DataTypeConverter _converter = new();

    [Theory]
    [InlineData("0.1", 0.1)]
    [InlineData("1.50", 1.5)]
    [InlineData("1.5e0", 1.5)]
    [InlineData("15E-1", 1.5)]
    [InlineData("0.00150e3", 1.5)]
    [InlineData("-0", 0d)]
    [InlineData("1e300", 1e300)]
    [InlineData("9007199254740992", 9007199254740992d)]
    public void GivenQuantityValueTheDoubleHoldsExactly_WhenToOpenEhr_ThenLosslessWhateverTheLexicalForm(string number, double expected)
    {
        var result = ReadQuantity($$"""{"value":{{number}},"system":"{{Ucum}}","code":"mg"}""");

        result.Issues.ShouldBeEmpty();
        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Value.ShouldBeOfType<DvQuantity>().Magnitude.ShouldBe(expected);
    }

    [Fact]
    public void GivenQuantityValueBeyondDoublePrecision_WhenToOpenEhr_ThenRoundedWithWarning()
    {
        var result = ReadQuantity($$"""{"value":0.1000000000000000000001,"system":"{{Ucum}}","code":"mg"}""");

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("Quantity.value[rounded]", QuantityMagnitudeRow));
        result.Value.ShouldBeOfType<DvQuantity>().Magnitude.ShouldBe(0.1);
    }

    [Theory]
    [InlineData("1e-400")]
    [InlineData("-1e-400")]
    [InlineData("-4.9e-325")]
    public void GivenNonzeroQuantityValueThatUnderflowsToZero_WhenToOpenEhr_ThenUnmapped(string number)
    {
        var result = ReadQuantity($$"""{"value":{{number}},"system":"{{Ucum}}","code":"mg"}""");

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Quantity.value[rounded]", QuantityMagnitudeRow));
    }

    [Fact]
    public void GivenSubnormalQuantityValueThatRoundsToNonzero_WhenToOpenEhr_ThenRoundedNotRefused()
    {
        var result = ReadQuantity($$"""{"value":4e-324,"system":"{{Ucum}}","code":"mg"}""");

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("Quantity.value[rounded]", QuantityMagnitudeRow));
        result.Value.ShouldBeOfType<DvQuantity>().Magnitude.ShouldBe(double.Epsilon);
    }

    [Fact]
    public void GivenSimpleQuantityValueBeyondDoublePrecision_WhenToOpenEhr_ThenRoundedWithWarning()
    {
        var result = _converter.ToOpenEhr(
            FhirOf("SimpleQuantity", $$"""{"value":9007199254740993,"system":"{{Ucum}}","code":"mg"}"""),
            "DV_QUANTITY",
            ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("SimpleQuantity.value[rounded]", "dv-quantity-to-simple-quantity#dv-quantity.simple.value"));
        result.Value.ShouldBeOfType<DvQuantity>().Magnitude.ShouldBe(9007199254740992d);
    }

    [Fact]
    public void GivenMoneyValueBeyondDoublePrecision_WhenToOpenEhr_ThenRoundedWithWarning()
    {
        var result = _converter.ToOpenEhr(FhirOf("Money", """{"value":9007199254740993,"currency":"EUR"}"""), "DV_QUANTITY", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("Money.value[rounded]", MoneyMagnitudeRow));
        result.Value.ShouldBeOfType<DvQuantity>().Magnitude.ShouldBe(9007199254740992d);
    }

    [Theory]
    [InlineData("12.50")]
    [InlineData("1.25e1")]
    public void GivenMoneyValueWithTrailingZerosOrExponent_WhenToOpenEhr_ThenLossless(string number)
    {
        var result = _converter.ToOpenEhr(FhirOf("Money", $$"""{"value":{{number}},"currency":"EUR"}"""), "DV_QUANTITY", ConversionOptions.Default);

        result.Issues.ShouldBeEmpty();
        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Value.ShouldBeOfType<DvQuantity>().Magnitude.ShouldBe(12.5);
    }

    [Fact]
    public void GivenMoneyValueThatUnderflowsToZero_WhenToOpenEhr_ThenUnmapped()
    {
        var result = _converter.ToOpenEhr(FhirOf("Money", """{"value":1e-400,"currency":"EUR"}"""), "DV_QUANTITY", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Money.value[rounded]", MoneyMagnitudeRow));
    }

    [Fact]
    public void GivenQuantityAccuracyBeyondDoublePrecision_WhenToOpenEhr_ThenRoundedWithWarning()
    {
        var result = ReadQuantity(QuantityWithAccuracy("0.1000000000000000000001"));

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning(QuantityAccuracyPath + ".value[rounded]", QuantityAccuracyRow));
        result.Value.ShouldBeOfType<DvQuantity>().Accuracy.ShouldBe(0.1);
    }

    [Theory]
    [InlineData("0.50")]
    [InlineData("5e-1")]
    public void GivenQuantityAccuracyWithTrailingZerosOrExponent_WhenToOpenEhr_ThenLossless(string number)
    {
        var result = ReadQuantity(QuantityWithAccuracy(number));

        result.Issues.ShouldBeEmpty();
        result.Value.ShouldBeOfType<DvQuantity>().Accuracy.ShouldBe(0.5);
    }

    [Theory]
    [InlineData("1e-400", "[rounded]")]
    [InlineData("1e400", "")]
    public void GivenQuantityAccuracyTheDoubleCannotHold_WhenToOpenEhr_ThenUnmapped(string number, string qualifier)
    {
        var result = ReadQuantity(QuantityWithAccuracy(number));

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal(QuantityAccuracyPath + ".value" + qualifier, QuantityAccuracyRow));
    }

    [Theory]
    [InlineData("30", "min", "PT30M")]
    [InlineData("30.0", "min", "PT30M")]
    [InlineData("3.00e1", "min", "PT30M")]
    [InlineData("1e-28", "s", "PT0.0000000000000000000000000001S")]
    [InlineData("0.5000", "s", "PT0.5000S")]
    public void GivenDurationValueTheDecimalHoldsExactly_WhenToOpenEhr_ThenLossless(string number, string code, string expected)
    {
        var result = ReadDuration(number, code);

        result.Issues.ShouldBeEmpty();
        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Value.ShouldBeOfType<DvDuration>().Value.ShouldBe(expected);
    }

    [Theory]
    [InlineData("1e-29")]
    [InlineData("-1e-29")]
    [InlineData("4e-29")]
    public void GivenNonzeroDurationValueThatRoundsToZero_WhenToOpenEhr_ThenUnmapped(string number)
    {
        var result = ReadDuration(number, "s");

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Duration.value[rounded]", DurationValueRow));
    }

    [Fact]
    public void GivenDurationValueBeyondDecimalPrecision_WhenToOpenEhr_ThenRoundedWithWarning()
    {
        var result = ReadDuration("0.12345678901234567890123456789", "s");

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("Duration.value[rounded]", DurationValueRow));
        result.Value.ShouldBeOfType<DvDuration>().Value.ShouldBe("PT0.1234567890123456789012345679S");
    }

    [Fact]
    public void GivenMillisecondsThatRoundToZeroSeconds_WhenToOpenEhr_ThenUnmapped()
    {
        var result = ReadDuration("1e-26", "ms");

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(
            Warning("Duration.value[ms]", DurationMsRow),
            Warning("Duration.code[ms]", DurationMsRow),
            Fatal("Duration.value[rounded]", DurationMsRow));
    }

    [Fact]
    public void GivenMillisecondsBeyondDecimalPrecisionInSeconds_WhenToOpenEhr_ThenRoundedWithWarning()
    {
        var result = ReadDuration("1.234567890123456789012345678", "ms");

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(
            Warning("Duration.value[ms]", DurationMsRow),
            Warning("Duration.code[ms]", DurationMsRow),
            Warning("Duration.value[rounded]", DurationMsRow));
        result.Value.ShouldBeOfType<DvDuration>().Value.ShouldBe("PT0.0012345678901234567890123457S");
    }

    [Fact]
    public void GivenDurationAccuracyBeyondDoublePrecision_WhenToOpenEhr_ThenRoundedWithWarning()
    {
        var result = ReadDurationWithAccuracy("0.1000000000000000000001");

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning(DurationAccuracyPath + ".value[rounded]", null));
        result.Value.ShouldBeOfType<DvDuration>().Accuracy.ShouldBe(0.1);
    }

    [Fact]
    public void GivenDurationAccuracyThatUnderflowsToZero_WhenToOpenEhr_ThenUnmapped()
    {
        var result = ReadDurationWithAccuracy("1e-400");

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal(DurationAccuracyPath + ".value[rounded]", null));
    }

    private static string QuantityWithAccuracy(string number) =>
        $$$"""{"value":5,"system":"{{{Ucum}}}","code":"mg","extension":[{"url":"{{{AccuracyUrl}}}","valueQuantity":{"value":{{{number}}},"system":"{{{Ucum}}}","code":"mg"}}]}""";

    private ConversionResult<object> ReadQuantity(string json) =>
        _converter.ToOpenEhr(FhirOf("Quantity", json), "DV_QUANTITY", ConversionOptions.Default);

    private ConversionResult<object> ReadDuration(string number, string code) =>
        _converter.ToOpenEhr(FhirOf("Duration", $$"""{"value":{{number}},"system":"{{Ucum}}","code":"{{code}}"}"""), "DV_DURATION", ConversionOptions.Default);

    private ConversionResult<object> ReadDurationWithAccuracy(string number) =>
        _converter.ToOpenEhr(
            FhirOf("Duration", $$$"""{"value":30,"system":"{{{Ucum}}}","code":"min","extension":[{"url":"{{{AccuracyUrl}}}","valueQuantity":{"value":{{{number}}},"system":"{{{Ucum}}}","code":"min"}}]}"""),
            "DV_DURATION",
            ConversionOptions.Default);
}
