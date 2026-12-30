// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Numbers are compared, ordered and aggregated exactly over a finite domain of plain decimals, and a stored or supplied
/// number outside that domain is refused rather than rounded into a different value.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerAqlExecutorNumberTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string FromBp = " FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure + "]";

    private static readonly string Systolic = "o/" + ItemPath("at0004") + "/value/magnitude";

    [SqlServerFact]
    public async Task GivenADoubleParameterThatIsNotItsRoundedDecimal_WhenComparing_ThenItMatchesOnlyTheStoredValueEqualToIt()
    {
        string database = await SeedAsync(("exact", 0.3), ("sum", 0.1 + 0.2));

        AqlExecutionResult sum = await QueryAsync(database, Names("= $x"), new() { ["x"] = 0.1 + 0.2 });
        AqlExecutionResult exact = await QueryAsync(database, Names("= $x"), new() { ["x"] = 0.3 });

        RowsOf(sum).ShouldBe([["sum"]]);
        RowsOf(exact).ShouldBe([["exact"]]);
    }

    [SqlServerFact]
    public async Task GivenAFloatParameter_WhenComparing_ThenItIsTheDecimalItWasWrittenAsNotItsWidenedBinaryValue()
    {
        string database = await SeedAsync(("tenth", 0.1), ("widened", 0.10000000149011612));

        RowsOf(await QueryAsync(database, Names("= $x"), new() { ["x"] = 0.1f })).ShouldBe([["tenth"]]);
    }

    [SqlServerFact]
    public async Task GivenALiteralWithMoreThanTenIntegerDigits_WhenComparingAndSelecting_ThenItIsBoundExactlyAtEighteenPlaces()
    {
        // 20 integer digits plus 18 places is beyond System.Decimal, so the bound value must not be rescaled as one.
        string database = await SeedAsync(("small", 0.5));

        RowsOf(await QueryAsync(database, Names("< 99999999999999999999.5"))).ShouldBe([["small"]]);
        RowsOf(await QueryAsync(database, Names("> 12345678901"))).ShouldBeEmpty();
        RowsOf(await QueryAsync(database, "SELECT 12345678901.5" + FromBp)).ShouldBe([[12345678901.5m]]);
    }

    [SqlServerFact]
    public async Task GivenDecimalsThatDifferInTheSixteenthDigit_WhenComparingOrderingAndTakingExtrema_ThenEachKeepsItsOwnValue()
    {
        string database = await SeedAsync(("low", 0.1234567890123456), ("high", 0.1234567890123457));

        RowsOf(await QueryAsync(database, Names("= 0.1234567890123457"))).ShouldBe([["high"]]);
        RowsOf(await QueryAsync(database, Names("> 0.1234567890123456"))).ShouldBe([["high"]]);
        RowsOf(await QueryAsync(database, "SELECT c/name/value" + FromBp + " ORDER BY " + Systolic + " DESC")).ShouldBe([["high"], ["low"]]);
        RowsOf(await QueryAsync(database, "SELECT MIN(" + Systolic + "), MAX(" + Systolic + ")" + FromBp)).ShouldBe([[0.1234567890123456m, 0.1234567890123457m]]);
    }

    [SqlServerFact]
    public async Task GivenAStoredNumberWithMoreFractionDigitsThanAreComparedExactly_WhenComparing_ThenItIsNotSupportedRatherThanRounded()
    {
        string database = await SeedAsync(("fine", 0.5), ("long", 0.00012345678901234567));

        AqlExecutionResult rounded = await QueryAsync(database, Names("= 0.000123456789012346"));

        rounded.ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldContain("exactly");
    }

    [SqlServerFact]
    public async Task GivenAStoredNumberInExponentForm_WhenComparingOrderingOrTakingExtrema_ThenEachIsNotSupported()
    {
        string database = await SeedAsync(("fine", 0.5), ("tiny", 0.00001));

        foreach (string aql in new[]
        {
            Names("= 0.00001"),
            "SELECT c/name/value" + FromBp + " ORDER BY " + Systolic,
            "SELECT MIN(" + Systolic + ")" + FromBp,
        })
        {
            var refusal = (await QueryAsync(database, aql)).ShouldBeOfType<AqlExecutionResult.NotSupported>();
            refusal.Reason.ShouldContain("exactly");
            refusal.ReasonCode.ShouldBe(AqlUnsupportedReason.StoredValue, aql);
        }
    }

    [SqlServerFact]
    public async Task GivenAStoredNumberOutsideDecimalRange_WhenProjected_ThenTheRefusalDoesNotEchoTheValue()
    {
        string database = await SeedAsync(("large", 1e30));

        AqlExecutionResult result = await QueryAsync(database, "SELECT " + Systolic + FromBp);

        string reason = result.ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason;
        reason.ShouldContain("cannot be returned exactly");
        reason.ShouldNotContain("1E+30", Case.Insensitive);
    }

    [SqlServerFact]
    public async Task GivenAParameterWithMoreSignificantDigitsThanAreComparedExactly_WhenQuerying_ThenItIsNotSupported()
    {
        string database = await SeedAsync(("fine", 0.5));

        AqlExecutionResult result = await QueryAsync(database, Names("= $x"), new() { ["x"] = 1e-30 });

        result.ShouldBeOfType<AqlExecutionResult.NotSupported>();
    }

    [SqlServerFact]
    public async Task GivenAMissingValue_WhenOrderingAndTakingExtrema_ThenItSortsFirstAndNumbersAreOrderedNumerically()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            new TenantId(1),
            Composition("two", BloodPressureObservation(("2026-01-01T10:00:00Z", 2, null))),
            Composition("none", BloodPressureObservation(("2026-01-01T10:00:00Z", null, 7))),
            Composition("ten", BloodPressureObservation(("2026-01-01T10:00:00Z", 10, null))));

        RowsOf(await QueryAsync(database, "SELECT c/name/value" + FromBp + " ORDER BY " + Systolic)).Select(r => r[0]).ShouldBe(["none", "two", "ten"]);
        RowsOf(await QueryAsync(database, "SELECT MIN(" + Systolic + "), MAX(" + Systolic + ")" + FromBp)).ShouldBe([[2m, 10m]]);
    }

    [SqlServerTheory]
    [InlineData("1 1.0 1.00 1e0 10e-1 0.1E+1 0.01e+02", 1)]
    [InlineData("0 -0 0.0 0e5 -0.00E-7", 1)]
    [InlineData("-1 1 -1.0", 2)]
    [InlineData("1 10 100 1e2 1E1", 3)]
    [InlineData("0.00001 1E-05 1e-5", 1)]
    [InlineData("0.1234567890123456 0.1234567890123457 0.12345678901234560", 2)]
    [InlineData("100000000000000000000 1e20 100000000000000000001", 2)]
    public async Task GivenStoredNumbersInSeveralSpellings_WhenMakingThemDistinct_ThenEachValueIsKeptOnce(string lexemes, int values)
    {
        string database = await SeedSpellingsAsync(lexemes.Split(' '));

        IReadOnlyList<IReadOnlyList<object?>> rows = RowsOf(await QueryAsync(database, "SELECT DISTINCT " + Systolic + FromBp));

        rows.Count.ShouldBe(values);
        rows.Select(row => row[0]).ShouldBeUnique();
        RowsOf(await QueryAsync(database, "SELECT COUNT(DISTINCT " + Systolic + "), COUNT(" + Systolic + ")" + FromBp))
            .ShouldBe([[(long)values, (long)lexemes.Split(' ').Length]]);
    }

    [SqlServerFact]
    public async Task GivenStoredNumbersInSeveralSpellings_WhenOrderingOrPagingDistinctValues_ThenEachValueTakesOnePlace()
    {
        string database = await SeedSpellingsAsync("10", "2.0", "2", "10.00", "-3");
        string distinct = "SELECT DISTINCT " + Systolic + FromBp + " ORDER BY " + Systolic;

        RowsOf(await QueryAsync(database, distinct)).ShouldBe([[-3m], [2m], [10m]]);
        RowsOf(await QueryAsync(database, distinct + " LIMIT 1 OFFSET 2")).ShouldBe([[10m]]);
        RowsOf(await QueryAsync(database, "SELECT DISTINCT 'k', " + Systolic + ", c/category/value" + FromBp + " ORDER BY " + Systolic + " DESC"))
            .Select(row => row[1]).ShouldBe([10m, 2m, -3m]);
    }

    [SqlServerFact]
    public async Task GivenNumbersOutsideTheExactDomain_WhenCountingDistinctValues_ThenTheyAreStillKeyedByValue()
    {
        string database = await SeedSpellingsAsync("1e30", "10E+29", "1000000000000000000000000000000", "1e31", "1e-40", "0.1e-39");

        RowsOf(await QueryAsync(database, "SELECT COUNT(DISTINCT " + Systolic + ")" + FromBp)).ShouldBe([[3L]]);
    }

    private static string Names(string comparison) => "SELECT c/name/value" + FromBp + " WHERE " + Systolic + " " + comparison + " ORDER BY c/name/value";

    private async Task<string> SeedAsync(params (string Name, double Systolic)[] compositions)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            new TenantId(1),
            [.. compositions.Select(c => Composition(c.Name, BloodPressureObservation(("2026-01-01T10:00:00Z", c.Systolic, null))))]);
        return database;
    }

    /// <summary>Stores one systolic per entry of <paramref name="lexemes"/>, spelled as given: the store itself writes one spelling per value.</summary>
    private async Task<string> SeedSpellingsAsync(params string[] lexemes)
    {
        string database = await SeedAsync([.. lexemes.Select((_, i) => ("c" + i, 700001d + i))]);
        for (int i = 0; i < lexemes.Length; i++)
        {
            string stored = (700001 + i).ToString(CultureInfo.InvariantCulture);
            await TestSql.ExecuteAsync(
                database, $"UPDATE dbo.Node SET JsonFragment = REPLACE(JsonFragment, N'\"magnitude\":{stored}', N'\"magnitude\":{lexemes[i]}');");
        }

        return database;
    }
}
