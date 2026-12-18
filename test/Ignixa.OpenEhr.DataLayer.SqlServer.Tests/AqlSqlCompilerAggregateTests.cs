// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Aql.Ast;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Each aggregate function is lowered through an explicit mapping to its own SQL aggregates (M1-F8): SUM and AVG
/// never fall through to MIN or MAX, and no function is emitted under another's name.
/// </summary>
public sealed partial class AqlSqlCompilerAggregateTests
{
    private static readonly Dictionary<AqlAggregateFunction, (string Aql, AqlProjectionKind Kind, string Name, string[] SqlAggregates)> Expected = new()
    {
        [AqlAggregateFunction.Count] = ("COUNT", AqlProjectionKind.Count, "COUNT", ["COUNT_BIG"]),
        [AqlAggregateFunction.Min] = ("MIN", AqlProjectionKind.MinMax, "MIN", ["COUNT_BIG", "MIN"]),
        [AqlAggregateFunction.Max] = ("MAX", AqlProjectionKind.MinMax, "MAX", ["COUNT_BIG", "MAX"]),
        [AqlAggregateFunction.Sum] = ("SUM", AqlProjectionKind.Sum, "SUM", ["COUNT_BIG", "SUM"]),

        // AVG is the exact quotient of SUM by the count of numbers, taken by the materializer; SQL AVG would round.
        [AqlAggregateFunction.Avg] = ("AVG", AqlProjectionKind.Average, "AVG", ["COUNT_BIG", "SUM"]),
    };

    public static TheoryData<AqlAggregateFunction> Functions => [.. Enum.GetValues<AqlAggregateFunction>()];

    [Theory]
    [MemberData(nameof(Functions))]
    public void GivenEachAggregateFunction_WhenCompiling_ThenItEmitsExactlyItsOwnSqlAggregatesAndProjection(AqlAggregateFunction function)
    {
        Expected.ShouldContainKey(function, $"Aggregate {function} has no expected SQL lowering; add one before admitting it.");
        (string aql, AqlProjectionKind kind, string name, string[] sqlAggregates) = Expected[function];
        AqlQuery query = Parse($"SELECT {aql}(c/name/value) FROM EHR e CONTAINS COMPOSITION c");
        ((AqlAggregate)query.Select.Columns[0].Expression).Function.ShouldBe(function);

        CompiledAqlQuery compiled = AqlSqlCompiler.Compile(query, new Dictionary<string, object?>(), tenantId: 1, skip: 0, take: 100);

        compiled.Projections.ShouldBe([new AqlProjection(kind, name)]);
        SqlAggregateNames(compiled.Sql).ShouldBe(sqlAggregates);
    }

    [Fact]
    public void GivenSumAndAverage_WhenCompiling_ThenEachReadsTheIntegerAndFractionSumsTheNumberCountAndTheOtherCount()
    {
        AqlQuery query = Parse("SELECT SUM(c/name/value), AVG(c/name/value) FROM EHR e CONTAINS COMPOSITION c");

        CompiledAqlQuery compiled = AqlSqlCompiler.Compile(query, new Dictionary<string, object?>(), tenantId: 1, skip: 0, take: 100);

        // Per function: SUM of the truncated integer parts as decimal(38,0), SUM of the fractions as decimal(38,18),
        // which cannot overflow for fewer than 1e18 rows, then the counts of numbers and of other values.
        Regex.Matches(compiled.Sql, @"SUM\(CONVERT\(decimal\(38, 0\), ROUND\(").Count.ShouldBe(2);
        Regex.Matches(compiled.Sql, @"SUM\(CONVERT\(decimal\(38, 18\), ").Count.ShouldBe(2);
        Regex.Matches(compiled.Sql, @"\bCOUNT_BIG\(").Count.ShouldBe(4);
        compiled.Sql.ShouldNotContain("AVG(");
        compiled.Sql.ShouldNotContain("decimal(38, 18)) / ");
    }

    private static string[] SqlAggregateNames(string sql) =>
        [.. SqlAggregate().Matches(sql).Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal)];

    [GeneratedRegex(@"\b(MIN|MAX|SUM|AVG|COUNT|COUNT_BIG|STDEV|VAR)\(")]
    private static partial Regex SqlAggregate();
}
