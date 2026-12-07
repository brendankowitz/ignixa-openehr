// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Tests;

public class DvTemporalValueParsingTests
{
    [Fact]
    public void GivenPartialDvDate_WhenValueParsed_ThenValueIsUntouchedAndPrecisionIsMonth()
    {
        var dvDate = new DvDate { Value = "2020-01" };

        dvDate.TryParseValue(out Iso8601Date parsed).ShouldBeTrue();
        dvDate.ParseValue().ShouldBe(parsed);

        parsed.Precision.ShouldBe(TemporalPrecision.Month);
        dvDate.Value.ShouldBe("2020-01");
    }

    [Fact]
    public void GivenDvTimeWithoutZone_WhenValueParsed_ThenOffsetIsNullAndValueIsUntouched()
    {
        var dvTime = new DvTime { Value = "10:30:00,50" };

        dvTime.TryParseValue(out Iso8601Time parsed).ShouldBeTrue();

        parsed.Offset.ShouldBeNull();
        parsed.FractionalDigits.ShouldBe("50");
        dvTime.Value.ShouldBe("10:30:00,50");
    }

    [Fact]
    public void GivenDvDateTimeWithOffset_WhenValueParsed_ThenOffsetIsCapturedAndValueIsUntouched()
    {
        var dvDateTime = new DvDateTime { Value = "2020-01-01T10:30:00-0330" };

        dvDateTime.ParseValue().Offset.ShouldBe(new TimeSpan(-3, -30, 0));
        dvDateTime.Value.ShouldBe("2020-01-01T10:30:00-0330");
    }

    [Fact]
    public void GivenDvDuration_WhenValueParsed_ThenComponentsAreCapturedAndValueIsUntouched()
    {
        var dvDuration = new DvDuration { Value = "P1Y2M3W4DT5H6M7.5S" };

        dvDuration.ParseValue().Weeks.ShouldBe(3);
        dvDuration.Value.ShouldBe("P1Y2M3W4DT5H6M7.5S");
    }

    [Fact]
    public void GivenLeapSecondValues_WhenValidatedAndParsed_ThenSecondIsSixtyAndTheValuesAreUntouched()
    {
        var time = new DvTime { Value = "23:59:60.5" };
        var dateTime = new DvDateTime { Value = "2016-12-31T23:59:60Z" };

        RmValidator.Validate(time).ShouldBeEmpty();
        RmValidator.Validate(dateTime).ShouldBeEmpty();
        time.ParseValue().Second.ShouldBe(60);
        dateTime.ParseValue().Time!.Value.Second.ShouldBe(60);
        dateTime.ParseValue().ToDateTimeOffset(TimeSpan.Zero);

        time.Value.ShouldBe("23:59:60.5");
        dateTime.Value.ShouldBe("2016-12-31T23:59:60Z");
    }
    [Fact]
    public void GivenMalformedValues_WhenTryParseValue_ThenFalse()
    {
        new DvDate { Value = "2020-13" }.TryParseValue(out _).ShouldBeFalse();
        new DvTime { Value = "25:00" }.TryParseValue(out _).ShouldBeFalse();
        new DvDateTime { Value = "2020-01-01T" }.TryParseValue(out _).ShouldBeFalse();
        new DvDuration { Value = "PT" }.TryParseValue(out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenNullValue_WhenTryParseValue_ThenFalse()
    {
        new DvDate().TryParseValue(out _).ShouldBeFalse();
        new DvTime().TryParseValue(out _).ShouldBeFalse();
        new DvDateTime().TryParseValue(out _).ShouldBeFalse();
        new DvDuration().TryParseValue(out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenNullValue_WhenParseValue_ThenInvalidOperation()
    {
        Should.Throw<InvalidOperationException>(() => new DvDate().ParseValue());
        Should.Throw<InvalidOperationException>(() => new DvTime().ParseValue());
        Should.Throw<InvalidOperationException>(() => new DvDateTime().ParseValue());
        Should.Throw<InvalidOperationException>(() => new DvDuration().ParseValue());
    }

    [Fact]
    public void GivenMalformedValue_WhenParseValue_ThenFormatException()
    {
        Should.Throw<FormatException>(() => new DvDate { Value = "2020-13" }.ParseValue());
    }
}
