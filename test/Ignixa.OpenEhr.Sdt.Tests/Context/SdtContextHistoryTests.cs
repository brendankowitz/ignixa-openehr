// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.Sdt.Tests.Context.ContextHarness;
using static Ignixa.OpenEhr.Sdt.Tests.Context.ContextTemplates;
using static Ignixa.OpenEhr.Sdt.Tests.Context.SdtContextCompositionTests;

namespace Ignixa.OpenEhr.Sdt.Tests.Context;

/// <summary>History origin precedence, the earliest event time, event offsets, and when an event context exists.</summary>
public class SdtContextHistoryTests
{
    private const string Base = "\"ctx/language\": \"en\", \"ctx/territory\": \"US\", \"ctx/composer_name\": \"Silvia Blake\"";
    private const string First = "\"sdt_inline.v1/obs/first:0/value\": \"a\"";
    private const string Second = "\"sdt_inline.v1/obs/second:0/value\": \"b\"";
    private const string Origin = "2021-01-01T10:00:00.5+01:00";

    private static string[] History(ContextOutcome outcome) => [.. outcome.Accepted().Where(line => line.StartsWith("/content/data", StringComparison.Ordinal))];

    private static string FirstTime(string time) => $"\"sdt_inline.v1/obs/first:0/time\": \"{time}\"";

    private static string SecondTime(string time) => $"\"sdt_inline.v1/obs/second:0/time\": \"{time}\"";

    [Fact]
    public void GivenExplicitOrigin_WhenResolved_ThenItWinsOverEveryContextTimeAndFeedsEventTimes()
    {
        ContextOutcome outcome = Resolve(Events(), $$"""
            { {{Base}}, "ctx/history_origin": "2020-01-01T00:00:00Z", "ctx/time": "2019-01-01T00:00:00Z", "sdt_inline.v1/obs/history_origin": "{{Origin}}", {{First}} }
            """);

        History(outcome).ShouldBe(["/content/data/events[0] time Derived " + DateTime(Origin)]);
        outcome.Warnings.ShouldBe(["context-overridden /content/data/origin 3"]);
    }

    [Fact]
    public void GivenHistoryOriginAndTime_WhenResolved_ThenTheTargetedOriginWins() =>
        History(Resolve(Events(), $$"""{ {{Base}}, "ctx/history_origin": "{{Origin}}", "ctx/time": "2019-01-01T00:00:00Z", {{First}} }""")).ShouldBe(
        [
            "/content/data origin Context " + DateTime(Origin),
            "/content/data/events[0] time Derived " + DateTime(Origin),
        ]);

    [Fact]
    public void GivenContextTimeAndEventTimes_WhenResolved_ThenTheContextTimeWinsOverTheEarliestEvent() =>
        History(Resolve(Events(), $$"""{ {{Base}}, "ctx/time": "2019-01-01T00:00:00Z", {{FirstTime("2021-01-01T00:00:00Z")}} }"""))
            .ShouldBe(["/content/data origin Context " + DateTime("2019-01-01T00:00:00Z")]);

    [Theory]
    [InlineData("2021-01-01T10:00:00+02:00", "2021-01-01T08:30:00+01:00", "2021-01-01T08:30:00+01:00")]
    [InlineData("2021-01-01T08:00:00.123Z", "2021-01-01T08:00:00.1229999Z", "2021-01-01T08:00:00.1229999Z")]
    [InlineData("2021-01-01T08:00:00.10Z", "2021-01-01T08:00:00.1Z", "2021-01-01T08:00:00.10Z")]
    [InlineData("2021-01-01T08:00:00.10000001Z", "2021-01-01T08:00:00.1Z", "2021-01-01T08:00:00.1Z")]
    [InlineData("20210101T080000Z", "2021-01-01T08:00:01Z", "20210101T080000Z")]
    [InlineData("2021-01-01T09:00:00", "2021-01-01T08:59:59.999", "2021-01-01T08:59:59.999")]
    [InlineData("2021-01-01T08:00Z", "2021-01-01T08:00Z", "2021-01-01T08:00Z")]
    [InlineData("2600-01-01T08:00:00.123456789012345679Z", "2600-01-01T08:00:00.123456789012345678Z", "2600-01-01T08:00:00.123456789012345678Z")]
    public void GivenEventTimesWithoutOrigin_WhenResolved_ThenTheEarliestInstantIsCopiedAsWritten(string first, string second, string origin)
    {
        ContextOutcome outcome = Resolve(Events(), $$"""{ {{Base}}, "ctx/end_time": "2021-02-01T00:00:00Z", {{FirstTime(first)}}, {{SecondTime(second)}} }""");

        History(outcome).ShouldBe(["/content/data origin Derived " + DateTime(origin)]);
        outcome.Warnings.ShouldContain("defaulted-time /content/data/origin -");
    }

    [Theory]
    [InlineData("2021-01-01T08:00:00Z", "2021-01-01T09:00:00")]
    [InlineData("2021-01-01T08:00Z", "2021-01-01T09:00:00Z")]
    [InlineData("2021-01-01", "2021-01-01T09:00:00Z")]
    public void GivenIncomparableEventTimesWithoutOrigin_WhenResolved_ThenMissingRequired(string first, string second) =>
        Resolve(Events(), $$"""{ {{Base}}, {{FirstTime(first)}}, {{SecondTime(second)}} }""").Refused()
            .ShouldBe(Issue("missing-required", "Required field missing.", "/content/data/origin"));

    [Fact]
    public void GivenIncomparableEventTimesAndAnOrigin_WhenResolved_ThenNoComparisonIsNeeded() =>
        History(Resolve(Events(), $$"""{ {{Base}}, "ctx/history_origin": "{{Origin}}", {{FirstTime("2021-01-01T08:00:00Z")}}, {{SecondTime("2021-01-01T09:00:00")}} }"""))
            .ShouldBe(["/content/data origin Context " + DateTime(Origin)]);

    [Fact]
    public void GivenNoTimeAtAll_WhenResolved_ThenTheClockSnapshotIsTheOriginAndTheEventTime()
    {
        ContextOutcome outcome = Resolve(Events(), $$"""{ {{Base}}, {{First}} }""");

        History(outcome).ShouldBe(["/content/data origin Clock " + DateTime(NowText), "/content/data/events[0] time Derived " + DateTime(NowText)]);
        outcome.Clock.Reads.ShouldBe(1);
    }

    [Theory]
    [InlineData("PT1H", Origin, "2021-01-01T11:00:00.5+01:00")]
    [InlineData("PT1.25S", "2021-01-01T10:00:00.5Z", "2021-01-01T10:00:01.75Z")]
    [InlineData("PT1H", "2021-12-31T23:30:00+01:00", "2022-01-01T00:30:00+01:00")]
    [InlineData("P1W", "2021-01-01T10:00:00", "2021-01-08T10:00:00")]
    [InlineData("PT0S", "20210101T100000Z", "20210101T100000Z")]
    [InlineData("PT30M", "2021-01-01T10:00:00.25-03:30", "2021-01-01T10:30:00.25-03:30")]
    [InlineData("PT1H", "2600-01-01T00:00:00.123456789012345678Z", "2600-01-01T01:00:00.123456789012345678Z")]
    [InlineData("PT0.000000000000000001S", "2600-12-31T23:59:59.999999999999999999Z", "2601-01-01T00:00:00.000000000000000000Z")]
    [InlineData("PT0.5S", "9999-12-31T23:59:58.99999999999999999+14:00", "9999-12-31T23:59:59.49999999999999999+14:00")]
    public void GivenEventMinimumOffset_WhenResolved_ThenTheEventTimeIsTheOriginPlusTheOffset(string offset, string origin, string time) =>
        History(Resolve(Events(firstOffset: Offset(offset)), $$"""{ {{Base}}, "ctx/history_origin": "{{origin}}", {{First}}, {{Second}} }""")).ShouldBe(
        [
            "/content/data origin Context " + DateTime(origin),
            "/content/data/events[0] time Derived " + DateTime(time),
            "/content/data/events[0] time Derived " + DateTime(origin),
        ]);

    [Fact]
    public void GivenOffsetWithoutLowerBound_WhenResolved_ThenTheOriginIsCopied() =>
        History(Resolve(Events(firstOffset: Offset(null)), $$"""{ {{Base}}, "ctx/history_origin": "{{Origin}}", {{First}} }"""))
            .ShouldContain("/content/data/events[0] time Derived " + DateTime(Origin));

    [Fact]
    public void GivenExplicitEventTime_WhenResolved_ThenItWinsOverTheOffset() =>
        History(Resolve(Events(firstOffset: Offset("PT1H")), $$"""{ {{Base}}, "ctx/history_origin": "{{Origin}}", {{FirstTime("2021-01-01T00:00:00Z")}} }"""))
            .ShouldBe(["/content/data origin Context " + DateTime(Origin)]);

    [Theory]
    [InlineData("P1M", true)]
    [InlineData("P1Y", true)]
    [InlineData("PT1H", false)]
    [InlineData("PT99999999999999999999S", true)]
    public void GivenCalendarOrExcludedOffset_WhenResolved_ThenUnsupportedOffset(string offset, bool included) =>
        Resolve(Events(firstOffset: Offset(offset, included)), $$"""{ {{Base}}, "ctx/history_origin": "{{Origin}}", {{First}} }""").Refused()
            .ShouldBe(Issue("unsupported-offset", "Event offset cannot be applied.", "/content/data/events[0]/time"));

    [Fact]
    public void GivenUnreadableOffset_WhenResolved_ThenUnsupportedOffset() =>
        Resolve(Events(firstOffset: UnreadableOffset()), $$"""{ {{Base}}, "ctx/history_origin": "{{Origin}}", {{First}} }""").Refused()
            .ShouldBe(Issue("unsupported-offset", "Event offset cannot be applied.", "/content/data/events[0]/time"));

    [Fact]
    public void GivenReducedPrecisionOriginAndAnOffset_WhenResolved_ThenUnsupportedOffset() =>
        Resolve(Events(firstOffset: Offset("PT1H")), $$"""{ {{Base}}, "ctx/history_origin": "2021-01-01T10:00+01:00", {{First}} }""").Refused()
            .ShouldBe(Issue("unsupported-offset", "Event offset cannot be applied.", "/content/data/events[0]/time"));

    [Fact]
    public void GivenUnappliedTemplateConstraintOnTheEvent_WhenResolved_ThenItsTimeIsNotSynthesized()
    {
        Resolve(Events(unappliedFirstEvent: true), $$"""{ {{Base}}, "ctx/history_origin": "{{Origin}}", {{First}} }""").Refused()
            .ShouldBe(Issue("unsupported-offset", "Event offset cannot be applied.", "/content/data/events[0]/time"));
        History(Resolve(Events(unappliedFirstEvent: true), $$"""{ {{Base}}, "ctx/history_origin": "{{Origin}}", {{Second}} }"""))
            .ShouldContain("/content/data/events[0] time Derived " + DateTime(Origin));
    }

    [Fact]
    public void GivenPersistentCompositionWithOnlyContextTime_WhenResolved_ThenNoEventContextButClinicalTimesUseIt()
    {
        ContextOutcome outcome = Resolve(Events("431"), $$"""{ {{Base}}, "ctx/time": "{{Time}}", {{First}} }""");

        outcome.Accepted().ShouldNotContain(line => line.Contains("context/", StringComparison.Ordinal));
        History(outcome).ShouldBe(["/content/data origin Context " + DateTime(Time), "/content/data/events[0] time Derived " + DateTime(Time)]);
        outcome.Clock.Reads.ShouldBe(0);
    }

    [Fact]
    public void GivenPersistentCompositionWithoutAnyTime_WhenResolved_ThenTheClockFeedsOnlyClinicalTimes() =>
        Resolve(Events("431"), $$"""{ {{Base}}, {{First}} }""").Accepted().ShouldNotContain(line => line.Contains("context/", StringComparison.Ordinal));

    [Fact]
    public void GivenPersistentCompositionWithAContextSpecificDefault_WhenResolved_ThenTheEventContextIsCreated() =>
        Resolve(Events("431"), $$"""{ {{Base}}, "ctx/time": "{{Time}}", "ctx/location": "Lab B2", {{First}} }""").Accepted()
            .Where(line => line.StartsWith("/ context", StringComparison.Ordinal)).ShouldBe(
            [
                "/ context/start_time Context " + DateTime(Time),
                "/ context/setting Default " + OtherCare,
                "/ context/location Context \"Lab B2\"",
            ]);

    [Fact]
    public void GivenPersistentCompositionWithAnUnusedContextSetting_WhenResolved_ThenTheContextIsCreatedForIt() =>
        Resolve(Events("431"), $$"""{ {{Base}}, "ctx/setting": "238", {{First}} }""").Accepted()
            .ShouldContain("/ context/setting Context " + OtherCare);

    [Fact]
    public void GivenAStateHistory_WhenResolved_ThenItsOriginAndEventTimesFollowTheSamePrecedenceAsTheData()
    {
        ContextOutcome outcome = Resolve(Events(state: true), $$"""{ {{Base}}, "ctx/history_origin": "{{Origin}}", {{First}}, "sdt_inline.v1/obs/posture:0/position": "sitting" }""");

        outcome.Accepted().Where(line => line.StartsWith("/content/", StringComparison.Ordinal)).ShouldBe(
        [
            "/content/data origin Context " + DateTime(Origin),
            "/content/data/events[0] time Derived " + DateTime(Origin),
            "/content/state origin Context " + DateTime(Origin),
            "/content/state/events[0] time Derived " + DateTime(Origin),
        ]);
    }

    [Fact]
    public void GivenStateEventTimesWithoutAnyContextTime_WhenResolved_ThenEachHistoryTakesTheEarliestOfItsOwnEvents()
    {
        ContextOutcome outcome = Resolve(Events(state: true), $$"""
            { {{Base}}, "ctx/end_time": "2021-02-01T00:00:00Z", {{FirstTime("2021-01-01T09:00:00Z")}}, "sdt_inline.v1/obs/posture:0/time": "2021-01-01T08:00:00Z", "sdt_inline.v1/obs/posture:0/position": "sitting" }
            """);

        outcome.Accepted().Where(line => line.StartsWith("/content/", StringComparison.Ordinal)).ShouldBe(
        [
            "/content/data origin Derived " + DateTime("2021-01-01T09:00:00Z"),
            "/content/state origin Derived " + DateTime("2021-01-01T08:00:00Z"),
        ]);
        outcome.Warnings.ShouldContain("defaulted-time /content/data/origin -");
    }

    [Fact]
    public void GivenOnlyAStateEvent_WhenResolved_ThenTheHiddenDataHistoryStillTakesItsOriginThroughTheObservation() =>
        Resolve(Events(state: true), $$"""{ {{Base}}, "ctx/time": "{{Time}}", "sdt_inline.v1/obs/posture:0/position": "sitting" }""").Accepted()
            .Where(line => line.StartsWith("/content", StringComparison.Ordinal) && line.Contains("origin", StringComparison.Ordinal)).ShouldBe(
            [
                "/content data/origin Context " + DateTime(Time),
                "/content/state origin Context " + DateTime(Time),
            ]);
}