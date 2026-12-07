// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Fhir.DataTypes.Tests.ConversionAssertions;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests;

/// <summary>
/// DV_DATE, DV_TIME and DV_DATE_TIME and the FHIR date, time, dateTime and instant primitives (IG mappings
/// <c>dv-date-to-date</c>, <c>dv-time-to-time</c>, <c>dv-date-time-to-date-time</c>). Literal pairs mirror the RI
/// fixtures of those mappings; the value is the bare JSON string the FHIR primitive carries.
/// </summary>
public class DataTypeConverterTemporalTests
{
    private const string DateRow = "dv-date-to-date#dv-date.";
    private const string TimeRow = "dv-time-to-time#dv-time.";
    private const string DateTimeRow = "dv-date-time-to-date-time#dv-date-time.";

    private readonly DataTypeConverter _converter = new();

    private static string Str(string value) => JsonValue.Create(value).ToJsonString();

    [Theory]
    [InlineData("1974-03-01", "1974-03-01")]
    [InlineData("2026-04", "2026-04")]
    [InlineData("2026", "2026")]
    [InlineData("19740301", "1974-03-01")]
    [InlineData("202604", "2026-04")]
    public void GivenDate_WhenToFhirDate_ThenLosslessAtStatedPrecision(string value, string expected)
    {
        _converter.ToFhir(new DvDate { Value = value }, "date", ConversionOptions.Default).ShouldBeLossless("date", Str(expected));
    }

    [Theory]
    [InlineData("2026-04")]
    [InlineData("202604")]
    public void GivenPartialDate_WhenToFhirDateTime_ThenLosslessWithoutPadding(string value)
    {
        _converter.ToFhir(new DvDate { Value = value }, "dateTime", ConversionOptions.Default).ShouldBeLossless("dateTime", Str("2026-04"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2026-13-01")]
    [InlineData("202613")]
    [InlineData("202600")]
    [InlineData("2026041")]
    [InlineData("20260")]
    public void GivenInvalidDate_WhenToFhirDate_ThenUnmappedAtValueRow(string? value)
    {
        var result = _converter.ToFhir(new DvDate { Value = value }, "date", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_DATE.value", DateRow + "value"));
    }

    [Theory]
    [InlineData("14:30:00", "14:30:00")]
    [InlineData("143000", "14:30:00")]
    [InlineData("14:30:00.123", "14:30:00.123")]
    [InlineData("14:30:00,5", "14:30:00.5")]
    public void GivenSecondPrecisionTime_WhenToFhirTime_ThenLossless(string value, string expected)
    {
        _converter.ToFhir(new DvTime { Value = value }, "time", ConversionOptions.Default).ShouldBeLossless("time", Str(expected));
    }

    [Theory]
    [InlineData("14:30", "14:30:00", "DV_TIME.value[minute-precision]", "value.minute-precision")]
    [InlineData("14", "14:00:00", "DV_TIME.value[hour-precision]", "value.hour-precision")]
    public void GivenTimeBelowSeconds_WhenToFhirTime_ThenCompletedAndCompletionReported(string value, string expected, string path, string row)
    {
        var result = _converter.ToFhir(new DvTime { Value = value }, "time", ConversionOptions.Default);

        result.ShouldBeLossy("time", Str(expected));
        result.ShouldHaveIssues(Warning(path, TimeRow + row));
    }

    [Fact]
    public void GivenCollectionTimeFixture01WithOffset_WhenToFhirTime_ThenOffsetDropReported()
    {
        var result = _converter.ToFhir(new DvTime { Value = "14:30:00+01:00" }, "time", ConversionOptions.Default);

        result.ShouldBeLossy("time", Str("14:30:00"));
        result.ShouldHaveIssues(Warning("DV_TIME.value[timezone]", "dv-time-to-time#dv-time.timezone"));
    }

    [Fact]
    public void GivenMoreThanNineFractionalDigits_WhenToFhirTime_ThenTruncatedAndReported()
    {
        var result = _converter.ToFhir(new DvTime { Value = "14:30:00.1234567891" }, "time", ConversionOptions.Default);

        result.ShouldBeLossy("time", Str("14:30:00.123456789"));
        result.ShouldHaveIssues(Warning("DV_TIME.value[fractional-seconds]", TimeRow + "value"));
    }

    [Theory]
    [InlineData("24:00:00")]
    [InlineData("noon")]
    public void GivenInvalidTime_WhenToFhirTime_ThenUnmappedAtValueRow(string value)
    {
        var result = _converter.ToFhir(new DvTime { Value = value }, "time", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_TIME.value", TimeRow + "value"));
    }

    [Theory]
    [InlineData("2026-03-01T14:30:00Z", "2026-03-01T14:30:00Z")]
    [InlineData("2026-03-01T14:30:00-00:00", "2026-03-01T14:30:00-00:00")]
    [InlineData("2026-03-01T14:30:00+0100", "2026-03-01T14:30:00+01:00")]
    [InlineData("2026-03-01T14:30:00+05", "2026-03-01T14:30:00+05:00")]
    [InlineData("20260301T143000.25Z", "2026-03-01T14:30:00.25Z")]
    [InlineData("2026-03-01", "2026-03-01")]
    [InlineData("2026", "2026")]
    [InlineData("202603", "2026-03")]
    public void GivenDateTime_WhenToFhirDateTime_ThenLosslessWithLexicalOffset(string value, string expected)
    {
        _converter.ToFhir(new DvDateTime { Value = value }, "dateTime", ConversionOptions.Default).ShouldBeLossless("dateTime", Str(expected));
    }

    [Fact]
    public void GivenWithAccuracyFixture02_WhenToFhirDateTime_ThenAccuracyDropReported()
    {
        var source = new DvDateTime { Value = "2026-03-01T14:30:00Z", Accuracy = new DvDuration { Value = "PT5M" } };

        var result = _converter.ToFhir(source, "dateTime", ConversionOptions.Default);

        result.ShouldBeLossy("dateTime", Str("2026-03-01T14:30:00Z"));
        result.ShouldHaveIssues(Warning("DV_DATE_TIME.accuracy", "dv-date-time-to-date-time#dv-temporal.accuracy"));
    }

    [Fact]
    public void GivenMinutePrecisionFixture03_WhenToFhirDateTime_ThenSecondsCompletedAndReported()
    {
        var result = _converter.ToFhir(new DvDateTime { Value = "2026-03-01T14:30+01:00" }, "dateTime", ConversionOptions.Default);

        result.ShouldBeLossy("dateTime", Str("2026-03-01T14:30:00+01:00"));
        result.ShouldHaveIssues(Warning("DV_DATE_TIME.value[minute-precision]", DateTimeRow + "value.minute-precision"));
    }

    [Fact]
    public void GivenNoOffsetFixture04_WhenToFhirDateTime_ThenUnmappedBecauseOffsetIsNeverInvented()
    {
        var result = _converter.ToFhir(new DvDateTime { Value = "2026-03-01T14:30:00" }, "dateTime", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_DATE_TIME.value[no-offset]", DateTimeRow + "value.no-offset"));
    }

    [Fact]
    public void GivenHourPrecisionFixture05_WhenToFhirDateTime_ThenCompletionReportedAndRefused()
    {
        var result = _converter.ToFhir(new DvDateTime { Value = "2026-03-01T14" }, "dateTime", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(
            Warning("DV_DATE_TIME.value[hour-precision]", DateTimeRow + "value.hour-precision"),
            Fatal("DV_DATE_TIME.value[no-offset]", DateTimeRow + "value.no-offset"));
    }

    [Fact]
    public void GivenHourPrecisionWithOffset_WhenToFhirDateTime_ThenCompletedAndReported()
    {
        var result = _converter.ToFhir(new DvDateTime { Value = "2026-03-01T14+01:00" }, "dateTime", ConversionOptions.Default);

        result.ShouldBeLossy("dateTime", Str("2026-03-01T14:00:00+01:00"));
        result.ShouldHaveIssues(Warning("DV_DATE_TIME.value[hour-precision]", DateTimeRow + "value.hour-precision"));
    }

    [Fact]
    public void GivenStatusAndRanges_WhenToFhirDateTime_ThenEachDropReported()
    {
        var source = new DvDateTime
        {
            Value = "2026-03-01T14:30:00Z",
            MagnitudeStatus = "<",
            NormalRange = new DvInterval<DvOrdered> { LowerUnbounded = true, UpperUnbounded = true },
            OtherReferenceRanges = [new ReferenceRange<DvOrdered>()],
            NormalStatus = new CodePhrase { CodeString = "N" },
        };

        var result = _converter.ToFhir(source, "dateTime", ConversionOptions.Default);

        result.ShouldBeLossy("dateTime", Str("2026-03-01T14:30:00Z"));
        result.ShouldHaveIssues(
            Warning("DV_DATE_TIME.magnitude_status", null),
            Warning("DV_DATE_TIME.normal_range", null),
            Warning("DV_DATE_TIME.other_reference_ranges", null),
            Warning("DV_DATE_TIME.normal_status", null));
    }

    [Fact]
    public void GivenFullDateTime_WhenToFhirInstant_ThenLossless()
    {
        _converter.ToFhir(new DvDateTime { Value = "2026-03-01T14:30:00.123Z" }, "instant", ConversionOptions.Default)
            .ShouldBeLossless("instant", Str("2026-03-01T14:30:00.123Z"));
    }

    [Theory]
    [InlineData("2026-03-01")]
    [InlineData("2026-03")]
    public void GivenDateOnlyValue_WhenToFhirInstant_ThenUnmappedAtValueRow(string value)
    {
        var result = _converter.ToFhir(new DvDateTime { Value = value }, "instant", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_DATE_TIME.value", DateTimeRow + "value"));
    }

    [Theory]
    [InlineData("date", "1974-03-01")]
    [InlineData("date", "2026-04")]
    [InlineData("dateTime", "2026-03-01")]
    public void GivenFhirDate_WhenToOpenEhrDvDate_ThenLosslessVerbatim(string type, string value)
    {
        var result = _converter.ToOpenEhr(FhirOf(type, Str(value)), "DV_DATE", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Value.ShouldBeOfType<DvDate>().Value.ShouldBe(value);
    }

    [Fact]
    public void GivenDateTimeWithTime_WhenToOpenEhrDvDate_ThenUnmapped()
    {
        var result = _converter.ToOpenEhr(FhirOf("dateTime", Str("2026-03-01T10:00:00Z")), "DV_DATE", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("dateTime", DateRow + "value"));
    }

    [Theory]
    [InlineData("dateTime", "2026-03-01T14:30:00Z")]
    [InlineData("dateTime", "2026-03-01T14:30:00+01:00")]
    [InlineData("instant", "2026-03-01T14:30:00.123-00:00")]
    [InlineData("date", "2026-03-01")]
    public void GivenFhirDateTime_WhenToOpenEhrDvDateTime_ThenLosslessVerbatim(string type, string value)
    {
        var result = _converter.ToOpenEhr(FhirOf(type, Str(value), FhirVersion.R5), "DV_DATE_TIME", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Value.ShouldBeOfType<DvDateTime>().Value.ShouldBe(value);
    }

    [Fact]
    public void GivenMicrosecondDateTime_WhenToOpenEhr_ThenTruncatedToMillisecondsAndReported()
    {
        var result = _converter.ToOpenEhr(FhirOf("dateTime", Str("2026-03-01T14:30:00.123456+01:00")), "DV_DATE_TIME", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.Value.ShouldBeOfType<DvDateTime>().Value.ShouldBe("2026-03-01T14:30:00.123+01:00");
        result.ShouldHaveIssues(Warning("dateTime[fractional-seconds]", DateTimeRow + "value"));
    }

    [Fact]
    public void GivenHighPrecisionFixture02_WhenTimeToOpenEhr_ThenTruncatedToMillisecondsAndReported()
    {
        var result = _converter.ToOpenEhr(FhirOf("time", Str("14:30:00.123456789")), "DV_TIME", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.Value.ShouldBeOfType<DvTime>().Value.ShouldBe("14:30:00.123");
        result.ShouldHaveIssues(Warning("time[fractional-seconds]", TimeRow + "value"));
    }

    [Fact]
    public void GivenTime_WhenToOpenEhr_ThenLosslessVerbatim()
    {
        var result = _converter.ToOpenEhr(FhirOf("time", Str("14:30:00")), "DV_TIME", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Value.ShouldBeOfType<DvTime>().Value.ShouldBe("14:30:00");
    }

    [Theory]
    [InlineData("date", "42", "DV_DATE", DateRow + "value")]
    [InlineData("date", "\"2026-13\"", "DV_DATE", DateRow + "value")]
    [InlineData("time", "\"25:00:00\"", "DV_TIME", TimeRow + "value")]
    [InlineData("dateTime", "true", "DV_DATE_TIME", DateTimeRow + "value")]
    [InlineData("instant", "\"yesterday\"", "DV_DATE_TIME", DateTimeRow + "value")]
    public void GivenInvalidFhirTemporal_WhenToOpenEhr_ThenUnmappedAtValueRow(string type, string json, string target, string row)
    {
        var result = _converter.ToOpenEhr(FhirOf(type, json), target, ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal(type, row));
    }

    [Fact]
    public void GivenPrimitiveElement_WhenDateToOpenEhr_ThenElementDropReported()
    {
        var source = new FhirValue("date", FhirVersion.R4, JsonValue.Create("2026-04"), JsonNode.Parse("""{"id":"d"}""")!.AsObject());

        var result = _converter.ToOpenEhr(source, "DV_DATE", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("date.id", null));
    }
}
