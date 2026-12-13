// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Headers;
using Microsoft.Extensions.Primitives;

namespace Ignixa.OpenEhr.Api.Tests.Headers;

public sealed class OpenEhrVersionAtTimeTests
{
    [Fact]
    public void GivenNoValue_WhenParsed_ThenNoTimeIsSelected()
    {
        OpenEhrVersionAtTime.TryParse(StringValues.Empty, out DateTimeOffset? time).ShouldBeTrue();

        time.ShouldBeNull();
    }

    [Theory]
    [InlineData("2015-01-20T19:30:22.765+01:00", 2015, 1, 20, 19, 30, 22, 7_650_000, 60)]
    [InlineData("2015-01-20T19:30:22Z", 2015, 1, 20, 19, 30, 22, 0, 0)]
    [InlineData("2015-01-20T19:30Z", 2015, 1, 20, 19, 30, 0, 0, 0)]
    [InlineData("2015-01-20T19:30:22.123456789-05:30", 2015, 1, 20, 19, 30, 22, 1_234_567, -330)]
    [InlineData("2015-01-20T19:30:22+0100", 2015, 1, 20, 19, 30, 22, 0, 60)]
    [InlineData("2015-01-20T19:30:22+01", 2015, 1, 20, 19, 30, 22, 0, 60)]
    [InlineData("2015-01-20T19:30:22.5 01:00", 2015, 1, 20, 19, 30, 22, 5_000_000, 60)]
    public void GivenAnIsoDateTimeWithAnOffset_WhenParsed_ThenItIsThatInstant(
        string value, int year, int month, int day, int hour, int minute, int second, long fractionTicks, int offsetMinutes)
    {
        OpenEhrVersionAtTime.TryParse(value, out DateTimeOffset? time).ShouldBeTrue();

        var expected = new DateTimeOffset(year, month, day, hour, minute, second, TimeSpan.FromMinutes(offsetMinutes)).AddTicks(fractionTicks);
        time.ShouldBe(expected);
        time!.Value.Offset.ShouldBe(TimeSpan.FromMinutes(offsetMinutes));
    }

    [Theory]
    [InlineData("2015-01-20T19:30:22", 2015, 1, 20, 19, 30, 22, 0)]
    [InlineData("2015-01-20T19:30", 2015, 1, 20, 19, 30, 0, 0)]
    [InlineData("2015-01-20T19:30:22.528123", 2015, 1, 20, 19, 30, 22, 5_281_230)]
    [InlineData("2015-01-20T19:30:22.123456789", 2015, 1, 20, 19, 30, 22, 1_234_567)]
    public void GivenAnExtendedIsoDateTimeWithoutAnOffset_WhenParsed_ThenItIsThatInstantInUtc(
        string value, int year, int month, int day, int hour, int minute, int second, long fractionTicks)
    {
        OpenEhrVersionAtTime.TryParse(value, out DateTimeOffset? time).ShouldBeTrue();

        time.ShouldBe(new DateTimeOffset(year, month, day, hour, minute, second, TimeSpan.Zero).AddTicks(fractionTicks));
        time!.Value.Offset.ShouldBe(TimeSpan.Zero);
    }

    [Theory]
    [InlineData("")]
    [InlineData("2015-01-20")]
    [InlineData("20150120T193022")]
    [InlineData("20150120T1930")]
    [InlineData("2015-01-20T193022")]
    [InlineData("2015-01-20T19:30:22.")]
    [InlineData("2015-01-20T19")]
    [InlineData("2015-02-30T19:30:22Z")]
    [InlineData("2015-01-20T25:30:22Z")]
    [InlineData("2015-01-20 19:30:22Z")]
    [InlineData("20150120T193022Z")]
    [InlineData("2015-01-20T19:30:22+25:00")]
    [InlineData("2015-01-20T19:30:22.Z")]
    [InlineData("yesterday")]
    [InlineData("2015-01-20T19:30:22Z ")]
    public void GivenAValueThatIsNotAnExtendedIsoDateTime_WhenParsed_ThenFalse(string value)
    {
        OpenEhrVersionAtTime.TryParse(value, out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenTheParameterTwice_WhenParsed_ThenFalse()
    {
        OpenEhrVersionAtTime.TryParse(new StringValues(["2015-01-20T19:30:22Z", "2015-01-20T19:30:22Z"]), out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenAMalformedValue_WhenTheProblemIsBuilt_ThenItIsInvalidWithAFixedMessage()
    {
        OpenEhrVersionAtTime.Invalid.Errors.ShouldBe(["version_at_time is not an extended ISO 8601 date-time."]);
    }
}
