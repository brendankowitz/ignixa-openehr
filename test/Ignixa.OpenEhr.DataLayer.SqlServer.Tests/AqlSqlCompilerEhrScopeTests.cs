// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// A root <c>EHR[ehr_id/value = ...]</c> binds the id once as a <c>uniqueidentifier</c>, and every Node, ObjectVersion
/// and VersionedObject row source restates it as its own <c>EhrId</c> equality, so each source can seek the
/// <c>(TenantId, EhrId, ...)</c> keys of its index without the optimizer having to carry the id across joins, optional
/// chains and <c>EXISTS</c>. The scope only adds predicates: an optional chain's is inside its <c>ON</c>, every existing
/// predicate stays, and the unscoped and malformed-id statements are unchanged.
/// </summary>
public sealed partial class AqlSqlCompilerEhrScopeTests
{
    private static readonly Guid EhrId = Guid.Parse("6f1f6a51-2a43-4d0e-9a39-1b2c3d4e5f60");
    private static readonly Guid OtherEhrId = Guid.Parse("0c9e2b7d-8a14-4f3e-b2d1-7e6f5a4b3c21");

    [Theory]
    [MemberData(nameof(EhrScopedAqlCases.Names), MemberType = typeof(EhrScopedAqlCases))]
    public void GivenAnEhrScopedRoot_WhenCompiling_ThenEveryNodeAndVersionSourceSeeksTheBoundEhrId(string name)
    {
        CompiledAqlQuery compiled = Compile(EhrScopedAqlCases.Get(name).Scoped, EhrId.ToString("D"));
        string ehr = EhrParameter(compiled);
        string sql = compiled.Sql;

        Regex.IsMatch(sql, $@"\b{RootAlias(sql)}\.EhrId = {ehr}(?![0-9])").ShouldBeTrue("the root EHR keeps its own predicate");
        string[] sources = Sources(sql);
        sources.ShouldNotBeEmpty();
        foreach (string alias in sources)
        {
            Regex.IsMatch(sql, $@"\b{alias}\.EhrId = {ehr}(?![0-9])").ShouldBeTrue($"source {alias} does not seek the bound EHR id:{Environment.NewLine}{sql}");
        }

        // A missing optional child is a null, not a filter: its seek must narrow only the join, so it is in the ON.
        int leftJoins = Regex.Matches(sql, @"\bLEFT JOIN ").Count;
        Regex.Matches(sql, $@"\bLEFT JOIN dbo\.Node AS (\w+) ON \1\.TenantId = @tenantId AND \1\.EhrId = {ehr} AND ").Count
            .ShouldBe(leftJoins, sql);
    }

    [Theory]
    [MemberData(nameof(EhrScopedAqlCases.Names), MemberType = typeof(EhrScopedAqlCases))]
    public void GivenAnEhrScopedRoot_WhenCompiling_ThenTheStatementIsTheUnscopedOnePlusOnlyTheEhrSeeks(string name)
    {
        EhrScopedAqlCase query = EhrScopedAqlCases.Get(name);
        CompiledAqlQuery scoped = Compile(query.Scoped, EhrId.ToString("D"));
        CompiledAqlQuery unscoped = Compile(query.Unscoped, EhrId.ToString("D"));
        string ehr = EhrParameter(scoped);

        Unscope(WithoutSerialHint(scoped.Sql, query), ehr).ShouldBe(unscoped.Sql);
        Describe(scoped.Parameters.Where(p => p.ParameterName != ehr), ehr).ShouldBe(Describe(unscoped.Parameters, ehr: null));
    }

    [Theory]
    [MemberData(nameof(EhrScopedAqlCases.Names), MemberType = typeof(EhrScopedAqlCases))]
    public void GivenAnEhrIdThatIsNotAGuid_WhenCompiling_ThenTheStatementIsTheUnscopedOneMatchingNothing(string name)
    {
        EhrScopedAqlCase query = EhrScopedAqlCases.Get(name);
        CompiledAqlQuery malformed = Compile(query.Scoped, "not-a-guid");
        CompiledAqlQuery unscoped = Compile(query.Unscoped, "not-a-guid");
        string root = RootAlias(unscoped.Sql);

        malformed.Parameters.ShouldNotContain(p => p.SqlDbType == SqlDbType.UniqueIdentifier);
        malformed.Sql.ShouldBe(Regex.Replace(unscoped.Sql, $@"\b{root}\.TenantId = @tenantId\b", m => m.Value + " AND 1 = 0"));
        Describe(malformed.Parameters, ehr: null).ShouldBe(Describe(unscoped.Parameters, ehr: null));
    }

    [Theory]
    [MemberData(nameof(EhrScopedAqlCases.Names), MemberType = typeof(EhrScopedAqlCases))]
    public void GivenDifferentEhrIdsOrALiteral_WhenCompiling_ThenTheStatementTextIsIdenticalSoThePlanIsReused(string name)
    {
        string scoped = EhrScopedAqlCases.Get(name).Scoped;
        string literal = scoped.Replace("$ehrId", "'" + EhrId.ToString("D").ToUpperInvariant() + "'", StringComparison.Ordinal);

        string first = Compile(scoped, EhrId.ToString("D")).Sql;

        Compile(scoped, OtherEhrId).Sql.ShouldBe(first);
        Compile(literal, OtherEhrId).Sql.ShouldBe(first);
    }

    [Theory]
    [MemberData(nameof(EhrScopedAqlCases.SerialNames), MemberType = typeof(EhrScopedAqlCases))]
    public void GivenAnOrdinaryScopedSelection_WhenCompiling_ThenTheStatementEndsInOneSerialHintWhateverTheIdOrItsForm(string name)
    {
        string scoped = EhrScopedAqlCases.Get(name).Scoped;
        string literal = scoped.Replace("$ehrId", "'" + EhrId.ToString("D") + "'", StringComparison.Ordinal);
        string upper = scoped.Replace("$ehrId", "'" + OtherEhrId.ToString("D").ToUpperInvariant() + "'", StringComparison.Ordinal);

        string first = Compile(scoped, EhrId.ToString("D")).Sql;

        first.ShouldEndWith(SerialHint);
        Regex.Matches(first, "OPTION").Count.ShouldBe(1, first);
        Compile(scoped, OtherEhrId).Sql.ShouldBe(first);
        Compile(literal, OtherEhrId).Sql.ShouldBe(first);
        Compile(upper, EhrId).Sql.ShouldBe(first);
    }

    [Theory]
    [MemberData(nameof(EhrScopedAqlCases.ParallelNames), MemberType = typeof(EhrScopedAqlCases))]
    public void GivenAnAggregateDistinctOrHistoryShape_WhenCompiling_ThenTheStatementCarriesNoHint(string name)
    {
        Compile(EhrScopedAqlCases.Get(name).Scoped, EhrId.ToString("D")).Sql.ShouldNotContain("OPTION");
    }

    [Theory]
    [MemberData(nameof(EhrScopedAqlCases.SerialNames), MemberType = typeof(EhrScopedAqlCases))]
    public void GivenAnEhrIdThatIsNotAGuid_WhenCompiling_ThenTheStatementCarriesNoHint(string name)
    {
        Compile(EhrScopedAqlCases.Get(name).Scoped, "not-a-guid").Sql.ShouldNotContain("OPTION");
    }

    [Theory]
    [MemberData(nameof(EhrScopedAqlCases.SerialNames), MemberType = typeof(EhrScopedAqlCases))]
    public void GivenThePopulationOrAWhereOnlyEhrId_WhenCompiling_ThenTheStatementCarriesNoHint(string name)
    {
        EhrScopedAqlCase query = EhrScopedAqlCases.Get(name);

        Compile(query.Unscoped, EhrId.ToString("D")).Sql.ShouldNotContain("OPTION");
        Compile(query.FilteredInWhere, EhrId.ToString("D")).Sql.ShouldNotContain("OPTION");
    }

    [Theory]
    [InlineData("SELECT e/ehr_id/value FROM EHR e[ehr_id/value = $ehrId]")]
    [InlineData("SELECT e/ehr_id/value FROM EHR e[ehr_id/value = $ehrId] CONTAINS EHR_STATUS s")]
    [InlineData("SELECT s/subject/external_ref/id/value FROM EHR e[ehr_id/value = $ehrId] CONTAINS EHR_STATUS s")]
    public void GivenAMetadataOnlyScopedQuery_WhenCompiling_ThenTheStatementCarriesNoHint(string aql)
    {
        string sql = Compile(aql, EhrId.ToString("D")).Sql;

        sql.ShouldContain("EhrId = @p");
        sql.ShouldNotContain("OPTION");
    }

    [Theory]
    [InlineData("SELECT TOP 3 BACKWARD c/name/value FROM EHR e[ehr_id/value = $ehrId] CONTAINS COMPOSITION c ORDER BY c/name/value")]
    [InlineData("SELECT v/uid/value FROM EHR e[ehr_id/value = $ehrId] CONTAINS VERSION v[ALL_VERSIONS]")]
    [InlineData("SELECT c/name/value FROM EHR e[ehr_id/value = $ehrId] CONTAINS VERSION v[uid/value = $uid] CONTAINS COMPOSITION c")]
    [InlineData("SELECT c/name/value FROM EHR e[ehr_id/value = $ehrId] CONTAINS VERSION v[ALL_VERSIONS] CONTAINS COMPOSITION c")]
    public void GivenABackwardOrHistoryScopedQuery_WhenCompiling_ThenTheStatementCarriesNoHint(string aql)
    {
        Compile(aql, EhrId.ToString("D")).Sql.ShouldNotContain("OPTION");
    }

    [Theory]
    [InlineData("SELECT TOP 3 c/name/value FROM EHR e[ehr_id/value = $ehrId] CONTAINS COMPOSITION c ORDER BY c/name/value DESC")]
    [InlineData("SELECT c/name/value FROM EHR e[ehr_id/value = $ehrId] CONTAINS VERSION v[LATEST_VERSION] CONTAINS COMPOSITION c")]
    public void GivenAForwardOrLatestVersionScopedQuery_WhenCompiling_ThenTheStatementEndsInTheSerialHint(string aql)
    {
        Compile(aql, EhrId.ToString("D")).Sql.ShouldEndWith(SerialHint);
    }

    [Fact]
    public void GivenTheScopedCorpus_WhenCompiling_ThenBothTheHintedAndUnhintedShapesAreCovered()
    {
        EhrScopedAqlCases.All.Select(c => c.Serial).Distinct().Order().ShouldBe([false, true]);
    }

    [Fact]
    public void GivenTheEhrIdComparedInWhere_WhenCompiling_ThenOnlyThatComparisonUsesIt()
    {
        // A WHERE test may sit under OR or NOT, so only the root predicate scopes the row sources.
        CompiledAqlQuery compiled = Compile(EhrScopedAqlCases.Get("WHERE-local optional chain").FilteredInWhere, EhrId.ToString("D"));
        string ehr = EhrParameter(compiled);

        Regex.Matches(compiled.Sql, $@"\.EhrId = {ehr}(?![0-9])").Count.ShouldBe(1, compiled.Sql);
    }

    [Fact]
    public void GivenTheScopedCorpus_WhenCompiling_ThenItReachesEveryKindOfRowSource()
    {
        Dictionary<string, Regex> kinds = new()
        {
            ["named node"] = new(@"INNER JOIN dbo\.Node AS n\d+ ON "),
            ["latest live or VERSION row"] = new(@"INNER JOIN dbo\.ObjectVersion AS v\d+ ON "),
            ["VERSIONED_OBJECT row"] = new(@"INNER JOIN dbo\.VersionedObject AS o\d+ ON "),
            ["witness"] = new(@"EXISTS \(SELECT 1 FROM dbo\.Node AS w\d+ WHERE "),
            ["anonymous node under a node or version"] = new(@"EXISTS \(SELECT 1 FROM dbo\.Node AS x\d+ WHERE "),
            ["anonymous node at the root"] = new(@"EXISTS \(SELECT 1 FROM dbo\.Node AS x\d+ INNER JOIN dbo\.ObjectVersion AS v\d+ ON "),
            ["anonymous VERSION"] = new(@"EXISTS \(SELECT 1 FROM dbo\.ObjectVersion AS v\d+ WHERE "),
            ["COMPOSITION uid"] = new(@"EXISTS \(SELECT 1 FROM dbo\.ObjectVersion AS u\d+ WHERE "),
            ["WHERE-local optional chain"] = new(@"\(SELECT 1 AS o\) AS g\d+ LEFT JOIN dbo\.Node AS k\d+ ON "),

            // Only a projected chain joins the main row source, and so orders it.
            ["projected optional chain"] = new(@"ORDER BY .*\bk\d+\.Ordinal"),
        };

        string[] statements = [.. EhrScopedAqlCases.All.Select(c => Compile(c.Scoped, EhrId.ToString("D")).Sql)];

        kinds.Where(kind => !statements.Any(kind.Value.IsMatch)).Select(kind => kind.Key).ShouldBeEmpty();
    }

    private const string SerialHint = " OPTION (MAXDOP 1)";

    // Compare the same lowering on both sides: the population-only fact plan has no scoped counterpart.
    private static CompiledAqlQuery Compile(string aql, object ehrId) =>
        AqlSqlCompiler.Compile(
            Parse(aql),
            new Dictionary<string, object?> { ["ehrId"] = ehrId, ["uid"] = "8d5d0f3a-1c2b-4e5f-9a8b-7c6d5e4f3a2b::test-system::1" },
            tenantId: 1,
            skip: 0,
            take: 100,
            jsonOnly: true);

    private static string EhrParameter(CompiledAqlQuery compiled)
    {
        SqlParameter parameter = compiled.Parameters.Where(p => p.SqlDbType == SqlDbType.UniqueIdentifier).ShouldHaveSingleItem();
        parameter.Value.ShouldBe(EhrId);
        return parameter.ParameterName;
    }

    /// <summary>The scoped statement without its fixed terminal serial hint, which only an eligible case carries.</summary>
    private static string WithoutSerialHint(string sql, EhrScopedAqlCase query)
    {
        if (!query.Serial)
        {
            return sql;
        }

        sql.ShouldEndWith(SerialHint);
        return sql[..^SerialHint.Length];
    }

    private static string RootAlias(string sql) => RootSource().Match(sql).Groups[1].Value;

    private static string[] Sources(string sql) => [.. RowSource().Matches(sql).Select(m => m.Groups[1].Value)];

    /// <summary>Removes every EHR-id seek and renumbers the later parameters down over the removed one.</summary>
    private static string Unscope(string sql, string ehr) =>
        Renumber(Regex.Replace(sql, $@" AND \w+\.EhrId = {ehr}(?![0-9])", string.Empty), ehr);

    private static string Renumber(string text, string? ehr)
    {
        if (ehr is null)
        {
            return text;
        }

        int removed = int.Parse(ehr.AsSpan(2), CultureInfo.InvariantCulture);
        return Parameter().Replace(text, m =>
        {
            int index = int.Parse(m.Groups[1].ValueSpan, CultureInfo.InvariantCulture);
            return index > removed ? "@p" + (index - 1).ToString(CultureInfo.InvariantCulture) : m.Value;
        });
    }

    private static string[] Describe(IEnumerable<SqlParameter> parameters, string? ehr) =>
    [
        .. parameters.Select(p =>
            $"{Renumber(p.ParameterName, ehr)}|{p.SqlDbType}|{p.Size}|{p.Precision}|{p.Scale}|{Convert.ToString(p.Value, CultureInfo.InvariantCulture)}"),
    ];

    [GeneratedRegex(@"\bFROM dbo\.Ehr AS (\w+) ")]
    private static partial Regex RootSource();

    [GeneratedRegex(@"\b(?:FROM|JOIN) dbo\.(?:Node|ObjectVersion|VersionedObject) AS (\w+) ")]
    private static partial Regex RowSource();

    [GeneratedRegex(@"@p([0-9]+)\b")]
    private static partial Regex Parameter();
}
