// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Tests that are ANDed together and reach into the same repeated step (the events of a blood pressure) apply to one
/// occurrence of it, so a systolic from one event and a diastolic from another never qualify an observation. The
/// grouping is by shared repeated step, so unrelated tests stay independent, and a negated or nested test that shares
/// such a step with a sibling is refused rather than guessed.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerAqlExecutorCorrelationTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string FromBp = " FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure + "]";
    private const string Name = "c/name/value";
    private const string EventTime = "o/" + EventPath + "/time/value";

    private static readonly TenantId Tenant = new(1);
    private static readonly string Systolic = "o/" + ItemPath("at0004") + "/value/magnitude";
    private static readonly string Diastolic = "o/" + ItemPath("at0005") + "/value/magnitude";

    private async Task<string> SeedAsync()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            Tenant,
            // No single event is high on both, though one event is high systolic and another high diastolic.
            Composition("split", BloodPressureObservation(("2026-01-01T10:00:00Z", 130, 70), ("2026-01-01T11:00:00Z", 90, 95))),
            Composition("same", BloodPressureObservation(("2026-01-01T10:00:00Z", 80, 60), ("2026-01-01T11:00:00Z", 130, 90))),
            Composition("both", BloodPressureObservation(("2026-01-01T09:00:00Z", 130, 90), ("2026-01-01T10:00:00Z", 140, 95))),
            Composition("none", BloodPressureObservation(("2026-01-01T10:00:00Z", 90, 60))));
        return database;
    }

    [SqlServerFact]
    public async Task GivenTwoTestsOnDifferentEventsOfOneObservation_WhenAndedAndNotProjected_ThenOnlyOneEventSatisfyingBothQualifies()
    {
        string database = await SeedAsync();
        string and = FromBp + " WHERE " + Systolic + " > 100 AND " + Diastolic + " > 85";

        RowsOf(await QueryAsync(database, "SELECT " + Name + and + " ORDER BY " + Name)).ShouldBe([["both"], ["same"]]);
        RowsOf(await QueryAsync(database, "SELECT COUNT(*)" + and)).ShouldBe([[2L]]);
        RowsOf(await QueryAsync(database, "SELECT COUNT(DISTINCT c)" + and)).ShouldBe([[2L]]);
    }

    [SqlServerFact]
    public async Task GivenThreeAndedTestsIncludingTheEventTime_WhenNotProjected_ThenAllThreeHoldForTheSameEvent()
    {
        string database = await SeedAsync();

        RowsOf(await QueryAsync(
            database,
            "SELECT " + Name + FromBp + " WHERE " + Systolic + " > 100 AND " + Diastolic + " > 85 AND " + EventTime + " > '2026-01-01T10:30:00Z'"))
            .ShouldBe([["same"]]);
    }

    [SqlServerFact]
    public async Task GivenAnOrInsideAnAnd_WhenTheyReachTheSameEvent_ThenTheOrAppliesToTheEventTheOtherTestSees()
    {
        string database = await SeedAsync();

        // "split": the OR holds for its first event and diastolic > 85 for its second, but never for one event.
        RowsOf(await QueryAsync(
            database,
            "SELECT " + Name + FromBp + " WHERE (" + Systolic + " > 125 OR " + Diastolic + " > 100) AND " + Diastolic + " > 85 ORDER BY " + Name))
            .ShouldBe([["both"], ["same"]]);
    }

    [SqlServerFact]
    public async Task GivenANegatedAnd_WhenTheTestsReachTheSameEvent_ThenItMeansNoEventSatisfiesBoth()
    {
        string database = await SeedAsync();

        RowsOf(await QueryAsync(
            database,
            "SELECT " + Name + FromBp + " WHERE NOT (" + Systolic + " > 100 AND " + Diastolic + " > 85) ORDER BY " + Name))
            .ShouldBe([["none"], ["split"]]);
    }

    [SqlServerFact]
    public async Task GivenTestsOnEachSideOfAnAnd_WhenOneIsProjectedAndTheOtherNot_ThenEachRowIsAnEventSatisfyingBoth()
    {
        string database = await SeedAsync();

        RowsOf(await QueryAsync(
            database,
            "SELECT " + Name + ", " + EventTime + FromBp + " WHERE " + Systolic + " > 100 AND " + Diastolic + " > 85 ORDER BY " + EventTime + ", " + Name))
            .ShouldBe([["both", "2026-01-01T09:00:00Z"], ["both", "2026-01-01T10:00:00Z"], ["same", "2026-01-01T11:00:00Z"]]);
    }

    [SqlServerFact]
    public async Task GivenTestsOnUnrelatedStepsOrWithNothingRepeated_WhenAnded_ThenTheyStayIndependent()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            Tenant,
            Composition("pair", BloodPressureObservation(("2026-01-01T10:00:00Z", 130, 70)), BloodPressureObservation(("2026-01-01T10:00:00Z", 90, 95))),
            Composition("none", BloodPressureObservation(("2026-01-01T10:00:00Z", 90, 60))));
        const string Two = " FROM EHR e CONTAINS COMPOSITION c CONTAINS (OBSERVATION a[" + BloodPressure + "] AND OBSERVATION b[" + BloodPressure + "])";
        string a = "a/" + ItemPath("at0004") + "/value/magnitude";
        string b = "b/" + ItemPath("at0005") + "/value/magnitude";

        // Different observations are different variables, so the systolic of one and the diastolic of the other combine.
        RowsOf(await QueryAsync(database, "SELECT COUNT(*)" + Two + " WHERE " + a + " > 100 AND " + b + " > 85")).ShouldBe([[1L]]);

        // Nothing repeated is shared with the name test, so a negated test beside it is not ambiguous.
        RowsOf(await QueryAsync(database, "SELECT " + Name + FromBp + " WHERE " + Name + " = 'none' AND NOT " + Diastolic + " > 85"))
            .ShouldBe([["none"]]);
    }

    [SqlServerFact]
    public async Task GivenANegatedOrNestedTestBesideATestOnTheSameRepeatedStep_WhenAnded_ThenItIsRefusedAsAmbiguous()
    {
        string database = await SeedAsync();
        string sys = Systolic + " > 100";
        string dia = Diastolic + " > 85";

        foreach (string where in new[]
        {
            sys + " AND NOT " + dia,
            "NOT " + sys + " AND NOT " + dia,
            sys + " AND NOT EXISTS " + Diastolic,
            sys + " AND (" + dia + " OR NOT " + Systolic + " < 50)",
            "(NOT " + sys + " OR " + dia + ") AND " + EventTime + " > '2026-01-01T09:30:00Z'",
        })
        {
            AqlExecutionResult result = await QueryAsync(database, "SELECT " + Name + FromBp + " WHERE " + where);

            var refusal = result.ShouldBeOfType<AqlExecutionResult.NotSupported>();
            refusal.Reason.ShouldContain("ambiguous", Case.Insensitive, where);
            refusal.ReasonCode.ShouldBe(AqlUnsupportedReason.Negation, where);
        }
    }
}
