// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Aql.Ast;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// The visibility guard goes around SQL that holds the marker of <see cref="AqlUnsupportedValue"/>, so SQL that can fail
/// on a stored value must hold it, also when SQL Server raises the error itself: a bad conversion, an overflow, a
/// division by zero or a negative length. These tests read the SQL of one feature at a time and fail for a construct
/// that nobody has reviewed. Give new SQL that can fail an <see cref="AqlUnsupportedValue.Raise"/> branch for the values
/// it cannot take; add it to a list here only when no stored value can make it fail.
/// </summary>
public sealed partial class AqlSqlCompilerRaisingSqlTests
{
    private const string Pair = "FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure + "]";

    private static readonly string Number = "o/" + ItemPath("at0004") + "/value/magnitude";
    private static readonly string Any = "o/" + ItemPath("at0004") + "/value/value";

    /// <summary>Functions and keywords before a parenthesis that no argument can make fail.</summary>
    private static readonly HashSet<string> Total = new(StringComparer.OrdinalIgnoreCase)
    {
        "AND", "APPLY", "AS", "BY", "ELSE", "EXISTS", "FROM", "IN", "NOT", "ON", "OR", "OVER", "SELECT", "THEN", "TOP", "VALUES", "WHEN", "WHERE", "CASE",
        "CHARINDEX", "COALESCE", "CONCAT", "COUNT", "COUNT_BIG", "DATALENGTH", "DATEPART", "ISNULL", "LEN", "LOWER", "LTRIM", "MAX", "MIN", "NULLIF",
        "PATINDEX", "REPLACE", "REVERSE", "RIGHT", "ROW_NUMBER", "RTRIM", "STUFF", "TRY_CONVERT", "UPPER",

        // Of constants, and of an instant.
        "NCHAR", "YEAR",

        // Their paths are constant and lax, and the store holds only well-formed documents.
        "JSON_QUERY", "JSON_VALUE", "OPENJSON",

        // The length in a type name.
        "nvarchar", "varchar", "decimal", "datetime2", "datetimeoffset",
    };

    /// <summary>Functions and operators that some argument makes fail.</summary>
    private static readonly HashSet<string> CanFail = new(StringComparer.OrdinalIgnoreCase)
    {
        "ABS", "CAST", "CEILING", "CONVERT", "DATEADD", "FLOOR", "LEFT", "ROUND", "SUBSTRING", "SUM", "SWITCHOFFSET", "%", "/", "*",
    };

    /// <summary>One feature per query. Every aggregate and function is here; <see cref="GivenEveryAggregateAndFunction_WhenListed_ThenEachHasACase"/>.</summary>
    public static TheoryData<string> Queries =>
    [
        $"SELECT o {Pair}",
        $"SELECT {Number} {Pair}",
        $"SELECT DISTINCT {Number} {Pair}",
        $"SELECT DISTINCT c/name/value {Pair}",
        $"SELECT e/ehr_id/value, e/time_created/value, e/ehr_status/subject/external_ref/id/value {Pair}",
        "SELECT v/uid/value, v/commit_audit/time_committed/value, v/contribution/id/value, c/uid/value FROM EHR e CONTAINS VERSION v CONTAINS COMPOSITION c",
        "SELECT v/uid/value FROM EHR e CONTAINS VERSIONED_OBJECT v",
        "SELECT c/uid/value FROM EHR e CONTAINS VERSION v[commit_audit/time_committed/value > '2025-01-01T00:00:00Z'] CONTAINS COMPOSITION c",
        "SELECT c/uid/value FROM EHR e CONTAINS VERSION v[uid/value = 'x::y::2'] CONTAINS COMPOSITION c",
        "SELECT c/uid/value FROM EHR e CONTAINS VERSION v[commit_audit/change_type/value = 'creation'] CONTAINS COMPOSITION c",
        $"SELECT DISTINCT o/{EventPath}/time {Pair} ORDER BY o/{EventPath}/time",
        $"SELECT f/name/value FROM EHR e CONTAINS FOLDER f",
        "SELECT s/uid/value FROM EHR e CONTAINS EHR_STATUS s",
        .. Enum.GetValues<AqlAggregateFunction>().Select(f => $"SELECT {f.ToString().ToUpperInvariant()}({Number}) {Pair}"),
        $"SELECT COUNT(*) {Pair}",
        $"SELECT COUNT(DISTINCT {Number}) {Pair}",
        $"SELECT MAX({Any}), MIN(c/context/start_time/value) {Pair}",
        .. new[] { Number, Any, "c/name/value", "c/context/start_time/value", "e/time_created/value", "c/uid/value" }
            .SelectMany(p => new[] { $"SELECT c/uid/value {Pair} ORDER BY {p}", $"SELECT TOP 2 BACKWARD c/uid/value {Pair} ORDER BY {p}", $"SELECT DISTINCT {p} {Pair} ORDER BY {p}" }),
        .. new[]
        {
            $"{Number} >= 140", $"{Number} != 1.5", $"{Any} >= 'x'", $"{Any} = 'x'", $"{Any} >= '2025-01-01T00:00:00Z'",
            $"{Any} = true", "e/time_created/value > '2025-01-01T00:00:00Z'", $"{Any} LIKE 'a*'", $"{Number} matches {{1, 2.5}}", $"{Any} matches {{'a', 'b'}}",
            $"EXISTS {Any}", $"NOT EXISTS {Any}", "c/uid/value = 'x'", "e/ehr_id/value != 'x'",
            $"{Any} = '20260101T100000,5+02'", $"{Any} matches {{'a', '2025-01-01T00:00:00Z'}}", $"{Any} != NOW()", $"NOW() > {Any}",
            $"{Any} > '2026-01-01'", $"NOT {Any} <= '10:00:00'", $"{Any} = 'PT1H'", $"{Any} matches {{'P1D', '2026', '10:00Z'}}",
            "c/context/start_time/value <= CURRENT_DATE_TIME()", "c/name/value != NOW()",
        }.Select(w => $"SELECT c/uid/value {Pair} WHERE {w}"),
        .. Calls.SelectMany(c => new[] { $"SELECT {c.Sql} {Pair}", $"SELECT c/uid/value {Pair} WHERE {c.Sql} = {c.Other}" }),
    ];

    private static IReadOnlyList<(AqlFunction Function, string Sql, string Other)> Calls =>
    [
        (AqlFunction.Length, "LENGTH(c/name/value)", "1"),
        (AqlFunction.Contains, "CONTAINS('a', c/name/value)", "true"),
        (AqlFunction.Position, "POSITION('a', c/name/value)", "1"),
        (AqlFunction.Substring, $"SUBSTRING(c/name/value, {Number})", "'a'"),
        (AqlFunction.Substring, $"SUBSTRING(c/name/value, {Number}, {Number})", "'a'"),
        (AqlFunction.Concat, "CONCAT(c/name/value, 'a')", "'a'"),
        (AqlFunction.ConcatWs, "CONCAT_WS(',', c/name/value, 'a')", "'a'"),
        (AqlFunction.Abs, $"ABS({Number})", "1"),
        (AqlFunction.Mod, $"MOD({Number}, {Number})", "1"),
        (AqlFunction.Ceil, $"CEIL({Number})", "1"),
        (AqlFunction.Floor, $"FLOOR({Number})", "1"),
        (AqlFunction.Round, $"ROUND({Number}, 2)", "1"),
        (AqlFunction.Round, $"ROUND({Number}, -30)", "1"),
    ];

    [Fact]
    public void GivenEveryAggregateAndFunction_WhenListed_ThenEachHasACase() =>
        Enum.GetValues<AqlFunction>().Except(Calls.Select(c => c.Function)).ShouldBe(
        [
            // They read no stored value, or are refused when compiled.
            AqlFunction.CurrentDate, AqlFunction.CurrentTime, AqlFunction.CurrentDateTime, AqlFunction.Now, AqlFunction.CurrentTimezone, AqlFunction.Terminology,
        ]);

    [Theory]
    [MemberData(nameof(Queries))]
    public void GivenSqlThatCanFailOnAStoredValue_WhenCompiled_ThenItHoldsTheMarkerThatGuardsIt(string aql)
    {
        CompiledAqlQuery compiled = AqlSqlCompiler.Compile(
            Parse(aql), new Dictionary<string, object?>(), tenantId: 7, skip: 0, take: 10, jsonOnly: true, options: null, CancellationToken.None);
        bool isGuarded = AqlUnsupportedValue.CanRaise(compiled.Sql);
        string sql = Literal().Replace(compiled.Sql, "''");

        string[] called = [.. Call().Matches(sql).Select(m => m.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase)];
        called.Where(name => !Total.Contains(name) && !CanFail.Contains(name)).ShouldBeEmpty("Nobody has reviewed whether this SQL can fail.");

        string[] failing = [.. Call().Matches(CannotFail().Replace(sql, "TOTAL")).Select(m => m.Groups[1].Value)
            .Concat(Operator().Matches(sql).Select(m => m.Value.Trim())).Where(CanFail.Contains).Distinct()];
        if (failing.Length > 0)
        {
            isGuarded.ShouldBeTrue($"{string.Join(", ", failing)} can fail without the marker in: {compiled.Sql}");
        }

        if (isGuarded && !compiled.Sql.Contains(".IsQueryable = 1", StringComparison.Ordinal))
        {
            // The keys of a DISTINCT sort may refuse outside its groups: they read what the groups aggregate, which SQL
            // Server cannot compute before the joins and the WHERE inside. The key of a whole value reads a column they
            // group by instead, which only the plan computes after them (F256).
            Match groups = Groups().Match(compiled.Sql);
            groups.Success.ShouldBeTrue($"Nothing guards the marker in: {compiled.Sql}");
            AqlUnsupportedValue.CanRaise(groups.Value).ShouldBeFalse();
        }
    }

    /// <summary>The plan alone can keep these rows out, so look at the guard: it repeats what chooses the version.</summary>
    [Theory]
    [InlineData("FOLDER f WHERE CONTAINS('a', f/name/value) = true", @"(\w+)\.IsLatest = 1 AND \1\.DataJson IS NOT NULL AND EXISTS ")]
    [InlineData("VERSION v CONTAINS EHR_STATUS s WHERE CONTAINS('a', s/name/value) = true", @"\w+\.IsLatest = 1 AND (\w+)\.ObjectUid = \w+\.EhrStatusUid AND \1\.DataJson IS NOT NULL THEN")]
    [InlineData("VERSION v[uid/value='x::y::2'] CONTAINS COMPOSITION c WHERE CONTAINS('a', c/name/value) = true", @"\(CASE WHEN CASE WHEN \w+\.VersionUid IS NOT NULL")]
    [InlineData("VERSION v CONTAINS COMPOSITION c WHERE CONTAINS('a', v/commit_audit/description/value) = true", @"(\w+)\.IsLatest = 1 AND \1\.DataJson IS NOT NULL THEN")]
    [InlineData("VERSION v[commit_audit/time_committed/value > '2025-01-01T00:00:00Z'] CONTAINS COMPOSITION c", @"[^@]*@tenantId[^@]*\.DataJson IS NOT NULL THEN")]
    [InlineData("VERSIONED_OBJECT x[uid/value='y'] CONTAINS VERSION v[LATEST_VERSION] CONTAINS COMPOSITION c WHERE CONTAINS('a', c/name/value) = true", @"[^@]*\.ObjectUid[^@]*@p\d+.*\w+\.IsLatest = 1 THEN")]
    public void GivenAVersionOrFolder_WhenItsValueCanRefuse_ThenTheGuardTestsItsRow(string from, string test)
    {
        string sql = Sql($"SELECT e/ehr_id/value FROM EHR e CONTAINS {from}");

        Regex.IsMatch(sql, @"CASE WHEN \w+\.IsQueryable = 1 AND " + test).ShouldBeTrue(sql);
    }

    [Theory]
    [InlineData("uid/value='x::y::2' and commit_audit/time_committed/value > '2025-01-01T00:00:00Z'")]
    [InlineData("commit_audit/time_committed/value > '2025-01-01T00:00:00Z' and uid/value='x::y::2'")]
    public void GivenAVersionPredicateWithAUid_WhenCompiled_ThenTheGuardOfItsOtherTestsHoldsTheUidInAnyOrder(string predicate)
    {
        string sql = Sql($"SELECT c/uid/value FROM EHR e CONTAINS VERSION v[{predicate}] CONTAINS COMPOSITION c");

        const string Uid = @"\(CASE WHEN CASE WHEN \1\.VersionUid IS NOT NULL THEN 1 END = 1 AND [^()]+\([^()]+\) = DATALENGTH\(@p\d+\) THEN 1 ELSE 0 END = 1\)";
        Regex.IsMatch(sql, @"\(CASE WHEN \w+\.IsQueryable = 1 AND (\w+)\.TenantId = @tenantId AND \1\.EhrId = \w+\.EhrId AND " + Uid + @" AND \1\.DataJson IS NOT NULL THEN").ShouldBeTrue(sql);
    }

    /// <summary>A guard repeats what makes a row visible, never another guarded test, so n uses take n times the SQL of one.</summary>
    [Theory]
    [InlineData("SELECT c/uid/value FROM EHR e CONTAINS VERSION v[{0}] CONTAINS COMPOSITION c", "commit_audit/time_committed/value > '2025-01-01T00:00:00Z'", " and ")]
    [InlineData("SELECT c/uid/value FROM EHR e CONTAINS VERSION v[uid/value='x::y::2' and {0}] CONTAINS COMPOSITION c", "commit_audit/time_committed/value > '2025-01-01T00:00:00Z'", " and ")]
    [InlineData("SELECT c/uid/value FROM EHR e CONTAINS VERSION v[commit_audit/time_committed/value > '2025-01-01T00:00:00Z'] CONTAINS COMPOSITION c WHERE {0}", "c/context/start_time/value > '2025-01-01T00:00:00Z'", " AND ")]
    [InlineData("SELECT c/uid/value FROM EHR e CONTAINS COMPOSITION c WHERE {0}", "NOT c/context/start_time/value > '2025-01-01T00:00:00Z'", " OR ")]
    [InlineData("SELECT c/uid/value FROM EHR e CONTAINS COMPOSITION c WHERE {0}", "c/context/start_time/value > '2025-01-01T00:00:00Z'", " AND ")]
    [InlineData("SELECT c/uid/value FROM EHR e CONTAINS COMPOSITION c CONTAINS INTERVAL_EVENT i WHERE {0}", "i/width/value > 'PT1H'", " AND ")]
    [InlineData("SELECT c/uid/value FROM EHR e CONTAINS COMPOSITION c CONTAINS ELEMENT i WHERE {0}", "NOT i/value/value > '2026-01-01'", " OR ")]
    [InlineData("SELECT c/uid/value FROM EHR e CONTAINS COMPOSITION c CONTAINS ELEMENT i WHERE {0}", "i/value/value != '10:00:00'", " OR ")]
    [InlineData("SELECT {0} FROM EHR e CONTAINS FOLDER f", "CONTAINS('a', f/name/value)", ", ")]
    [InlineData("SELECT {0} FROM EHR e CONTAINS FOLDER f", "MAX(f/name/value)", ", ")]
    public void GivenManyTestsThatCanRefuse_WhenCompiled_ThenTheSqlGrowsLinearly(string aql, string test, string separator)
    {
        string Query(int count) => string.Format(CultureInfo.InvariantCulture, aql, string.Join(separator, Enumerable.Repeat(test, count)));

        // A test that nothing guards says nothing about the guards.
        AqlUnsupportedValue.CanRaise(Sql(Query(1))).ShouldBeTrue();

        // Few enough that SQL which doubles with each test still fits in memory and fails here.
        Sql(Query(8)).Length.ShouldBeLessThan(2 * Sql(Query(4)).Length + 100);
    }

    /// <summary>The comparisons of a VERSION predicate are long, so no guard outside the predicate holds a copy of them.</summary>
    [Theory]
    [InlineData("commit_audit/time_committed/value > '2025-01-01T00:00:00Z'")]
    [InlineData("commit_audit/change_type/value = 'creation'")]
    public void GivenAVersionPredicate_WhenManyConditionsAreGuarded_ThenNoneRepeatsIt(string comparison)
    {
        // Without the numbers of aliases and parameters, which get longer.
        int Length(int comparisons, int conditions) => Regex.Replace(Sql(
            $"SELECT c/uid/value FROM EHR e CONTAINS VERSION v[{string.Join(" and ", Enumerable.Repeat(comparison, comparisons))}] CONTAINS COMPOSITION c "
            + $"WHERE {string.Join(" AND ", Enumerable.Repeat("c/context/start_time/value > '2025-01-01T00:00:00Z'", conditions))} ORDER BY c/name/value"), @"\d+", string.Empty).Length;

        (Length(4, 8) - Length(1, 8)).ShouldBe(Length(4, 1) - Length(1, 1));
    }

    [Fact]
    public void GivenManySortKeysThatCanRefuse_WhenCompiled_ThenTheSqlGrowsLinearly()
    {
        string[] keys =
        [
            "c/name/value", "c/uid/value", "v/uid/value", "v/commit_audit/time_committed/value", "v/commit_audit/change_type/value",
            "v/commit_audit/description/value", "e/time_created/value", "e/ehr_status/uid/value",
        ];
        static string Query(string orderBy) => $"SELECT c/uid/value FROM EHR e CONTAINS VERSION v CONTAINS COMPOSITION c ORDER BY {orderBy}";

        Sql(Query(string.Join(", ", keys))).Length.ShouldBeLessThan(keys.Sum(key => Sql(Query(key)).Length));
    }

    private static string Sql(string aql) =>
        AqlSqlCompiler.Compile(Parse(aql), new Dictionary<string, object?>(), tenantId: 7, skip: 0, take: 10).Sql;

    [GeneratedRegex("N?'(?:[^']|'')*'")]
    private static partial Regex Literal();

    // Not the names of columns: AS x(a, b).
    [GeneratedRegex(@"(?<!\bAS )\b([A-Za-z_][A-Za-z_0-9]*)\s*\(")]
    private static partial Regex Call();

    // Not COUNT(*) or SELECT *.
    [GeneratedRegex(@" % | / |(?<=[\w)]) \* ")]
    private static partial Regex Operator();

    [GeneratedRegex(@"FROM \(SELECT .* GROUP BY .*\) AS d\b", RegexOptions.Singleline)]
    private static partial Regex Groups();

    /// <summary>A GUID, a stored server time, a text argument or a number as text that has room for it, a length as a decimal, and a missing value.</summary>
    [GeneratedRegex(@"CONVERT\(nvarchar\(36\), \w+\.\w+\)|CONVERT\(nvarchar\(19\), \w+\.\w+, 126\)|CONVERT\(nvarchar\(3\), DATEPART\(millisecond, \w+\.\w+\)\)|CONVERT\(nvarchar\(max\), \w+\.x\d+\)|CONVERT\(nvarchar\(48\), \w+\.e\)|CONVERT\(decimal\(38, 18\), LEN\(\(|CAST\(NULL AS nvarchar\(50\)\)")]
    private static partial Regex CannotFail();
}
