// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Ordering and extrema over a DV_DATE_TIME follow the instant while returning the stored text; only a DV_DATE_TIME that
/// names an instant is ordered chronologically, and an ordering that would be a guess is refused.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerAqlExecutorTemporalOrderingTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string FromBp = " FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure + "]";
    private const string FromNote = " FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + Note + "]";
    private const string EventTime = "o/" + EventPath + "/time/value";

    private static readonly string NoteValue = "o/" + ItemPath("at0004") + "/value/value";

    [SqlServerFact]
    public async Task GivenInstantsWithDifferentOffsets_WhenOrdering_ThenChronologicalOrderIsUsedAndStoredTextReturned()
    {
        string database = await SeedTimesAsync("2026-01-01T10:00:00+02:00", "2026-01-01T09:00:00Z", "2026-01-01T08:30:00Z");

        RowsOf(await QueryAsync(database, "SELECT " + EventTime + FromBp + " ORDER BY " + EventTime))
            .ShouldBe([["2026-01-01T10:00:00+02:00"], ["2026-01-01T08:30:00Z"], ["2026-01-01T09:00:00Z"]]);
        RowsOf(await QueryAsync(database, "SELECT " + EventTime + FromBp + " ORDER BY " + EventTime + " DESC"))
            .ShouldBe([["2026-01-01T09:00:00Z"], ["2026-01-01T08:30:00Z"], ["2026-01-01T10:00:00+02:00"]]);
        RowsOf(await QueryAsync(database, "SELECT DISTINCT " + EventTime + FromBp + " ORDER BY " + EventTime))
            .ShouldBe([["2026-01-01T10:00:00+02:00"], ["2026-01-01T08:30:00Z"], ["2026-01-01T09:00:00Z"]]);
    }

    [SqlServerFact]
    public async Task GivenInstantsWithDifferentOffsets_WhenTakingExtrema_ThenTheEarliestAndLatestInstantsAreReturnedAsStored()
    {
        string database = await SeedTimesAsync("2026-01-01T10:00:00+02:00", "2026-01-01T09:00:00Z", "2026-01-01T08:30:00Z");

        RowsOf(await QueryAsync(database, "SELECT MIN(" + EventTime + "), MAX(" + EventTime + ")" + FromBp))
            .ShouldBe([["2026-01-01T10:00:00+02:00", "2026-01-01T09:00:00Z"]]);
    }

    [SqlServerFact]
    public async Task GivenEqualInstantsWrittenDifferently_WhenOrdering_ThenTheTieIsBrokenByTheStoredText()
    {
        string database = await SeedTimesAsync("2026-01-01T10:00:00+02:00", "2026-01-01T08:00:00Z");

        RowsOf(await QueryAsync(database, "SELECT " + EventTime + FromBp + " ORDER BY " + EventTime))
            .ShouldBe([["2026-01-01T08:00:00Z"], ["2026-01-01T10:00:00+02:00"]]);
    }

    [SqlServerFact]
    public async Task GivenTextThatLooksLikeAnInstant_WhenComparingOrderingAndTakingExtrema_ThenItIsTextNotAnInstant()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            new TenantId(1),
            Composition("a", Observation(Note, Event(null, Text("at0004", "Note", "2026-01-01T10:00:00+02:00")))),
            Composition("b", Observation(Note, Event(null, Text("at0004", "Note", "2026-01-01T09:00:00Z")))));

        RowsOf(await QueryAsync(database, "SELECT " + NoteValue + FromNote + " ORDER BY " + NoteValue))
            .ShouldBe([["2026-01-01T09:00:00Z"], ["2026-01-01T10:00:00+02:00"]]);
        RowsOf(await QueryAsync(database, "SELECT MAX(" + NoteValue + ")" + FromNote)).ShouldBe([["2026-01-01T10:00:00+02:00"]]);
        RowsOf(await QueryAsync(database, "SELECT c/name/value" + FromNote + " WHERE " + NoteValue + " < '2026-01-01T08:30:00Z'")).ShouldBeEmpty();
    }

    [SqlServerFact]
    public async Task GivenStoredTimesWithMixedPrecision_WhenUsingChronologicalOperations_ThenOverprecisionIsRefusedWithoutChangingRawText()
    {
        const string Exact = "2026-01-01T10:00:00.1234567Z";
        foreach (string overprecision in new[]
        {
            "2026-01-01T10:00:00.12345678Z",
            "2026-01-01T10:00:00.12345670001Z",
            "2026-01-01T10:00:00.123456789+01:00",
            "2026-01-01T10:00:00.123456789012Z",
            "2026-01-01T10:00:00.99999995Z",
            "2026-01-01T23:59:59.99999999Z",
        })
        {
            string database = await SeedTimesAsync(Exact, overprecision);
            RowsOf(await QueryAsync(database, "SELECT " + EventTime + FromBp))
                .Select(row => row[0]).ShouldBe([Exact, overprecision], ignoreOrder: true);

            foreach (string aql in new[]
            {
                "SELECT " + EventTime + FromBp + " WHERE " + EventTime + " >= '" + Exact + "'",
                "SELECT " + EventTime + FromBp + " ORDER BY " + EventTime,
                "SELECT DISTINCT " + EventTime + FromBp + " ORDER BY " + EventTime,
                "SELECT MIN(" + EventTime + "), MAX(" + EventTime + ")" + FromBp,
            })
            {
                var refusal = (await QueryAsync(database, aql)).ShouldBeOfType<AqlExecutionResult.NotSupported>(aql);
                refusal.Reason.ShouldContain("fractional-second precision");
                refusal.Reason.ShouldNotContain(overprecision);
                refusal.ReasonCode.ShouldBe(AqlUnsupportedReason.StoredValue);
            }
        }
    }

    [SqlServerTheory]
    [InlineData("2026-01-01T10:00:00.12345670Z", "2026-01-01T10:00:00.1234567Z")]
    [InlineData("2026-01-01T10:00:00.0000000000Z", "2026-01-01T10:00:00Z")]
    [InlineData("2026-01-01T10:00:00.50000000000000000000+02:00", "2026-01-01T08:00:00.5Z")]
    [InlineData("2026-01-01T10:00:00.25000000-05:30", "2026-01-01T15:30:00.25Z")]
    [InlineData("2026-01-01T10:00:60.00000000Z", "2026-01-01T10:01:00Z")]
    [InlineData("2026-01-01T10:00:60.123456700-01:00", "2026-01-01T11:01:00.1234567Z")]
    public async Task GivenAStoredTimeWithTrailingFractionZeros_WhenUsingChronologicalOperations_ThenItIsTheInstantOfTheEquivalentLiteral(
        string stored, string instant)
    {
        const string Before = "2025-01-01T00:00:00Z";
        const string After = "2027-01-01T00:00:00Z";
        string database = await SeedTimesAsync(After, stored, Before);

        await WhereShouldReturnAsync(database, "=", instant, [stored]);
        await WhereShouldReturnAsync(database, ">", instant, [After]);
        await WhereShouldReturnAsync(database, "<=", instant, [Before, stored]);
        foreach (string select in new[] { "SELECT ", "SELECT DISTINCT " })
        {
            RowsOf(await QueryAsync(database, select + EventTime + FromBp + " ORDER BY " + EventTime)).ShouldBe([[Before], [stored], [After]]);
        }

        RowsOf(await QueryAsync(database, "SELECT MIN(" + EventTime + "), MAX(" + EventTime + ")" + FromBp + " WHERE " + EventTime + " = '" + instant + "'"))
            .ShouldBe([[stored, stored]]);
    }

    [SqlServerTheory]
    [InlineData("2026-02-30T10:00:00.00000000Z")]
    [InlineData("2026-01-01T10:00:00.00000000xZ")]
    [InlineData("2026-01-01T10:00:00.00000000+02")]
    [InlineData("2026-01-01T10:00:00.00000000-0200")]
    public Task GivenTrailingFractionZerosOnAnUnconvertibleValue_WhenUsingChronologicalOperations_ThenItIsStillRefused(string invalid) =>
        ChronologicalUsesShouldRefuseAsync(invalid);

    [SqlServerFact]
    public async Task GivenInstantsWithoutAnOffsetOrIncomplete_WhenOrderingOrTakingExtrema_ThenEachIsNotSupported()
    {
        foreach (string unordered in new[] { "2026-01-01T09:00:00", "2026-01", "not a time", "2026-01-01T10:00Z" })
        {
            string database = await SeedTimesAsync("2026-01-01T10:00:00+02:00", unordered);

            foreach (string aql in new[]
            {
                "SELECT " + EventTime + FromBp + " ORDER BY " + EventTime,
                "SELECT DISTINCT " + EventTime + FromBp + " ORDER BY " + EventTime,
                "SELECT MIN(" + EventTime + ")" + FromBp,
                "SELECT MAX(" + EventTime + ")" + FromBp,
            })
            {
                (await QueryAsync(database, aql)).ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldContain("instant");
            }
        }
    }

    [SqlServerFact]
    public async Task GivenDates_WhenOrderingOrTakingExtrema_ThenEachIsNotSupported()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            new TenantId(1),
            Composition("d1", Observation(Note, Event(null, ElementOf("at0004", "Date", new DvDate { Value = "2026-01-02" })))),
            Composition("d2", Observation(Note, Event(null, ElementOf("at0004", "Date", new DvDate { Value = "2026-01" })))));

        foreach (string aql in new[]
        {
            "SELECT " + NoteValue + FromNote + " ORDER BY " + NoteValue,
            "SELECT MIN(" + NoteValue + ")" + FromNote,
        })
        {
            var refusal = (await QueryAsync(database, aql)).ShouldBeOfType<AqlExecutionResult.NotSupported>();
            refusal.Reason.ShouldContain("DV_DATE");
            refusal.ReasonCode.ShouldBe(AqlUnsupportedReason.StoredValue);
        }
    }

    [SqlServerFact]
    public async Task GivenOffsetLeapSecond_WhenComparingToAnInstant_ThenItIsTheNextSecondAndStoredTextIsReturned()
    {
        const string Before = "2026-01-01T10:00:59+02:00";
        const string Leap = "2026-01-01T10:00:60+02:00";
        const string After = "2026-01-01T10:01:01+02:00";
        string database = await SeedTimesAsync(Before, Leap, After);

        await WhereShouldReturnAsync(database, ">=", "2026-01-01T10:01:00+02:00", [Leap, After]);
        await WhereShouldReturnAsync(database, ">=", "2026-01-01T08:01:00Z", [Leap, After]);
        await WhereShouldReturnAsync(database, ">", "2026-01-01T10:01:00+02:00", [After]);
        await WhereShouldReturnAsync(database, "<", "2026-01-01T10:01:00+02:00", [Before]);
        await WhereShouldReturnAsync(database, "<=", "2026-01-01T10:01:00+02:00", [Before, Leap]);
        await WhereShouldReturnAsync(database, "=", "2026-01-01T10:01:00+02:00", [Leap]);
        await WhereShouldReturnAsync(database, "=", "2026-01-01T08:01:00Z", [Leap]);
        await WhereShouldReturnAsync(database, "!=", "2026-01-01T10:01:00+02:00", [Before, After]);
    }

    [SqlServerFact]
    public async Task GivenUtcLeapSecond_WhenComparingToAnInstant_ThenItIsTheNextSecondAndStoredTextIsReturned()
    {
        const string Before = "2026-01-01T08:00:59Z";
        const string Leap = "2026-01-01T08:00:60Z";
        const string After = "2026-01-01T08:01:01Z";
        string database = await SeedTimesAsync(Before, Leap, After);

        await WhereShouldReturnAsync(database, ">=", "2026-01-01T08:01:00Z", [Leap, After]);
        await WhereShouldReturnAsync(database, "<", "2026-01-01T08:01:00Z", [Before]);
        await WhereShouldReturnAsync(database, "=", "2026-01-01T10:01:00+02:00", [Leap]);
        await WhereShouldReturnAsync(database, "=", "2026-01-01T08:01:00Z", [Leap]);
    }

    [SqlServerFact]
    public async Task GivenLeapSecondWithFractionAndOffsetThatRollsTheYear_WhenComparing_ThenTheFractionAndOffsetAreKept()
    {
        const string Before = "2026-12-31T23:59:59.75-05:00";
        const string Leap = "2026-12-31T23:59:60.25-05:00";
        const string After = "2027-01-01T00:00:00.5-05:00";
        string database = await SeedTimesAsync(Before, Leap, After);

        await WhereShouldReturnAsync(database, "=", "2027-01-01T00:00:00.25-05:00", [Leap]);
        await WhereShouldReturnAsync(database, "=", "2027-01-01T05:00:00.25Z", [Leap]);
        await WhereShouldReturnAsync(database, ">=", "2027-01-01T00:00:00.25-05:00", [Leap, After]);
        await WhereShouldReturnAsync(database, "<", "2027-01-01T00:00:00.25-05:00", [Before]);
        await WhereShouldReturnAsync(database, "<=", "2027-01-01T00:00:00.249-05:00", [Before]);
    }

    [SqlServerFact]
    public async Task GivenLeapSeconds_WhenOrderingOrTakingDistinctValues_ThenTheyFollowTheNextSecondAndKeepStoredText()
    {
        string database = await SeedTimesAsync(
            "2026-01-01T10:01:01+02:00",
            "2026-01-01T08:00:60Z",
            "2026-01-01T10:00:59+02:00",
            "2026-12-31T23:59:60.25-05:00",
            "2027-01-01T00:00:00.5-05:00");

        string[][] ascending =
        [
            ["2026-01-01T10:00:59+02:00"],
            ["2026-01-01T08:00:60Z"],
            ["2026-01-01T10:01:01+02:00"],
            ["2026-12-31T23:59:60.25-05:00"],
            ["2027-01-01T00:00:00.5-05:00"],
        ];
        RowsOf(await QueryAsync(database, "SELECT " + EventTime + FromBp + " ORDER BY " + EventTime)).ShouldBe(ascending);
        RowsOf(await QueryAsync(database, "SELECT DISTINCT " + EventTime + FromBp + " ORDER BY " + EventTime)).ShouldBe(ascending);
        RowsOf(await QueryAsync(database, "SELECT " + EventTime + FromBp + " ORDER BY " + EventTime + " DESC"))
            .ShouldBe([.. ascending.Reverse()]);
    }

    [SqlServerFact]
    public async Task GivenLeapSeconds_WhenTakingExtrema_ThenTheNextSecondDecidesAndStoredTextIsReturned()
    {
        string leapIsMinimum = await SeedTimesAsync("2026-01-01T08:00:60Z", "2026-01-01T08:01:01Z", "2026-01-01T11:00:00+02:00");
        RowsOf(await QueryAsync(leapIsMinimum, "SELECT MIN(" + EventTime + ")" + FromBp)).ShouldBe([["2026-01-01T08:00:60Z"]]);

        string leapIsMaximum = await SeedTimesAsync("2026-01-01T10:00:59+02:00", "2026-01-01T08:00:30Z", "2026-01-01T10:00:60+02:00");
        RowsOf(await QueryAsync(leapIsMaximum, "SELECT MAX(" + EventTime + ")" + FromBp)).ShouldBe([["2026-01-01T10:00:60+02:00"]]);

        string fractionalLeapIsMaximum = await SeedTimesAsync("2026-12-31T23:59:59.75-05:00", "2026-12-31T23:59:60.25-05:00", "2027-01-01T00:00:00.1-05:00");
        RowsOf(await QueryAsync(fractionalLeapIsMaximum, "SELECT MAX(" + EventTime + ")" + FromBp)).ShouldBe([["2026-12-31T23:59:60.25-05:00"]]);
    }

    [SqlServerFact]
    public async Task GivenLeapSecondAndTheSameInstantWrittenAsZeroSeconds_WhenOrdering_ThenTheTieIsBrokenByTheStoredText()
    {
        const string Leap = "2026-01-01T10:00:60Z";
        const string Zero = "2026-01-01T10:01:00Z";
        const string OtherOffsetZero = "2026-01-01T12:01:00+02:00";
        string database = await SeedTimesAsync(OtherOffsetZero, Zero, Leap);

        RowsOf(await QueryAsync(database, "SELECT " + EventTime + FromBp + " ORDER BY " + EventTime))
            .ShouldBe([[Leap], [Zero], [OtherOffsetZero]]);
        RowsOf(await QueryAsync(database, "SELECT DISTINCT " + EventTime + FromBp + " ORDER BY " + EventTime))
            .ShouldBe([[Leap], [Zero], [OtherOffsetZero]]);
        RowsOf(await QueryAsync(database, "SELECT " + EventTime + FromBp + " ORDER BY " + EventTime + " DESC"))
            .ShouldBe([[OtherOffsetZero], [Zero], [Leap]]);
        RowsOf(await QueryAsync(database, "SELECT MIN(" + EventTime + "), MAX(" + EventTime + ")" + FromBp))
            .ShouldBe([[Leap, OtherOffsetZero]]);
        await WhereShouldReturnAsync(database, "=", "2026-01-01T10:01:00Z", [Leap, Zero, OtherOffsetZero]);
    }

    [SqlServerFact]
    public async Task GivenLeapSecondWhoseNextSecondIsOutsideSqlRange_WhenUsingChronologicalOperations_ThenItIsRefusedWithoutChangingRawText()
    {
        foreach (string unrepresentable in new[] { "9999-12-31T23:59:60Z", "9999-12-31T23:59:60.5+02:00", "9999-12-31T23:59:60+00:00", "9999-12-31T21:59:60.5-02:00" })
        {
            string database = await SeedTimesAsync("2026-01-01T10:00:00Z", unrepresentable);
            RowsOf(await QueryAsync(database, "SELECT " + EventTime + FromBp))
                .Select(row => row[0]).ShouldBe(["2026-01-01T10:00:00Z", unrepresentable], ignoreOrder: true);

            foreach (string aql in new[]
            {
                "SELECT " + EventTime + FromBp + " WHERE " + EventTime + " >= '2026-01-01T00:00:00Z'",
                "SELECT " + EventTime + FromBp + " ORDER BY " + EventTime,
                "SELECT DISTINCT " + EventTime + FromBp + " ORDER BY " + EventTime,
                "SELECT MIN(" + EventTime + ")" + FromBp,
                "SELECT MAX(" + EventTime + ")" + FromBp,
            })
            {
                var refusal = (await QueryAsync(database, aql)).ShouldBeOfType<AqlExecutionResult.NotSupported>(aql);
                refusal.Reason.ShouldContain("leap second");
                refusal.Reason.ShouldNotContain(unrepresentable);
            }
        }
    }

    [SqlServerFact]
    public async Task GivenLeapSecondWithTooManyFractionDigits_WhenComparing_ThenThePrecisionRefusalComesFirst()
    {
        string database = await SeedTimesAsync("2026-01-01T10:00:00Z", "2026-01-01T10:00:60.12345678Z");

        var refusal = (await QueryAsync(database, "SELECT " + EventTime + FromBp + " WHERE " + EventTime + " >= '2026-01-01T00:00:00Z'"))
            .ShouldBeOfType<AqlExecutionResult.NotSupported>();
        refusal.Reason.ShouldContain("fractional-second precision");
    }

    [SqlServerTheory]
    [InlineData("2026-02-30T10:00:59Z")]
    [InlineData("2026-02-30T10:00:00.5Z")]
    [InlineData("2026-01-01T10:00:61Z")]
    [InlineData("2026-01-01T10:60:00Z")]
    [InlineData("2026-01-01T25:00:00+01:00")]
    [InlineData("2026-01-01T10:00:00.25-15:00")]
    [InlineData("2026-02-30T10:00:60Z")]
    [InlineData("2026-01-01T10:60:60Z")]
    [InlineData("9999-12-31T23:59:60-02:00")]
    [InlineData("0001-01-01T00:00:60+02:00")]
    [InlineData("9999-12-31T23:59:59-02:00")]
    [InlineData("2026-01-01T10:00:60.5xZ")]
    [InlineData("2026-01-01 10:00:60Z")]
    [InlineData("2026-01-01T10:00:600Z")]
    [InlineData("2026-01-01T10:00+oopsZ")]
    [InlineData("20260101T100000Z")]
    [InlineData("2026-01-01T10:00:00,5Z")]
    [InlineData("20260101T100060Z")]
    public Task GivenAnUnconvertibleOffsetBearingDateTime_WhenUsingChronologicalOperations_ThenItIsRefusedWithoutLeakingTheValue(string invalid) =>
        ChronologicalUsesShouldRefuseAsync(invalid);

    [SqlServerTheory]
    [InlineData("2026-01-01T10:00:00+02")]
    [InlineData("2026-01-01T10:00:00-02")]
    [InlineData("20260101T100000+0200")]
    [InlineData("20260101T100000-0200")]
    [InlineData("2026-01-01T10:00:60.5-0200")]
    public Task GivenACompleteDateTimeWithAShortOffset_WhenUsingChronologicalOperations_ThenItIsRefusedWithoutLeakingTheValue(string unsupported) =>
        ChronologicalUsesShouldRefuseAsync(unsupported);

    [SqlServerFact]
    public async Task GivenDateTimesWithoutAnOffsetOrWithoutSeconds_WhenComparingOrOrdering_ThenTheyStayUnmatchedAndOrderingIsNotSupported()
    {
        const string Exact = "2026-01-01T10:00:00Z";
        string database = await SeedTimesAsync(
            Exact,
            "2026-01",
            "2026-01-01",
            "20260101",
            "2026-01-01T10:00:00",
            "20260101T100000",
            "2026-01-01T10:00:60",
            "2026-01-01T10:00:60.5",
            "2026-01-01T10Z",
            "2026-01-01T10+02:00",
            "2026-01-01T10-02:00",
            "2026-01-01T10+02",
            "2026-01-01T10:00Z",
            "2026-01-01T10:00+02:00",
            "2026-01-01T10:00-0200",
            "20260101T10Z",
            "20260101T10+0200",
            "20260101T1000Z",
            "20260101T1000-02",
            "20260101T1000-02:00");

        await WhereShouldReturnAsync(database, ">=", "2026-01-01T00:00:00Z", [Exact]);
        await WhereShouldReturnAsync(database, "<", "2030-01-01T00:00:00Z", [Exact]);
        foreach (string aql in new[]
        {
            "SELECT " + EventTime + FromBp + " ORDER BY " + EventTime,
            "SELECT MIN(" + EventTime + ")" + FromBp,
            "SELECT MAX(" + EventTime + ")" + FromBp,
        })
        {
            (await QueryAsync(database, aql)).ShouldBeOfType<AqlExecutionResult.NotSupported>(aql).Reason.ShouldContain("need a complete instant");
        }
    }

    private async Task ChronologicalUsesShouldRefuseAsync(string invalid)
    {
        string database = await SeedTimesAsync("2026-01-01T10:00:00Z", invalid);
        RowsOf(await QueryAsync(database, "SELECT " + EventTime + FromBp))
            .Select(row => row[0]).ShouldBe(["2026-01-01T10:00:00Z", invalid], ignoreOrder: true);

        foreach (string aql in new[]
        {
            "SELECT " + EventTime + FromBp + " WHERE " + EventTime + " >= '2026-01-01T00:00:00Z'",
            "SELECT " + EventTime + FromBp + " WHERE " + EventTime + " < '2030-01-01T00:00:00Z'",
            "SELECT " + EventTime + FromBp + " WHERE " + EventTime + " = '2026-01-01T10:00:00Z'",
            "SELECT " + EventTime + FromBp + " ORDER BY " + EventTime,
            "SELECT DISTINCT " + EventTime + FromBp + " ORDER BY " + EventTime,
            "SELECT MIN(" + EventTime + ")" + FromBp,
            "SELECT MAX(" + EventTime + ")" + FromBp,
        })
        {
            var refusal = (await QueryAsync(database, aql)).ShouldBeOfType<AqlExecutionResult.NotSupported>(aql);
            refusal.Reason.ShouldContain("cannot be converted exactly by the SQL executor");
            refusal.Reason.ShouldNotContain(invalid);
        }
    }

    private async Task WhereShouldReturnAsync(string database, string op, string instant, string[] expected) =>
        RowsOf(await QueryAsync(database, "SELECT " + EventTime + FromBp + " WHERE " + EventTime + " " + op + " '" + instant + "'"))
            .Select(row => row[0]).ShouldBe(expected, ignoreOrder: true, customMessage: op + " " + instant);

    private async Task<string> SeedTimesAsync(params string[] times)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, new TenantId(1), Composition("bp", BloodPressureObservation([.. times.Select(t => (t, (double?)1, (double?)null))])));
        return database;
    }
}
