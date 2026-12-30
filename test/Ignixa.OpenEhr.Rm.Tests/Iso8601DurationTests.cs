// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;

namespace Ignixa.OpenEhr.Rm.Tests;

public class Iso8601DurationTests
{
    [Fact]
    public void GivenAllComponentsIncludingWeeks_WhenParsed_ThenEveryComponentIsCaptured()
    {
        Iso8601Duration duration = Iso8601Duration.Parse("P1Y2M3W4DT5H6M7.5S");

        duration.IsNegative.ShouldBeFalse();
        duration.Years.ShouldBe(1);
        duration.Months.ShouldBe(2);
        duration.Weeks.ShouldBe(3);
        duration.Days.ShouldBe(4);
        duration.Hours.ShouldBe(5);
        duration.Minutes.ShouldBe(6);
        duration.Seconds.ShouldBe(7.5m);
    }

    [Fact]
    public void GivenZeroSecondsDuration_WhenParsed_ThenOnlySecondsIsPresent()
    {
        Iso8601Duration duration = Iso8601Duration.Parse("PT0S");

        duration.Seconds.ShouldBe(0m);
        duration.Years.ShouldBeNull();
        duration.Months.ShouldBeNull();
        duration.Weeks.ShouldBeNull();
        duration.Days.ShouldBeNull();
        duration.Hours.ShouldBeNull();
        duration.Minutes.ShouldBeNull();
    }

    [Fact]
    public void GivenNegativeDuration_WhenParsed_ThenIsNegative()
    {
        Iso8601Duration duration = Iso8601Duration.Parse("-P1D");

        duration.IsNegative.ShouldBeTrue();
        duration.Days.ShouldBe(1);
    }

    [Fact]
    public void GivenMonthBeforeAndMinuteAfterT_WhenParsed_ThenTheyAreDistinguished()
    {
        Iso8601Duration duration = Iso8601Duration.Parse("P3MT4M");

        duration.Months.ShouldBe(3);
        duration.Minutes.ShouldBe(4);
    }

    [Theory]
    [InlineData("PT1,5S", "1.5")]
    [InlineData("PT0.250S", "0.250")]
    [InlineData("PT10S", "10")]
    public void GivenFractionalSeconds_WhenParsed_ThenValueAndScaleArePreserved(string text, string expected)
    {
        Iso8601Duration duration = Iso8601Duration.Parse(text);

        duration.Seconds!.Value.ToString(CultureInfo.InvariantCulture).ShouldBe(expected);
    }

    [Theory]
    [InlineData("P1Y", 1, null, null, null)]
    [InlineData("P12M", null, 12, null, null)]
    [InlineData("P2W", null, null, 2, null)]
    [InlineData("P10D", null, null, null, 10)]
    public void GivenSingleDateComponent_WhenParsed_ThenOnlyThatComponentIsSet(
        string text, int? years, int? months, int? weeks, int? days)
    {
        Iso8601Duration duration = Iso8601Duration.Parse(text);

        duration.Years.ShouldBe(years);
        duration.Months.ShouldBe(months);
        duration.Weeks.ShouldBe(weeks);
        duration.Days.ShouldBe(days);
    }

    [Theory]
    [InlineData("PT0.00000000000000000000000000001S")]
    [InlineData("PT0.0000000000000000000000000000000001S")]
    [InlineData("PT1.00000000000000000000000000001S")]
    [InlineData("PT79228162514264337593543950336S")]
    public void GivenSecondsThatCannotBeRepresentedExactly_WhenTryParsed_ThenRejectedInsteadOfRounded(string text)
    {
        Iso8601Duration.TryParse(text, out _).ShouldBeFalse();
        Should.Throw<FormatException>(() => Iso8601Duration.Parse(text)).Message.ShouldContain(text);
    }

    [Theory]
    [InlineData("PT007.50S", "7.50")]
    [InlineData("PT0.1234567890123456789012345678S", "0.1234567890123456789012345678")]
    public void GivenExactlyRepresentableSeconds_WhenParsed_ThenValueIsExact(string text, string expected)
    {
        Iso8601Duration.Parse(text).Seconds!.Value.ToString(CultureInfo.InvariantCulture).ShouldBe(expected);
    }

    [Theory]
    [InlineData("PT0.00000000000000000000000000000S", "0")]
    [InlineData("PT0.000000000000000000000000000000000000S", "0")]
    [InlineData("PT1.000000000000000000000000000000S", "1")]
    [InlineData("PT0.50000000000000000000000000000000S", "0.5")]
    [InlineData("PT12,3400000000000000000000000000000S", "12.34")]
    public void GivenExactValueWithExcessTrailingZeros_WhenParsed_ThenAcceptedWithSameNumericValue(string text, string expected)
    {
        Iso8601Duration.TryParse(text, out Iso8601Duration duration).ShouldBeTrue();

        duration.Seconds.ShouldBe(decimal.Parse(expected, CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("P")]
    [InlineData("-P")]
    [InlineData("PT")]
    [InlineData("P1DT")]
    [InlineData("1D")]
    [InlineData("P1")]
    [InlineData("PD")]
    [InlineData("P1H")]
    [InlineData("P1S")]
    [InlineData("PT1D")]
    [InlineData("PT1Y")]
    [InlineData("PT1W")]
    [InlineData("P1D1Y")]
    [InlineData("P1M1Y")]
    [InlineData("PT1S1M")]
    [InlineData("P1.5D")]
    [InlineData("P1.5Y")]
    [InlineData("PT1.5M")]
    [InlineData("PT1.S")]
    [InlineData("PT.5S")]
    [InlineData("P-1D")]
    [InlineData("+P1D")]
    [InlineData("--P1D")]
    [InlineData("p1d")]
    [InlineData("P1D ")]
    [InlineData(" P1D")]
    [InlineData("P1Dx")]
    [InlineData("P1D\n")]
    [InlineData("P99999999999Y")]
    [InlineData("P1YT")]
    public void GivenMalformedDuration_WhenTryParsed_ThenRejected(string? text)
    {
        Iso8601Duration.TryParse(text, out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenMalformedDuration_WhenParsed_ThenFormatExceptionNamesTheInput()
    {
        FormatException exception = Should.Throw<FormatException>(() => Iso8601Duration.Parse("P1DT"));

        exception.Message.ShouldContain("P1DT");
    }
}
