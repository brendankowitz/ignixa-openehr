// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// AQL run by <see cref="SqlServerAqlExecutor"/> against compositions committed through the SQL Server store: which
/// compositions and occurrences a query sees, how values are typed and compared, and how results are paged and capped.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerAqlExecutorTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string FromBp = " FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure + "]";
    private const string EventTime = "o/" + EventPath + "/time/value";

    private static readonly TenantId Tenant = new(1);
    private static readonly TenantId OtherTenant = new(2);

    private static readonly string Systolic = "o/" + ItemPath("at0004") + "/value/magnitude";

    [SqlServerTheory]
    [InlineData("SELECT {0}, {1}{2}")]
    [InlineData("SELECT {0}{2} ORDER BY {1}")]
    [InlineData("SELECT COUNT({0}), COUNT({1}){2}")]
    public async Task GivenIndependentRepeatedGroups_WhenBothContributeToTheRowGrain_ThenFanOutIsNotSupported(string query)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        Cluster Group(string id, string label) => new() { ArchetypeNodeId = id, Name = new DvText { Value = label } };
        await NewEhrWithAsync(
            store,
            Tenant,
            Composition("synthetic", Observation(Note, Event(null,
                Group("at0010", "left one"), Group("at0010", "left two"),
                Group("at0020", "right one"), Group("at0020", "right two")))));
        string left = "o/" + ItemPath("at0010") + "/name/value";
        string right = "o/" + ItemPath("at0020") + "/name/value";
        const string From = " FROM EHR e CONTAINS OBSERVATION o[" + Note + "]";

        string aql = string.Format(System.Globalization.CultureInfo.InvariantCulture, query, left, right, From);
        AqlExecutionResult result = await ExecuteAsync(database, aql);

        result.ShouldBeOfType<AqlExecutionResult.NotSupported>(aql).Reason.ShouldContain("fan-out");
    }

    [SqlServerFact]
    public async Task GivenPersistedNamespacedNodeIds_WhenQueryingWithParameters_ThenContainmentAndProjectedPathMatchExactly()
    {
        const string ObservationId = "org.openehr::" + Note;
        const string ClusterId = "org.openehr::openEHR-EHR-CLUSTER.example.v1";
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        Cluster group = new() { ArchetypeNodeId = ClusterId, Name = new DvText { Value = "nested" } };
        await NewEhrWithAsync(store, Tenant, Composition("namespaced", Observation(ObservationId, Event(null, group))));

        string aql = "SELECT o/" + ItemPath("$item") + "/name/value FROM EHR e CONTAINS OBSERVATION o[$observation]";
        var parameters = new Dictionary<string, object?> { ["observation"] = ObservationId, ["item"] = ClusterId };

        Values(await ExecuteAsync(database, aql, parameters)).ShouldBe([["nested"]]);
        parameters["item"] = ClusterId + "]";
        (await ExecuteAsync(database, aql, parameters)).ShouldBeOfType<AqlExecutionResult.NotSupported>();
    }

    [SqlServerFact]
    public async Task GivenHistoricalDeletedNonqueryableAndOtherTenantData_WhenQuerying_ThenOnlyLatestLiveQueryableTenantVersionsMatch()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        var ehrId = Guid.NewGuid();
        var updated = Guid.NewGuid();
        var deleted = Guid.NewGuid();
        await NewEhrAsync(store, Tenant, ehrId);
        await CommitAsync(store, Tenant, ehrId, updated, Composition("updated", BloodPressureObservation(("2026-01-01T10:00:00Z", 100, null))));
        await CommitAsync(store, Tenant, ehrId, updated, Composition("updated", BloodPressureObservation(("2026-01-01T10:00:00Z", 110, null))), trunk: 2);
        await CommitAsync(store, Tenant, ehrId, deleted, Composition("deleted", BloodPressureObservation(("2026-01-01T10:00:00Z", 200, null))));
        await store.CommitAsync(Tenant, TestWrites.DeleteComposition(ehrId, deleted, 2, TestSupport.OpenEhrTestRm.At(3)), null, CancellationToken.None);
        await CommitAsync(store, Tenant, ehrId, Guid.NewGuid(), Composition("live", BloodPressureObservation(("2026-01-01T10:00:00Z", 300, null))));
        var hidden = Guid.NewGuid();
        await NewEhrAsync(store, Tenant, hidden, isQueryable: false);
        await CommitAsync(store, Tenant, hidden, Guid.NewGuid(), Composition("hidden", BloodPressureObservation(("2026-01-01T10:00:00Z", 400, null))));
        await NewEhrAsync(store, OtherTenant, ehrId);
        await CommitAsync(store, OtherTenant, ehrId, updated, Composition("other tenant", BloodPressureObservation(("2026-01-01T10:00:00Z", 500, null))));

        AqlExecutionResult result = await ExecuteAsync(database, "SELECT " + Systolic + FromBp + " ORDER BY " + Systolic);

        Values(result).ShouldBe([[110m], [300m]]);
        Values(await ExecuteAsync(database, "SELECT TOP 1 BACKWARD " + Systolic + FromBp + " ORDER BY " + Systolic)).ShouldBe([[300m]]);
        Values(await ExecuteAsync(database, "SELECT 'k'" + FromBp)).ShouldBe([["k"], ["k"]]);
    }

    [SqlServerFact]
    public async Task GivenRepeatedEventsWithEqualValues_WhenSelectingSharedPathsAndAnOptionalSibling_ThenEachEventKeepsItsOwnValues()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        PointEvent<ItemStructure> first = Event("2026-01-01T10:00:00Z", Quantity("at0004", "Systolic", 120));
        first.State = new ItemTree { ArchetypeNodeId = "at0010", Name = new DvText { Value = "state" } };
        await NewEhrWithAsync(store, Tenant, Composition("bp", Observation(
            BloodPressure, first, Event("2026-01-01T11:00:00Z", Quantity("at0004", "Systolic", 120)), Event("2026-01-01T12:00:00Z"))));
        string units = "o/" + ItemPath("at0004") + "/value/units";
        const string State = EventPath + "/state[at0010]/name/value";

        AqlExecutionResult result = await ExecuteAsync(
            database,
            "SELECT " + EventTime + " AS time, " + Systolic + ", " + units + " AS units, o/" + State + FromBp + " ORDER BY " + EventTime + " DESC");

        AqlExecutionResult.Rows rows = result.ShouldBeOfType<AqlExecutionResult.Rows>();
        rows.Columns.ShouldBe(
        [
            new AqlResultColumn("time", "/" + EventPath + "/time/value"),
            new AqlResultColumn("#1", "/" + ItemPath("at0004") + "/value/magnitude"),
            new AqlResultColumn("units", "/" + ItemPath("at0004") + "/value/units"),
            new AqlResultColumn("#3", "/" + State),
        ]);
        Values(result).ShouldBe(
        [
            ["2026-01-01T12:00:00Z", null, null, null],
            ["2026-01-01T11:00:00Z", 120m, "mm[Hg]", null],
            ["2026-01-01T10:00:00Z", 120m, "mm[Hg]", "state"],
        ]);
    }

    [SqlServerFact]
    public async Task GivenBothSidesOfContainmentOrMatch_WhenQuerying_ThenTheCompositionIsCountedOnce()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            Tenant,
            Composition("both", BloodPressureObservation(("2026-01-01T10:00:00Z", 120, 80)), Observation(Pulse, Event("2026-01-01T10:00:00Z"))),
            Composition("pulse only", Observation(Pulse, Event("2026-01-01T10:00:00Z"))),
            Composition("neither", Observation(Note, Event("2026-01-01T10:00:00Z"))));

        AqlExecutionResult result = await ExecuteAsync(
            database,
            "SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c CONTAINS (OBSERVATION a[" + BloodPressure + "] OR OBSERVATION b[" + Pulse + "]) ORDER BY c/name/value");

        Values(result).ShouldBe([["both"], ["pulse only"]]);
    }

    [SqlServerFact]
    public async Task GivenNestedSections_WhenContainmentNamesOrOmitsTheSectionVariable_ThenNamedSectionsAreRowsAndAnonymousOnesAreWitnesses()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            Tenant,
            Composition(
                "sections",
                Section("outer", Section("inner", BloodPressureObservation(("2026-01-01T10:00:00Z", 120, 80)))),
                BloodPressureObservation(("2026-01-01T10:00:00Z", 140, 90))));

        AqlExecutionResult anonymous = await ExecuteAsync(
            database,
            "SELECT " + Systolic + " FROM EHR e CONTAINS COMPOSITION c CONTAINS SECTION CONTAINS OBSERVATION o[" + BloodPressure + "]");
        AqlExecutionResult named = await ExecuteAsync(
            database,
            "SELECT " + Systolic + " FROM EHR e CONTAINS COMPOSITION c CONTAINS SECTION s CONTAINS OBSERVATION o[" + BloodPressure + "]");
        AqlExecutionResult all = await ExecuteAsync(database, "SELECT " + Systolic + FromBp + " ORDER BY " + Systolic);

        Values(anonymous).ShouldBe([[120m]]);
        Values(named).ShouldBe([[120m], [120m]]);
        Values(all).ShouldBe([[120m], [140m]]);
    }

    [SqlServerFact]
    public async Task GivenNamedSectionVariable_WhenSelectingFromSectionAndObservation_ThenEachContainingSectionIsItsOwnRow()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            Tenant,
            Composition("sections", Section("outer", Section("inner", BloodPressureObservation(("2026-01-01T10:00:00Z", 120, 80))))));

        AqlExecutionResult result = await ExecuteAsync(
            database,
            "SELECT s/name/value, " + Systolic + " FROM EHR e CONTAINS COMPOSITION c CONTAINS SECTION s CONTAINS OBSERVATION o[" + BloodPressure + "] ORDER BY s/name/value");

        Values(result).ShouldBe([["inner", 120m], ["outer", 120m]]);
    }

    [SqlServerFact]
    public async Task GivenStringsWithTrailingSpacesAndOverFourThousandCharacters_WhenComparingAndSelecting_ThenMatchingIsExactAndNothingIsTruncated()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        string longText = new string('x', 4500) + "end";
        await NewEhrWithAsync(
            store,
            Tenant,
            Composition("a", Observation(Note, Event(null, Text("at0004", "Note", "abc")))),
            Composition("b", Observation(Note, Event(null, Text("at0004", "Note", "abc ")))),
            Composition("c", Observation(Note, Event(null, Text("at0004", "Note", longText)))));
        string from = " FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + Note + "]";
        string note = "o/" + ItemPath("at0004") + "/value/value";

        AqlExecutionResult exact = await ExecuteAsync(database, "SELECT c/name/value" + from + " WHERE " + note + " = 'abc'");
        AqlExecutionResult spaced = await ExecuteAsync(database, "SELECT c/name/value" + from + " WHERE " + note + " = 'abc '");
        AqlExecutionResult less = await ExecuteAsync(database, "SELECT c/name/value" + from + " WHERE " + note + " < 'abc ' ORDER BY c/name/value");
        AqlExecutionResult longValue = await ExecuteAsync(database, "SELECT " + note + from + " WHERE " + note + " = $long", new() { ["long"] = longText });
        AqlExecutionResult distinct = await ExecuteAsync(database, "SELECT DISTINCT " + note + from + " WHERE " + note + " LIKE 'abc*' ORDER BY " + note);

        Values(exact).ShouldBe([["a"]]);
        Values(spaced).ShouldBe([["b"]]);
        Values(less).ShouldBe([["a"]]);
        Values(longValue).ShouldBe([[longText]]);
        Values(distinct).ShouldBe([["abc"], ["abc "]]);
    }

    [SqlServerFact]
    public async Task GivenNumbersStringsAndBooleans_WhenComparing_ThenOnlyValuesOfTheLiteralsTypeCompare()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            Tenant,
            Composition("n100", Observation(Note, Event(null, Quantity("at0004", "q", 100), Boolean("at0005", "flag", true)))),
            Composition("n120.5", Observation(Note, Event(null, Quantity("at0004", "q", 120.5), Boolean("at0005", "flag", false)))),
            Composition("text", Observation(Note, Event(null, Text("at0004", "q", "120.5")))),
            Composition("absent", Observation(Note, Event(null))));
        string from = " FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + Note + "]";
        string magnitude = "o/" + ItemPath("at0004") + "/value/magnitude";
        string text = "o/" + ItemPath("at0004") + "/value/value";
        string flag = "o/" + ItemPath("at0005") + "/value/value";

        async Task<object?[]> NamesAsync(string where, Dictionary<string, object?>? parameters = null) =>
            [.. Values(await ExecuteAsync(database, "SELECT c/name/value" + from + " WHERE " + where + " ORDER BY c/name/value", parameters)).Select(row => row[0])];

        (await NamesAsync(magnitude + " = 100")).ShouldBe(["n100"]);
        (await NamesAsync(magnitude + " = 100.0")).ShouldBe(["n100"]);
        (await NamesAsync(magnitude + " > 100")).ShouldBe(["n120.5"]);
        (await NamesAsync(magnitude + " >= 100")).ShouldBe(["n100", "n120.5"]);
        (await NamesAsync(magnitude + " < 120.5")).ShouldBe(["n100"]);
        (await NamesAsync(magnitude + " <= 120.5")).ShouldBe(["n100", "n120.5"]);
        (await NamesAsync(magnitude + " != 100")).ShouldBe(["n120.5"]);
        (await NamesAsync("NOT " + magnitude + " = 100")).ShouldBe(["absent", "n120.5", "text"]);
        (await NamesAsync(magnitude + " > $min", new() { ["min"] = 110 })).ShouldBe(["n120.5"]);
        (await NamesAsync(magnitude + " = $v", new() { ["v"] = 120.5m })).ShouldBe(["n120.5"]);
        (await NamesAsync(text + " = '120.5'")).ShouldBe(["text"]);
        (await NamesAsync(text + " = 120.5")).ShouldBeEmpty();
        (await NamesAsync(flag + " = true")).ShouldBe(["n100"]);
        (await NamesAsync(flag + " != true")).ShouldBe(["n120.5"]);
        (await NamesAsync(flag + " = $f", new() { ["f"] = false })).ShouldBe(["n120.5"]);
        (await NamesAsync("EXISTS " + magnitude)).ShouldBe(["n100", "n120.5"]);
        (await NamesAsync("NOT EXISTS " + magnitude)).ShouldBe(["absent", "text"]);
        (await NamesAsync(magnitude + " matches {100, 7}")).ShouldBe(["n100"]);
        (await NamesAsync(text + " matches {'120.5', $x}", new() { ["x"] = "y" })).ShouldBe(["text"]);
        (await NamesAsync(magnitude + " = 100 OR " + flag + " = false")).ShouldBe(["n100", "n120.5"]);
        (await NamesAsync(magnitude + " >= 100 AND NOT c/name/value = 'n100'")).ShouldBe(["n120.5"]);
        (await NamesAsync(text + " LIKE '12?.*'")).ShouldBe(["text"]);
        (await NamesAsync(text + " LIKE '12%'")).ShouldBeEmpty();
    }

    [SqlServerFact]
    public async Task GivenDateTimesWithDifferentOffsets_WhenComparing_ThenInstantsCompareAndMalformedValuesDoNotMatch()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            Tenant,
            Composition("early", BloodPressureObservation(("2026-01-01T10:00:00+02:00", 1, null))),
            Composition("late", BloodPressureObservation(("2026-01-01T09:00:00Z", 2, null))),
            Composition("local", BloodPressureObservation(("2026-01-01T09:00:00", 3, null))),
            Composition("junk", BloodPressureObservation(("not a time", 4, null))));

        async Task<object?[]> NamesAsync(string where, Dictionary<string, object?>? parameters = null) =>
            [.. Values(await ExecuteAsync(database, "SELECT c/name/value" + FromBp + " WHERE " + where + " ORDER BY c/name/value", parameters)).Select(row => row[0])];

        (await NamesAsync(EventTime + " < '2026-01-01T08:30:00Z'")).ShouldBe(["early"]);
        (await NamesAsync(EventTime + " = '2026-01-01T08:00:00Z'")).ShouldBe(["early"]);
        (await NamesAsync(EventTime + " = '2026-01-01T08:00:00.0000000000Z'")).ShouldBe(["early"]);
        (await NamesAsync(EventTime + " >= '2026-01-01T10:00:00+01:00'")).ShouldBe(["late"]);
        (await NamesAsync(EventTime + " > $t", new() { ["t"] = new DateTimeOffset(2026, 1, 1, 8, 30, 0, TimeSpan.Zero) })).ShouldBe(["late"]);
        (await NamesAsync("NOT " + EventTime + " < '2026-01-01T08:30:00Z'")).ShouldBe(["junk", "late", "local"]);
    }

    [SqlServerFact]
    public async Task GivenEhrIdPredicateAndEhrPaths_WhenQuerying_ThenOnlyThatEhrMatchesWhetherLiteralOrParameter()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        Guid first = await NewEhrWithAsync(store, Tenant, Composition("first"));
        await NewEhrWithAsync(store, Tenant, Composition("second"));

        AqlExecutionResult literal = await ExecuteAsync(
            database, "SELECT e/ehr_id/value, c/name/value FROM EHR e[ehr_id/value = '" + first.ToString("D").ToUpperInvariant() + "'] CONTAINS COMPOSITION c");
        AqlExecutionResult byGuid = await ExecuteAsync(
            database, "SELECT c/name/value FROM EHR e[ehr_id/value = $ehrId] CONTAINS COMPOSITION c", new() { ["ehrId"] = first });
        AqlExecutionResult unparseable = await ExecuteAsync(
            database, "SELECT c/name/value FROM EHR e[ehr_id/value = $ehrId] CONTAINS COMPOSITION c", new() { ["ehrId"] = "not-a-guid" });
        AqlExecutionResult byEhrPath = await ExecuteAsync(
            database, "SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c WHERE e/ehr_id/value = $id", new() { ["id"] = first.ToString("D") });

        Values(literal).ShouldBe([[first.ToString("D"), "first"]]);
        Values(byGuid).ShouldBe([["first"]]);
        Values(unparseable).ShouldBeEmpty();
        Values(byEhrPath).ShouldBe([["first"]]);
    }

    [SqlServerFact]
    public async Task GivenEhrsWithRepeatedIdsInTheJoin_WhenSelectingEhrIdsDistinctly_ThenEachIdAppearsOnce()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        Guid first = Guid.Parse("00000001-0000-0000-0000-000000000002");
        Guid second = Guid.Parse("00000002-0000-0000-0000-000000000001");
        await NewEhrAsync(store, Tenant, second);
        await CommitAsync(store, Tenant, second, Guid.NewGuid(), Composition("two A"));
        await CommitAsync(store, Tenant, second, Guid.NewGuid(), Composition("two B"));
        await NewEhrAsync(store, Tenant, first);
        await CommitAsync(store, Tenant, first, Guid.NewGuid(), Composition("one"));

        AqlExecutionResult result = await ExecuteAsync(database, "SELECT DISTINCT e/ehr_id/value FROM EHR e CONTAINS COMPOSITION c");

        Values(result).ShouldBe([[first.ToString("D")], [second.ToString("D")]]);
    }

    [SqlServerFact]
    public async Task GivenEhrsWithDifferentIds_WhenOrderingIdsDescending_ThenTheirTextOrderIsUsed()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        Guid first = Guid.Parse("00000001-0000-0000-0000-000000000002");
        Guid second = Guid.Parse("00000002-0000-0000-0000-000000000001");
        await NewEhrAsync(store, Tenant, first);
        await NewEhrAsync(store, Tenant, second);

        AqlExecutionResult result = await ExecuteAsync(database, "SELECT e/ehr_id/value FROM EHR e ORDER BY e/ehr_id/value DESC");

        Values(result).ShouldBe([[second.ToString("D")], [first.ToString("D")]]);
    }

    [SqlServerFact]
    public async Task GivenAnObjectValuedAttribute_WhenSelectingIt_ThenItsCanonicalJsonIsReturned()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, Composition("bp", BloodPressureObservation(("2026-01-01T10:00:00Z", 120, 80))));

        AqlExecutionResult result = await ExecuteAsync(database, "SELECT o/" + ItemPath("at0004") + "/value, o/name" + FromBp);

        object?[] row = [.. Values(result).ShouldHaveSingleItem()];
        JsonElement quantity = row[0].ShouldBeOfType<JsonElement>();
        quantity.GetProperty("magnitude").GetDouble().ShouldBe(120);
        row[1].ShouldBeOfType<JsonElement>().GetProperty("value").GetString().ShouldBe("Observation");
    }

    [SqlServerFact]
    public async Task GivenADeepStoredDataValue_WhenProjectedAsJson_ThenAllNestedValuesAreReturned()
    {
        var code = new CodePhrase { TerminologyId = new TerminologyId { Value = "local" }, CodeString = "synthetic" };
        var value = new DvCodedText { Value = "innermost", DefiningCode = code };
        const int Mappings = 40;
        for (int i = 0; i < Mappings; i++)
        {
            value = new DvCodedText
            {
                Value = "outer",
                DefiningCode = code,
                Mappings = [new TermMapping { Match = '=', Target = code, Purpose = value }],
            };
        }

        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, Composition("deep", Observation(
            Note, Event(null, ElementOf("at0004", "deep value", value)))));

        AqlExecutionResult result = await ExecuteAsync(database,
            "SELECT o/" + ItemPath("at0004") + "/value FROM EHR e CONTAINS OBSERVATION o[" + Note + "]");

        JsonElement projected = Values(result).ShouldHaveSingleItem().ShouldHaveSingleItem().ShouldBeOfType<JsonElement>();
        for (int i = 0; i < Mappings; i++)
        {
            projected = projected.GetProperty("mappings")[0].GetProperty("purpose");
        }

        projected.GetProperty("value").GetString().ShouldBe("innermost");
    }

    [SqlServerFact]
    public async Task GivenAggregates_WhenCounting_ThenRowsValuesAndDistinctValuesAreCountedAndMinMaxAreTyped()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            Tenant,
            Composition("one", BloodPressureObservation(("2026-01-01T10:00:00Z", 120, 80), ("2026-01-01T11:00:00Z", 120, null), ("2026-01-01T12:00:00Z", null, null))),
            Composition("two", BloodPressureObservation(("2026-01-01T10:00:00Z", 95.5, 60))));

        AqlExecutionResult counts = await ExecuteAsync(
            database,
            "SELECT COUNT(*) AS rows, COUNT(" + Systolic + "), COUNT(DISTINCT " + Systolic + "), COUNT(DISTINCT c), MIN(" + Systolic + "), MAX(" + Systolic + ")" + FromBp);
        AqlExecutionResult compositions = await ExecuteAsync(database, "SELECT COUNT(c) FROM EHR e CONTAINS COMPOSITION c");
        AqlExecutionResult nothing = await ExecuteAsync(database, "SELECT COUNT(*), MAX(" + Systolic + ")" + FromBp + " WHERE " + Systolic + " > 500");

        AqlExecutionResult.Rows rows = counts.ShouldBeOfType<AqlExecutionResult.Rows>();
        rows.Columns[0].ShouldBe(new AqlResultColumn("rows", null));
        Values(counts).ShouldBe([[4L, 3L, 2L, 2L, 95.5m, 120m]]);
        Values(compositions).ShouldBe([[2L]]);
        Values(nothing).ShouldBe([[0L, null]]);
    }

    [SqlServerFact]
    public async Task GivenMixedTypes_WhenTakingMax_ThenNotSupported()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            Tenant,
            Composition("number", Observation(Note, Event(null, Quantity("at0004", "q", 1)))),
            Composition("text", Observation(Note, Event(null, Text("at0004", "q", "x")))));

        AqlExecutionResult result = await ExecuteAsync(
            database, "SELECT MAX(o/" + ItemPath("at0004") + "/value/magnitude), MAX(o/" + ItemPath("at0004") + "/value/value) FROM EHR e CONTAINS OBSERVATION o[" + Note + "]");
        AqlExecutionResult mixed = await ExecuteAsync(
            database, "SELECT MAX(o/" + ItemPath("at0004") + "/value) FROM EHR e CONTAINS OBSERVATION o[" + Note + "]");

        Values(result).ShouldBe([[1m, "x"]]);
        mixed.ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldContain("MAX");
    }

    [SqlServerFact]
    public async Task GivenLimitOffsetAndRestPaging_WhenQuerying_ThenRestSlicesTheOrderedAqlWindow()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, [.. Enumerable.Range(1, 6).Select(i => Composition("c" + i))]);
        const string Aql = "SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c ORDER BY c/name/value DESC";

        Values(await ExecuteAsync(database, Aql + " LIMIT 3 OFFSET 1")).ShouldBe([["c5"], ["c4"], ["c3"]]);
        Values(await ExecuteAsync(database, Aql + " LIMIT 3 OFFSET 1", fetch: 2, offset: 2)).ShouldBe([["c3"]]);
        Values(await ExecuteAsync(database, Aql + " LIMIT 3 OFFSET 1", fetch: 1, offset: 1)).ShouldBe([["c4"]]);
        Values(await ExecuteAsync(database, Aql, fetch: 2, offset: 4)).ShouldBe([["c2"], ["c1"]]);
        Values(await ExecuteAsync(database, Aql, offset: 6)).ShouldBeEmpty();
    }

    [SqlServerFact]
    public async Task GivenTopWithAndWithoutDirection_WhenQuerying_ThenForwardTakesTheFirstRowsAndBackwardTheLastInOrder()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, [.. Enumerable.Range(1, 6).Select(i => Composition("c" + i))]);
        const string From = " c/name/value FROM EHR e CONTAINS COMPOSITION c ORDER BY c/name/value";

        Values(await ExecuteAsync(database, "SELECT TOP 3" + From)).ShouldBe([["c1"], ["c2"], ["c3"]]);
        Values(await ExecuteAsync(database, "SELECT TOP 3 FORWARD" + From)).ShouldBe([["c1"], ["c2"], ["c3"]]);
        Values(await ExecuteAsync(database, "SELECT TOP 3 BACKWARD" + From)).ShouldBe([["c4"], ["c5"], ["c6"]]);
        Values(await ExecuteAsync(database, "SELECT TOP 3 BACKWARD" + From + " DESC")).ShouldBe([["c3"], ["c2"], ["c1"]]);
        Values(await ExecuteAsync(database, "SELECT TOP 10 BACKWARD" + From)).ShouldBe([["c1"], ["c2"], ["c3"], ["c4"], ["c5"], ["c6"]]);
    }

    [SqlServerFact]
    public async Task GivenTopAndRestPaging_WhenQuerying_ThenRestSlicesTheTopWindow()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, [.. Enumerable.Range(1, 6).Select(i => Composition("c" + i))]);
        const string From = " c/name/value FROM EHR e CONTAINS COMPOSITION c ORDER BY c/name/value";

        Values(await ExecuteAsync(database, "SELECT TOP 3 BACKWARD" + From, fetch: 1, offset: 1)).ShouldBe([["c5"]]);
        Values(await ExecuteAsync(database, "SELECT TOP 3 BACKWARD" + From, fetch: 5, offset: 2)).ShouldBe([["c6"]]);
        Values(await ExecuteAsync(database, "SELECT TOP 3 BACKWARD" + From, offset: 3)).ShouldBeEmpty();
        Values(await ExecuteAsync(database, "SELECT TOP 3" + From, fetch: 1, offset: 2)).ShouldBe([["c3"]]);
        Values(await ExecuteAsync(database, "SELECT TOP 3 FORWARD" + From, offset: 1)).ShouldBe([["c2"], ["c3"]]);
    }

    /// <summary>
    /// The last N rows are those of the complete stable order, so ties on the ORDER BY value split exactly where the
    /// unwindowed query would put them, and every REST page of the window agrees with that order.
    /// </summary>
    [SqlServerFact]
    public async Task GivenTiedOrderValuesAcrossEhrs_WhenTakingTopBackward_ThenTheWindowIsTheTailOfTheStableOrder()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, Composition("a"), Composition("b"), Composition("b"));
        await NewEhrWithAsync(store, Tenant, Composition("b"), Composition("c"));
        await NewEhrWithAsync(store, Tenant, Composition("b"), Composition("a"));
        const string Columns = " c/name/value, c/uid/value FROM EHR e CONTAINS COMPOSITION c ORDER BY c/name/value";
        IReadOnlyList<IReadOnlyList<object?>> all = Values(await ExecuteAsync(database, "SELECT" + Columns));
        all.Count.ShouldBe(7);

        for (int count = 1; count <= 7; count++)
        {
            string top = "SELECT TOP " + count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Values(await ExecuteAsync(database, top + " BACKWARD" + Columns)).ShouldBe(all.TakeLast(count), "TOP " + count + " BACKWARD");
            Values(await ExecuteAsync(database, top + Columns)).ShouldBe(all.Take(count), "TOP " + count);
            Values(await ExecuteAsync(database, top + " BACKWARD" + Columns, fetch: 2, offset: 1))
                .ShouldBe(all.TakeLast(count).Skip(1).Take(2), "TOP " + count + " BACKWARD, page 2 at 1");
        }
    }

    [SqlServerFact]
    public async Task GivenDistinctTopBackward_WhenQuerying_ThenTheLastDistinctValuesAreReturnedInOrder()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, Composition("a"), Composition("b"), Composition("b"), Composition("c"), Composition("d"));
        await NewEhrWithAsync(store, Tenant, Composition("d"), Composition("c"));
        const string From = " c/name/value FROM EHR e CONTAINS COMPOSITION c ORDER BY c/name/value";

        Values(await ExecuteAsync(database, "SELECT DISTINCT TOP 3 BACKWARD" + From)).ShouldBe([["b"], ["c"], ["d"]]);
        Values(await ExecuteAsync(database, "SELECT DISTINCT TOP 3 BACKWARD 'k'," + From + " DESC", fetch: 1, offset: 1)).ShouldBe([["k", "b"]]);
        Values(await ExecuteAsync(database, "SELECT DISTINCT TOP 2" + From)).ShouldBe([["a"], ["b"]]);
    }

    [SqlServerFact]
    public async Task GivenTopAboveTheRowCap_WhenQuerying_ThenNotSupportedAndAtTheCapTheWindowIsReturned()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, [.. Enumerable.Range(1, 4).Select(i => Composition("c" + i))]);
        const string From = " c/name/value FROM EHR e CONTAINS COMPOSITION c ORDER BY c/name/value";
        var cap = new SqlServerAqlOptions { MaxRows = 3 };

        Values(await ExecuteAsync(database, "SELECT TOP 3 BACKWARD" + From, options: cap)).ShouldBe([["c2"], ["c3"], ["c4"]]);
        Values(await ExecuteAsync(database, "SELECT TOP 3" + From, options: cap)).ShouldBe([["c1"], ["c2"], ["c3"]]);
        (await ExecuteAsync(database, "SELECT TOP 4" + From, options: cap)).ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldContain("3");
        (await ExecuteAsync(database, "SELECT TOP 4 BACKWARD" + From, options: cap)).ShouldBeOfType<AqlExecutionResult.NotSupported>();
    }

    /// <summary>A CNF-style query: the most recent compositions by name, newest first, as a client renders a list.</summary>
    [SqlServerFact]
    public async Task GivenCnfStyleTopOverMultipleEhrs_WhenQuerying_ThenTheWindowIsTheFirstRowsOfTheDescendingOrder()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, Composition("2026-01-01 visit"), Composition("2026-03-01 visit"));
        await NewEhrWithAsync(store, Tenant, Composition("2026-02-01 visit"));

        AqlExecutionResult result = await ExecuteAsync(
            database, "SELECT TOP 2 c/name/value AS name FROM EHR e CONTAINS COMPOSITION c ORDER BY c/name/value DESC");

        AqlExecutionResult.Rows rows = result.ShouldBeOfType<AqlExecutionResult.Rows>();
        rows.Columns.ShouldBe([new AqlResultColumn("name", "/name/value")]);
        rows.Values.ShouldBe([["2026-03-01 visit"], ["2026-02-01 visit"]]);
    }

    [SqlServerFact]
    public async Task GivenLiteralAndNullColumns_WhenQuerying_ThenEachRowCarriesTheTypedLiteralsBesideThePath()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, Composition("c1"), Composition("c2"));

        AqlExecutionResult result = await ExecuteAsync(
            database,
            "SELECT 'x' AS s, 1 AS i, 2.50 AS r, true AS b, NULL AS n, '2026-01-01T10:00:00.5+01:00' AS dt, "
            + "'2026-01-01' AS d, '10:00:00' AS tm, c/name/value FROM EHR e CONTAINS COMPOSITION c ORDER BY c/name/value");

        AqlExecutionResult.Rows rows = result.ShouldBeOfType<AqlExecutionResult.Rows>();
        rows.Columns.ShouldBe([
            new AqlResultColumn("s", null), new AqlResultColumn("i", null), new AqlResultColumn("r", null), new AqlResultColumn("b", null),
            new AqlResultColumn("n", null), new AqlResultColumn("dt", null), new AqlResultColumn("d", null), new AqlResultColumn("tm", null),
            new AqlResultColumn("#8", "/name/value")]);
        object?[] Row(string name) => ["x", 1L, 2.5m, true, null, "2026-01-01T10:00:00.5+01:00", "2026-01-01", "10:00:00", name];
        rows.Values.ShouldBe([Row("c1"), Row("c2")]);
        rows.Values[0][1].ShouldBeOfType<long>();
        rows.Values[0][2].ShouldBeOfType<decimal>();
        rows.Values[0][3].ShouldBeOfType<bool>();
    }

    [SqlServerFact]
    public async Task GivenOnlyLiteralColumns_WhenQuerying_ThenThereIsOneRowPerMatchAndDistinctCollapsesThemToOne()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, Composition("a"), Composition("a"));
        await NewEhrWithAsync(store, Tenant, Composition("b"));
        const string From = " FROM EHR e CONTAINS COMPOSITION c";

        Values(await ExecuteAsync(database, "SELECT 'k', NULL" + From)).ShouldBe([["k", null], ["k", null], ["k", null]]);
        Values(await ExecuteAsync(database, "SELECT DISTINCT 'k', NULL" + From)).ShouldBe([["k", null]]);
        Values(await ExecuteAsync(database, "SELECT DISTINCT 'k'" + From + " WHERE c/name/value = 'none'")).ShouldBeEmpty();
        Values(await ExecuteAsync(database, "SELECT DISTINCT 'k'" + From, offset: 1)).ShouldBeEmpty();
        Values(await ExecuteAsync(database, "SELECT 1" + From + " WHERE c/name/value = 'b'")).ShouldBe([[1L]]);
    }

    [SqlServerFact]
    public async Task GivenLiteralBesidePathsWithDistinctPagingAndAggregates_WhenQuerying_ThenTheLiteralNeverSplitsOrOrdersRows()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, Composition("a"), Composition("b"), Composition("a"));
        const string From = " FROM EHR e CONTAINS COMPOSITION c";

        Values(await ExecuteAsync(database, "SELECT DISTINCT 'k', c/name/value, NULL" + From + " ORDER BY c/name/value"))
            .ShouldBe([["k", "a", null], ["k", "b", null]]);
        Values(await ExecuteAsync(database, "SELECT 'k', c/name/value" + From + " ORDER BY c/name/value DESC", fetch: 2, offset: 1))
            .ShouldBe([["k", "a"], ["k", "a"]]);
        Values(await ExecuteAsync(database, "SELECT 'k', c/name/value" + From + " ORDER BY c/name/value LIMIT 1 OFFSET 2")).ShouldBe([["k", "b"]]);
        Values(await ExecuteAsync(database, "SELECT COUNT(*), 'k', NULL, COUNT(DISTINCT c/name/value)" + From)).ShouldBe([[3L, "k", null, 2L]]);
        Values(await ExecuteAsync(database, "SELECT TOP 1 BACKWARD 7, c/name/value" + From + " ORDER BY c/name/value")).ShouldBe([[7L, "b"]]);
    }

    [SqlServerFact]
    public async Task GivenLiteralsAgainstTheByteCap_WhenQuerying_ThenTheyAreChargedAtTheirReturnedSize()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, Composition("c1"));

        // Four chars (8 bytes) plus a bigint (8 bytes) is 16 bytes.
        const string Aql = "SELECT 'abcd', 1 FROM EHR e CONTAINS COMPOSITION c";
        Values(await ExecuteAsync(database, Aql, options: new SqlServerAqlOptions { MaxResultBytes = 16 })).ShouldBe([["abcd", 1L]]);
        (await ExecuteAsync(database, Aql, options: new SqlServerAqlOptions { MaxResultBytes = 15 }))
            .ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldContain("15");
    }

    [SqlServerFact]
    public async Task GivenRowCap_WhenResultFillsOrExceedsIt_ThenExactFitIsReturnedAndOverflowIsNotSupported()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, [.. Enumerable.Range(1, 4).Select(i => Composition("c" + i))]);
        const string Aql = "SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c ORDER BY c/name/value";
        var cap = new SqlServerAqlOptions { MaxRows = 3 };

        Values(await ExecuteAsync(database, Aql, offset: 1, options: cap)).ShouldBe([["c2"], ["c3"], ["c4"]]);
        Values(await ExecuteAsync(database, Aql, fetch: 3, options: cap)).ShouldBe([["c1"], ["c2"], ["c3"]]);
        Values(await ExecuteAsync(database, Aql + " LIMIT 3", options: cap)).ShouldBe([["c1"], ["c2"], ["c3"]]);
        AqlExecutionResult.NotSupported overflow = (await ExecuteAsync(database, Aql, options: cap)).ShouldBeOfType<AqlExecutionResult.NotSupported>();
        overflow.Reason.ShouldContain("3");
        overflow.IsResultLimit.ShouldBeTrue();
        (await ExecuteAsync(database, Aql + " LIMIT 4", options: cap)).ShouldBeOfType<AqlExecutionResult.NotSupported>();
    }

    [SqlServerFact]
    public async Task GivenByteCap_WhenResultFillsOrExceedsIt_ThenExactFitIsReturnedAndOverflowIsNotSupported()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, Composition("abcd"), Composition("efgh"));
        const string Aql = "SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c ORDER BY c/name/value";

        // Two four-character UTF-16 strings are 16 bytes.
        Values(await ExecuteAsync(database, Aql, options: new SqlServerAqlOptions { MaxResultBytes = 16 })).ShouldBe([["abcd"], ["efgh"]]);
        (await ExecuteAsync(database, Aql, options: new SqlServerAqlOptions { MaxResultBytes = 15 }))
            .ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldContain("15");
    }

    [SqlServerFact]
    public async Task GivenCrossTenantComposition_WhenQueryingBothTenants_ThenEachSeesOnlyItsOwn()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        await NewEhrAsync(store, Tenant, ehrId);
        await CommitAsync(store, Tenant, ehrId, compositionUid, Composition("mine"));
        await NewEhrAsync(store, OtherTenant, ehrId);
        await CommitAsync(store, OtherTenant, ehrId, compositionUid, Composition("theirs"));
        const string Aql = "SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c";

        Values(await ExecuteAsync(database, Aql)).ShouldBe([["mine"]]);
        Values(await ExecuteAsync(database, Aql, tenant: OtherTenant)).ShouldBe([["theirs"]]);
    }

    private static IReadOnlyList<IReadOnlyList<object?>> Values(AqlExecutionResult result) =>
        result.ShouldBeOfType<AqlExecutionResult.Rows>().Values;

    private static Task<AqlExecutionResult> ExecuteAsync(
        string database,
        string aql,
        Dictionary<string, object?>? parameters = null,
        int? fetch = null,
        int? offset = null,
        SqlServerAqlOptions? options = null,
        TenantId? tenant = null) =>
        new SqlServerAqlExecutor(_ => database, options).ExecuteAsync(
            tenant ?? Tenant,
            Parse(aql),
            parameters ?? [],
            fetch,
            offset,
            CancellationToken.None);
}
