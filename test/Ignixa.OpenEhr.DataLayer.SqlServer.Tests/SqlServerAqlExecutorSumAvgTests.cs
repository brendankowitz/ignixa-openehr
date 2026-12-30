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
/// SUM and AVG are exact over the decimal domain numbers are compared in: a sum that cannot be returned exactly, an
/// average that would need rounding, or a value that is not a number fails the query rather than being approximated.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerAqlExecutorSumAvgTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string FromBp = " FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure + "]";

    private static readonly string Systolic = "o/" + ItemPath("at0004") + "/value/magnitude";

    [SqlServerFact]
    public async Task GivenNumbers_WhenSummingAndAveraging_ThenEachIsItsOwnExactResultNotAnExtremum()
    {
        string database = await SeedAsync(2, 10, 0.25, -0.25);

        AqlExecutionResult result = await QueryAsync(
            database, $"SELECT SUM({Systolic}), AVG({Systolic}), MIN({Systolic}), MAX({Systolic}), COUNT({Systolic})" + FromBp);

        RowsOf(result).ShouldBe([[12m, 3m, -0.25m, 10m, 4L]]);
    }

    [SqlServerFact]
    public async Task GivenNumbersWithMoreDigitsThanADoubleHolds_WhenSummingAndAveraging_ThenNoDigitIsLost()
    {
        string sumDatabase = await SeedAsync(1000000, 0.1234567890123457);
        string averageDatabase = await SeedAsync(0.1234567890123456, 0.1234567890123458);
        string eighteenPlacesDatabase = await SeedAsync(0.1234567890123457, 0, 0, 0);

        RowsOf(await QueryAsync(sumDatabase, $"SELECT SUM({Systolic})" + FromBp)).ShouldBe([[1000000.1234567890123457m]]);
        RowsOf(await QueryAsync(averageDatabase, $"SELECT AVG({Systolic})" + FromBp)).ShouldBe([[0.1234567890123457m]]);
        RowsOf(await QueryAsync(eighteenPlacesDatabase, $"SELECT AVG({Systolic})" + FromBp)).ShouldBe([[0.030864197253086425m]]);
    }

    [SqlServerFact]
    public async Task GivenCountsWhoseSumPassesTheComparedRange_WhenSummingAndAveraging_ThenBothAreExactWithoutOverflow()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, new TenantId(1), Composition("big", Counts([.. Enumerable.Repeat(long.MaxValue, 12)])));

        AqlExecutionResult result = await QueryAsync(database, $"SELECT SUM({Systolic}), AVG({Systolic})" + FromBp);

        RowsOf(result).ShouldBe([[12m * long.MaxValue, (decimal)long.MaxValue]]);
    }

    [SqlServerFact]
    public async Task GivenASumNeedingMoreThanTwentyEightSignificantDigits_WhenSumming_ThenItIsNotSupportedRatherThanRounded()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            new TenantId(1),
            Composition("big", Counts([.. Enumerable.Repeat(long.MaxValue, 12)])),
            Composition("fraction", Quantities(0.12345678)));

        AqlExecutionResult result = await QueryAsync(database, $"SELECT SUM({Systolic})" + FromBp);

        result.ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldContain("SUM");
    }

    [SqlServerFact]
    public async Task GivenAnAverageThatIsNotATerminatingDecimal_WhenAveraging_ThenItIsNotSupportedRatherThanRounded()
    {
        string database = await SeedAsync(1, 1, 2);

        AqlExecutionResult average = await QueryAsync(database, $"SELECT AVG({Systolic})" + FromBp);
        AqlExecutionResult sum = await QueryAsync(database, $"SELECT SUM({Systolic})" + FromBp);

        string reason = average.ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason;
        reason.ShouldContain("AVG");
        reason.ShouldContain("round");
        RowsOf(sum).ShouldBe([[4m]]);
    }

    [SqlServerFact]
    public async Task GivenAnAverageNeedingMoreThanEighteenDecimalPlaces_WhenAveraging_ThenItIsNotSupported()
    {
        // 0.1234567890123457 / 8 = 0.0154320986265432125: exact, but one place past the decimal(38,18) domain.
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, new TenantId(1), Composition("q", Quantities(0.1234567890123457, 0, 0, 0, 0, 0, 0, 0)));

        AqlExecutionResult result = await QueryAsync(database, $"SELECT AVG({Systolic})" + FromBp);

        var refusal = result.ShouldBeOfType<AqlExecutionResult.NotSupported>();
        refusal.Reason.ShouldContain("AVG");
        refusal.ReasonCode.ShouldBe(AqlUnsupportedReason.Calculation);
    }

    [SqlServerFact]
    public async Task GivenNoMatchingValue_WhenSummingAndAveraging_ThenBothAreNullWhileCountIsZero()
    {
        string database = await SeedAsync(2, 10);

        AqlExecutionResult result = await QueryAsync(
            database, $"SELECT COUNT({Systolic}), SUM({Systolic}), AVG({Systolic})" + FromBp + $" WHERE {Systolic} > 1000");

        RowsOf(result).ShouldBe([[0L, null, null]]);
    }

    [SqlServerFact]
    public async Task GivenValuesThatAreNotNumbers_WhenSummingOrAveraging_ThenEachIsNotSupported()
    {
        string database = await SeedAsync(2, 10);

        foreach (string aql in new[]
        {
            "SELECT SUM(c/name/value)" + FromBp,
            "SELECT AVG(c/name/value)" + FromBp,
            "SELECT AVG(o/" + EventPath + "/time/value)" + FromBp,
        })
        {
            var refusal = (await QueryAsync(database, aql)).ShouldBeOfType<AqlExecutionResult.NotSupported>();
            refusal.Reason.ShouldContain("only defined over numbers");
            refusal.ReasonCode.ShouldBe(AqlUnsupportedReason.Aggregate, aql);
        }

        // A whole DV_QUANTITY is refused for being structured before any value is read.
        (await QueryAsync(database, "SELECT SUM(o/" + ItemPath("at0004") + "/value)" + FromBp))
            .ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldContain("structured value");
    }

    [SqlServerFact]
    public async Task GivenAStoredNumberInExponentForm_WhenSummingOrAveraging_ThenEachIsNotSupported()
    {
        string database = await SeedAsync(0.5, 0.00001);

        foreach (string function in new[] { "SUM", "AVG" })
        {
            (await QueryAsync(database, $"SELECT {function}({Systolic})" + FromBp))
                .ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldContain("exactly");
        }
    }

    [SqlServerFact]
    public async Task GivenALiteralColumn_WhenSummingAndAveraging_ThenTheLiteralIsReturnedBesideThem()
    {
        string database = await SeedAsync(2, 4);

        AqlExecutionResult result = await QueryAsync(database, $"SELECT 'zq' AS tag, SUM({Systolic}) AS s, AVG({Systolic}) AS a" + FromBp);

        RowsOf(result).ShouldBe([["zq", 6m, 3m]]);
    }

    private static Observation Quantities(params double[] magnitudes) =>
        Observation(BloodPressure, [.. magnitudes.Select(m => Event("2026-01-01T10:00:00Z", Quantity("at0004", "Systolic", m)))]);

    private static Observation Counts(params long[] magnitudes) =>
        Observation(BloodPressure, [.. magnitudes.Select(m => Event("2026-01-01T10:00:00Z", ElementOf("at0004", "Systolic", new DvCount { Magnitude = m })))]);

    private async Task<string> SeedAsync(params double[] systolic)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            new TenantId(1),
            [.. systolic.Select((s, i) => Composition("bp" + i, BloodPressureObservation(("2026-01-01T10:00:00Z", s, null))))]);
        return database;
    }
}
