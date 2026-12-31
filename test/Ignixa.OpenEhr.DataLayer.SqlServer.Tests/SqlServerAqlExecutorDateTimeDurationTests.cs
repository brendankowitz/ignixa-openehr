// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// A string compared with a stored DV_DATE, DV_TIME or DV_DURATION compares by the value it names, whatever its spelling,
/// and matches nothing where the two have no definite order or are not of one type.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerAqlExecutorDateTimeDurationTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string FromNotes = " FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + Note + "]";

    private static readonly string Any = "o/" + ItemPath("at0004") + "/value/value";

    private static readonly string[] Dates =
        ["2025", "2025-12-31", "2026", "2026-01", "202601", "2026-01-01", "20260101", "2026-01-02", "2026-02", "2027", "0000-02-29"];

    private static readonly string[] Times =
        ["09", "10", "10:00", "10:00:00", "10:00:00.5", "10:00:00.50000000000", "10:01", "23:59:60", "10Z", "10:00Z", "10:00:00Z", "12:00:00+02:00", "10:00:00.5Z", "01:00:00+02:00", "23:00:00Z", "08:00:00-02:00"];

    private static readonly string[] Durations =
        ["-P1D", "-PT1.5S", "-PT0.5S", "PT0S", "-PT0S", "PT45M", "PT60M", "PT1H", "PT3600,0S", "PT1H0.0000000000000000000000000001S", "P7D", "P1W", "P10D", "P30D", "P1M", "P31D", "P12M", "P1Y", "P1Y2M1W3DT4H5M6.5S", "P2147483647Y2147483647M2147483647W2147483647DT2147483647H2147483647M79228162514264337593543950335S"];

    // One relation of the stored value to the operand per stored value above: < = > or ? where nothing matches.
    public static TheoryData<string, string> DateRelations => new()
    {
        { "2026-01-01", "< < ? ? ? = = > > > <" },
        { "20260101", "< < ? ? ? = = > > > <" },
        { "2026-01", "< < ? = = ? ? ? > > <" },
        { "202601", "< < ? = = ? ? ? > > <" },
        { "2026", "< < = ? ? ? ? ? ? > <" },
        { "0000", "> > > > > > > > > > ?" },
        { "2026-02-30", "? ? ? ? ? ? ? ? ? ? ?" },
        { "10:00:00", "? ? ? ? ? ? ? ? ? ? ?" },
        { "PT1H", "? ? ? ? ? ? ? ? ? ? ?" },
        { "2026-01-01T00:00:00Z", "? ? ? ? ? ? ? ? ? ? ?" },
        { "word", "? ? ? ? ? ? ? ? ? ? ?" },
    };

    public static TheoryData<string, string> TimeRelations => new()
    {
        { "10:00:00", "< ? ? = > > > > ? ? ? ? ? ? ? ?" },
        { "100000", "< ? ? = > > > > ? ? ? ? ? ? ? ?" },
        { "10:00:00,5", "< ? ? < = = > > ? ? ? ? ? ? ? ?" },
        { "10:00", "< ? = ? ? ? > > ? ? ? ? ? ? ? ?" },
        { "10", "< = ? ? ? ? ? > ? ? ? ? ? ? ? ?" },
        { "10:00:00Z", "? ? ? ? ? ? ? ? ? ? = = > < > =" },
        { "10:00:00+00", "? ? ? ? ? ? ? ? ? ? = = > < > =" },
        { "120000+0200", "? ? ? ? ? ? ? ? ? ? = = > < > =" },
        { "12:00:00+0200", "? ? ? ? ? ? ? ? ? ? = = > < > =" },
        { "08:00:00-0200", "? ? ? ? ? ? ? ? ? ? = = > < > =" },
        { "10:00Z", "? ? ? ? ? ? ? ? ? = ? ? ? < > ?" },
        { "10:00:00.12345678", "? ? ? ? ? ? ? ? ? ? ? ? ? ? ? ?" },
        { "24:00:00", "? ? ? ? ? ? ? ? ? ? ? ? ? ? ? ?" },
        { "2026-01-01", "? ? ? ? ? ? ? ? ? ? ? ? ? ? ? ?" },
        { "word", "? ? ? ? ? ? ? ? ? ? ? ? ? ? ? ?" },
    };

    // P1M is 30.42 days and P1Y 365.24, the averages of the openEHR to_seconds, so P12M (365.04 days) is shorter than P1Y.
    public static TheoryData<string, string> DurationRelations => new()
    {
        { "PT1H", "< < < < < < = = = > > > > > > > > > > >" },
        { "PT45M", "< < < < < = > > > > > > > > > > > > > >" },
        { "P1W", "< < < < < < < < < < = = > > > > > > > >" },
        { "P9D", "< < < < < < < < < < < < > > > > > > > >" },
        { "P30D", "< < < < < < < < < < < < < = > > > > > >" },
        { "P1M", "< < < < < < < < < < < < < < = > > > > >" },
        { "P12M", "< < < < < < < < < < < < < < < < = > > >" },
        { "P1Y", "< < < < < < < < < < < < < < < < < = > >" },
        { "PT31556736S", "< < < < < < < < < < < < < < < < < = > >" },
        { "-PT0S", "< < < = = > > > > > > > > > > > > > > >" },
        { "PT0S", "< < < = = > > > > > > > > > > > > > > >" },
        { "-PT0.5S", "< < = > > > > > > > > > > > > > > > > >" },
        { "-PT1S", "< < > > > > > > > > > > > > > > > > > >" },
        { "-PT24H", "= > > > > > > > > > > > > > > > > > > >" },
        { "-PT24H0.5S", "> > > > > > > > > > > > > > > > > > > >" },
        { "PT1H0.0000000000000000000000000001S", "< < < < < < < < < = > > > > > > > > > >" },
        { "P2147483647Y2147483647M2147483647W2147483647DT2147483647H2147483647M79228162514264337593543950335S", "< < < < < < < < < < < < < < < < < < < =" },
        { "-P2147483647Y2147483647M2147483647W2147483647DT2147483647H2147483647M79228162514264337593543950335S", "> > > > > > > > > > > > > > > > > > > >" },
        { "2026-01-01", "? ? ? ? ? ? ? ? ? ? ? ? ? ? ? ? ? ? ? ?" },
        { "P", "? ? ? ? ? ? ? ? ? ? ? ? ? ? ? ? ? ? ? ?" },
        { "word", "? ? ? ? ? ? ? ? ? ? ? ? ? ? ? ? ? ? ? ?" },
    };

    [SqlServerTheory]
    [MemberData(nameof(DateRelations))]
    public Task GivenStoredDates_WhenComparedWithAString_ThenTheyCompareByDay(string operand, string relations) =>
        ShouldRelateAsync(Dates, value => new DvDate { Value = value }, operand, relations);

    [SqlServerTheory]
    [MemberData(nameof(TimeRelations))]
    public Task GivenStoredTimes_WhenComparedWithAString_ThenTheyCompareByInstantOfOneDay(string operand, string relations) =>
        ShouldRelateAsync(Times, value => new DvTime { Value = value }, operand, relations);

    [SqlServerTheory]
    [MemberData(nameof(DurationRelations))]
    public Task GivenStoredDurations_WhenComparedWithAString_ThenTheyCompareBySeconds(string operand, string relations) =>
        ShouldRelateAsync(Durations, value => new DvDuration { Value = value }, operand, relations);

    [SqlServerTheory]
    [InlineData("time", "100000")]
    [InlineData("time", "10:00:00,5")]
    [InlineData("time", "10:00:00.12345678")]
    [InlineData("time", "10:00:00+02")]
    [InlineData("time", "10:00:00+0200")]
    [InlineData("time", "24:00:00")]
    [InlineData("time", "10:60")]
    [InlineData("time", "10:00:00+14:01")]
    [InlineData("time", "10:00:00+02:60")]
    [InlineData("time", "10:00:61")]
    [InlineData("time", "10:00:00.5      ")]
    [InlineData("time", "10:00:00Z ")]
    [InlineData("time", "10Z ")]
    [InlineData("time", "10:00:00.5Z  ")]
    [InlineData("time", "10:00:00+02:00 ")]
    [InlineData("time", "10:00:00 ")]
    [InlineData("time", "10:00 ")]
    [InlineData("date", "2026-02-30")]
    [InlineData("date", "2026-01-01 ")]
    [InlineData("date", "20260101 ")]
    [InlineData("date", "2026 ")]
    [InlineData("date", "2026-1-1")]
    [InlineData("duration", "P")]
    [InlineData("duration", "P1D1Y")]
    [InlineData("duration", "P1DT")]
    [InlineData("duration", "PT.5S")]
    [InlineData("duration", "PT1.")]
    [InlineData("duration", "PT1,")]
    [InlineData("duration", "PT1.S")]
    [InlineData("duration", "PT1H1.")]
    [InlineData("duration", "PT1.5")]
    [InlineData("duration", "PT1S ")]
    [InlineData("duration", "PT1.5S ")]
    [InlineData("duration", "P1D ")]
    [InlineData("duration", "P1DT1H ")]
    [InlineData("duration", "-P0.00M")]
    [InlineData("duration", "PT5,S")]
    [InlineData("duration", "P1W1M")]
    [InlineData("duration", "P1D1W")]
    [InlineData("duration", "PT1M1H")]
    [InlineData("duration", "PT1S1M")]
    [InlineData("duration", "PT1S1.5S")]
    [InlineData("duration", "-PT000,")]
    [InlineData("duration", "PT10H2,")]
    [InlineData("duration", "P36M30DT10.")]
    [InlineData("duration", "P2147483648Y")]
    [InlineData("duration", "PT9999999999999999999999999999999S")]
    [InlineData("duration", "PT0.00000000000000000000000000001S")]
    public async Task GivenAStoredValueThatCannotBeReadExactly_WhenCompared_ThenTheQueryIsRefused(string type, string stored)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        (DataValue value, string operand) = type switch
        {
            "time" => ((DataValue)new DvTime { Value = stored }, "10:00:00"),
            "date" => (new DvDate { Value = stored }, "2026-01-01"),
            _ => (new DvDuration { Value = stored }, "PT1H"),
        };
        await NewEhrWithAsync(store, new TenantId(1), Holding("x", value));

        AqlExecutionResult result = await QueryAsync(database, $"SELECT c/name/value{FromNotes} WHERE {Any} != '{operand}'");

        result.ShouldBeOfType<AqlExecutionResult.NotSupported>().ReasonCode.ShouldBe(AqlUnsupportedReason.StoredValue);
        // An operand of another type never reads the value.
        RowsOf(await QueryAsync(database, $"SELECT c/name/value{FromNotes} WHERE {Any} != 'word'")).ShouldBeEmpty();
    }

    /// <summary>
    /// A commit accepts a time or a duration of any length. SQL Server cuts text that grows past 4,000 characters while it
    /// is taken apart, so lengths around that and around the limit must give the answer or the refusal, never a SQL error.
    /// </summary>
    [SqlServerTheory]
    [InlineData("10:00:00.{0}", "10:00:00")]
    [InlineData("10:00:00.{0}Z", "10:00:00Z")]
    [InlineData("PT1.{0}S", "PT1S")]
    [InlineData("PT{0}1S", "PT1S")]
    [InlineData("P{0}1D", "PT24H")]
    [InlineData("-PT{0}1,0S", "-PT1S")]
    public async Task GivenALongStoredValue_WhenCompared_ThenItIsReadUpToTheLimitAndRefusedBeyondIt(string form, string operand)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        Guid ehrId = await NewEhrWithAsync(store, new TenantId(1), Holding("other", new DvText { Value = "word" }));
        foreach (int length in new[] { 999, 1000, 1001, 3998, 3999, 4000, 4001, 8000, 9000 })
        {
            string stored = string.Format(null, form, new string('0', length - form.Length + 3));
            stored.Length.ShouldBe(length);
            DataValue value = form.Contains('P', StringComparison.Ordinal) ? new DvDuration { Value = stored } : new DvTime { Value = stored };
            (value is DvDuration duration ? duration.TryParseValue(out _) : ((DvTime)value).TryParseValue(out _)).ShouldBeTrue($"a commit accepts {length} characters");
            var uid = Guid.NewGuid();
            await CommitAsync(store, new TenantId(1), ehrId, uid, Holding("long", value));

            AqlExecutionResult result = await QueryAsync(database, $"SELECT c/name/value{FromNotes} WHERE {Any} = '{operand}'");

            if (length <= 1000)
            {
                RowsOf(result).ShouldHaveSingleItem(length.ToString(CultureInfo.InvariantCulture)).ShouldBe(["long"]);
            }
            else
            {
                result.ShouldBeOfType<AqlExecutionResult.NotSupported>(length.ToString(CultureInfo.InvariantCulture)).ReasonCode.ShouldBe(AqlUnsupportedReason.StoredValue);
            }

            await store.CommitAsync(new TenantId(1), TestWrites.DeleteComposition(ehrId, uid, 2, TestRm.At(2)), null, CancellationToken.None);
        }
    }

    /// <summary>No commit accepts these, so only damaged data holds them. Every step of the reading must survive them all the same.</summary>
    [SqlServerTheory]
    [InlineData("S")]
    [InlineData(",")]
    [InlineData("-")]
    [InlineData("P")]
    [InlineData("T")]
    [InlineData("Z")]
    [InlineData("9")]
    public async Task GivenLongDamagedValues_WhenCompared_ThenTheyAreRefused(string character)
    {
        foreach (int length in new[] { 1000, 4000 })
        {
            foreach ((string start, string operand) in new[] { ("2026-01-01", "2026-01-01"), ("10:00:00", "10:00:00"), ("PT1", "PT1S") })
            {
                string stored = start.PadRight(length, character[0]);
                (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
                await NewEhrWithAsync(
                    store,
                    new TenantId(1),
                    Holding("x", start[0] == 'P' ? new DvDuration { Value = stored } : start.Contains(':', StringComparison.Ordinal) ? new DvTime { Value = stored } : new DvDate { Value = stored }));

                (await QueryAsync(database, $"SELECT c/name/value{FromNotes} WHERE {Any} != '{operand}'")).ShouldBeOfType<AqlExecutionResult.NotSupported>($"{start}, {length}")
                    .ReasonCode.ShouldBe(AqlUnsupportedReason.StoredValue);
            }
        }
    }

    /// <summary>CURRENT_DATE() and CURRENT_TIME() are the server's local date and time without an offset, so a time with one never matches.</summary>
    [SqlServerTheory]
    [InlineData("{0} < CURRENT_DATE()", "past")]
    [InlineData("CURRENT_DATE() < {0}", "future", "word")]
    [InlineData("{0} != CURRENT_DATE()", "future", "past", "word")]
    [InlineData("{0} = CURRENT_DATE()")]
    [InlineData("{0} >= CURRENT_TIME()", "last", "word")]
    [InlineData("CURRENT_TIME() >= {0}", "first")]
    [InlineData("NOT {0} <= CURRENT_TIME()", "date-time", "first+", "future", "last", "last+", "past", "word")]
    public async Task GivenTheCurrentDateOrTime_WhenComparedOnAPathOfSeveralTypes_ThenOnlyValuesOfItsTypeMatch(string condition, params string[] names)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            new TenantId(1),
            Holding("past", new DvDate { Value = "2000-01-01" }),
            Holding("future", new DvDate { Value = "2999-01" }),
            Holding("first", new DvTime { Value = "00:00:00" }),
            Holding("last", new DvTime { Value = "23:59:60" }),
            Holding("first+", new DvTime { Value = "00:00:00Z" }),
            Holding("last+", new DvTime { Value = "23:59:60Z" }),
            Holding("date-time", new DvDateTime { Value = "2000-01-01T00:00:00Z" }),
            Holding("word", new DvText { Value = "word" }));

        AqlExecutionResult result = await QueryAsync(database, $"SELECT c/name/value{FromNotes} WHERE {string.Format(null, condition, Any)}");

        RowsOf(result).Select(row => (string)row[0]!).Order(StringComparer.Ordinal).ShouldBe(names);
    }

    [SqlServerFact]
    public void GivenAServerInAnotherZone_WhenComparingWithTheClock_ThenItsLocalDateAndTimeAreBound()
    {
        // 14:01 UTC of the day before.
        var now = new DateTimeOffset(2025, 4, 3, 2, 1, 0, 123, TimeSpan.FromHours(12));
        CompiledAqlQuery Compile(string clock) => AqlSqlCompiler.CompileAt(
            Parse($"SELECT c/name/value{FromNotes} WHERE {Any} < {clock}"), new Dictionary<string, object?>(), 1, 0, 10, jsonOnly: true, now);

        Compile("CURRENT_DATE()").Parameters.ShouldContain(p => Equals(p.Value, "20250403"));
        Compile("CURRENT_TIME()").Parameters.ShouldContain(p => Equals(p.Value, new TimeSpan(2, 1, 0).Ticks));
    }

    /// <summary>A compact time looks like a year, or like a year and month when it has an offset; such a string names both.</summary>
    [SqlServerTheory]
    [InlineData("2026", "year", "20:26")]
    [InlineData("2026-01", "month", "20:26-01:00")]
    public async Task GivenAStringThatNamesADateAndATime_WhenComparedOnAPathOfBoth_ThenEachRowComparesByItsOwnType(string operand, string date, string time)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            new TenantId(1),
            Holding("year", new DvDate { Value = "2026" }),
            Holding("month", new DvDate { Value = "2026-01" }),
            Holding("20:26", new DvTime { Value = "20:26" }),
            Holding("20:26-01:00", new DvTime { Value = "20:26-01:00" }));

        AqlExecutionResult result = await QueryAsync(database, $"SELECT c/name/value{FromNotes} WHERE {Any} = '{operand}'");

        RowsOf(result).Select(row => (string)row[0]!).ShouldBe([date, time], ignoreOrder: true);
    }

    [SqlServerFact]
    public async Task GivenTextRows_WhenComparedWithADateTimeOrDuration_ThenOnlyTheCharactersCount()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        string[] texts = ["2026-01-01", "20260101", "10:00:00", "PT60M"];
        await NewEhrWithAsync(store, new TenantId(1), [.. texts.Select(text => Holding(text, new DvText { Value = text }))]);

        foreach (string text in texts)
        {
            foreach (string test in new[] { "= {0}", "matches {{{0}}}" })
            {
                (await NamesAsync(database, test, text, literal: true)).ShouldBe([text]);
                (await NamesAsync(database, test, text, literal: false)).ShouldBe([text]);
            }
        }
    }

    [SqlServerFact]
    public async Task GivenAPathOfOneTemporalType_WhenTheOperandIsOfAnother_ThenItIsRefused()
    {
        (string database, _) = await CreateStoreAsync(databases);

        // INTERVAL_EVENT.width can only hold a DV_DURATION.
        const string Width = "SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c CONTAINS INTERVAL_EVENT i WHERE i/width/value ";
        foreach (string operand in new[] { "word", "2026-01-01", "2026-01-01T10:00:00Z" })
        {
            (await QueryAsync(database, $"{Width}= '{operand}'")).ShouldBeOfType<AqlExecutionResult.NotSupported>()
                .ReasonCode.ShouldBe(AqlUnsupportedReason.Value, operand);
        }

        RowsOf(await QueryAsync(database, Width + "> 'PT1H'")).ShouldBeEmpty();
    }

    private static Composition Holding(string name, DataValue value) =>
        Composition(name, Observation(Note, Event("2026-01-01T10:00:00Z", ElementOf("at0004", "Item", value))));

    private static async Task<string[]> NamesAsync(string database, string test, string operand, bool literal)
    {
        string aql = $"SELECT c/name/value{FromNotes} WHERE {Any} {string.Format(null, test, literal ? $"'{operand}'" : "$p")}";
        Dictionary<string, object?> parameters = literal ? [] : new() { ["p"] = JsonSerializer.SerializeToElement(operand) };
        return [.. RowsOf(await QueryAsync(database, aql, parameters)).Select(row => (string)row[0]!).Order(StringComparer.Ordinal)];
    }

    private async Task ShouldRelateAsync(string[] stored, Func<string, DataValue> valueOf, string operand, string relations)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, new TenantId(1), [.. stored.Select(value => Holding(value, valueOf(value))), Holding("number", new DvQuantity { Magnitude = 1, Units = "1" })]);
        (string Value, string Relation)[] pairs = [.. stored.Zip(relations.Split(' '))];
        relations.Split(' ').Length.ShouldBe(stored.Length);

        foreach ((string test, string matching) in new[] { ("< {0}", "<"), ("<= {0}", "<="), ("= {0}", "="), ("matches {{{0}}}", "="), ("!= {0}", "<>"), (">= {0}", "=>"), ("> {0}", ">") })
        {
            string[] expected = [.. pairs.Where(p => matching.Contains(p.Relation, StringComparison.Ordinal)).Select(p => p.Value).Order(StringComparer.Ordinal)];
            (await NamesAsync(database, test, operand, literal: false)).ShouldBe(expected, "parameter " + test);
            (await NamesAsync(database, test, operand, literal: true)).ShouldBe(expected, "literal " + test);
        }
    }
}
