// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Tests;

public class Iso8601TimeTests
{
    [Theory]
    [InlineData("10", 10, null, null, null, TemporalPrecision.Hour)]
    [InlineData("10:30", 10, 30, null, null, TemporalPrecision.Minute)]
    [InlineData("1030", 10, 30, null, null, TemporalPrecision.Minute)]
    [InlineData("10:30:45", 10, 30, 45, null, TemporalPrecision.Second)]
    [InlineData("103045", 10, 30, 45, null, TemporalPrecision.Second)]
    [InlineData("00:00:00", 0, 0, 0, null, TemporalPrecision.Second)]
    [InlineData("23:59:59", 23, 59, 59, null, TemporalPrecision.Second)]
    [InlineData("10:30:45.123", 10, 30, 45, "123", TemporalPrecision.FractionalSecond)]
    [InlineData("10:30:45,5", 10, 30, 45, "5", TemporalPrecision.FractionalSecond)]
    [InlineData("103045.250", 10, 30, 45, "250", TemporalPrecision.FractionalSecond)]
    [InlineData("23:59:60", 23, 59, 60, null, TemporalPrecision.Second)]
    [InlineData("23:59:60.5", 23, 59, 60, "5", TemporalPrecision.FractionalSecond)]
    [InlineData("235960", 23, 59, 60, null, TemporalPrecision.Second)]
    [InlineData("10:30:60", 10, 30, 60, null, TemporalPrecision.Second)]
    public void GivenValidTimeWithoutZone_WhenParsed_ThenComponentsPrecisionAndNullOffset(
        string text, int hour, int? minute, int? second, string? fraction, TemporalPrecision precision)
    {
        Iso8601Time time = Iso8601Time.Parse(text);

        time.Hour.ShouldBe(hour);
        time.Minute.ShouldBe(minute);
        time.Second.ShouldBe(second);
        time.FractionalDigits.ShouldBe(fraction);
        time.Precision.ShouldBe(precision);
        time.Offset.ShouldBeNull();
    }

    [Theory]
    [InlineData("10:30:00Z", 0, 0)]
    [InlineData("10:30:00+01:00", 1, 0)]
    [InlineData("10:30:00+0100", 1, 0)]
    [InlineData("10:30:00+01", 1, 0)]
    [InlineData("10:30:00-03:30", -3, -30)]
    [InlineData("10:30:00-0330", -3, -30)]
    [InlineData("10:30Z", 0, 0)]
    [InlineData("10+05:30", 5, 30)]
    [InlineData("10:30:00+14:00", 14, 0)]
    [InlineData("10:30:00-00:00", 0, 0)]
    [InlineData("23:59:60Z", 0, 0)]
    [InlineData("23:59:60+01:00", 1, 0)]
    public void GivenTimeWithZone_WhenParsed_ThenOffsetMatches(string text, int offsetHours, int offsetMinutes)
    {
        Iso8601Time time = Iso8601Time.Parse(text);

        time.Offset.ShouldBe(new TimeSpan(offsetHours, offsetMinutes, 0));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("1")]
    [InlineData("24:00:00")]
    [InlineData("24")]
    [InlineData("25:00")]
    [InlineData("10:60")]
    [InlineData("10:30:61")]
    [InlineData("23:59:61")]
    [InlineData("235961")]
    [InlineData("23:59:61.5")]
    [InlineData("23:59:99")]
    [InlineData("10:3")]
    [InlineData("10:30:4")]
    [InlineData("10:30:45.")]
    [InlineData("10:30:45,")]
    [InlineData("10:30.5")]
    [InlineData("10.5")]
    [InlineData("10:30:45.5.5")]
    [InlineData("T10:30")]
    [InlineData("10:30T")]
    [InlineData("10:3045")]
    [InlineData("1030:45")]
    [InlineData("10:30:45z")]
    [InlineData("10:30:45+")]
    [InlineData("10:30:45+1")]
    [InlineData("10:30:45+01:3")]
    [InlineData("10:30:45+15:00")]
    [InlineData("10:30:45+01:60")]
    [InlineData("10:30:45Z+01")]
    [InlineData("10:30:45 ")]
    [InlineData("10:30:45\n")]
    [InlineData("2020-01-01T10:30")]
    public void GivenMalformedTime_WhenTryParsed_ThenRejected(string? text)
    {
        Iso8601Time.TryParse(text, out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenMalformedTime_WhenParsed_ThenFormatExceptionNamesTheInput()
    {
        FormatException exception = Should.Throw<FormatException>(() => Iso8601Time.Parse("25:00"));

        exception.Message.ShouldContain("25:00");
    }
}
