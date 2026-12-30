// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Built-in functions run in SQL Server with the AQL meaning: strings count Unicode code points, numbers stay exact in
/// the decimal domain comparisons use, a call whose result is undefined or out of range fails the query, and a WHERE
/// call is a test of one occurrence that never adds rows.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerAqlExecutorFunctionTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string Emoji = "a\U0001F600bc\U0001F600";
    private const string FromC = " FROM EHR e CONTAINS COMPOSITION c";
    private const string FromBp = " FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure + "]";

    private static readonly string Systolic = "o/" + ItemPath("at0004") + "/value/magnitude";
    private static readonly string Diastolic = "o/" + ItemPath("at0005") + "/value/magnitude";

    [SqlServerFact]
    public async Task GivenTextWithSupplementaryCharacters_WhenMeasuringAndSearching_ThenPositionsCountCodePoints()
    {
        string database = await SeedNamesAsync(Emoji);

        AqlExecutionResult result = await QueryAsync(
            database,
            "SELECT LENGTH(c/name/value), POSITION('bc', c/name/value), POSITION('', c/name/value), POSITION('zz', c/name/value), "
            + "CONTAINS(c/name/value, ''), CONTAINS(c/name/value, 'bc'), CONTAINS(c/name/value, 'BC'), LENGTH('ab '), LENGTH('')" + FromC);

        RowsOf(result).ShouldBe([[5m, 3m, 1m, 0m, true, true, false, 3m, 0m]]);
    }

    [SqlServerFact]
    public async Task GivenSubstringBounds_WhenTakingSubstrings_ThenStartsBeforeOneAndPastTheEndClampByCodePoint()
    {
        string database = await SeedNamesAsync(Emoji);

        AqlExecutionResult result = await QueryAsync(
            database,
            "SELECT SUBSTRING(c/name/value, 2, 3), SUBSTRING(c/name/value, 2), SUBSTRING(c/name/value, 0, 2), SUBSTRING(c/name/value, -1, 3), "
            + "SUBSTRING(c/name/value, 10), SUBSTRING(c/name/value, 1, 99999999999999999999.0), "
            + "SUBSTRING(c/name/value, -99999999999999999999.0, 99999999999999999999.0), SUBSTRING(c/name/value, 3, 0)" + FromC);

        RowsOf(result).ShouldBe([["\U0001F600bc", "\U0001F600bc\U0001F600", "a", "a", string.Empty, Emoji, string.Empty, string.Empty]]);
    }

    [SqlServerFact]
    public async Task GivenConcatenation_WhenJoiningTextAndNestedCalls_ThenEachArgumentAppearsOnceInOrder()
    {
        string database = await SeedNamesAsync(Emoji);

        AqlExecutionResult result = await QueryAsync(
            database,
            "SELECT CONCAT(c/name/value, '-', 'x'), CONCAT('only'), CONCAT_WS('/', c/name/value, 'x', SUBSTRING('yz', 1, 1)), "
            + "LENGTH(CONCAT(c/name/value, c/name/value)), CONCAT($p, 'q')" + FromC,
            new Dictionary<string, object?> { ["p"] = "p" });

        RowsOf(result).ShouldBe([[Emoji + "-x", "only", Emoji + "/x/y", 10m, "pq"]]);
    }

    [SqlServerFact]
    public async Task GivenNumericFunctionsOfLiterals_WhenEvaluating_ThenResultsAreExactDecimals()
    {
        string database = await SeedNamesAsync("n");

        AqlExecutionResult result = await QueryAsync(
            database,
            "SELECT ABS(-2.5), MOD(7, -3), MOD(-7, 3), MOD(7.5, 2), CEIL(1.2), CEIL(-1.2), FLOOR(-1.2), ROUND(2.5), ROUND(-2.5), "
            + "ROUND(1.2345, 2), ROUND(1250, -2), ROUND(1.5, 30), ROUND(123, -25), ABS(-0.123456789012345678), ROUND(ABS(-1.25), 1)" + FromC);

        RowsOf(result).ShouldBe([[2.5m, 1m, -1m, 1.5m, 2m, -1m, -2m, 3m, -3m, 1.23m, 1300m, 1.5m, 0m, 0.123456789012345678m, 1.3m]]);
    }

    [SqlServerFact]
    public async Task GivenACallWithNoExactResult_WhenEvaluating_ThenTheQueryIsNotSupportedRatherThanApproximated()
    {
        string database = await SeedNamesAsync(Emoji);

        foreach ((string expression, string reason, AqlUnsupportedReason code) in new[]
        {
            ("MOD(1, 0)", "zero", AqlUnsupportedReason.Calculation),
            ("MOD(LENGTH(c/name/value), 0)", "zero", AqlUnsupportedReason.Calculation),
            ("CEIL(99999999999999999999.5)", "1e20", AqlUnsupportedReason.Calculation),
            ("FLOOR(-99999999999999999999.5)", "1e20", AqlUnsupportedReason.Calculation),
            ("ROUND(99999999999999999999.5)", "1e20", AqlUnsupportedReason.Calculation),
            ("ROUND(-50000000000000000000.0, -20)", "1e20", AqlUnsupportedReason.Calculation),
            ("SUBSTRING(c/name/value, 1, -1)", "SUBSTRING", AqlUnsupportedReason.Function),
            ("SUBSTRING(c/name/value, 1.5)", "SUBSTRING", AqlUnsupportedReason.Function),
            ("SUBSTRING(c/name/value, 1, 0.5)", "SUBSTRING", AqlUnsupportedReason.Function),
        })
        {
            var refusal = (await QueryAsync(database, $"SELECT {expression}" + FromC)).ShouldBeOfType<AqlExecutionResult.NotSupported>();
            refusal.Reason.ShouldContain(reason);
            refusal.ReasonCode.ShouldBe(code, expression);
        }

        RowsOf(await QueryAsync(database, "SELECT ROUND(-49999999999999999999.0, -20), CEIL(99999999999999999999.0)" + FromC))
            .ShouldBe([[0m, 99999999999999999999m]]);

        // SQL Server searches for at most 8,000 bytes; a longer search string is refused rather than truncated.
        var longest = new Dictionary<string, object?> { ["n"] = new string('b', 4000) };
        var tooLong = new Dictionary<string, object?> { ["n"] = new string('b', 4001) };
        RowsOf(await QueryAsync(database, "SELECT CONTAINS(c/name/value, $n), POSITION($n, c/name/value)" + FromC, longest))
            .ShouldBe([[false, 0m]]);
        foreach (string expression in new[] { "CONTAINS(c/name/value, $n)", "POSITION($n, c/name/value)" })
        {
            var refusal = (await QueryAsync(database, $"SELECT {expression}" + FromC, tooLong)).ShouldBeOfType<AqlExecutionResult.NotSupported>();
            refusal.Reason.ShouldContain("4000");
            refusal.ReasonCode.ShouldBe(AqlUnsupportedReason.Function);
        }
    }

    [SqlServerFact]
    public async Task GivenFunctionComparisons_WhenFiltering_ThenEachSideIsTypedAndComparedExactly()
    {
        string database = await SeedNamesAsync("ab", "cd", "xyz", Emoji);

        async Task<IReadOnlyList<IReadOnlyList<object?>>> Names(string where, Dictionary<string, object?>? parameters = null) =>
            RowsOf(await QueryAsync(database, "SELECT c/name/value" + FromC + " WHERE " + where + " ORDER BY c/name/value", parameters));

        (await Names("LENGTH(c/name/value) > 2")).ShouldBe([[Emoji], ["xyz"]]);
        (await Names("CONTAINS(c/name/value, 'b') = true")).ShouldBe([["ab"], [Emoji]]);
        (await Names("CONTAINS(c/name/value, 'b') != true")).ShouldBe([["cd"], ["xyz"]]);
        (await Names("c/name/value = CONCAT('c', 'd')")).ShouldBe([["cd"]]);
        (await Names("CONCAT('c', 'd') = c/name/value")).ShouldBe([["cd"]]);
        (await Names("c/name/value > CONCAT('c', 'z')")).ShouldBe([["xyz"]]);
        (await Names("SUBSTRING(c/name/value, 1, 1) = SUBSTRING('xa', 1, 1)")).ShouldBe([["xyz"]]);
        (await Names("NOT (LENGTH(c/name/value) = 2)")).ShouldBe([[Emoji], ["xyz"]]);
        (await Names("POSITION('y', c/name/value) >= 2")).ShouldBe([["xyz"]]);
        (await Names("LENGTH(c/name/value) = $n", new() { ["n"] = 3 })).ShouldBe([["xyz"]]);
        (await Names("CONCAT(c/name/value, $s) = 'abq'", new() { ["s"] = "q" })).ShouldBe([["ab"]]);
        (await Names("c/name/value = 'ab' OR LENGTH(c/name/value) = 3")).ShouldBe([["ab"], ["xyz"]]);
    }

    [SqlServerFact]
    public async Task GivenFunctionsOverRepeatedEvents_WhenFiltering_ThenTheyTestOneOccurrenceWithoutAddingRows()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            new TenantId(1),
            Composition("two", BloodPressureObservation(("2026-01-01T10:00:00Z", 120, 80), ("2026-01-01T11:00:00Z", 140, 90))),
            Composition("one", BloodPressureObservation(("2026-01-01T10:00:00Z", 99.5, 70))));

        RowsOf(await QueryAsync(database, $"SELECT COUNT(*)" + FromBp + $" WHERE ABS({Systolic}) > 100")).ShouldBe([[1L]]);
        RowsOf(await QueryAsync(database, $"SELECT COUNT(*)" + FromBp + $" WHERE ROUND({Systolic}, 0) = 120 AND ROUND({Diastolic}, 0) = 90"))
            .ShouldBe([[0L]]);
        RowsOf(await QueryAsync(database, $"SELECT COUNT(*)" + FromBp + $" WHERE ROUND({Systolic}, 0) = 120 AND ROUND({Diastolic}, 0) = 80"))
            .ShouldBe([[1L]]);
        RowsOf(await QueryAsync(database, $"SELECT {Systolic}" + FromBp + $" WHERE ABS({Systolic}) > 130")).ShouldBe([[140m]]);
        RowsOf(await QueryAsync(database, $"SELECT {Systolic}, ROUND({Systolic}, 0), MOD({Systolic}, 7)" + FromBp + $" ORDER BY {Systolic}"))
            .ShouldBe([[99.5m, 100m, 1.5m], [120m, 120m, 1m], [140m, 140m, 0m]]);
    }

    [SqlServerFact]
    public async Task GivenArgumentsThatAreMissingOrOfAnotherType_WhenEvaluating_ThenTheResultIsNull()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, new TenantId(1), Composition("bp", BloodPressureObservation(("2026-01-01T10:00:00Z", 120, null))));

        AqlExecutionResult result = await QueryAsync(
            database, $"SELECT LENGTH({Systolic}), ABS(c/name/value), CONTAINS({Systolic}, 'x')" + FromBp);
        RowsOf(result).ShouldBe([[null, null, null]]);

        string missingUnits = $"o/{ItemPath("at0005")}/value/units";
        RowsOf(await QueryAsync(database, $"SELECT CONCAT(c/name/value, {missingUnits}), CONCAT_WS('/', c/name/value, {missingUnits})" + FromBp))
            .ShouldBe([[null, null]]);

        // Calls over independent repeated chains of one variable would multiply rows, so they are refused like paths.
        (await QueryAsync(database, $"SELECT LENGTH({Systolic}), CONCAT(c/name/value, {missingUnits})" + FromBp))
            .ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldContain("fan-out");
    }

    [SqlServerFact]
    public async Task GivenDistinctAndTop_WhenSelectingFunctions_ThenRowsAreGroupedAndWindowedAsForPaths()
    {
        string database = await SeedNamesAsync("ab", "cd", "xyz", Emoji);

        RowsOf(await QueryAsync(database, "SELECT DISTINCT LENGTH(c/name/value)" + FromC)).Select(row => row[0]).OrderBy(value => value).ShouldBe([2m, 3m, 5m]);
        RowsOf(await QueryAsync(database, "SELECT DISTINCT CONTAINS(c/name/value, 'b') AS b" + FromC)).Count.ShouldBe(2);
        RowsOf(await QueryAsync(database, "SELECT TOP 1 LENGTH(c/name/value)" + FromC + " ORDER BY c/name/value")).ShouldBe([[2m]]);
        RowsOf(await QueryAsync(database, "SELECT TOP 1 BACKWARD LENGTH(c/name/value), 'zq'" + FromC + " ORDER BY c/name/value"))
            .ShouldBe([[3m, "zq"]]);
        RowsOf(await QueryAsync(database, "SELECT c/name/value, LENGTH(c/name/value)" + FromC + " WHERE LENGTH(c/name/value) < 3 ORDER BY c/name/value DESC"))
            .ShouldBe([["cd", 2m], ["ab", 2m]]);
    }

    [SqlServerFact]
    public async Task GivenTemporalFunctions_WhenSelectingAndFiltering_ThenOneClockReadingIsUsedAndDateTimesCompareAsInstants()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, new TenantId(1), Composition("bp", BloodPressureObservation(("2000-01-01T10:00:00Z", 120, 80))));
        string time = $"o/{EventPath}/time/value";

        IReadOnlyList<object?> row = RowsOf(await QueryAsync(
            database, "SELECT CURRENT_DATE(), CURRENT_TIME(), CURRENT_DATE_TIME(), NOW(), CURRENT_TIMEZONE()" + FromBp)).ShouldHaveSingleItem();

        string dateTime = row[2].ShouldBeOfType<string>();
        dateTime.ShouldMatch(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}[+-]\d{2}:\d{2}$");
        row.ShouldBe([dateTime[..10], dateTime[11..19], dateTime, dateTime, dateTime[^6..]]);
        DateTimeOffset.ParseExact(dateTime, "yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture)
            .ShouldBeInRange(DateTimeOffset.Now.AddMinutes(-5), DateTimeOffset.Now.AddMinutes(5));

        RowsOf(await QueryAsync(database, "SELECT COUNT(*)" + FromBp + $" WHERE {time} < NOW()")).ShouldBe([[1L]]);
        RowsOf(await QueryAsync(database, "SELECT COUNT(*)" + FromBp + $" WHERE CURRENT_DATE_TIME() < {time}")).ShouldBe([[0L]]);
        RowsOf(await QueryAsync(database, "SELECT COUNT(*)" + FromBp + " WHERE CURRENT_DATE() = SUBSTRING(CURRENT_DATE_TIME(), 1, 10)"))
            .ShouldBe([[1L]]);
        RowsOf(await QueryAsync(database, "SELECT COUNT(*)" + FromBp + $" WHERE SUBSTRING({time}, 1, 4) = '2000'")).ShouldBe([[1L]]);
    }

    private async Task<string> SeedNamesAsync(params string[] names)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, new TenantId(1), [.. names.Select(name => Composition(name))]);
        return database;
    }
}
