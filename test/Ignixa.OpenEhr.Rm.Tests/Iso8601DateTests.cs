// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Tests;

public class Iso8601DateTests
{
    [Theory]
    [InlineData("2020", 2020, null, null, TemporalPrecision.Year)]
    [InlineData("2020-01", 2020, 1, null, TemporalPrecision.Month)]
    [InlineData("2020-01-31", 2020, 1, 31, TemporalPrecision.Day)]
    [InlineData("20200131", 2020, 1, 31, TemporalPrecision.Day)]
    [InlineData("2020-02-29", 2020, 2, 29, TemporalPrecision.Day)]
    [InlineData("2000-02-29", 2000, 2, 29, TemporalPrecision.Day)]
    [InlineData("1999-12", 1999, 12, null, TemporalPrecision.Month)]
    [InlineData("202001", 2020, 1, null, TemporalPrecision.Month)]
    [InlineData("0000", 0, null, null, TemporalPrecision.Year)]
    [InlineData("0000-01", 0, 1, null, TemporalPrecision.Month)]
    [InlineData("0000-01-01", 0, 1, 1, TemporalPrecision.Day)]
    [InlineData("0000-02-29", 0, 2, 29, TemporalPrecision.Day)]
    [InlineData("00000229", 0, 2, 29, TemporalPrecision.Day)]
    public void GivenValidDate_WhenParsed_ThenComponentsAndPrecisionMatch(
        string text, int year, int? month, int? day, TemporalPrecision precision)
    {
        Iso8601Date date = Iso8601Date.Parse(text);

        date.Year.ShouldBe(year);
        date.Month.ShouldBe(month);
        date.Day.ShouldBe(day);
        date.Precision.ShouldBe(precision);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("20")]
    [InlineData("99")]
    [InlineData("202")]
    [InlineData("20200")]
    [InlineData("202013")]
    [InlineData("202000")]
    [InlineData("2020-1")]
    [InlineData("2020-1-1")]
    [InlineData("2020-13")]
    [InlineData("2020-00")]
    [InlineData("2020-00-10")]
    [InlineData("2020-01-00")]
    [InlineData("2020-01-32")]
    [InlineData("2020-04-31")]
    [InlineData("2019-02-29")]
    [InlineData("1900-02-29")]
    [InlineData("20201301")]
    [InlineData("2020-0131")]
    [InlineData("202001-31")]
    [InlineData("0000-02-30")]
    [InlineData("2020-01-01 ")]
    [InlineData(" 2020-01-01")]
    [InlineData("2020-01-01\n")]
    [InlineData("2020-01-01T10")]
    [InlineData("2020-01-01x")]
    [InlineData("２０２０-01-01")]
    public void GivenMalformedDate_WhenTryParsed_ThenRejected(string? text)
    {
        Iso8601Date.TryParse(text, out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenMalformedDate_WhenParsed_ThenFormatExceptionNamesTheInput()
    {
        FormatException exception = Should.Throw<FormatException>(() => Iso8601Date.Parse("2020-13"));

        exception.Message.ShouldContain("2020-13");
    }
}
