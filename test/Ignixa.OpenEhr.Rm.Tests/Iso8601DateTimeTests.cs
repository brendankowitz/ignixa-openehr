// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Tests;

public class Iso8601DateTimeTests
{
    [Theory]
    [InlineData("2020", TemporalPrecision.Year)]
    [InlineData("2020-01", TemporalPrecision.Month)]
    [InlineData("2020-01-01", TemporalPrecision.Day)]
    [InlineData("20200101", TemporalPrecision.Day)]
    [InlineData("2020-01-01T10", TemporalPrecision.Hour)]
    [InlineData("2020-01-01T10:30", TemporalPrecision.Minute)]
    [InlineData("2020-01-01T10:30:00", TemporalPrecision.Second)]
    [InlineData("20200101T103000", TemporalPrecision.Second)]
    [InlineData("20200101T1030", TemporalPrecision.Minute)]
    [InlineData("2020-01-01T10:30:00.5", TemporalPrecision.FractionalSecond)]
    [InlineData("2020-01-01T10:30:00,125", TemporalPrecision.FractionalSecond)]
    [InlineData("202001", TemporalPrecision.Month)]
    [InlineData("0000", TemporalPrecision.Year)]
    [InlineData("0000-02-29T23:59:59", TemporalPrecision.Second)]
    public void GivenValidDateTimeWithoutOffset_WhenParsed_ThenPrecisionMatchesAndOffsetIsNull(
        string text, TemporalPrecision precision)
    {
        Iso8601DateTime dateTime = Iso8601DateTime.Parse(text);

        dateTime.Precision.ShouldBe(precision);
        dateTime.Offset.ShouldBeNull();
    }

    [Fact]
    public void GivenPartialDateOnly_WhenParsed_ThenTimeIsAbsent()
    {
        Iso8601DateTime dateTime = Iso8601DateTime.Parse("2020-01");

        dateTime.Date.Year.ShouldBe(2020);
        dateTime.Date.Month.ShouldBe(1);
        dateTime.Date.Day.ShouldBeNull();
        dateTime.Time.ShouldBeNull();
    }

    [Fact]
    public void GivenFractionalSecondWithDotAndComma_WhenParsed_ThenDigitsArePreserved()
    {
        Iso8601DateTime.Parse("2020-01-01T10:30:00.500").Time!.Value.FractionalDigits.ShouldBe("500");
        Iso8601DateTime.Parse("2020-01-01T10:30:00,25").Time!.Value.FractionalDigits.ShouldBe("25");
    }

    [Theory]
    [InlineData("2020-01-01T10:30:00Z", 0, 0)]
    [InlineData("2020-01-01T10:30:00+01:00", 1, 0)]
    [InlineData("2020-01-01T10:30:00-0330", -3, -30)]
    [InlineData("2020-01-01T10:30Z", 0, 0)]
    [InlineData("2020-01-01T10+02", 2, 0)]
    [InlineData("20200101T103000+0100", 1, 0)]
    [InlineData("2016-12-31T23:59:60Z", 0, 0)]
    [InlineData("20161231T235960+0100", 1, 0)]
    public void GivenDateTimeWithOffset_WhenParsed_ThenOffsetMatches(string text, int hours, int minutes)
    {
        Iso8601DateTime dateTime = Iso8601DateTime.Parse(text);

        dateTime.Offset.ShouldBe(new TimeSpan(hours, minutes, 0));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("20")]
    [InlineData("2020-01T10")]
    [InlineData("2020T10")]
    [InlineData("2020-01-01T")]
    [InlineData("2020-01-01T10:30:00Zjunk")]
    [InlineData("2020-01-01 10:30:00")]
    [InlineData("2020-01-01t10:30:00")]
    [InlineData("2020-13-01T10:30:00")]
    [InlineData("2020-02-30T10:30:00")]
    [InlineData("2020-01-01T24:00:00")]
    [InlineData("2020-01-01T10:61:00")]
    [InlineData("2020-01-01T10:30:61")]
    [InlineData("2016-12-31T23:59:61Z")]
    [InlineData("2020-01-01T10:30:00+25:00")]
    [InlineData("20200101T10:30:00")]
    [InlineData("2020-01-01T1030")]
    [InlineData("10:30:00")]
    [InlineData("2020-01-01T10:30:00 ")]
    [InlineData("T10:30:00")]
    public void GivenMalformedDateTime_WhenTryParsed_ThenRejected(string? text)
    {
        Iso8601DateTime.TryParse(text, out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("2020T10")]
    [InlineData("2020-01T10")]
    [InlineData("2020-01T10:30:00Z")]
    [InlineData("202001T10")]
    [InlineData("202001T1030")]
    public void GivenPartialDateWithTime_WhenTryParsed_ThenRejectedBecauseTimeNeedsACompleteDate(string text)
    {
        Iso8601DateTime.TryParse(text, out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenMalformedDateTime_WhenParsed_ThenFormatExceptionNamesTheInput()
    {
        FormatException exception = Should.Throw<FormatException>(() => Iso8601DateTime.Parse("2020-01-01T"));

        exception.Message.ShouldContain("2020-01-01T");
    }

    [Fact]
    public void GivenPartialDateTime_WhenConvertedToDateTimeOffset_ThenMissingPartsTakeEarliestValueAndAssumedOffset()
    {
        Iso8601DateTime dateTime = Iso8601DateTime.Parse("2020-03");

        DateTimeOffset result = dateTime.ToDateTimeOffset(TimeSpan.FromHours(2));

        result.ShouldBe(new DateTimeOffset(2020, 3, 1, 0, 0, 0, TimeSpan.FromHours(2)));
        result.Offset.ShouldBe(TimeSpan.FromHours(2));
    }

    [Theory]
    [InlineData("202013")]
    [InlineData("202000")]
    [InlineData("0000-02-30T10:00")]
    public void GivenCompactOrYearZeroDateOutsideTheCalendar_WhenTryParsed_ThenRejected(string text)
    {
        Iso8601DateTime.TryParse(text, out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenYearZero_WhenConvertedToDateTimeOffset_ThenArgumentOutOfRangeBecauseDateTimeOffsetStartsAtYearOne()
    {
        Iso8601DateTime dateTime = Iso8601DateTime.Parse("0000-06-01T12:00Z");

        Should.Throw<ArgumentOutOfRangeException>(() => dateTime.ToDateTimeOffset(TimeSpan.Zero));
    }
    [Theory]
    [InlineData("2016-12-31T23:59:60Z", "2017-01-01T00:00:00.0000000+00:00")]
    [InlineData("2016-12-31T23:59:60.5+01:00", "2017-01-01T00:00:00.5000000+01:00")]
    [InlineData("20161231T235960,25-0500", "2017-01-01T00:00:00.2500000-05:00")]
    [InlineData("2016-06-30T10:30:60Z", "2016-06-30T10:31:00.0000000+00:00")]
    public void GivenLeapSecond_WhenConvertedToDateTimeOffset_ThenItRollsOverToTheNextSecondKeepingTheFraction(string text, string expected)
    {
        Iso8601DateTime dateTime = Iso8601DateTime.Parse(text);

        dateTime.Time!.Value.Second.ShouldBe(60);
        dateTime.ToDateTimeOffset(TimeSpan.FromHours(3)).ShouldBe(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void GivenLeapSecondOnTheLastRepresentableDay_WhenConvertedToDateTimeOffset_ThenArgumentOutOfRange()
    {
        Iso8601DateTime dateTime = Iso8601DateTime.Parse("9999-12-31T23:59:60Z");

        Should.Throw<ArgumentOutOfRangeException>(() => dateTime.ToDateTimeOffset(TimeSpan.Zero));
    }

    [Fact]
    public void GivenYearOnlyDateTime_WhenConvertedToDateTimeOffset_ThenMonthAndDayAreOne()
    {
        DateTimeOffset result = Iso8601DateTime.Parse("2020").ToDateTimeOffset(TimeSpan.Zero);

        result.ShouldBe(new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public void GivenFullDateTimeWithOffset_WhenConvertedToDateTimeOffset_ThenOwnOffsetWinsOverAssumed()
    {
        DateTimeOffset result = Iso8601DateTime.Parse("2020-01-02T10:30:45.1234567+01:00")
            .ToDateTimeOffset(TimeSpan.FromHours(9));

        result.ShouldBe(new DateTimeOffset(2020, 1, 2, 10, 30, 45, TimeSpan.FromHours(1)).AddTicks(1234567));
        result.Offset.ShouldBe(TimeSpan.FromHours(1));
    }

    [Fact]
    public void GivenHourPrecisionWithoutOffset_WhenConvertedToDateTimeOffset_ThenMinutesAndSecondsAreZeroAndAssumedOffsetApplies()
    {
        DateTimeOffset result = Iso8601DateTime.Parse("2020-01-02T10").ToDateTimeOffset(TimeSpan.FromHours(-5));

        result.ShouldBe(new DateTimeOffset(2020, 1, 2, 10, 0, 0, TimeSpan.FromHours(-5)));
    }

    [Fact]
    public void GivenFractionLongerThanTicks_WhenConvertedToDateTimeOffset_ThenExtraDigitsAreTruncated()
    {
        DateTimeOffset result = Iso8601DateTime.Parse("2020-01-02T10:30:45.123456789Z")
            .ToDateTimeOffset(TimeSpan.FromHours(9));

        result.ShouldBe(new DateTimeOffset(2020, 1, 2, 10, 30, 45, TimeSpan.Zero).AddTicks(1234567));
    }
}
