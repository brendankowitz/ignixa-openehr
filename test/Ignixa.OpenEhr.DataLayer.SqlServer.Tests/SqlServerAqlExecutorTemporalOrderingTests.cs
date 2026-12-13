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
            "2026-01-01T10:00:00.12345670Z",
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
            }
        }
    }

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
            (await QueryAsync(database, aql)).ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldContain("DV_DATE");
        }
    }

    private async Task<string> SeedTimesAsync(params string[] times)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, new TenantId(1), Composition("bp", BloodPressureObservation([.. times.Select(t => (t, (double?)1, (double?)null))])));
        return database;
    }
}
