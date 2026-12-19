// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using System.Security.Cryptography;
using Ignixa.OpenEhr.Aql.Ast;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

public sealed class AqlSqlCompilerParityTests
{
    [Fact]
    public void GivenSharedRepeatedStep_WhenPaged_ThenOneWitnessPrecedesThePagingBindings()
    {
        CompiledAqlQuery result = Build(Parse(EhrScopedAqlCases.Get("correlated AND").Scoped), 7);

        result.Sql.ShouldContain("EXISTS (SELECT 1 FROM (SELECT 1 AS o) AS g14 LEFT JOIN dbo.Node AS k7 ON k7.TenantId = @tenantId AND k7.EhrId = @p1", Case.Sensitive);
        result.Sql.ShouldEndWith("OFFSET @p19 ROWS FETCH NEXT @p20 ROWS ONLY OPTION (MAXDOP 1)");
        result.Parameters.Where(p => p.SqlDbType == SqlDbType.Decimal)
            .Select(p => (p.ParameterName, (int)p.Precision, (int)p.Scale))
            .ShouldBe([("@p14", 38, 18), ("@p18", 38, 18)]);
        result.Parameters.TakeLast(2).Select(p => p.Value).ShouldBe([2L, 11L]);
    }

    [Fact]
    public void GivenNegatedConjunction_WhenSiblingTouchesItsRepeatedStep_ThenOuterScopeRejectsAmbiguity()
    {
        string pair = EhrScopedAqlCases.Get("correlated AND").Scoped;
        string statement = pair.Replace(" WHERE ", " WHERE NOT (", StringComparison.Ordinal)
            + ") AND " + EhrScopedAqlCases.Systolic + " < 150";

        Should.Throw<AqlNotSupportedException>(() => Build(Parse(statement), 7)).Message.ShouldContain("ambiguous");
    }

    [Fact]
    public async Task GivenSharedTree_WhenCompilingInParallel_ThenBindingsAndClockAreIndependent()
    {
        AqlQuery query = Parse(EhrScopedAqlCases.Get("correlated AND").Scoped
            .Replace("SELECT ", "SELECT CURRENT_DATE_TIME(), ", StringComparison.Ordinal));
        int[] tenants = [.. Enumerable.Range(1, 16)];
        var expected = tenants.ToDictionary(i => i, i => Build(query, i));
        IEnumerable<int> order = tenants.Concat(tenants).OrderBy(_ => RandomNumberGenerator.GetInt32(int.MaxValue));
        await Task.WhenAll(order.Select(i => Task.Run(() =>
        {
            CompiledAqlQuery actual = Build(query, i);
            actual.Sql.ShouldBe(expected[i].Sql);
            actual.Parameters[0].Value.ShouldBe(i);
            actual.Parameters[1].Value.ShouldBe(EhrId(i));
            string clock = i % 2 == 0 ? "2025-04-03T02:01:00.123+12:00" : "2025-04-04T02:01:00.123+12:00";
            actual.Parameters.ShouldContain(p => Equals(p.Value, clock));
            actual.Parameters.Count.ShouldBe(expected[i].Parameters.Count);
            foreach (var (left, right) in actual.Parameters.Zip(expected[i].Parameters))
            {
                left.ShouldNotBeSameAs(right);
                (left.ParameterName, left.SqlDbType, left.Size, left.Precision, left.Scale, left.Value)
                    .ShouldBe((right.ParameterName, right.SqlDbType, right.Size, right.Precision, right.Scale, right.Value));
            }
        })));
    }

    private static Guid EhrId(int tenant) => new(tenant, 0, 0, new byte[8]);

    private static CompiledAqlQuery Build(AqlQuery query, int tenant)
    {
        var arguments = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["EHRID"] = EhrId(tenant),
        };
        var now = new DateTimeOffset(2025, 4, 3 + (tenant % 2), 2, 1, 0, 123, TimeSpan.FromHours(12));
        return AqlSqlCompiler.CompileAt(query, arguments, tenant, 2, 11, jsonOnly: false, now);
    }
}
