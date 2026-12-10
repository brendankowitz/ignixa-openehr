// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// A path that is only tested in WHERE is an existential test of the occurrences it names. It never adds rows to the
/// result or to COUNT; a path that is also selected or ordered shares the selected occurrence. Tests that AND together
/// share one occurrence of a repeated step that nothing projects (see <see cref="SqlServerAqlExecutorCorrelationTests"/>).
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerAqlExecutorWhereTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string FromBp = " FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure + "]";
    private const string Name = "c/name/value";
    private const string EventTime = "o/" + EventPath + "/time/value";

    private static readonly TenantId Tenant = new(1);
    private static readonly string Systolic = "o/" + ItemPath("at0004") + "/value/magnitude";
    private static readonly string Diastolic = "o/" + ItemPath("at0005") + "/value/magnitude";

    [SqlServerFact]
    public async Task GivenSeveralEventsMatchingAWhereOnlyPath_WhenSelectingAndCounting_ThenTheObservationIsOneRow()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            Tenant,
            Composition("high", BloodPressureObservation(("2026-01-01T10:00:00Z", 130, null), ("2026-01-01T11:00:00Z", 120, null), ("2026-01-01T12:00:00Z", 90, null))));

        Values(await ExecuteAsync(database, "SELECT " + Name + FromBp + " WHERE " + Systolic + " > 100")).ShouldBe([["high"]]);
        Values(await ExecuteAsync(database, "SELECT COUNT(*)" + FromBp + " WHERE " + Systolic + " > 100")).ShouldBe([[1L]]);
        Values(await ExecuteAsync(database, "SELECT COUNT(*)" + FromBp + " WHERE " + Systolic + " > 500")).ShouldBe([[0L]]);
    }

    [SqlServerFact]
    public async Task GivenWhereOnlyPath_WhenNegatingOrTestingExistence_ThenNoOccurrenceSatisfiesTheTest()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            Tenant,
            Composition("high", BloodPressureObservation(("2026-01-01T10:00:00Z", 130, null), ("2026-01-01T11:00:00Z", 90, null))),
            Composition("low", BloodPressureObservation(("2026-01-01T10:00:00Z", 90, null))),
            Composition("none", BloodPressureObservation(("2026-01-01T10:00:00Z", null, 80))),
            Composition("noevents", BloodPressureObservation()));
        string select = "SELECT " + Name + FromBp + " WHERE ";
        const string Order = " ORDER BY " + Name;

        Values(await ExecuteAsync(database, select + Systolic + " > 100" + Order)).ShouldBe([["high"]]);
        Values(await ExecuteAsync(database, select + "NOT " + Systolic + " > 100" + Order)).ShouldBe([["low"], ["noevents"], ["none"]]);
        Values(await ExecuteAsync(database, select + "EXISTS " + Systolic + Order)).ShouldBe([["high"], ["low"]]);
        Values(await ExecuteAsync(database, select + "NOT EXISTS " + Systolic + Order)).ShouldBe([["noevents"], ["none"]]);
        Values(await ExecuteAsync(database, select + Systolic + " != 90" + Order)).ShouldBe([["high"]]);
        Values(await ExecuteAsync(database, select + Systolic + " MATCHES {90, 100}" + Order)).ShouldBe([["high"], ["low"]]);
    }

    [SqlServerFact]
    public async Task GivenAPathThatIsAlsoSelected_WhenFilteringOnIt_ThenTheSelectedOccurrenceIsTheOneTested()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            Tenant,
            Composition("bp", BloodPressureObservation(("2026-01-01T10:00:00Z", 130, 70), ("2026-01-01T11:00:00Z", 90, 95))));

        // The event is selected, so each row is one event and both tests apply to that same event.
        Values(await ExecuteAsync(database, "SELECT " + EventTime + FromBp + " WHERE " + Systolic + " > 100"))
            .ShouldBe([["2026-01-01T10:00:00Z"]]);
        Values(await ExecuteAsync(database, "SELECT " + EventTime + ", " + Systolic + FromBp + " WHERE " + Systolic + " > 100"))
            .ShouldBe([["2026-01-01T10:00:00Z", 130m]]);
        Values(await ExecuteAsync(database, "SELECT " + EventTime + FromBp + " WHERE " + Systolic + " > 100 AND " + Diastolic + " > 85"))
            .ShouldBe([]);

        // Nothing selects the event here, so both tests must hold for one and the same event: no event is both high
        // systolic and high diastolic, so the observation does not qualify.
        Values(await ExecuteAsync(database, "SELECT " + Name + FromBp + " WHERE " + Systolic + " > 100 AND " + Diastolic + " > 85"))
            .ShouldBe([]);
    }

    private static IReadOnlyList<IReadOnlyList<object?>> Values(AqlExecutionResult result) =>
        result.ShouldBeOfType<AqlExecutionResult.Rows>().Values;

    private Task<AqlExecutionResult> ExecuteAsync(string database, string aql) =>
        new SqlServerAqlExecutor(_ => database).ExecuteAsync(Tenant, Parse(aql), new Dictionary<string, object?>(), null, null, CancellationToken.None);
}
