// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

public sealed class AqlSqlCompilerNumericPopulationTests
{
    private const string From = " FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure + "]";
    private const string Count = "SELECT COUNT(*)";
    private const string Path = "o/" + EventPath + "/data[at0003]/items[at0004]/value/magnitude";
    private const string Where = " WHERE " + Path + " >= 140";

    [Fact]
    public void GivenOneRepeatedComparison_WhenCompiling_ThenBothBranchesShareTheExactOperandAndOnlyTheKeyIsAdded()
    {
        CompiledAqlQuery query = Compile(Count + " AS hits" + From + " WHERE " + Path + " >= $cut");

        query.Sql.ShouldContain("dbo.NumericFact");
        query.Sql.ShouldContain("OPENJSON");
        query.Sql.ShouldNotContain(BloodPressure);
        query.Sql.ShouldNotContain("at0004");
        query.Columns.Single().Name.ShouldBe("hits");
        query.Parameters.Single(p => p.SqlDbType == SqlDbType.Decimal).Scale.ShouldBe((byte)18);
        query.Parameters.ShouldContain(p => Equals(p.Value,
            """["OBSERVATION","openEHR-EHR-OBSERVATION.blood_pressure.v2",["/data[at0001]","/events[at0006]","/data[at0003]","/items[at0004]"],["value","magnitude"]]"""));
        CompiledAqlQuery control = query.JsonControl.ShouldNotBeNull();
        query.Sql.ShouldContain(control.Sql);
        query.Parameters.Count.ShouldBe(control.Parameters.Count + 1);
        query.Parameters.Take(control.Parameters.Count).ShouldBe(control.Parameters);
    }

    // The answer is one snapshot's only while every check of the stored data is made by the statement that counts.
    [Fact]
    public void GivenAnEligibleCount_WhenCompiling_ThenOneStatementHoldsEveryCheckAndTheCount()
    {
        string sql = Compile(Count + From + Where).Sql;
        int start = sql.IndexOf("SELECT @count = ", StringComparison.Ordinal);
        string count = sql[start..sql.IndexOf(";", start, StringComparison.Ordinal)];

        count.ShouldStartWith("SELECT @count = CASE WHEN @snapshot = 1");
        count.ShouldContain("listed.First = @path AND listed.Last = @path");
        count.ShouldContain("v.NumericFactsTrusted = 0");
        count.ShouldContain("m.ExactValue IS NULL");
        count.ShouldContain("f.ExactValue >= ");
        count.ShouldContain("IsQueryable = 1");
        count.ShouldEndWith("END OPTION (RECOMPILE)");
        count.ShouldContain("FROM dbo.ObjectVersion AS live WITH (INDEX(IX_ObjectVersion_LatestLive))");
        Regex.Count(sql, @"WITH \(INDEX\(").ShouldBe(1);
        Regex.Count(sql, "RECOMPILE").ShouldBe(1);
        Regex.Matches(sql[..start], @"dbo\.\w+").Select(m => m.Value).ShouldBe(["dbo.NumericPath"]);
        sql[(start + count.Length)..].TrimStart(';', '\r', '\n').ShouldStartWith("IF @count IS NOT NULL SELECT @count ELSE SELECT COUNT_BIG(*)");
    }

    [Fact]
    public async Task GivenAnEligibleCount_WhenPagedAwayOrOverBudget_ThenItStillStopsBeforeConnecting()
    {
        var parameters = new Dictionary<string, object?>();
        AqlQuery query = Parse(Count + From + Where);
        var executor = new SqlServerAqlExecutor(_ => throw new InvalidOperationException());
        var limited = new SqlServerAqlExecutor(_ => throw new InvalidOperationException(), new SqlServerAqlOptions { MaxJoinUnits = 9 });
        var tenant = new TenantId(1);

        RowsOf(await executor.ExecuteAsync(tenant, query, parameters, 1, 1, CancellationToken.None)).ShouldBeEmpty();
        RowsOf(await executor.ExecuteAsync(tenant, query, parameters, 0, 0, CancellationToken.None)).ShouldBeEmpty();
        (await limited.ExecuteAsync(tenant, query, parameters, 1, 0, CancellationToken.None)).ShouldBeOfType<AqlExecutionResult.NotSupported>();
    }

    [Theory]
    [InlineData("SELECT o/name/value" + From + Where)]
    [InlineData("SELECT COUNT(o)" + From + Where)]
    [InlineData(Count + ", 1" + From + Where)]
    [InlineData("SELECT DISTINCT COUNT(*)" + From + Where)]
    [InlineData("SELECT TOP 1 COUNT(*)" + From + Where)]
    [InlineData(Count + From + Where + " OR " + Path + " < 130")]
    [InlineData(Count + From + Where + " AND " + Path + " < 200")]
    [InlineData(Count + From + " WHERE NOT " + Path + " >= 140")]
    [InlineData(Count + From + " WHERE " + Path + " = '140'")]
    [InlineData(Count + From + " WHERE o/data[at0001]/origin/value = 140")]
    [InlineData(Count + From + " WHERE o/" + EventPath + "/time/value = 140")]
    [InlineData(Count + From + " CONTAINS ELEMENT" + Where)]
    [InlineData(Count + " FROM EHR e CONTAINS COMPOSITION CONTAINS OBSERVATION o[" + BloodPressure + "]" + Where)]
    [InlineData(Count + " FROM EHR e CONTAINS COMPOSITION c CONTAINS SECTION CONTAINS OBSERVATION o[" + BloodPressure + "]" + Where)]
    [InlineData(Count + " FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o" + Where)]
    [InlineData(Count + " FROM EHR e CONTAINS COMPOSITION c[uid/value='x'] CONTAINS OBSERVATION o[" + BloodPressure + "]" + Where)]
    [InlineData(Count + " FROM EHR e[ehr_id/value='6f1f6a51-2a43-4d0e-9a39-1b2c3d4e5f60'] CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure + "]" + Where)]
    [InlineData(Count + " FROM EHR e CONTAINS VERSION v[ALL_VERSIONS] CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure + "]" + Where)]
    public void GivenADifferentScopeOrGrain_WhenCompiling_ThenOnlyJsonIsUsed(string aql) =>
        Compile(aql).Sql.ShouldNotContain("dbo.NumericFact");

    [Fact]
    public void GivenNoDecimalBinding_WhenSelectingTheOperand_ThenThereIsNone()
    {
        AqlSqlCompiler.DecimalOperand([("@tenantId", SqlDbType.Int)]).ShouldBeNull();
    }

    [Fact]
    public void GivenOneDecimalBinding_WhenSelectingTheOperand_ThenItIsReturned()
    {
        AqlSqlCompiler.DecimalOperand([("@tenantId", SqlDbType.Int), ("@cut", SqlDbType.Decimal)]).ShouldBe("@cut");
    }

    [Fact]
    public void GivenSeveralDecimalBindings_WhenSelectingTheOperand_ThenItIsRefusedWithFixedText()
    {
        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(
            () => AqlSqlCompiler.DecimalOperand([("@zqa", SqlDbType.Decimal), ("@zqb", SqlDbType.Decimal)]));

        error.Message.ShouldBe("The numeric population index needs exactly one decimal operand.");
        error.Feature.ShouldBeNull();
    }

    private static CompiledAqlQuery Compile(string aql) =>
        AqlSqlCompiler.Compile(Parse(aql), new Dictionary<string, object?> { ["cut"] = 140.5m }, 1, 0, 100);
}
