// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// A text operand compared with a stored value follows the stored value's type: a DV_DATE_TIME compares by instant and a
/// text by its characters, whether the operand is a literal, a string parameter or a MATCHES item.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerAqlExecutorDateTimeOperandTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string Time = "o/" + EventPath + "/time/value";
    private const string FromEvents = " FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure + "]";
    private const string FromNotes = " FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + Note + "]";

    // Any DATA_VALUE can stand at an ELEMENT's value, so only each row tells whether this is a date-time.
    private static readonly string Any = "o/" + ItemPath("at0004") + "/value/value";

    public static TheoryData<string> HalfPastTenSpellings => new()
    {
        "2026-01-01T10:00:00.5Z",
        "2026-01-01T10:00:00,5Z",
        "2026-01-01T10:00:00.50000000000Z",
        "20260101T100000.5Z",
        "20260101T100000,5+0000",
        "2026-01-01T12:00:00.5+02",
        "2026-01-01T12:00:00.5+0200",
        "2026-01-01T12:00:00.5+02:00",
    };

    public static TheoryData<string> NotExactInstants => new()
    {
        "2026-01-01T10:00:00.5",
        "2026-01-01T10:00:00,5",
        "2026-02-30T10:00:00Z",
        "2026-01-01T10:00:00.12345678Z",
        "2026-01-01T10Z",
        "0000-01-01T10:00:00Z",
        "9999-12-31T23:59:60Z",
        "20260101",
        "yesterday",
        "",
    };

    [SqlServerTheory]
    [MemberData(nameof(HalfPastTenSpellings))]
    public async Task GivenAnyIsoSpellingOfAnInstant_WhenComparedWithADateTime_ThenItComparesByInstant(string operand)
    {
        string database = await SeedEventsAsync();
        (string Test, string[] Names)[] cases =
        [
            ("> {0}", ["later"]),
            (">= {0}", ["half", "half+02", "later"]),
            ("< {0}", ["ten", "ten+02"]),
            ("<= {0}", ["half", "half+02", "ten", "ten+02"]),
            ("= {0}", ["half", "half+02"]),
            ("!= {0}", ["later", "ten", "ten+02"]),
            ("matches {{{0}}}", ["half", "half+02"]),
        ];

        foreach ((string test, string[] names) in cases)
        {
            foreach ((string text, Dictionary<string, object?> parameters) in Forms(test, operand))
            {
                string aql = $"SELECT c/name/value{FromEvents} WHERE {Time} {text}";
                NamesOf(await QueryAsync(database, aql, parameters)).ShouldBe(names, aql);
            }
        }
    }

    [SqlServerTheory]
    [MemberData(nameof(NotExactInstants))]
    public async Task GivenTextThatIsNoExactInstant_WhenComparedWithADateTime_ThenItIsRefusedAsAValue(string operand)
    {
        string database = await SeedEventsAsync();

        foreach (string test in new[] { "> {0}", "= {0}", "!= {0}", "matches {{'2026-01-01T10:00:00Z', {0}}}" })
        {
            foreach ((string text, Dictionary<string, object?> parameters) in Forms(test, operand))
            {
                string aql = $"SELECT c/name/value{FromEvents} WHERE {Time} {text}";
                AqlExecutionResult result = await QueryAsync(database, aql, parameters);
                result.ShouldBeOfType<AqlExecutionResult.NotSupported>(aql).ReasonCode.ShouldBe(AqlUnsupportedReason.Value, aql);
            }
        }
    }

    [SqlServerFact]
    public async Task GivenAPathOfSeveralTypes_WhenComparedWithAnInstant_ThenEachRowComparesByItsOwnType()
    {
        string database = await SeedNotesAsync();
        (string Test, string Operand, string[] Names)[] cases =
        [
            // The text row holds the characters 2026-01-01T10:00:00Z and the date-time row 2026-01-01T12:00:00+02:00.
            ("= {0}", "2026-01-01T10:00:00Z", ["date-time", "text"]),
            ("= {0}", "2026-01-01T12:00:00+02:00", ["date-time"]),
            ("!= {0}", "2026-01-01T10:00:00Z", ["word"]),
            ("> {0}", "2026-01-01T09:00:00Z", ["date-time", "text", "word"]),
            ("< {0}", "2026-01-01T11:00:00Z", ["date-time", "text"]),
            ("matches {{{0}}}", "2026-01-01T10:00:00Z", ["date-time", "text"]),
        ];

        foreach ((string test, string operand, string[] names) in cases)
        {
            foreach ((string text, Dictionary<string, object?> parameters) in Forms(test, operand))
            {
                string aql = $"SELECT c/name/value{FromNotes} WHERE {Any} {text}";
                NamesOf(await QueryAsync(database, aql, parameters)).ShouldBe(names, aql);
            }
        }
    }

    [SqlServerFact]
    public async Task GivenAPathOfSeveralTypes_WhenTheTextIsNoInstant_ThenADateTimeRowMismatchesAndTextRowsCompare()
    {
        string database = await SeedNotesAsync();
        (string Where, string Operand, string[] Names)[] cases =
        [
            ("{1} = {0}", "word", ["word"]),
            ("{1} != {0}", "word", ["text"]),
            ("{1} > {0}", "2026-01-01T10:00:00", ["text", "word"]),
            ("{1} < {0}", "2026-01-01T10:00:00", []),
            ("NOT {1} = {0}", "word", ["date", "date-time", "number", "text"]),
        ];

        foreach ((string where, string operand, string[] names) in cases)
        {
            foreach ((string text, Dictionary<string, object?> parameters) in Forms(where, operand))
            {
                string aql = $"SELECT c/name/value{FromNotes} WHERE {text}";
                NamesOf(await QueryAsync(database, aql, parameters)).ShouldBe(names, aql);
            }
        }
    }

    [SqlServerFact]
    public async Task GivenDatesTimesAndDurations_WhenComparedWithADateTime_ThenNoComparisonIsTrue()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            new TenantId(1),
            Holding("date", new DvDate { Value = "2026-01-01" }),
            Holding("time", new DvTime { Value = "10:00:00Z" }),
            Holding("duration", new DvDuration { Value = "PT1H" }));

        // An instant, and a date-time that names none for want of an offset or of seconds.
        foreach (string operand in new[] { "2026-01-01T10:00:00Z", "2026-01-01T10:00:00", "2026-01-01T10Z" })
        {
            foreach (string test in new[] { "= {0}", "!= {0}", "< {0}", "<= {0}", "> {0}", ">= {0}", "matches {{{0}}}" })
            {
                foreach ((string text, Dictionary<string, object?> parameters) in Forms(test, operand))
                {
                    string aql = $"SELECT c/name/value{FromNotes} WHERE {Any} {text}";
                    NamesOf(await QueryAsync(database, aql, parameters)).ShouldBeEmpty(aql);
                }
            }
        }

        // A string that names a value of their own type does compare.
        foreach ((string operand, string name) in new[] { ("20260101", "date"), ("2026-01", "none"), ("PT60M", "duration"), ("12:00:00+02:00", "time") })
        {
            foreach ((string text, Dictionary<string, object?> parameters) in Forms("= {0}", operand))
            {
                NamesOf(await QueryAsync(database, $"SELECT c/name/value{FromNotes} WHERE {Any} {text}", parameters))
                    .ShouldBe(name == "none" ? [] : [name], text);
            }
        }
    }

    [SqlServerFact]
    public async Task GivenATextPath_WhenTheOperandLooksLikeADateTime_ThenItComparesAsText()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, new TenantId(1), Composition("2026-01-01T10:00:00Z"), Composition("2026-01-01T12:00:00+02:00"));

        foreach ((string text, Dictionary<string, object?> parameters) in Forms("= {0}", "2026-01-01T10:00:00Z"))
        {
            NamesOf(await QueryAsync(database, "SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c WHERE c/name/value " + text, parameters))
                .ShouldBe(["2026-01-01T10:00:00Z"], text);
        }
    }

    [SqlServerTheory]
    [InlineData("{0} > NOW()")]
    [InlineData("{0} < NOW()")]
    [InlineData("{0} != NOW()")]
    [InlineData("NOW() < {0}")]
    [InlineData("NOW() > {0}")]
    [InlineData("NOW() != {0}")]
    [InlineData("{0} > CURRENT_DATE_TIME()")]
    [InlineData("{0} != CURRENT_DATE_TIME()")]
    [InlineData("CURRENT_DATE_TIME() > {0}")]
    public async Task GivenATextPath_WhenComparedWithTheClock_ThenNoRowMatches(string test)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, new TenantId(1), Composition("vitals"), Composition("2000-01-01T10:00:00Z"));
        string where = " FROM EHR e CONTAINS COMPOSITION c WHERE ";
        string condition = string.Format(null, test, "c/name/value");

        NamesOf(await QueryAsync(database, "SELECT c/name/value" + where + condition)).ShouldBeEmpty();
        NamesOf(await QueryAsync(database, $"SELECT c/name/value{where}NOT ({condition})")).ShouldBe(["2000-01-01T10:00:00Z", "vitals"]);
    }

    [SqlServerTheory]
    [InlineData("{0} < NOW()", "date-time")]
    [InlineData("{0} != NOW()", "date-time")]
    [InlineData("{0} > NOW()")]
    [InlineData("{0} = NOW()")]
    [InlineData("NOW() > {0}", "date-time")]
    [InlineData("NOW() != {0}", "date-time")]
    [InlineData("NOW() <= {0}")]
    [InlineData("CURRENT_DATE_TIME() >= {0}", "date-time")]
    [InlineData("NOT ({0} > NOW())", "date", "date-time", "number", "text", "word")]
    [InlineData("NOT ({0} != NOW())", "date", "number", "text", "word")]
    public async Task GivenAPathOfSeveralTypes_WhenComparedWithTheClock_ThenOnlyADateTimeCanMatch(string test, params string[] expected)
    {
        string database = await SeedNotesAsync();

        NamesOf(await QueryAsync(database, $"SELECT c/name/value{FromNotes} WHERE {string.Format(null, test, Any)}")).ShouldBe(expected);
    }

    [SqlServerFact]
    public async Task GivenTheEhrId_WhenComparedWithTheClock_ThenItIsRefused()
    {
        (string database, _) = await CreateStoreAsync(databases);

        AqlExecutionResult result = await QueryAsync(database, "SELECT e/ehr_id/value FROM EHR e WHERE e/ehr_id/value = NOW()");

        result.ShouldBeOfType<AqlExecutionResult.NotSupported>().ReasonCode.ShouldBe(AqlUnsupportedReason.Comparison);
    }

    [SqlServerFact]
    public async Task GivenAnInstantParameter_WhenTheQueryAlsoOrdersByTheDateTime_ThenBothAreChronological()
    {
        string database = await SeedEventsAsync();
        var parameters = new Dictionary<string, object?> { ["p"] = JsonElement.Parse("\"2026-01-01T10:00:00,2Z\"") };

        AqlExecutionResult result = await QueryAsync(database, $"SELECT c/name/value{FromEvents} WHERE {Time} > $p ORDER BY {Time} DESC", parameters);

        RowsOf(result).Select(row => (string)row[0]!).First().ShouldBe("later");
        NamesOf(result).ShouldBe(["half", "half+02", "later"]);
    }

    [SqlServerFact]
    public async Task GivenACommitTime_WhenComparedWithAnInstantParameter_ThenItComparesByInstant()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, new TenantId(1), Composition("a"));
        const string Versions = "SELECT c/name/value FROM EHR e CONTAINS VERSION v{0} CONTAINS COMPOSITION c";
        string stored = (string)RowsOf(await QueryAsync(database, "SELECT v/commit_audit/time_committed/value FROM EHR e CONTAINS VERSION v CONTAINS COMPOSITION c"))
            .ShouldHaveSingleItem()[0]!;

        // The same instant at another offset, which as text is a different and here a later string.
        string shifted = DateTimeOffset.Parse(stored, System.Globalization.CultureInfo.InvariantCulture)
            .ToOffset(TimeSpan.FromHours(3)).ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", System.Globalization.CultureInfo.InvariantCulture);
        var parameters = new Dictionary<string, object?> { ["p"] = shifted };

        NamesOf(await QueryAsync(database, string.Format(null, Versions, string.Empty) + " WHERE v/commit_audit/time_committed/value = $p", parameters)).ShouldBe(["a"]);
        NamesOf(await QueryAsync(database, string.Format(null, Versions, "[commit_audit/time_committed/value >= $p]"), parameters)).ShouldBe(["a"]);
        NamesOf(await QueryAsync(database, string.Format(null, Versions, "[commit_audit/time_committed/value < $p]"), parameters)).ShouldBeEmpty();
    }

    [SqlServerFact]
    public async Task GivenAStoredCommaFraction_WhenComparedWithAnyInstant_ThenItIsRefused()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, new TenantId(1), Composition("comma", BloodPressureObservation(("2026-01-01T10:00:00,5Z", 150, null))));

        foreach ((string text, Dictionary<string, object?> parameters) in Forms("= {0}", "2026-01-01T10:00:00,5Z"))
        {
            AqlExecutionResult result = await QueryAsync(database, $"SELECT c/name/value{FromEvents} WHERE {Time} {text}", parameters);
            result.ShouldBeOfType<AqlExecutionResult.NotSupported>().ReasonCode.ShouldBe(AqlUnsupportedReason.StoredValue, text);
        }
    }

    [SqlServerTheory]
    [InlineData("SELECT f/name/value FROM EHR e CONTAINS FOLDER f WHERE f/feeder_audit/originating_system_audit/time/value = {0}")]
    [InlineData("SELECT v/uid/value FROM EHR e CONTAINS VERSION v[commit_audit/time_committed/value = {0}]")]
    public async Task GivenADateTimeOutsideTheCompositionTree_WhenComparedWithOtherText_ThenItIsRefusedAsAValue(string aql)
    {
        (string database, _) = await CreateStoreAsync(databases);

        foreach ((string text, Dictionary<string, object?> parameters) in Forms(aql, "word"))
        {
            AqlExecutionResult result = await QueryAsync(database, text, parameters);
            result.ShouldBeOfType<AqlExecutionResult.NotSupported>(text).ReasonCode.ShouldBe(AqlUnsupportedReason.Value, text);
        }
    }

    [SqlServerFact]
    public async Task GivenAPathThatOnlyHoldsADuration_WhenComparedWithADateTime_ThenItIsRefused()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        Observation observation = Observation(Note);
        observation.Data!.Events =
        [
            new IntervalEvent<ItemStructure>
            {
                Name = new DvText { Value = "Interval" },
                ArchetypeNodeId = "at0006",
                Time = new DvDateTime { Value = "2026-01-01T10:00:00Z" },
                Width = new DvDuration { Value = "PT1H" },
                MathFunction = new DvCodedText { Value = "mean", DefiningCode = new CodePhrase { TerminologyId = new TerminologyId { Value = "openehr" }, CodeString = "146" } },
                Data = new ItemTree { Name = new DvText { Value = "Tree" }, ArchetypeNodeId = "at0003" },
            },
        ];
        await NewEhrWithAsync(store, new TenantId(1), Composition("interval", observation));
        const string Query = "SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c CONTAINS INTERVAL_EVENT x WHERE x/width/value ";

        foreach ((string text, Dictionary<string, object?> parameters) in Forms("!= {0}", "2026-01-01T10:00:00Z"))
        {
            (await QueryAsync(database, Query + text, parameters)).ShouldBeOfType<AqlExecutionResult.NotSupported>(text)
                .ReasonCode.ShouldBe(AqlUnsupportedReason.Value, text);
        }

        NamesOf(await QueryAsync(database, Query + "!= 'PT2H'")).ShouldBe(["interval"]);
    }

    /// <summary>
    /// Text that looks like a date-time but is none names no value, as a valid date-time without an offset does, so it only
    /// ever compares with text, by its characters. The stored values are those a lenient reading would match.
    /// </summary>
    [SqlServerTheory]
    [InlineData("2026-02-30T10:00:00Z", "2026-03-02T10:00:00Z", "2026-03-02")]
    [InlineData("2026-02-28T24:00:00Z", "2026-03-01T00:00:00Z", "2026-02-28")]
    [InlineData("2026-02-28T10:00:00+15:00", "2026-02-27T19:00:00Z", "2026-02-28")]
    [InlineData("2026-02-28T10:00:00", "2026-02-28T10:00:00Z", "2026-02-28")]
    [InlineData("2026-02-28T10:00Z", "2026-02-28T10:00:00Z", "2026-02-28")]
    public async Task GivenAnOperandThatNamesNoInstant_WhenComparedOnAPathOfSeveralTypes_ThenOnlyTextMatches(string operand, string dateTime, string date)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            new TenantId(1),
            Holding("same text", new DvText { Value = operand }),
            Holding("other text", new DvText { Value = dateTime }),
            Holding("date-time", new DvDateTime { Value = dateTime }),
            Holding("date", new DvDate { Value = date }),
            Holding("time", new DvTime { Value = "10:00:00" }),
            Holding("duration", new DvDuration { Value = "PT10H" }));

        foreach ((string test, string[] names) in new (string, string[])[]
        {
            ("{1} = {0}", ["same text"]),
            ("{1} matches {{{0}}}", ["same text"]),
            ("{1} != {0}", ["other text"]),
            ("NOT {1} = {0}", ["date", "date-time", "duration", "other text", "time"]),
            ("NOT {1} != {0}", ["date", "date-time", "duration", "same text", "time"]),
        })
        {
            foreach ((string condition, Dictionary<string, object?> parameters) in Forms(test, operand))
            {
                AqlExecutionResult result = await QueryAsync(
                    database, $"SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[{Note}] WHERE {condition}", parameters);
                NamesOf(result).ShouldBe(names, condition);
            }
        }
    }

    /// <summary>The test with the operand as a literal and as a string parameter; {1} is the path of several types.</summary>
    private static IEnumerable<(string Text, Dictionary<string, object?> Parameters)> Forms(string test, string operand) =>
    [
        (string.Format(null, test, $"'{operand}'", Any), []),
        (string.Format(null, test, "$p", Any), new Dictionary<string, object?> { ["p"] = operand }),
    ];

    private static string[] NamesOf(AqlExecutionResult result) =>
        [.. RowsOf(result).Select(row => (string)row[0]!).Order(StringComparer.Ordinal)];

    private async Task<string> SeedEventsAsync()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            new TenantId(1),
            At("ten", "2026-01-01T10:00:00Z"),
            At("ten+02", "2026-01-01T12:00:00+02:00"),
            At("half", "2026-01-01T10:00:00.5Z"),
            At("half+02", "2026-01-01T12:00:00.500+02:00"),
            At("later", "2026-01-01T10:00:01Z"));
        return database;

        static Composition At(string name, string time) => Composition(name, BloodPressureObservation((time, 150, null)));
    }

    private async Task<string> SeedNotesAsync()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            new TenantId(1),
            Holding("date-time", new DvDateTime { Value = "2026-01-01T12:00:00+02:00" }),
            Holding("text", new DvText { Value = "2026-01-01T10:00:00Z" }),
            Holding("word", new DvText { Value = "word" }),
            Holding("date", new DvDate { Value = "2026-01-01" }),
            Holding("number", new DvQuantity { Magnitude = 1, Units = "1" }));
        return database;
    }

    private static Composition Holding(string name, DataValue value) =>
        Composition(name, Observation(Note, Event("2026-01-01T10:00:00Z", ElementOf("at0004", "Item", value))));
}
