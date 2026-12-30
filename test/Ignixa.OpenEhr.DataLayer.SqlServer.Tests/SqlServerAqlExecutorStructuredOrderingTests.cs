// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Ordering by a whole structured value: a DV_DATE_TIME sorts by its instant, as its <c>value</c> does, before any row
/// limit applies, and a value with no one scalar to sort by is refused instead of being sorted by its stored JSON text.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerAqlExecutorStructuredOrderingTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string FromC = " FROM EHR e CONTAINS COMPOSITION c";
    private const string FromBp = FromC + " CONTAINS OBSERVATION o[" + BloodPressure + "]";
    private const string StartTime = "c/context/start_time";
    private const string EventTime = "o/" + EventPath + "/time";

    private static readonly string ItemValue = "o/" + ItemPath("at0004") + "/value";

    [SqlServerFact]
    public async Task GivenDifferentOffsets_WhenOrderingByAWholeStartTimeWithALimit_ThenTheLatestInstantIsKept()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            new TenantId(1),
            At("eight UTC", "2026-01-01T10:00:00+02:00"),
            At("nine UTC", "2026-01-01T09:00:00Z"));

        (await NamesAsync(database, "SELECT c/name/value" + FromC + " ORDER BY " + StartTime + " DESC LIMIT 1")).ShouldBe(["nine UTC"]);
    }

    [SqlServerFact]
    public async Task GivenMagnitudesOfDifferentLengths_WhenOrderingByAWholeQuantity_ThenItIsRefusedAndItsMagnitudeSortsNumerically()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            new TenantId(1),
            Holding("nine", Quantity("at0004", "Systolic", 9)),
            Holding("ten", Quantity("at0004", "Systolic", 10)));

        await ShouldRefuseAsync(database, "SELECT c/name/value" + FromBp + " ORDER BY " + ItemValue + " LIMIT 1", AqlFeature.OrderBy);
        (await NamesAsync(database, "SELECT c/name/value" + FromBp + " ORDER BY " + ItemValue + "/magnitude LIMIT 1")).ShouldBe(["nine"]);
        (await NamesAsync(database, "SELECT c/name/value" + FromBp + " ORDER BY " + ItemValue + "/magnitude DESC LIMIT 1")).ShouldBe(["ten"]);
    }

    /// <summary>The text order of these times is d, b, c, a; the order of their instants is a, b, c, d.</summary>
    [SqlServerTheory]
    [InlineData(StartTime)]
    [InlineData(EventTime)]
    public async Task GivenOffsetsAndAMissingTimeAcrossTwoEhrs_WhenOrderingByTheWholeTime_ThenEveryRowLimitFollowsTheInstant(string path)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            new TenantId(1),
            At("c", "2026-01-01T09:00:00Z"),
            At("a", "2026-01-01T10:00:00+02:00"));
        await NewEhrWithAsync(
            store,
            new TenantId(1),
            At("d", "2026-01-01T07:30:00-02:00"),
            At("missing", null),
            At("b", "2026-01-01T08:30:00Z"));

        await ShouldFollowAsync(database, path, ["missing", "a", "b", "c", "d"]);
        await ShouldFollowAsync(database, path + "/value", ["missing", "a", "b", "c", "d"]);
    }

    /// <summary>A DV_COUNT is only ever reached through a value of several possible types, so a query sorts by its magnitude explicitly.</summary>
    [SqlServerFact]
    public async Task GivenCountsAndAMissingValueAcrossTwoEhrs_WhenOrdering_ThenTheMagnitudeIsNumericAndTheWholeValueIsRefused()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, new TenantId(1), Holding("ten", Count(10)), Holding("nine", Count(9)));
        await NewEhrWithAsync(store, new TenantId(1), Holding("hundred", Count(100)), Holding("missing"), Holding("two", Count(2)));

        await ShouldFollowAsync(database, ItemValue + "/magnitude", ["missing", "two", "nine", "ten", "hundred"]);
        await ShouldRefuseAsync(database, "SELECT c/name/value" + FromBp + " ORDER BY " + ItemValue, AqlFeature.OrderBy);
    }

    [SqlServerFact]
    public async Task GivenEqualAndRepeatedTimes_WhenOrderingDistinctWholeTimes_ThenStoredValuesAreGroupedAndSortedByInstant()
    {
        const string Eight = "2026-01-01T10:00:00+02:00";
        const string AlsoEight = "2026-01-01T08:00:00Z";
        const string Nine = "2026-01-01T09:00:00Z";
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, new TenantId(1), At("1", Nine), At("2", Eight), At("3", null));
        await NewEhrWithAsync(store, new TenantId(1), At("4", Nine), At("5", AlsoEight), At("6", Eight));
        const string Select = "SELECT DISTINCT " + StartTime + FromC;

        // One instant written in two ways is two stored values; a tie between them falls to the stored text,
        // in the direction of the sort, as it does for /value.
        (await TimesAsync(database, Select + " ORDER BY " + StartTime)).ShouldBe([null, AlsoEight, Eight, Nine]);
        (await TimesAsync(database, Select + " ORDER BY " + StartTime + " DESC LIMIT 1")).ShouldBe([Nine]);
        (await TimesAsync(database, Select + " ORDER BY " + StartTime + " DESC LIMIT 2 OFFSET 2")).ShouldBe([AlsoEight, null]);
        (await TimesAsync(database, "SELECT DISTINCT TOP 1 BACKWARD " + StartTime + FromC + " ORDER BY " + StartTime)).ShouldBe([Nine]);
        (await TimesAsync(database, Select)).ShouldBe([null, AlsoEight, Eight, Nine], ignoreOrder: true);
        RowsOf(await QueryAsync(database, "SELECT COUNT(DISTINCT " + StartTime + "), COUNT(" + StartTime + ")" + FromC)).ShouldBe([[3L, 5L]]);

        // The sorted column need not be the first, and every column keeps its own shape.
        IReadOnlyList<IReadOnlyList<object?>> rows = RowsOf(await QueryAsync(
            database, "SELECT DISTINCT c/name/value, " + StartTime + FromC + " ORDER BY " + StartTime + " DESC, c/name/value"));
        rows.Select(r => r[0]).ShouldBe(["1", "4", "2", "6", "5", "3"]);
        rows[0][1].ShouldBeOfType<JsonElement>().GetProperty("_type").GetString().ShouldBe("DV_DATE_TIME");
    }

    [SqlServerFact]
    public async Task GivenATimeWithNoExactInstant_WhenOrderingByTheWholeTime_ThenItIsRefusedAsItsValueIs()
    {
        foreach (string unordered in new[] { "2026-01-01T10:00:00.12345678Z", "2026-01-01T09:00:00", "2026-01" })
        {
            (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
            await NewEhrWithAsync(store, new TenantId(1), At("a", "2026-01-01T10:00:00Z"), At("b", unordered));

            foreach (string select in new[] { "SELECT c/name/value", "SELECT DISTINCT " + StartTime })
            {
                string value = select.Replace(StartTime, StartTime + "/value", StringComparison.Ordinal);
                var expected = (await QueryAsync(database, value + FromC + " ORDER BY " + StartTime + "/value"))
                    .ShouldBeOfType<AqlExecutionResult.NotSupported>();
                var refusal = (await QueryAsync(database, select + FromC + " ORDER BY " + StartTime))
                    .ShouldBeOfType<AqlExecutionResult.NotSupported>(unordered);
                refusal.ShouldBe(expected);
                refusal.Reason.ShouldNotContain(unordered);
            }

            (await TimesAsync(database, "SELECT DISTINCT " + StartTime + FromC)).Count.ShouldBe(2);
        }
    }

    [SqlServerFact]
    public async Task GivenWholeEhrCreationTimes_WhenSelectedSortedOrMadeDistinct_ThenTheyKeepTheirShapeAndOrder()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        Guid late = Guid.Parse("00000000-0000-0000-0000-000000000001");
        Guid early = Guid.Parse("00000000-0000-0000-0000-000000000002");
        Guid same = Guid.Parse("00000000-0000-0000-0000-000000000003");
        await NewEhrAsync(store, new TenantId(1), late, createdAt: TestRm.At(5));
        await NewEhrAsync(store, new TenantId(1), early, createdAt: TestRm.At(0));
        await NewEhrAsync(store, new TenantId(1), same, createdAt: TestRm.At(0));

        async Task<IReadOnlyList<object?>> EhrsAsync(string order) =>
            [.. RowsOf(await QueryAsync(database, "SELECT e/ehr_id/value FROM EHR e ORDER BY " + order)).Select(r => r[0])];

        (await EhrsAsync("e/time_created DESC, e/ehr_id/value")).ShouldBe([late.ToString(), early.ToString(), same.ToString()]);
        (await EhrsAsync("e/time_created, e/ehr_id/value")).ShouldBe([early.ToString(), same.ToString(), late.ToString()]);

        IReadOnlyList<string?> stored = await TimesAsync(database, "SELECT e/time_created/value FROM EHR e ORDER BY e/time_created/value DESC LIMIT 2", whole: false);
        (await TimesAsync(database, "SELECT e/time_created FROM EHR e ORDER BY e/time_created DESC LIMIT 2")).ShouldBe(stored);
        (await TimesAsync(database, "SELECT DISTINCT e/time_created FROM EHR e ORDER BY e/time_created DESC")).ShouldBe(stored);
        RowsOf(await QueryAsync(database, "SELECT COUNT(DISTINCT e/time_created) FROM EHR e")).ShouldBe([[2L]]);
    }

    /// <summary>
    /// Every query over paths where some RM types hold a primitive and others an object: a stored object has no order
    /// among the primitives, so it refuses the sort wherever it would have been placed and whichever page is asked for.
    /// </summary>
    [SqlServerTheory]
    [InlineData("/value")]
    [InlineData("/accuracy")]
    public async Task GivenAMatchedObjectAmongPrimitives_WhenOrdering_ThenEveryPageOfTheSortIsRefused(string attribute)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        bool isValue = attribute == "/value";
        await NewEhrWithAsync(
            store,
            new TenantId(1),
            Holding("b", isValue ? Text("at0004", "Item", "b") : Accurate(2)),
            Holding("a", isValue ? Text("at0004", "Item", "a") : Accurate(1)),
            Holding("missing"));
        await NewEhrWithAsync(store, new TenantId(1), Holding("object", isValue ? State() : AccurateDate()));
        string path = ItemValue + attribute;

        foreach (string direction in new[] { "", " DESC" })
        {
            string order = FromBp + " ORDER BY " + path + direction;
            foreach (string aql in new[]
            {
                "SELECT c/name/value" + order,
                "SELECT c/name/value" + order + " LIMIT 1",
                "SELECT c/name/value" + order + " LIMIT 1 OFFSET 1",
                "SELECT c/name/value" + order + " LIMIT 1 OFFSET 50",
                "SELECT TOP 1 c/name/value" + order,
                "SELECT TOP 1 BACKWARD c/name/value" + order,
                "SELECT c/name/value" + FromBp + " ORDER BY c/name/value, " + path + direction + " LIMIT 1",
                "SELECT DISTINCT " + path + order + " LIMIT 1",
                "SELECT DISTINCT " + path + order + " LIMIT 1 OFFSET 50",
                "SELECT DISTINCT TOP 1 BACKWARD " + path + order,
                "SELECT DISTINCT c/name/value, " + path + FromBp + " ORDER BY c/name/value, " + path + direction + " LIMIT 1",
            })
            {
                await ShouldRefuseAsync(database, aql, AqlFeature.OrderBy);
            }
        }

        // Nothing asked for the order of the path in these, so its stored values are still answered.
        RowsOf(await QueryAsync(database, "SELECT " + path + FromBp)).Count.ShouldBe(4);
        RowsOf(await QueryAsync(database, "SELECT DISTINCT " + path + FromBp)).Count.ShouldBe(4);
        RowsOf(await QueryAsync(database, "SELECT DISTINCT c/name/value, " + path + FromBp + " ORDER BY c/name/value"))
            .Select(r => r[0]).ShouldBe(["a", "b", "missing", "object"]);
        RowsOf(await QueryAsync(database, "SELECT COUNT(" + path + "), COUNT(DISTINCT " + path + ")" + FromBp)).ShouldBe([[3L, 3L]]);
    }

    [SqlServerFact]
    public async Task GivenObjectsOutsideTheMatchedRows_WhenOrderingAMixedPath_ThenTheyNeitherRefuseNorMoveARow()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        Guid ehrId = await NewEhrWithAsync(
            store,
            new TenantId(1),
            Holding("b", Text("at0004", "Item", "b"), Quantity("at0005", "Kept", 1)),
            Holding("null", Text("at0004", "Item", "zq-null"), Quantity("at0005", "Kept", 1)),
            Holding("c", Text("at0004", "Item", "c"), Quantity("at0005", "Kept", 1)),
            Holding("missing", Quantity("at0005", "Kept", 1)));
        await TestSql.ExecuteAsync(
            database, "UPDATE dbo.Node SET JsonFragment = REPLACE(JsonFragment, N'\"value\":\"zq-null\"', N'\"value\":null');");

        // Another tenant's object, and one that a later version replaced.
        await NewEhrWithAsync(store, new TenantId(2), Holding("theirs", State()));
        var replaced = Guid.NewGuid();
        await CommitAsync(store, new TenantId(1), ehrId, replaced, Holding("a", State()));
        await CommitAsync(
            store, new TenantId(1), ehrId, replaced, Holding("a", Text("at0004", "Item", "a"), Quantity("at0005", "Kept", 1)), trunk: 2);

        string path = ItemValue + "/value";
        string[] expected = ["missing", "null", "a", "b", "c"];
        await ShouldFollowAsync(database, path, expected);

        // Then objects the query excludes: by the composition, by a sibling item, by the EHR, and by the sorted value.
        await NewEhrWithAsync(
            store,
            new TenantId(1),
            [.. Enumerable.Range(0, 20).Select(_ => Holding("object", State(), Quantity("at0005", "Dropped", 2)))]);
        foreach (string where in new[]
        {
            " WHERE c/name/value != 'object'",
            " WHERE o/" + ItemPath("at0005") + "/value/magnitude = 1",
            " WHERE e/ehr_id/value = '" + ehrId + "'",
        })
        {
            await ShouldFollowAsync(database, path, expected, where);
            string distinct = "SELECT DISTINCT " + path + FromBp + where + " ORDER BY " + path;
            RowsOf(await QueryAsync(database, distinct)).Select(r => r[0]).ShouldBe([null, null, "a", "b", "c"]);
            RowsOf(await QueryAsync(database, distinct + " DESC LIMIT 2")).Select(r => r[0]).ShouldBe(["c", "b"]);
        }

        (await NamesAsync(database, "SELECT c/name/value" + FromBp + " WHERE " + path + " >= 'a' ORDER BY " + path + " DESC")).ShouldBe(["c", "b", "a"]);
        await ShouldRefuseAsync(database, "SELECT c/name/value" + FromBp + " ORDER BY " + path + " LIMIT 1", AqlFeature.OrderBy);
    }

    /// <summary>An object has no place among the primitives, so it cannot be assumed not to be the extremum.</summary>
    [SqlServerFact]
    public async Task GivenAMatchedObjectAmongPrimitives_WhenAggregating_ThenItIsRefusedUnlessTheQueryExcludesIt()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            new TenantId(1),
            Holding("a", Text("at0004", "Item", "a")),
            Holding("z", Text("at0004", "Item", "~")),
            Holding("object", State()));
        await NewEhrWithAsync(store, new TenantId(2), Holding("one", Accurate(1)), Holding("two", Accurate(2)), Holding("object", AccurateDate()));

        foreach ((int tenant, string attribute, string function, object expected) in new (int, string, string, object)[]
        {
            (1, "/value", "MIN", "a"),
            (1, "/value", "MAX", "~"),
            (2, "/accuracy", "MIN", 1m),
            (2, "/accuracy", "MAX", 2m),
            (2, "/accuracy", "SUM", 3m),
            (2, "/accuracy", "AVG", 1.5m),
        })
        {
            string aql = "SELECT " + function + "(" + ItemValue + attribute + ")" + FromBp;
            Task<AqlExecutionResult> RunAsync(string text) => new SqlServerAqlExecutor(_ => database)
                .ExecuteAsync(new TenantId(tenant), Parse(text), new Dictionary<string, object?>(), null, null, CancellationToken.None);

            string reason = (await RunAsync(aql)).ShouldBeOfType<AqlExecutionResult.NotSupported>(aql).Reason;
            reason.ShouldContain("objects");
            reason.ShouldNotContain("zq-secret");
            RowsOf(await RunAsync(aql + " WHERE c/name/value != 'object'")).ShouldBe([[expected]]);
        }
    }

    /// <summary>A condition on such a path keeps matching primitives only; the object is not a match and not a refusal.</summary>
    [SqlServerFact]
    public async Task GivenAStoredObjectAmongPrimitives_WhenFiltering_ThenOnlyPrimitivesMatch()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, new TenantId(1), Holding("a", Text("at0004", "Item", "a")), Holding("b", Text("at0004", "Item", "b")), Holding("object", State()));
        string path = ItemValue + "/value";

        foreach ((string condition, string[] expected) in new (string, string[])[]
        {
            (path + " = 'a'", ["a"]),
            (path + " LIKE '*'", ["a", "b"]),
            (path + " matches {'a', 'zq-secret'}", ["a"]),
        })
        {
            (await NamesAsync(database, "SELECT c/name/value" + FromBp + " WHERE " + condition + " ORDER BY c/name/value")).ShouldBe(expected, condition);
        }
    }

    /// <summary>A structured operand is refused before any row is read, so no stored value decides the answer.</summary>
    [SqlServerFact]
    public async Task GivenAWholeStructuredOperand_WhenQuerying_ThenThePublicRefusalNamesTheFeatureAndNotTheLiteral()
    {
        (string database, _) = await CreateStoreAsync(databases);
        const string Where = "SELECT c/name/value" + FromC + " WHERE ";

        await ShouldRefuseAsync(database, Where + "c/context = 'zq-secret'", AqlFeature.Comparison);
        await ShouldRefuseAsync(database, Where + "NOT " + StartTime + " >= '2026-01-01T00:00:00Z'", AqlFeature.Comparison);
        await ShouldRefuseAsync(database, Where + "c/composer LIKE 'zq-secret*'", AqlFeature.Like);
        await ShouldRefuseAsync(database, Where + "NOT c/composer matches {'zq-secret'}", AqlFeature.MatchesValues);
        await ShouldRefuseAsync(database, "SELECT MAX(" + StartTime + ")" + FromC, AqlFeature.Max);
    }

    /// <summary>Checks both directions and every form of row limit against the whole <paramref name="ascending"/> order.</summary>
    private static async Task ShouldFollowAsync(string database, string path, string[] ascending, string where = "")
    {
        string[] descending = [.. ascending.Reverse()];
        string select = "SELECT c/name/value" + FromBp + where + " ORDER BY " + path;

        foreach ((string direction, string[] expected) in new[] { (" ASC", ascending), (" DESC", descending) })
        {
            (await NamesAsync(database, select + direction)).ShouldBe(expected);
            (await NamesAsync(database, select + direction + " LIMIT 2")).ShouldBe(expected[..2]);
            (await NamesAsync(database, select + direction + " LIMIT 2 OFFSET 2")).ShouldBe(expected[2..4]);
            (await NamesAsync(database, "SELECT TOP 2 c/name/value" + FromBp + where + " ORDER BY " + path + direction)).ShouldBe(expected[..2]);
            (await NamesAsync(database, "SELECT TOP 2 BACKWARD c/name/value" + FromBp + where + " ORDER BY " + path + direction))
                .ShouldBe(expected[^2..], ignoreOrder: true);

            var paged = new List<string>();
            for (int offset = 0; offset < expected.Length; offset += 2)
            {
                AqlExecutionResult page = await new SqlServerAqlExecutor(_ => database).ExecuteAsync(
                    new TenantId(1), Parse(select + direction), new Dictionary<string, object?>(), 2, offset, CancellationToken.None);
                paged.AddRange(RowsOf(page).Select(r => (string)r[0]!));
            }

            paged.ShouldBe(expected);
        }
    }

    private static async Task ShouldRefuseAsync(string database, string aql, AqlFeature feature)
    {
        var refusal = (await QueryAsync(database, aql)).ShouldBeOfType<AqlExecutionResult.NotSupported>(aql);
        refusal.Feature.ShouldBe(feature);
        refusal.IsFeaturePublic.ShouldBeTrue();
        refusal.ReasonCode.ShouldBe(AqlUnsupportedReason.StructuredValue);
        refusal.Reason.ShouldContain("scalar path");
        refusal.Reason.ShouldNotContain("zq-secret");
    }

    private static async Task<IReadOnlyList<string>> NamesAsync(string database, string aql) =>
        [.. RowsOf(await QueryAsync(database, aql)).Select(r => (string)r[0]!)];

    /// <summary>The stored text of each time in the first column, which must be the whole object unless <paramref name="whole"/> is false.</summary>
    private static async Task<IReadOnlyList<string?>> TimesAsync(string database, string aql, bool whole = true) =>
        [.. RowsOf(await QueryAsync(database, aql)).Select(r => whole ? ValueOf(r[0]) : (string?)r[0])];

    private static string? ValueOf(object? cell)
    {
        if (cell is null)
        {
            return null;
        }

        JsonElement time = cell.ShouldBeOfType<JsonElement>();
        time.EnumerateObject().Select(p => p.Name).ShouldBe(["_type", "value"], ignoreOrder: true);
        time.GetProperty("_type").GetString().ShouldBe("DV_DATE_TIME");
        return time.GetProperty("value").GetString();
    }

    /// <summary>A composition whose context and one event both have <paramref name="time"/>, or neither has a time.</summary>
    private static Composition At(string name, string? time)
    {
        Composition composition = Composition(name, Observation(BloodPressure, Event(time, Quantity("at0004", "Systolic", 9))));
        composition.Context = time is null ? null : new EventContext { StartTime = new DvDateTime { Value = time } };
        return composition;
    }

    private static Composition Holding(string name, params Item[] items) =>
        Composition(name, Observation(BloodPressure, Event(null, items)));

    private static Element Count(long magnitude) => ElementOf("at0004", "Count", new DvCount { Magnitude = magnitude });

    /// <summary>A DV_STATE, whose <c>value</c> is a whole DV_CODED_TEXT where a DV_TEXT has a string.</summary>
    private static Element State() => ElementOf(
        "at0004",
        "Item",
        new DvState
        {
            Value = new DvCodedText
            {
                Value = "zq-secret",
                DefiningCode = new CodePhrase { TerminologyId = new TerminologyId { Value = "local" }, CodeString = "at0100" },
            },
            IsTerminal = false,
        });

    private static Element Accurate(double accuracy) =>
        ElementOf("at0004", "Item", new DvQuantity { Magnitude = 9, Units = "mm[Hg]", Accuracy = accuracy });

    /// <summary>A DV_DATE, whose <c>accuracy</c> is a whole DV_DURATION where a DV_QUANTITY has a number.</summary>
    private static Element AccurateDate() =>
        ElementOf("at0004", "Item", new DvDate { Value = "2026-01-01", Accuracy = new DvDuration { Value = "P1D" } });
}
