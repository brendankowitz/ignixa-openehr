// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Sdt.Tests.Values.SdtTextValueTests;
using static Ignixa.OpenEhr.Sdt.Tests.Values.ValueHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Values;

/// <summary>Dates, times, date-times and durations: byte-exact strings, lexical checks only, temporal accuracy.</summary>
public class SdtTemporalValueTests
{
    private const string InvalidValue = "invalid-value";
    private const string InvalidValueMessage = "Invalid field value.";

    [Theory]
    [InlineData("date", "DV_DATE", "2020")]
    [InlineData("date", "DV_DATE", "2020-02")]
    [InlineData("date", "DV_DATE", "20200229")]
    [InlineData("time", "DV_TIME", "10")]
    [InlineData("time", "DV_TIME", "103015,5")]
    [InlineData("time", "DV_TIME", "10:30:15.123456789+05:30")]
    [InlineData("time", "DV_TIME", "10:30Z")]
    [InlineData("date_time", "DV_DATE_TIME", "2020-01-01T10:30:00,50Z")]
    [InlineData("date_time", "DV_DATE_TIME", "20200101T1030+0530")]
    [InlineData("date_time", "DV_DATE_TIME", "2020-01-01T10:30:00.000-03:00")]
    [InlineData("date_time", "DV_DATE_TIME", "2020-01")]
    public void GivenTemporalString_WhenReadAndRoundTripped_ThenItIsKeptByteForByte(string element, string type, string text)
    {
        Read(element, $$"""{ "": "{{text}}" }""").Json().ShouldBe($$"""{"_type":"{{type}}","value":"{{text}}"}""");
        DvTemporal value = type switch
        {
            "DV_DATE" => new DvDate { Value = text },
            "DV_TIME" => new DvTime { Value = text },
            _ => new DvDateTime { Value = text },
        };
        RoundTrip(element, value).ShouldBe([$" \"{text}\""]);
        string? read = Read(element, $$"""{ "": "{{text}}" }""").Value switch { DvDate date => date.Value, DvTime time => time.Value, DvDateTime dateTime => dateTime.Value, _ => null };
        Encoding.UTF8.GetBytes(read.ShouldNotBeNull()).ShouldBe(Encoding.UTF8.GetBytes(text));
    }

    [Theory]
    [InlineData("date", "2020-13")]
    [InlineData("date", "2019-02-29")]
    [InlineData("date", "2020-1-1")]
    [InlineData("time", "24:00:00")]
    [InlineData("time", "10:30 ")]
    [InlineData("date_time", "2020-01-01 10:30")]
    [InlineData("date_time", "2020-01-01T10:30+15:00")]
    [InlineData("duration", "P1H")]
    [InlineData("duration", "PT")]
    public void GivenStringTheIso8601ReaderRefuses_WhenRead_ThenInvalidValue(string element, string text) =>
        Read(element, $$"""{ "": "{{text}}" }""").Refused().ShouldBe(Issue(InvalidValue, InvalidValueMessage, 0));

    [Fact]
    public void GivenNumberForADate_WhenRead_ThenInvalidValueWithoutCoercion() =>
        Read("date", """{ "": 2020 }""").Refused().ShouldBe(Issue(InvalidValue, InvalidValueMessage, 0));

    [Fact]
    public void GivenTemporalAccuracyAndExtras_WhenRead_ThenTheAccuracyIsADuration() =>
        Read("date_time", """
            {
              "": "2020-01-01T10:00Z",
              "/_accuracy": "PT1M",
              "|magnitude_status": "~",
              "|normal_status": "H",
              "/_normal_range/lower": "2020-01-01T00:00Z",
              "/_normal_range|upper_unbounded": true
            }
            """).Json().ShouldBe(
            """{"_type":"DV_DATE_TIME","normal_status":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"H"},"""
            + "\"normal_range\":" + """{"_type":"DV_INTERVAL","lower":{"_type":"DV_DATE_TIME","value":"2020-01-01T00:00Z"},"lower_unbounded":false,"upper_unbounded":true,"lower_included":true,"upper_included":false},"""
            + "\"magnitude_status\":\"~\",\"accuracy\":" + """{"_type":"DV_DURATION","value":"PT1M"},"value":"2020-01-01T10:00Z"}""");

    [Fact]
    public void GivenRealAccuracyOnADate_WhenRead_ThenUnknownSuffixSinceTemporalAccuracyIsADuration() =>
        Read("date", """{ "": "2020", "|accuracy": 1 }""").Refused()
            .ShouldBe(Issue("unknown-suffix", "Unknown attribute suffix.", 1, kind: SdtIssueKind.Suffix, span: (23, 8)));

    [Fact]
    public void GivenTemporalWithAccuracyAndRange_WhenRoundTripped_ThenEveryPartIsEmitted() =>
        RoundTrip("date", new DvDate
        {
            Value = "2020-02",
            Accuracy = new DvDuration { Value = "P1M", Accuracy = 0.0 },
            MagnitudeStatus = ">",
            NormalRange = new DvInterval<DvOrdered> { Upper = new DvDate { Value = "2021" }, LowerUnbounded = true, UpperIncluded = true },
        }).ShouldBe(
        [
            " \"2020-02\"",
            "|magnitude_status \">\"",
            "/_normal_range|lower_unbounded true",
            "/_normal_range|lower_included false",
            "/_normal_range/upper \"2021\"",
            "/_accuracy \"P1M\"",
            "/_accuracy|accuracy 0",
        ]);

    [Fact]
    public void GivenTemporalStringTheReaderRefuses_WhenWritten_ThenItNeedsAFragmentAndRoundTrips()
    {
        var date = new DvDate { Value = "2020-02-30" };
        Write("date", date).RequiresFragment.ShouldBeTrue();
        RoundTrip("date", date).ShouldBe(["|raw"]);
    }

    [Fact]
    public void GivenDurationWithAmountExtras_WhenRead_ThenTheAccuracyIsAReal() =>
        Read("duration", """{ "": "-P1Y2M3W4DT5H6M7,5S", "|accuracy": 2.5, "|accuracy_is_percent": true }""").Json()
            .ShouldBe("""{"_type":"DV_DURATION","accuracy":2.5,"accuracy_is_percent":true,"value":"-P1Y2M3W4DT5H6M7,5S"}""");

    [Fact]
    public void GivenDurationWithZeroAccuracyAndFalsePercent_WhenRoundTripped_ThenZeroAndFalseAreEmitted() =>
        RoundTrip("duration", new DvDuration { Value = "PT0S", Accuracy = 0.0, AccuracyIsPercent = false, NormalStatus = Phrase("openehr", "N") })
            .ShouldBe([" \"PT0S\"", "|normal_status \"N\"", "|accuracy 0", "|accuracy_is_percent false"]);

    [Theory]
    [InlineData("date")]
    [InlineData("time")]
    [InlineData("date_time")]
    [InlineData("duration")]
    public void GivenTemporalWithoutItsValue_WhenRead_ThenMissingRequired(string element) =>
        Read(element, """{ "|magnitude_status": "=" }""").Refused().ShouldBe(Issue("missing-required", "Required field missing.", 0));

    [Theory]
    [MemberData(nameof(TemporalsWithoutValue))]
    public void GivenTemporalWithoutItsValue_WhenWritten_ThenItNeedsAFragmentAndRoundTrips(string element, DvQuantified value)
    {
        Write(element, value).RequiresFragment.ShouldBeTrue();
        RoundTrip(element, value).ShouldBe(["|raw"]);
    }

    public static TheoryData<string, DvQuantified> TemporalsWithoutValue() => new()
    {
        { "date", new DvDate { MagnitudeStatus = "=" } },
        { "time", new DvTime { MagnitudeStatus = "=" } },
        { "date_time", new DvDateTime { MagnitudeStatus = "=" } },
        { "duration", new DvDuration { MagnitudeStatus = "=" } },
    };
}
