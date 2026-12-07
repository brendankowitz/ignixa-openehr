// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Tests;

/// <summary>
/// The end-of-day time <c>24:00:00</c> is rejected everywhere openEHR stores a time. BASE 1.2.0 (vendor/openehr-bmm,
/// openehr_base_1.2.0.bmm.json) allows <c>h = Hours_in_day</c> in the generic <c>Time_Definitions.valid_hour</c>, but narrows
/// it for ISO 8601 text: the <c>Iso8601_time</c> class note says "the time <c>24:00:00</c> is not allowed, for consistency
/// with <c>Iso8601_date_time</c>", the <c>Iso8601_date_time</c> class note says "the time <c>24:00:00</c> is not allowed,
/// since it would mean the date was really on the next day", and <c>Time_Definitions.valid_iso8601_time</c> gives
/// "<c>hh</c> is "00" - "23"".
/// </summary>
public class Iso8601HourTwentyFourTests
{
    [Theory]
    [InlineData("24:00:00")]
    [InlineData("24:00")]
    [InlineData("24:00:00.0")]
    [InlineData("24:00:00Z")]
    public void GivenTimeAtHourTwentyFour_WhenParsedOrValidatedAsATime_ThenRejected(string time)
    {
        Iso8601Time.TryParse(time, out _).ShouldBeFalse();
        Rules(new DvTime { Value = time }).ShouldBe(["/value|iso8601_time"]);
    }

    [Theory]
    [InlineData("2024-01-01T24:00:00")]
    [InlineData("2024-01-01T24:00")]
    [InlineData("2024-01-01T24:00:00.0")]
    [InlineData("2024-01-01T24:00:00Z")]
    public void GivenDateTimeAtHourTwentyFour_WhenParsedOrValidatedAsADateTime_ThenRejected(string dateTime)
    {
        Iso8601DateTime.TryParse(dateTime, out _).ShouldBeFalse();
        Rules(new DvDateTime { Value = dateTime }).ShouldBe(["/value|iso8601_date_time"]);
        Rules(new ServiceUse { StartTime = dateTime }).ShouldBe(["/start_time|iso8601_date_time"]);
    }

    private static IEnumerable<string> Rules(object root) => RmValidator.Validate(root).Select(issue => $"{issue.Path}|{issue.Rule}");
}
