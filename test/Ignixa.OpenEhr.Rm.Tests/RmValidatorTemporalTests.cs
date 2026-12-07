// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Tests;

public class RmValidatorTemporalTests
{
    [Theory]
    [InlineData("2020")]
    [InlineData("2020-01")]
    [InlineData("2020-01-01")]
    [InlineData("20200101")]
    [InlineData("2024-02-29")]
    [InlineData("2000-02-29")]
    [InlineData("2021-12-31")]
    [InlineData("202101")]
    [InlineData("0000")]
    [InlineData("0000-02-29")]
    public void GivenDvDateWithValidValue_WhenValidate_ThenNoIssues(string value)
    {
        RmValidator.Validate(new DvDate { Value = value }).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("2021-02-30")]
    [InlineData("2023-02-29")]
    [InlineData("1900-02-29")]
    [InlineData("2021-04-31")]
    [InlineData("2021-13")]
    [InlineData("2021-13-01")]
    [InlineData("2021-00-10")]
    [InlineData("2021-01-00")]
    [InlineData("2021-1-1")]
    [InlineData("202113")]
    [InlineData("0000-02-30")]
    [InlineData("2021-01-01T10:00")]
    [InlineData("not-a-date")]
    [InlineData("")]
    public void GivenDvDateWithInvalidValue_WhenValidate_ThenReportsIso8601DateAtValue(string value)
    {
        var issue = RmValidator.Validate(new DvDate { Value = value }).ShouldHaveSingleItem();

        issue.ShouldBe(new RmValidationIssue("/value", "DV_DATE", "value", "Attribute 'value' of DV_DATE is not a valid ISO 8601 date.") { Rule = "iso8601_date" });
    }

    [Theory]
    [InlineData("10")]
    [InlineData("10:30")]
    [InlineData("10:30:15")]
    [InlineData("10:30:15.123")]
    [InlineData("10:30:15,5")]
    [InlineData("103015")]
    [InlineData("00:00:00")]
    [InlineData("23:59:59")]
    [InlineData("10:30Z")]
    [InlineData("10:30+05")]
    [InlineData("10:30+05:30")]
    [InlineData("10:30-0530")]
    [InlineData("10:30:15.5-03:00")]
    [InlineData("23:59:60")]
    [InlineData("23:59:60.5")]
    [InlineData("235960")]
    [InlineData("23:59:60Z")]
    [InlineData("23:59:60+01:00")]
    public void GivenDvTimeWithValidValue_WhenValidate_ThenNoIssues(string value)
    {
        RmValidator.Validate(new DvTime { Value = value }).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("25")]
    [InlineData("25:00")]
    [InlineData("24:00")]
    [InlineData("10:60")]
    [InlineData("10:30:61")]
    [InlineData("23:59:61")]
    [InlineData("235961")]
    [InlineData("1:30")]
    [InlineData("10:30+5")]
    [InlineData("10:30+05:3")]
    [InlineData("10:30+05:60")]
    [InlineData("10:30+05:")]
    [InlineData("10:30 Z")]
    [InlineData("10:30z")]
    [InlineData("10:30GMT")]
    [InlineData("not-a-time")]
    [InlineData("")]
    public void GivenDvTimeWithInvalidValue_WhenValidate_ThenReportsIso8601TimeAtValue(string value)
    {
        var issue = RmValidator.Validate(new DvTime { Value = value }).ShouldHaveSingleItem();

        issue.ShouldBe(new RmValidationIssue("/value", "DV_TIME", "value", "Attribute 'value' of DV_TIME is not a valid ISO 8601 time.") { Rule = "iso8601_time" });
    }

    [Theory]
    [InlineData("2020")]
    [InlineData("2020-01")]
    [InlineData("2020-01-01")]
    [InlineData("2020-01-01T10")]
    [InlineData("2020-01-01T10:30")]
    [InlineData("2020-01-01T10:30:00")]
    [InlineData("2020-01-01T10:30:00.5Z")]
    [InlineData("2024-02-29T00:00:00+14:00")]
    [InlineData("2021-10-22T15:34:09.788+03:00")]
    [InlineData("2021-10-22T15:34:09-03")]
    [InlineData("2021-10-22T15:34:09+0530")]
    [InlineData("20200101T103000Z")]
    [InlineData("202001")]
    [InlineData("0000-01-01T00:00Z")]
    [InlineData("2016-12-31T23:59:60Z")]
    [InlineData("2016-12-31T23:59:60.5+01:00")]
    [InlineData("20161231T235960Z")]
    public void GivenDvDateTimeWithValidValue_WhenValidate_ThenNoIssues(string value)
    {
        RmValidator.Validate(RmSamples.DateTime(value)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("not-a-time")]
    [InlineData("2021-02-30T10:00:00Z")]
    [InlineData("2023-02-29T10:00")]
    [InlineData("2020-13-01T10:00:00Z")]
    [InlineData("2020-01-00")]
    [InlineData("2020-01-01T25:00")]
    [InlineData("2020-01-01T24:00:00")]
    [InlineData("2020-01-01T10:60")]
    [InlineData("2016-12-31T23:59:61Z")]
    [InlineData("2020-01-01T10:00:00+5")]
    [InlineData("2020-01-01T10:00:00+05:")]
    [InlineData("2020-01-01T10:00:00UTC")]
    [InlineData("2020-01T10:00")]
    [InlineData("202001T10:00")]
    [InlineData("202001T1000")]
    [InlineData("2020-01-01 10:00")]
    [InlineData("2020-01-01T")]
    [InlineData("")]
    public void GivenDvDateTimeWithInvalidValue_WhenValidate_ThenReportsIso8601DateTimeAtValue(string value)
    {
        var issue = RmValidator.Validate(RmSamples.DateTime(value)).ShouldHaveSingleItem();

        issue.ShouldBe(new RmValidationIssue("/value", "DV_DATE_TIME", "value", "Attribute 'value' of DV_DATE_TIME is not a valid ISO 8601 date-time.") { Rule = "iso8601_date_time" });
    }

    [Theory]
    [InlineData("P1Y")]
    [InlineData("PT30M")]
    [InlineData("P1W")]
    [InlineData("P1Y2M3DT4H5M6.5S")]
    [InlineData("-P1D")]
    [InlineData("PT0S")]
    public void GivenDvDurationWithValidValue_WhenValidate_ThenNoIssues(string value)
    {
        RmValidator.Validate(new DvDuration { Value = value }).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("P")]
    [InlineData("PT")]
    [InlineData("30M")]
    [InlineData("P1H")]
    [InlineData("P1.5Y")]
    [InlineData("P1DT")]
    [InlineData("not-a-duration")]
    [InlineData("")]
    public void GivenDvDurationWithInvalidValue_WhenValidate_ThenReportsIso8601DurationAtValue(string value)
    {
        var issue = RmValidator.Validate(new DvDuration { Value = value }).ShouldHaveSingleItem();

        issue.ShouldBe(new RmValidationIssue("/value", "DV_DURATION", "value", "Attribute 'value' of DV_DURATION is not a valid ISO 8601 duration.") { Rule = "iso8601_duration" });
    }

    [Fact]
    public void GivenEventTimeNotATime_WhenValidate_ThenReportsTheProbeCaseAtTheEventTimeValue()
    {
        var composition = RmSamples.Composition();
        composition.Content = [RmSamples.Observation(eventTime: "not-a-time")];

        var issue = RmValidator.Validate(composition).ShouldHaveSingleItem();

        issue.ShouldBe(new RmValidationIssue(
            "/content[0]/data/events[0]/time/value",
            "DV_DATE_TIME",
            "value",
            "Attribute 'value' of DV_DATE_TIME is not a valid ISO 8601 date-time.") { Rule = "iso8601_date_time" });
    }

    [Fact]
    public void GivenContextStartTimeWithMonthThirteen_WhenValidate_ThenReportsAtContextStartTimeValue()
    {
        var composition = RmSamples.Composition();
        composition.Context = RmSamples.Context("2021-13-01T10:00:00Z");

        var issue = RmValidator.Validate(composition).ShouldHaveSingleItem();

        issue.Path.ShouldBe("/context/start_time/value");
        issue.Rule.ShouldBe("iso8601_date_time");
    }

    [Fact]
    public void GivenElementValueDvDateOfFebruaryThirtieth_WhenValidate_ThenReportsInsideTheNestedValue()
    {
        var tree = new ItemTree { Name = RmSamples.Text("tree"), ArchetypeNodeId = "at0001", Items = [RmSamples.Element(new DvDate { Value = "2021-02-30" })] };

        RmValidator.Validate(tree).Select(i => $"{i.Path}|{i.Rule}").ShouldBe(["/items[0]/value/value|iso8601_date"]);
    }

    [Fact]
    public void GivenNullTemporalValue_WhenValidate_ThenReportsOnlyTheMandatoryIssue()
    {
        var issue = RmValidator.Validate(new DvDateTime { Value = null }).ShouldHaveSingleItem();

        issue.ShouldBe(new RmValidationIssue("/value", "DV_DATE_TIME", "value", "Mandatory attribute 'value' of DV_DATE_TIME is missing.") { Rule = "mandatory" });
    }

    [Fact]
    public void GivenTemporalValues_WhenValidate_ThenTheStoredTextIsNeverRewritten()
    {
        var dateTime = RmSamples.DateTime("20200101T103000,50+0530");
        var invalid = new DvDate { Value = "2021-02-30" };

        RmValidator.Validate(dateTime);
        RmValidator.Validate(invalid);

        dateTime.Value.ShouldBe("20200101T103000,50+0530");
        invalid.Value.ShouldBe("2021-02-30");
    }

    [Theory]
    [InlineData("2021-10-22T15:34:09.788+03:00", "PT30M")]
    [InlineData("2020", "P1W")]
    public void GivenServiceUseWithValidIso8601Strings_WhenValidate_ThenNoIssues(string startTime, string duration)
    {
        RmValidator.Validate(new ServiceUse { StartTime = startTime, Duration = duration }).ShouldBeEmpty();
    }

    [Fact]
    public void GivenServiceUseWithInvalidStartTimeAndDuration_WhenValidate_ThenReportsBothIso8601StringAttributes()
    {
        var serviceUse = new ServiceUse { StartTime = "2021-13-01T10:00:00", Duration = "30 minutes" };

        var issues = RmValidator.Validate(serviceUse);

        issues.ShouldBe(
        [
            new RmValidationIssue("/start_time", "SERVICE_USE", "start_time", "Attribute 'start_time' of SERVICE_USE is not a valid ISO 8601 date-time.") { Rule = "iso8601_date_time" },
            new RmValidationIssue("/duration", "SERVICE_USE", "duration", "Attribute 'duration' of SERVICE_USE is not a valid ISO 8601 duration.") { Rule = "iso8601_duration" },
        ]);
    }

    [Fact]
    public void GivenGenericContentItemWithInvalidCreationAndAuthorisationTimes_WhenValidate_ThenReportsBoth()
    {
        var item = new GenericContentItem
        {
            Name = RmSamples.Text("item"),
            ArchetypeNodeId = "at0001",
            CreationTime = "2023-02-29",
            AuthorisationTime = "2021-01-01T25:00:00Z",
        };
        var valid = new GenericContentItem { Name = RmSamples.Text("item"), ArchetypeNodeId = "at0001", CreationTime = "2024-02-29", AuthorisationTime = "2024-02-29T10:00" };

        RmValidator.Validate(item).Select(i => $"{i.Path}|{i.RmTypeName}|{i.Rule}").ShouldBe(
            ["/creation_time|GENERIC_CONTENT_ITEM|iso8601_date_time", "/authorisation_time|GENERIC_CONTENT_ITEM|iso8601_date_time"]);
        RmValidator.Validate(valid).ShouldBeEmpty();
    }

    [Fact]
    public void GivenRegistry_WhenListingIso8601StringAttributes_ThenEveryOneIsKnown()
    {
        var attributes = RmTypeRegistry.All
            .SelectMany(t => t.Attributes.Select(a => (Type: t.RmName, Attribute: a)))
            .Where(x => x.Attribute.RmTypeName.StartsWith("Iso8601_", StringComparison.Ordinal))
            .Select(x => $"{x.Type}.{x.Attribute.Name}:{x.Attribute.RmTypeName}")
            .Order(StringComparer.Ordinal)
            .ToList();

        attributes.ShouldBe(
        [
            "GENERIC_CONTENT_ITEM.authorisation_time:Iso8601_date_time",
            "GENERIC_CONTENT_ITEM.creation_time:Iso8601_date_time",
            "SERVICE_USE.duration:Iso8601_duration",
            "SERVICE_USE.start_time:Iso8601_date_time",
        ]);
    }

    [Fact]
    public void GivenInvalidTemporalValues_WhenCheckMandatory_ThenNoLexicalIssuesAreReported()
    {
        var composition = RmSamples.Composition();
        composition.Context = RmSamples.Context("2021-02-30T10:00:00Z");
        composition.Content = [RmSamples.Observation(eventTime: "not-a-time")];

        RmValidator.CheckMandatory(composition).ShouldBeEmpty();
    }

    [Fact]
    public void GivenMandatoryAndLexicalIssues_WhenValidate_ThenTheyAreReportedInOneTraversalOrder()
    {
        var composition = RmSamples.Composition();
        composition.Language = null;
        composition.Composer = null;
        composition.Context = RmSamples.Context("2021-02-30");
        composition.Content = [RmSamples.Observation(eventTime: "not-a-time")];

        var issues = RmValidator.Validate(composition);

        issues.Select(i => $"{i.Path}|{i.Rule}").ShouldBe(
        [
            "/language|mandatory",
            "/context/start_time/value|iso8601_date_time",
            "/composer|mandatory",
            "/content[0]/data/events[0]/time/value|iso8601_date_time",
        ]);
    }

    [Fact]
    public void GivenStructuralIssues_WhenValidateAndCheckMandatory_ThenBothCarryTheStructuralRuleIds()
    {
        var cluster = new Cluster { Name = RmSamples.Text("c"), ArchetypeNodeId = "at0001", Items = [null!] };
        var element = new Element { ArchetypeNodeId = "at0002" };

        string[] expected = ["/items|cardinality", "/items[0]|null_element"];
        RmValidator.Validate(cluster).Select(i => $"{i.Path}|{i.Rule}").ShouldBe(expected);
        RmValidator.CheckMandatory(cluster).Select(i => $"{i.Path}|{i.Rule}").ShouldBe(expected);
        RmValidator.CheckMandatory(element).Select(i => $"{i.Path}|{i.Rule}").ShouldBe(["/name|mandatory"]);
    }

    [Fact]
    public void GivenSameInvalidDateSharedTwice_WhenValidate_ThenReportsOnceUnderFirstPath()
    {
        var shared = new DvDate { Value = "2021-02-30" };
        var tree = new ItemTree { Name = RmSamples.Text("t"), ArchetypeNodeId = "at0001", Items = [RmSamples.Element(shared), RmSamples.Element(shared)] };

        RmValidator.Validate(tree).Select(i => i.Path).ShouldBe(["/items[0]/value/value"]);
    }

    [Fact]
    public void GivenNull_WhenValidate_ThenThrowsArgumentNullException()
    {
        Should.Throw<ArgumentNullException>(() => RmValidator.Validate(null!));
    }

    [Fact]
    public void GivenUnregisteredRootType_WhenValidate_ThenThrowsArgumentException()
    {
        Should.Throw<ArgumentException>(() => RmValidator.Validate("not an RM object"));
    }
}
