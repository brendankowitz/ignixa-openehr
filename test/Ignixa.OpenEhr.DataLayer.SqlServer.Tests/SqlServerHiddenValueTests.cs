// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Rm;
using Microsoft.Data.SqlClient;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// A stored value that cannot be compared exactly refuses the queries that read it, but only while they may see it: one
/// in a superseded or deleted version, or in an EHR that is not queryable, does not affect the answer (F255).
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerHiddenValueTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string Good = "2026-01-01T10:00:00Z";
    private const string Early = "2001-01-01T10:00:00Z";
    private const string Comma = "2001-01-01T10:00:00,5Z";
    private const string Compact = "20010101T100000Z";
    private const string ShortOffset = "2001-01-01T10:00:00+02";
    private const string Time = "o/" + EventPath + "/time/value";
    private const string Containment = " CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure + "] ";

    private static readonly XNamespace Plan = "http://schemas.microsoft.com/sqlserver/2004/07/showplan";
    private static readonly TenantId Tenant = new(1);
    private static readonly string Value = "o/" + ItemPath("at0004") + "/value/value";
    private static readonly string Magnitude = "o/" + ItemPath("at0004") + "/value/magnitude";

    // A path that only holds a date-time, and one of several types.
    private static readonly string[] InstantConditions =
    [
        $"{Time} > $p", $"NOT {Time} <= $p", $"{Time} < NOW()", $"CURRENT_DATE_TIME() != {Time}",
        $"{Value} > $p", $"{Value} matches {{'{Early}', $p}}", $"NOW() >= {Value}",
    ];

    public enum Hidden
    {
        Superseded,
        Deleted,
        NotQueryable,
    }

    public enum Bad
    {
        Number,
        DateTime,
        PartialDate,
        ModByZero,
        SubstringPosition,
        SearchLength,
    }

    public static TheoryData<Hidden, Bad, bool> Cases
    {
        get
        {
            var cases = new TheoryData<Hidden, Bad, bool>();
            foreach (Hidden hidden in Enum.GetValues<Hidden>())
            {
                foreach (Bad bad in Enum.GetValues<Bad>())
                {
                    cases.Add(hidden, bad, false);
                    cases.Add(hidden, bad, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Conditions over the visible systolics 150, 150, 150 and 100, and the number of them that match.</summary>
    public static TheoryData<string, int> Conditions => new()
    {
        { $"NOT {Magnitude} >= 140", 1 },
        { $"NOT ({Magnitude} >= 140 OR {Magnitude} < 50)", 1 },
        { $"{Magnitude} >= 140 OR c/name/value = 'none'", 3 },
        { $"{Magnitude} < 140 OR c/name/value LIKE 'visib*'", 4 },
        { $"NOT ({Magnitude} >= 140 AND c/name/value = 'visible')", 1 },
        { $"c/name/value = 'visible' AND NOT {Magnitude} >= 140", 1 },
        { $"{Magnitude} matches {{100, 150}}", 4 },
        { $"NOT {Magnitude} matches {{150}}", 1 },
        { $"EXISTS {Magnitude} AND {Magnitude} != 150", 1 },
        { $"NOT (EXISTS {Magnitude} AND {Magnitude} >= 140)", 1 },
        { $"NOT (NOT {Magnitude} >= 140)", 3 },
        { $"{Magnitude} >= 140 AND o/{EventPath}/time/value >= '2025-01-01T00:00:00Z'", 3 },
    };

    /// <summary>Every place outside WHERE that can refuse a value.</summary>
    public static TheoryData<string, string> Uses => new()
    {
        { $"SELECT MAX({Magnitude})", string.Empty },
        { $"SELECT SUM({Magnitude}), AVG({Magnitude})", string.Empty },
        { $"SELECT COUNT(DISTINCT {Magnitude})", string.Empty },
        { $"SELECT DISTINCT {Magnitude}", string.Empty },
        { $"SELECT c/name/value", $"ORDER BY {Magnitude} DESC" },
        { $"SELECT ABS({Magnitude})", string.Empty },
        { $"SELECT MOD(10, {Magnitude})", "WHERE c/name/value = 'visible'" },
        { $"SELECT TOP 2 BACKWARD c/name/value", $"ORDER BY {Magnitude}" },
    };

    public static TheoryData<Hidden, string> HiddenSpellings
    {
        get
        {
            var cases = new TheoryData<Hidden, string>();
            foreach (Hidden hidden in Enum.GetValues<Hidden>())
            {
                cases.Add(hidden, Comma);
                cases.Add(hidden, Compact);
                cases.Add(hidden, ShortOffset);
            }

            return cases;
        }
    }

    /// <summary>A value that is greater than the operand, one of its type that no comparison can read, and the operand.</summary>
    public static TheoryData<string, string, string> Temporals => new()
    {
        { "2026-01-02", "2026-02-30", "2026-01-01" },
        { "10:00:00", "10:00:00,5", "09:00:00" },
        { "10:00:00Z", "10:00:00.12345678Z", "09:00:00Z" },
        { "PT2H", "P1D1Y", "PT1H" },
    };

    public static TheoryData<Hidden, string, string, string> HiddenTemporals
    {
        get
        {
            var cases = new TheoryData<Hidden, string, string, string>();
            foreach (Hidden hidden in Enum.GetValues<Hidden>())
            {
                foreach (object[] values in Temporals)
                {
                    cases.Add(hidden, (string)values[0], (string)values[1], (string)values[2]);
                }
            }

            return cases;
        }
    }

    [SqlServerTheory]
    [MemberData(nameof(Cases))]
    public async Task GivenABadValueThatNobodyCanSee_WhenQueryingItsPath_ThenOnlyTheVisibleRowsDecide(Hidden hidden, Bad bad, bool oneEhr)
    {
        (string database, Guid ehrId) = await SeedAsync(hidden, bad);
        Guid scope = hidden == Hidden.NotQueryable ? await HiddenEhrAsync(database) : ehrId;

        AqlExecutionResult result = await QueryAsync(database, $"SELECT c/name/value {From(oneEhr ? scope : null)} {Test(bad)}");

        // Every row of an EHR that is not queryable is hidden.
        RowsOf(result).Select(r => r[0]).ShouldBe(
            Enumerable.Repeat<object?>("visible", oneEhr && hidden == Hidden.NotQueryable ? 0 : 3));
    }

    [SqlServerTheory]
    [MemberData(nameof(Conditions))]
    public async Task GivenAHiddenValue_WhenItsTestIsNegatedOrCombined_ThenTheHiddenRowNeverMatches(string condition, int matches)
    {
        foreach (Hidden hidden in Enum.GetValues<Hidden>())
        {
            (string database, Guid ehrId) = await SeedAsync(hidden, Bad.Number);
            await CommitAsync(new SqlServerOpenEhrStore(_ => database), Tenant, ehrId, Guid.NewGuid(), Bp("visible", Good, 100));

            foreach (Guid? scope in new Guid?[] { null, ehrId })
            {
                AqlExecutionResult result = await QueryAsync(database, $"SELECT c/name/value {From(scope)} WHERE {condition}");
                RowsOf(result).Select(r => r[0]).ShouldBe(Enumerable.Repeat<object?>("visible", matches), $"{hidden}, scope {scope}");
            }
        }
    }

    [SqlServerTheory]
    [MemberData(nameof(Uses))]
    public async Task GivenAHiddenValue_WhenItIsSelectedSortedOrAggregated_ThenTheAnswerIsThatOfTheVisibleRows(string select, string tail)
    {
        (string clean, Guid cleanEhr) = await SeedAsync(null, Bad.Number);
        foreach (Hidden hidden in Enum.GetValues<Hidden>())
        {
            (string database, Guid ehrId) = await SeedAsync(hidden, Bad.Number);
            foreach (bool oneEhr in new[] { false, true })
            {
                AqlExecutionResult expected = await QueryAsync(clean, $"{select} {From(oneEhr ? cleanEhr : null)} {tail}");
                AqlExecutionResult actual = await QueryAsync(database, $"{select} {From(oneEhr ? ehrId : null)} {tail}");
                RowsOf(expected).ShouldNotBeEmpty();
                RowsOf(actual).ShouldBe(RowsOf(expected), $"{hidden}, one EHR {oneEhr}");
            }
        }
    }

    [SqlServerTheory]
    [InlineData(Bad.Number)]
    [InlineData(Bad.DateTime)]
    [InlineData(Bad.PartialDate)]
    [InlineData(Bad.ModByZero)]
    [InlineData(Bad.SubstringPosition)]
    [InlineData(Bad.SearchLength)]
    public async Task GivenAVisibleBadValue_WhenQueryingItsPath_ThenTheQueryIsStillRefused(Bad bad)
    {
        (string database, Guid ehrId) = await SeedAsync(null, bad);
        await CommitAsync(new SqlServerOpenEhrStore(_ => database), Tenant, ehrId, Guid.NewGuid(), Composition(bad, isBad: true));

        foreach (Guid? scope in new Guid?[] { null, ehrId })
        {
            (await QueryAsync(database, $"SELECT c/name/value {From(scope)} {Test(bad)}")).ShouldBeOfType<AqlExecutionResult.NotSupported>();
        }
    }

    /// <summary>A string parameter and the clock compare by instant (F246), which refuses these stored spellings of one.</summary>
    [SqlServerTheory]
    [MemberData(nameof(HiddenSpellings))]
    public async Task GivenAHiddenTimeInAnUnsupportedSpelling_WhenComparedWithAParameterOrTheClock_ThenOnlyTheVisibleRowsDecide(Hidden hidden, string spelling)
    {
        (string database, Guid ehrId) = await SeedAsync(hidden, Timed(Early), Timed(spelling));

        foreach (Guid? scope in new Guid?[] { null, ehrId })
        {
            foreach ((string aql, object?[] cells) in InstantQueries(scope))
            {
                RowsOf(await QueryAsync(database, aql, InstantParameter())).Select(r => r[0]).ShouldBe(cells, aql);
            }
        }
    }

    /// <summary>Every row of an EHR that is not queryable is hidden, so a query of that EHR alone has nothing to refuse.</summary>
    [SqlServerTheory]
    [InlineData(Comma)]
    [InlineData(Compact)]
    [InlineData(ShortOffset)]
    public async Task GivenAnEhrThatIsNotQueryable_WhenItsUnsupportedTimeIsComparedWithAParameterOrTheClock_ThenTheAnswerIsEmpty(string spelling)
    {
        (string database, _) = await SeedAsync(Hidden.NotQueryable, Timed(Early), Timed(spelling));
        string from = From(await HiddenEhrAsync(database));

        foreach (string condition in InstantConditions)
        {
            RowsOf(await QueryAsync(database, $"SELECT c/name/value {from} WHERE {condition}", InstantParameter())).ShouldBeEmpty(condition);
            RowsOf(await QueryAsync(database, $"SELECT COUNT(*), MAX({Time}) {from} WHERE {condition}", InstantParameter()))
                .ShouldHaveSingleItem(condition).ShouldBe([0L, null], condition);
        }
    }

    [SqlServerTheory]
    [InlineData(Comma)]
    [InlineData(Compact)]
    [InlineData(ShortOffset)]
    public async Task GivenAVisibleTimeInAnUnsupportedSpelling_WhenComparedWithAParameterOrTheClock_ThenTheQueryIsRefused(string spelling)
    {
        (string database, Guid ehrId) = await SeedAsync(null, Timed(Early), Timed(Early));
        await CommitAsync(new SqlServerOpenEhrStore(_ => database), Tenant, ehrId, Guid.NewGuid(), Timed(spelling));

        foreach (Guid? scope in new Guid?[] { null, ehrId })
        {
            foreach ((string aql, _) in InstantQueries(scope))
            {
                (await QueryAsync(database, aql, InstantParameter())).ShouldBeOfType<AqlExecutionResult.NotSupported>(aql)
                    .ReasonCode.ShouldBe(AqlUnsupportedReason.StoredValue, aql);
            }
        }
    }

    /// <summary>A DV_DATE, DV_TIME or DV_DURATION compares by value (F247), which refuses one that cannot be read exactly.</summary>
    [SqlServerTheory]
    [MemberData(nameof(HiddenTemporals))]
    public async Task GivenAHiddenDateTimeOrDurationThatCannotBeRead_WhenCompared_ThenOnlyTheVisibleRowsDecide(Hidden hidden, string good, string bad, string operand)
    {
        (string database, Guid ehrId) = await SeedAsync(hidden, Holding(good, good), Holding(good, bad));

        foreach (Guid? scope in new Guid?[] { null, ehrId })
        {
            foreach ((string aql, object?[] cells) in TemporalQueries(scope, good))
            {
                RowsOf(await QueryAsync(database, aql, new Dictionary<string, object?> { ["p"] = operand })).Select(r => r[0]).ShouldBe(cells, aql);
            }

            await ShouldRefuseOnlyVisibleRowsAsync(
                database,
                AqlSqlCompiler.Compile(Parse($"SELECT c/name/value {From(scope)} WHERE NOT {Value} <= '{operand}'"), new Dictionary<string, object?>(), Tenant.Value, 0, 10));
        }
    }

    [SqlServerTheory]
    [MemberData(nameof(Temporals))]
    public async Task GivenAVisibleDateTimeOrDurationThatCannotBeRead_WhenCompared_ThenTheQueryIsRefused(string good, string bad, string operand)
    {
        (string database, Guid ehrId) = await SeedAsync(null, Holding(good, good), Holding(good, good));
        await CommitAsync(new SqlServerOpenEhrStore(_ => database), Tenant, ehrId, Guid.NewGuid(), Holding(good, bad));

        foreach (Guid? scope in new Guid?[] { null, ehrId })
        {
            foreach ((string aql, _) in TemporalQueries(scope, good))
            {
                (await QueryAsync(database, aql, new Dictionary<string, object?> { ["p"] = operand })).ShouldBeOfType<AqlExecutionResult.NotSupported>(aql)
                    .ReasonCode.ShouldBe(AqlUnsupportedReason.StoredValue, aql);
            }
        }
    }

    /// <summary>A changed or deleted composition keeps its earlier version, which only a query over all versions reads.</summary>
    [SqlServerTheory]
    [InlineData(Hidden.Superseded)]
    [InlineData(Hidden.Deleted)]
    public async Task GivenAnEarlierVersionWithAnUnsupportedTime_WhenQueryingVersions_ThenOnlyAQueryOverAllOfThemIsRefused(Hidden hidden)
    {
        (string database, _) = await SeedAsync(hidden, Timed(Early), Timed(ShortOffset));
        string Aql(string selector) => $"SELECT c/name/value FROM EHR e CONTAINS VERSION v[{selector}]{Containment}WHERE {Time} > $p";

        RowsOf(await QueryAsync(database, Aql("LATEST_VERSION"), InstantParameter())).Count.ShouldBe(3);
        (await QueryAsync(database, Aql("ALL_VERSIONS"), InstantParameter())).ShouldBeOfType<AqlExecutionResult.NotSupported>()
            .ReasonCode.ShouldBe(AqlUnsupportedReason.StoredValue);
    }

    /// <summary>A time that names no instant makes every comparison false, so NOT around one returns its row.</summary>
    [SqlServerTheory]
    [InlineData("2001-01-01T10:00:00")]
    [InlineData("2001-01-01T10:00Z")]
    public async Task GivenATimeThatNamesNoInstant_WhenItsComparisonIsNegated_ThenTheRowIsReturned(string stored)
    {
        (string database, _) = await SeedAsync(null, Timed(stored), Timed(stored));

        foreach (string test in new[] { $"{Time} > $p", $"{Time} <= $p", $"{Time} != $p", $"{Time} = NOW()" })
        {
            RowsOf(await QueryAsync(database, $"SELECT c/name/value {From(null)} WHERE {test}", InstantParameter())).ShouldBeEmpty(test);
            RowsOf(await QueryAsync(database, $"SELECT c/name/value {From(null)} WHERE NOT {test}", InstantParameter())).Count.ShouldBe(3, test);
        }
    }

    /// <summary>The optimizer may keep a hidden row out by luck, so look at where the plan evaluates the comparison.</summary>
    [SqlServerFact]
    public async Task GivenAComparisonWithAParameterOrTheClock_WhenPlanned_ThenItRunsOnlyForVisibleRows()
    {
        (string database, Guid ehrId) = await SeedAsync(Hidden.Superseded, Timed(Early), Timed(Comma));

        foreach (Guid? scope in new Guid?[] { null, ehrId })
        {
            foreach (string condition in InstantConditions)
            {
                await ShouldRefuseOnlyVisibleRowsAsync(
                    database, AqlSqlCompiler.Compile(Parse($"SELECT c/name/value {From(scope)} WHERE {condition}"), InstantParameter(), Tenant.Value, 0, 10));
            }
        }
    }

    /// <summary>The uid of a predicate hides the other versions from a comparison with a parameter too.</summary>
    [SqlServerTheory]
    [InlineData("uid/value='{0}' and commit_audit/time_committed/value > $p")]
    [InlineData("commit_audit/time_committed/value > $p and uid/value='{0}'")]
    public async Task GivenASupersededCommitTimeInAnUnsupportedSpelling_WhenThePredicateComparesItWithAParameter_ThenOnlyTheChosenVersionDecides(string predicate)
    {
        (string database, Guid _) = await SeedAsync(Hidden.Superseded, Bad.Number);
        string latest = await TestSql.ScalarAsync<string>(database, "SELECT VersionUid FROM dbo.ObjectVersion WHERE TrunkVersion = 2;");
        await TestSql.ExecuteAsync(
            database,
            "UPDATE dbo.ObjectVersion SET AuditJson = JSON_MODIFY(AuditJson, '$.time_committed.value', '2026-01-01T10:00:00+02') WHERE IsLatest = 0;");
        string Aql(string uid) =>
            $"SELECT c/name/value FROM EHR e CONTAINS VERSION v[{string.Format(CultureInfo.InvariantCulture, predicate, uid)}] CONTAINS COMPOSITION c";

        RowsOf(await QueryAsync(database, Aql(latest), InstantParameter())).ShouldHaveSingleItem();
        CompiledAqlQuery compiled = AqlSqlCompiler.Compile(Parse(Aql(latest)), InstantParameter(), Tenant.Value, 0, 10);
        await PlanAsync(database, compiled with { Sql = compiled.Sql + " OPTION (FORCE ORDER, LOOP JOIN, MAXDOP 1)" });

        (await QueryAsync(database, Aql(latest[..^1] + "1"), InstantParameter())).ShouldBeOfType<AqlExecutionResult.NotSupported>();
    }

    /// <summary>One condition over two compositions of the EHR: the version of each must be visible, whichever holds the value.</summary>
    [SqlServerTheory]
    [InlineData("{0} >= 140 OR {1} >= 140")]
    [InlineData("{1} >= 140 OR {0} >= 140")]
    [InlineData("NOT ({0} < 140 AND {1} < 140)")]
    [InlineData("{0} >= 140 AND {1} >= 140")]
    [InlineData("({0} >= 140 OR {1} >= 140) AND {0} < 200")]
    public async Task GivenAHiddenValueInOneOfTwoCompositions_WhenOneConditionReadsBoth_ThenBothVersionsAreChecked(string condition)
    {
        const string From = "CONTAINS (COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure + "]) AND (COMPOSITION d CONTAINS OBSERVATION p[" + BloodPressure + "])";
        string where = string.Format(CultureInfo.InvariantCulture, condition, Magnitude, "p" + Magnitude[1..]);

        // The plan alone can hide a missing version, so look at the guards: one for both, or one each for an AND of independent tests.
        string sql = AqlSqlCompiler.Compile(Parse($"SELECT c/name/value FROM EHR e {From} WHERE {where}"), new Dictionary<string, object?>(), Tenant.Value, 0, 10).Sql;
        MatchCollection guards = Regex.Matches(sql, @"CASE WHEN \w+\.IsQueryable = 1((?: AND (\w+)\.IsLatest = 1)+) THEN");
        guards.SelectMany(g => g.Groups[2].Captures.Select(c => c.Value)).Distinct().Count().ShouldBe(2, sql);
        guards.Count.ShouldBe(condition.Contains("0} >= 140 AND", StringComparison.Ordinal) ? 2 : 1, sql);

        foreach (Hidden hidden in Enum.GetValues<Hidden>())
        {
            (string database, Guid ehrId) = await SeedAsync(hidden, Bad.Number);
            foreach (string ehr in new[] { "EHR e", $"EHR e[ehr_id/value='{ehrId}']" })
            {
                // Every ordered pair of the three visible compositions, a composition with itself included.
                RowsOf(await QueryAsync(database, $"SELECT c/name/value FROM {ehr} {From} WHERE {where}")).Count.ShouldBe(9, $"{hidden}, {ehr}");
            }
        }
    }

    /// <summary>The value is read in a subquery over the repeated events, for which the guard outside it must decide.</summary>
    [SqlServerTheory]
    [InlineData("EXISTS {0} AND {0} >= 140")]
    [InlineData("NOT (EXISTS {0} AND {0} < 140)")]
    [InlineData("NOT ({0} < 140 OR NOT EXISTS {0})")]
    public async Task GivenAHiddenValueReadOnlyInASubquery_WhenQuerying_ThenOnlyVisibleVersionsAreRead(string condition)
    {
        string where = string.Format(CultureInfo.InvariantCulture, condition, Magnitude);
        CompiledAqlQuery compiled = AqlSqlCompiler.Compile(Parse($"SELECT c/name/value {From(null)} WHERE {where}"), new Dictionary<string, object?>(), Tenant.Value, 0, 10);
        compiled.Sql.ShouldContain("EXISTS (SELECT 1 FROM");

        foreach (Hidden hidden in Enum.GetValues<Hidden>())
        {
            (string database, Guid ehrId) = await SeedAsync(hidden, Bad.Number);
            foreach (Guid? scope in new Guid?[] { null, ehrId })
            {
                RowsOf(await QueryAsync(database, $"SELECT c/name/value {From(scope)} WHERE {where}")).Count.ShouldBe(3, $"{hidden}, scope {scope}");
            }
        }
    }

    [SqlServerFact]
    public async Task GivenASupersededBadValue_WhenQueryingVersions_ThenOnlyAQueryOverAllOfThemIsRefused()
    {
        (string database, Guid _) = await SeedAsync(Hidden.Superseded, Bad.Number);
        string Aql(string selector) =>
            $"SELECT c/name/value FROM EHR e CONTAINS VERSION v[{selector}]{Containment}WHERE {Magnitude} >= 140 AND v/commit_audit/time_committed/value > '2000-01-01T00:00:00Z'";

        RowsOf(await QueryAsync(database, Aql("LATEST_VERSION"))).Count.ShouldBe(3);
        (await QueryAsync(database, Aql("ALL_VERSIONS"))).ShouldBeOfType<AqlExecutionResult.NotSupported>();
    }

    /// <summary>The sort key of a whole time reads a column the groups are built by, and is not guarded; the plan decides.</summary>
    [SqlServerTheory]
    [InlineData("SELECT DISTINCT")]
    [InlineData("SELECT DISTINCT TOP 5 BACKWARD")]
    public async Task GivenAHiddenTime_WhenSortingDistinctWholeTimes_ThenOnlyTheVisibleOnesAreRead(string select)
    {
        foreach (Hidden hidden in Enum.GetValues<Hidden>())
        {
            (string database, Guid ehrId) = await SeedAsync(hidden, Bad.DateTime);
            foreach (Guid? scope in new Guid?[] { null, ehrId })
            {
                AqlExecutionResult result = await QueryAsync(database, $"{select} o/{EventPath}/time {From(scope)} ORDER BY o/{EventPath}/time");
                RowsOf(result).ShouldHaveSingleItem($"{hidden}, scope {scope}");
            }
        }
    }

    /// <summary>A predicate that picks versions hides the others, a bad value in them included.</summary>
    [SqlServerFact]
    public async Task GivenASupersededBadValue_WhenQueryingOneVersionByItsUid_ThenOnlyThatVersionDecides()
    {
        (string database, Guid _) = await SeedAsync(Hidden.Superseded, Bad.Number);
        string latest = await TestSql.ScalarAsync<string>(database, "SELECT VersionUid FROM dbo.ObjectVersion WHERE TrunkVersion = 2;");
        string Aql(string uid) => $"SELECT c/name/value FROM EHR e CONTAINS VERSION v[uid/value='{uid}']{Containment}WHERE {Magnitude} >= 140";

        RowsOf(await QueryAsync(database, Aql(latest))).ShouldHaveSingleItem();
        (await QueryAsync(database, Aql(latest[..^1] + "1"))).ShouldBeOfType<AqlExecutionResult.NotSupported>();
    }

    /// <summary>The uid of a predicate hides the other versions from the rest of it, on whichever side it stands.</summary>
    [SqlServerTheory]
    [InlineData("uid/value='{0}' and commit_audit/time_committed/value > '2000-01-01T00:00:00Z'")]
    [InlineData("commit_audit/time_committed/value > '2000-01-01T00:00:00Z' and uid/value='{0}'")]
    public async Task GivenASupersededBadCommitTime_WhenThePredicateAlsoHasAUid_ThenOnlyThatVersionDecides(string predicate)
    {
        (string database, Guid _) = await SeedAsync(Hidden.Superseded, Bad.Number);
        string latest = await TestSql.ScalarAsync<string>(database, "SELECT VersionUid FROM dbo.ObjectVersion WHERE TrunkVersion = 2;");
        await TestSql.ExecuteAsync(
            database,
            "UPDATE dbo.ObjectVersion SET AuditJson = JSON_MODIFY(AuditJson, '$.time_committed.value', '2026-01-01T10:00:00+02') WHERE IsLatest = 0;");
        string Aql(string uid) =>
            $"SELECT c/name/value FROM EHR e CONTAINS VERSION v[{string.Format(CultureInfo.InvariantCulture, predicate, uid)}] CONTAINS COMPOSITION c";

        RowsOf(await QueryAsync(database, Aql(latest))).ShouldHaveSingleItem();
        CompiledAqlQuery compiled = AqlSqlCompiler.Compile(Parse(Aql(latest)), new Dictionary<string, object?>(), Tenant.Value, 0, 10);
        await PlanAsync(database, compiled with { Sql = compiled.Sql + " OPTION (FORCE ORDER, LOOP JOIN, MAXDOP 1)" });

        (await QueryAsync(database, Aql(latest[..^1] + "1"))).ShouldBeOfType<AqlExecutionResult.NotSupported>();
    }

    /// <summary>SQL Server takes no subquery in an aggregate or a grouping key, and the guards of these rows hold one.</summary>
    [SqlServerTheory]
    [InlineData("SELECT MAX(f/name/value), MIN(f/name/value) FROM EHR e CONTAINS FOLDER f", "directory", "directory")]
    [InlineData("SELECT COUNT(DISTINCT f/name/value) FROM EHR e CONTAINS FOLDER f", 1L)]
    [InlineData("SELECT DISTINCT f/name/value FROM EHR e CONTAINS FOLDER f ORDER BY f/name/value", "directory")]
    [InlineData("SELECT f/name/value FROM EHR e CONTAINS FOLDER f ORDER BY f/name/value", "directory")]
    [InlineData("SELECT TOP 1 BACKWARD f/name/value FROM EHR e CONTAINS FOLDER f ORDER BY f/name/value", "directory")]
    [InlineData("SELECT MAX({0}), SUM({0}) FROM EHR e CONTAINS VERSION v[commit_audit/change_type/value='modification']{1}", 150, 150)]
    [InlineData("SELECT COUNT(DISTINCT {0}) FROM EHR e CONTAINS VERSION v[commit_audit/change_type/value='modification']{1}", 1L)]
    [InlineData("SELECT DISTINCT {0} FROM EHR e CONTAINS VERSION v[commit_audit/change_type/value='modification']{1} ORDER BY {0}", 150)]
    public async Task GivenAGuardWithASubquery_WhenAggregatingOrGrouping_ThenTheQueryRuns(string aql, params object[] expected)
    {
        (string database, Guid ehrId) = await SeedAsync(Hidden.Superseded, Bad.Number);
        await new SqlServerOpenEhrStore(_ => database).CommitAsync(
            Tenant, TestWrites.CreateFolder(ehrId, Guid.NewGuid(), TestRm.At(3), "directory"), null, CancellationToken.None);

        AqlExecutionResult result = await QueryAsync(database, string.Format(CultureInfo.InvariantCulture, aql, Magnitude, Containment));

        RowsOf(result).ShouldHaveSingleItem().Select(cell => Convert.ToString(cell, CultureInfo.InvariantCulture)).ShouldBe(expected.Select(e => Convert.ToString(e, CultureInfo.InvariantCulture)));
    }

    /// <summary>Every aggregate, DISTINCT and sort over a value of every kind of variable is SQL that SQL Server accepts.</summary>
    [SqlServerTheory]
    [InlineData("e", "time_created/value", "")]
    [InlineData("e", "ehr_status/uid/value", "")]
    [InlineData("s", "uid/value", " CONTAINS EHR_STATUS s")]
    [InlineData("s", "uid/value", " CONTAINS VERSION v CONTAINS EHR_STATUS s")]
    [InlineData("f", "name/value", " CONTAINS FOLDER f")]
    [InlineData("f", "uid/value", " CONTAINS VERSION v CONTAINS FOLDER f")]
    [InlineData("v", "uid/value", " CONTAINS VERSION v")]
    [InlineData("v", "commit_audit/time_committed/value", " CONTAINS VERSION v[commit_audit/time_committed/value>'2000-01-01T00:00:00Z'] CONTAINS COMPOSITION c")]
    [InlineData("v", "commit_audit/change_type/value", " CONTAINS VERSION v[commit_audit/change_type/value='creation'] CONTAINS COMPOSITION c")]
    [InlineData("x", "uid/value", " CONTAINS VERSIONED_OBJECT x")]
    [InlineData("x", "uid/value", " CONTAINS VERSIONED_OBJECT x CONTAINS VERSION v[ALL_VERSIONS] CONTAINS FOLDER f")]
    [InlineData("c", "name/value", " CONTAINS COMPOSITION c")]
    [InlineData("c", "uid/value", " CONTAINS VERSION v[LATEST_VERSION] CONTAINS COMPOSITION c")]
    [InlineData("o", "data[at0001]/events[at0006]/data[at0003]/items[at0004]/value/magnitude", Containment)]
    public async Task GivenAValueOfAnyVariable_WhenAggregatingGroupingOrSorting_ThenSqlServerRunsTheQuery(string variable, string path, string containment)
    {
        (string database, Guid ehrId) = await SeedAsync(null, Bad.Number);
        await new SqlServerOpenEhrStore(_ => database).CommitAsync(
            Tenant, TestWrites.CreateFolder(ehrId, Guid.NewGuid(), TestRm.At(3), "directory"), null, CancellationToken.None);
        string value = variable + "/" + path;

        foreach (string select in new[] { $"MAX({value})", $"MIN({value})", $"SUM({value})", $"AVG({value})", $"COUNT({value})", $"COUNT(DISTINCT {value})", $"DISTINCT {value}", $"LENGTH({value})", $"DISTINCT LENGTH({value})" })
        {
            bool sumsText = select[0] is 'S' or 'A' && !path.EndsWith("magnitude", StringComparison.Ordinal);
            AqlExecutionResult result = await QueryAsync(database, $"SELECT {select} FROM EHR e{containment}");
            result.ShouldBeOfType(sumsText ? typeof(AqlExecutionResult.NotSupported) : typeof(AqlExecutionResult.Rows), select);
        }

        foreach (string select in new[] { value, "DISTINCT " + value, "TOP 1 BACKWARD " + value, "DISTINCT TOP 1 BACKWARD " + value })
        {
            RowsOf(await QueryAsync(database, $"SELECT {select} FROM EHR e{containment} ORDER BY {value} DESC")).ShouldNotBeEmpty(select);
        }
    }

    /// <summary>A deletion is a version too, so only a query for versions of something leaves it out.</summary>
    [SqlServerTheory]
    [InlineData("", 6L)]
    [InlineData(" CONTAINS COMPOSITION c", 4L)]
    public async Task GivenADeletion_WhenCountingVersionsByCommitTime_ThenItCountsUnlessTheyMustContainSomething(string contents, long expected)
    {
        // Three compositions and the first version of a fourth, its deletion, and the status of the EHR.
        (string database, Guid _) = await SeedAsync(Hidden.Deleted, Bad.Number);
        string aql = $"SELECT COUNT(*) FROM EHR e CONTAINS VERSION v[commit_audit/time_committed/value > '2000-01-01T00:00:00Z']{contents}";

        RowsOf(await QueryAsync(database, aql)).ShouldBe([[expected]]);
    }

    /// <summary>A composition is no EHR_STATUS, so what it holds at the same path cannot refuse a query for the statuses.</summary>
    [SqlServerFact]
    public async Task GivenACompositionWithALongName_WhenSearchingTheNamesOfStatusVersions_ThenItIsNotRead()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, AqlTestData.Composition(new string('n', 4001)));
        const string Aql = "SELECT s/uid/value FROM EHR e CONTAINS VERSION v CONTAINS EHR_STATUS s WHERE CONTAINS('zz', s/name/value) = false";

        RowsOf(await QueryAsync(database, Aql)).ShouldHaveSingleItem();
        CompiledAqlQuery compiled = AqlSqlCompiler.Compile(Parse(Aql), new Dictionary<string, object?>(), Tenant.Value, 0, 10);
        await PlanAsync(database, compiled with { Sql = compiled.Sql + " OPTION (FORCE ORDER, LOOP JOIN, MAXDOP 1)" });
    }

    /// <summary>The audit of a deletion is not one of a version that holds a composition, but a query of the versions alone reads it.</summary>
    [SqlServerFact]
    public async Task GivenABadAuditOfADeletion_WhenQueryingVersions_ThenOnlyAQueryWithoutContentsIsRefused()
    {
        (string database, Guid _) = await SeedAsync(Hidden.Deleted, Bad.Number);
        await TestSql.ExecuteAsync(
            database,
            """
            UPDATE dbo.ObjectVersion
            SET AuditJson = JSON_MODIFY(AuditJson, '$.description', JSON_QUERY(CONCAT(N'{"_type":"DV_TEXT","value":"', REPLICATE(CAST(N'n' AS nvarchar(max)), 4001), N'"}')))
            WHERE DataJson IS NULL;
            """);
        const string Test = "WHERE CONTAINS('visible', v/commit_audit/description/value) = true OR v/commit_audit/change_type/value = 'creation'";

        string contents = $"SELECT c/name/value FROM EHR e CONTAINS VERSION v CONTAINS COMPOSITION c {Test}";
        RowsOf(await QueryAsync(database, contents)).Count.ShouldBe(3);

        // The version before its contents, and the test as early as SQL Server can run it.
        CompiledAqlQuery compiled = AqlSqlCompiler.Compile(Parse(contents), new Dictionary<string, object?>(), Tenant.Value, 0, 10);
        await PlanAsync(database, compiled with { Sql = compiled.Sql + " OPTION (FORCE ORDER, LOOP JOIN, MAXDOP 1)" });

        (await QueryAsync(database, $"SELECT v/uid/value FROM EHR e CONTAINS VERSION v {Test}")).ShouldBeOfType<AqlExecutionResult.NotSupported>();
    }

    /// <summary>
    /// What keeps a refusal behind the visibility of its row must survive optimization: the expression that can refuse
    /// tests it itself or reads a value computed under that test, or the loop join that evaluates the expression skips it
    /// (its pass-through) for a hidden row. All read the version's and the EHR's columns, so none can run below their joins.
    /// </summary>
    [SqlServerTheory]
    [InlineData(Bad.Number)]
    [InlineData(Bad.DateTime)]
    [InlineData(Bad.PartialDate)]
    [InlineData(Bad.ModByZero)]
    [InlineData(Bad.SubstringPosition)]
    [InlineData(Bad.SearchLength)]
    public async Task GivenATestThatCanRefuse_WhenPlanned_ThenItRunsOnlyForVisibleRows(Bad bad)
    {
        (string database, Guid ehrId) = await SeedAsync(Hidden.Superseded, bad);

        foreach (Guid? scope in new Guid?[] { null, ehrId })
        {
            CompiledAqlQuery compiled = AqlSqlCompiler.Compile(
                Parse($"SELECT c/name/value {From(scope)} {Test(bad)}"), new Dictionary<string, object?>(), Tenant.Value, 0, 10);
            await ShouldRefuseOnlyVisibleRowsAsync(database, compiled);
        }
    }

    private static async Task ShouldRefuseOnlyVisibleRowsAsync(string database, CompiledAqlQuery compiled)
    {
        XDocument plan = await PlanAsync(database, compiled);
        XElement[] refusing = [.. plan.Descendants(Plan + "RelOp").Where(o => ScalarsOf(o).Any(s => s.Contains("AQL_UNSUPPORTED", StringComparison.Ordinal)))];

        refusing.ShouldNotBeEmpty();
        refusing.ShouldAllBe(o => IsGuarded(o), compiled.Sql);
    }

    private static bool IsGuarded(XElement refusing) =>
        ScalarsOf(refusing).Where(s => s.Contains("AQL_UNSUPPORTED", StringComparison.Ordinal)).All(s => TestsVisibility(s) || ReadsGuardedValue(refusing, s))
        || refusing.Ancestors(Plan + "NestedLoops").Any(join =>
            join.Elements(Plan + "PassThru").Any(p => p.Descendants(Plan + "ScalarOperator").Any(s => TestsVisibility((string?)s.Attribute("ScalarString") ?? string.Empty)))
            && join.Elements(Plan + "RelOp").Last().DescendantsAndSelf().Contains(refusing));

    private static bool ReadsGuardedValue(XElement refusing, string scalar) =>
        refusing.Document!.Descendants(Plan + "DefinedValue").Any(d =>
            (string?)d.Element(Plan + "ColumnReference")?.Attribute("Column") is { } column
            && scalar.Contains($"[{column}]", StringComparison.Ordinal)
            && TestsVisibility((string?)d.Element(Plan + "ScalarOperator")?.Attribute("ScalarString") ?? string.Empty));

    private static bool TestsVisibility(string scalar) =>
        scalar.Contains("[IsLatest]", StringComparison.Ordinal) && scalar.Contains("[IsQueryable]", StringComparison.Ordinal);

    /// <summary>The expressions of one operator, without those of the operators below it.</summary>
    private static IEnumerable<string> ScalarsOf(XElement relOp) =>
        relOp.Descendants(Plan + "ScalarOperator")
            .Where(s => s.Ancestors(Plan + "RelOp").First() == relOp)
            .Select(s => (string?)s.Attribute("ScalarString") ?? string.Empty);

    private static string From(Guid? ehrId) => (ehrId is { } id ? $"FROM EHR e[ehr_id/value='{id}']" : "FROM EHR e") + Containment;

    /// <summary>A test that every visible composition of <see cref="SeedAsync"/> passes and that refuses the bad one.</summary>
    private static string Test(Bad bad) => bad switch
    {
        Bad.Number => $"WHERE {Magnitude} >= 140",
        Bad.DateTime => $"WHERE o/{EventPath}/time/value >= '2025-01-01T00:00:00Z'",

        // A DV_DATE is refused as a sort key; in WHERE it is just not a date-time.
        Bad.PartialDate => $"ORDER BY {Value}",
        Bad.ModByZero => $"WHERE MOD(151, {Magnitude}) = 1",
        Bad.SubstringPosition => $"WHERE SUBSTRING('text', {Magnitude}) = ''",
        _ => "WHERE CONTAINS('visible', c/name/value) = true",
    };

    private static Composition Bp(string name, string time, double systolic) => Composition(name, BloodPressureObservation((time, systolic, null)));

    private static Composition Composition(string name, Observation observation) => AqlTestData.Composition(name, observation);

    private static Composition Composition(Bad bad, bool isBad) => bad switch
    {
        Bad.PartialDate => Composition("visible", Observation(BloodPressure, Event(Good, ElementOf("at0004", "Item", isBad ? new DvDate { Value = "2026-01-01" } : new DvText { Value = "text" })))),
        _ when !isBad => Bp("visible", Good, 150),
        Bad.Number => Bp("visible", Good, 0.00001),
        Bad.DateTime => Bp("visible", "2026-01-01T10:00:00.12345678Z", 150),
        Bad.ModByZero => Bp("visible", Good, 0),
        Bad.SubstringPosition => Bp("visible", Good, 1.5),
        _ => Bp(new string('n', 4_001), Good, 150),
    };

    /// <summary>A composition with <paramref name="time"/> as the time of its event and as the value of its element.</summary>
    private static Composition Timed(string time) =>
        Composition("visible", Observation(BloodPressure, Event(time, ElementOf("at0004", "Item", new DvDateTime { Value = time }))));

    /// <summary>A composition whose element holds <paramref name="value"/>, in the type that <paramref name="good"/> is written in.</summary>
    private static Composition Holding(string good, string value)
    {
        DataValue stored = good[0] == 'P' ? new DvDuration { Value = value } : good.Contains(':', StringComparison.Ordinal) ? new DvTime { Value = value } : new DvDate { Value = value };
        return Composition("visible", Observation(BloodPressure, Event(Good, ElementOf("at0004", "Item", stored))));
    }

    /// <summary>Queries that compare with $p, and the cells that three compositions holding <paramref name="good"/> give.</summary>
    private static IEnumerable<(string Aql, object?[] Cells)> TemporalQueries(Guid? scope, string good)
    {
        object?[] three = ["visible", "visible", "visible"];
        foreach (string condition in new[]
        {
            $"{Value} > $p", $"NOT {Value} <= $p", $"{Value} matches {{'{good}', $p}}", $"EXISTS {Value} AND {Value} != $p", $"NOT ({Value} < $p OR {Value} = $p)",
        })
        {
            yield return ($"SELECT c/name/value {From(scope)} WHERE {condition}", three);
        }

        string from = $"{From(scope)} WHERE {Value} > $p";
        yield return ($"SELECT c/name/value {from} ORDER BY c/name/value", three);
        yield return ($"SELECT DISTINCT {Value} {from}", [good]);
        yield return ($"SELECT COUNT(DISTINCT {Value}) {from}", [1L]);
    }

    private static Dictionary<string, object?> InstantParameter() => new() { ["p"] = "2000-01-01T12:00:00+02:00" };

    /// <summary>Queries with an operand that compares by instant, and the cells that three compositions of <see cref="Early"/> give.</summary>
    private static IEnumerable<(string Aql, object?[] Cells)> InstantQueries(Guid? scope)
    {
        object?[] three = ["visible", "visible", "visible"];
        foreach (string condition in InstantConditions)
        {
            yield return ($"SELECT c/name/value {From(scope)} WHERE {condition}", three);
        }

        string from = $"{From(scope)} WHERE {Time} > $p";
        yield return ($"SELECT c/name/value {from} ORDER BY {Time} DESC", three);
        yield return ($"SELECT DISTINCT c/name/value {from}", ["visible"]);
        yield return ($"SELECT COUNT(*) {from}", [3L]);
        yield return ($"SELECT MAX({Time}) {from}", [Early]);
        yield return ($"SELECT LENGTH({Time}) {from}", [20m, 20m, 20m]);
    }

    /// <summary>One EHR with three visible compositions, and one bad value hidden as <paramref name="hidden"/> says.</summary>
    private Task<(string Database, Guid EhrId)> SeedAsync(Hidden? hidden, Bad bad) =>
        SeedAsync(hidden, Composition(bad, isBad: false), Composition(bad, isBad: true));

    private async Task<(string Database, Guid EhrId)> SeedAsync(Hidden? hidden, Composition good, Composition bad)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        Guid ehrId = await NewEhrWithAsync(store, Tenant, [.. Enumerable.Range(0, hidden == Hidden.Superseded ? 2 : 3).Select(_ => good)]);
        var hiddenUid = Guid.NewGuid();
        switch (hidden)
        {
            case Hidden.Superseded:
                await CommitAsync(store, Tenant, ehrId, hiddenUid, bad);
                await CommitAsync(store, Tenant, ehrId, hiddenUid, good, trunk: 2);
                break;
            case Hidden.Deleted:
                await CommitAsync(store, Tenant, ehrId, hiddenUid, bad);
                await store.CommitAsync(Tenant, TestWrites.DeleteComposition(ehrId, hiddenUid, 2, TestRm.At(2)), null, CancellationToken.None);
                break;
            case Hidden.NotQueryable:
                var closed = Guid.NewGuid();
                await NewEhrAsync(store, Tenant, closed, isQueryable: false);
                await CommitAsync(store, Tenant, closed, hiddenUid, bad);
                break;
        }

        return (database, ehrId);
    }

    private static Task<Guid> HiddenEhrAsync(string database) =>
        TestSql.ScalarAsync<Guid>(database, "SELECT EhrId FROM dbo.Ehr WHERE IsQueryable = 0;");

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Only compiler-generated parameterized SQL.")]
    private static async Task<XDocument> PlanAsync(string database, CompiledAqlQuery compiled)
    {
        await using var connection = new SqlConnection(database);
        await connection.OpenAsync();
        await using (var on = new SqlCommand("SET STATISTICS XML ON;", connection))
        {
            await on.ExecuteNonQueryAsync();
        }

        await using SqlCommand command = connection.CreateCommand();
        command.CommandText = compiled.Sql;
        command.Parameters.AddRange([.. compiled.Parameters]);
        await using SqlDataReader reader = await command.ExecuteReaderAsync();
        do
        {
            while (await reader.ReadAsync())
            {
                if (reader.GetName(0).Contains("Showplan", StringComparison.Ordinal))
                {
                    return XDocument.Parse(reader.GetString(0));
                }
            }
        }
        while (await reader.NextResultAsync());

        throw new InvalidOperationException("The statement returned no plan.");
    }
}
