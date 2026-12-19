// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.ObjectModel;
using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Ignixa.OpenEhr.Aql.Ast;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

public sealed class AqlSqlCompilerParityTests
{
    [Fact]
    public void GivenLiteralsAroundAggregates_WhenCompiling_ThenLiteralOrdinalsSkipAggregateColumns()
    {
        CompiledAqlQuery result = Build(Parse("SELECT 'a', COUNT(*), 2 FROM EHR e"), 7);

        result.Sql.ShouldStartWith("SELECT @p1 AS l0, COUNT_BIG(*), @p2 AS l1 FROM ");
        result.Parameters.Select(p => p.Value).ShouldBe([7, "a", 2L]);
    }

    [Fact]
    public void GivenPositiveAndInsideOr_WhenReusingRepeatedSteps_ThenAllTestsShareOneWitness()
    {
        string statement = EhrScopedAqlCases.Get("correlated AND").Scoped
            + $" AND ({EhrScopedAqlCases.Systolic} < 150 OR ({EhrScopedAqlCases.Systolic} < 160 AND {EhrScopedAqlCases.Diastolic} < 90))";

        CompiledAqlQuery result = Build(Parse(statement), 7);

        result.Sql.Split("EXISTS (SELECT 1 FROM (SELECT 1 AS o) AS g", StringSplitOptions.None).Length.ShouldBe(2);
        result.Parameters.Where(p => p.SqlDbType == SqlDbType.Decimal).Select(p => p.ParameterName)
            .ShouldBe(["@p14", "@p18", "@p19", "@p20", "@p21"]);
    }

    [Fact]
    public void GivenInvalidSelectAndWhereOperands_WhenCompiling_ThenWhereComparisonRefusesFirst()
    {
        AqlQuery query = Parse("SELECT LENGTH($missing) FROM EHR e WHERE LENGTH('a') = NULL");

        Should.Throw<AqlNotSupportedException>(() => Build(query, 7)).Message
            .ShouldBe("NULL is not a LENGTH comparison argument: a function of NULL has no value to return.");
    }

    [Fact]
    public void GivenJsonArgument_WhenNextLookupDisposesItsDocument_ThenLoweringUsesTheCapturedValue()
    {
        using var document = JsonDocument.Parse("\"alpha\"");
        var arguments = new DisposingArguments(document);
        AqlQuery query = Parse("SELECT e/ehr_id/value FROM EHR e WHERE e/system_id/value MATCHES {$first, $second}");

        CompiledAqlQuery result = AqlSqlCompiler.Compile(query, arguments, 7, 0, 10);

        Should.Throw<ObjectDisposedException>(() => document.RootElement.ValueKind);
        result.Parameters.Select(p => p.Value).ShouldBe([7, "alpha", "beta", 0L, 10L]);
    }

    [Fact]
    public void GivenUndefinedJson_WhenCapturing_ThenLoweringStillRefusesInOperandOrder()
    {
        AqlQuery query = Parse("SELECT e/ehr_id/value FROM EHR e WHERE e/system_id/value MATCHES {$first, $second}");
        var arguments = new Dictionary<string, object?> { ["second"] = default(JsonElement) };

        Should.Throw<AqlNotSupportedException>(() => AqlSqlCompiler.Compile(query, arguments, 7, 0, 10))
            .Message.ShouldContain("parameter $first, which is missing");
        arguments["first"] = "alpha";
        Should.Throw<AqlNotSupportedException>(() => AqlSqlCompiler.Compile(query, arguments, 7, 0, 10))
            .Message.ShouldContain("parameter $second is JSON of kind Undefined");
    }

    [Fact]
    public void GivenSubMillisecondClock_WhenComparingAnInstant_ThenBindingTruncatesAndKeepsOffset()
    {
        AqlQuery query = Parse("SELECT e/ehr_id/value FROM EHR e WHERE e/time_created/value < NOW()");
        var expected = new DateTimeOffset(2025, 4, 3, 2, 1, 0, 123, TimeSpan.FromMinutes(345));

        CompiledAqlQuery result = AqlSqlCompiler.CompileAt(
            query, new Dictionary<string, object?>(), 7, 2, 11, jsonOnly: false, now: expected.AddTicks(9876));

        result.Parameters.Select(p => (p.ParameterName, p.SqlDbType)).ShouldBe(
            [("@tenantId", SqlDbType.Int), ("@p1", SqlDbType.DateTimeOffset), ("@p2", SqlDbType.BigInt), ("@p3", SqlDbType.BigInt)]);
        result.Parameters[1].Scale.ShouldBe((byte)7);
        result.Parameters[1].Value.ShouldBeOfType<DateTimeOffset>().EqualsExact(expected).ShouldBeTrue();
    }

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

    private sealed class DisposingArguments(JsonDocument document)
        : ReadOnlyDictionary<string, object?>(new Dictionary<string, object?> { ["first"] = document.RootElement, ["second"] = "beta" }),
          IReadOnlyDictionary<string, object?>
    {
        bool IReadOnlyDictionary<string, object?>.TryGetValue(string key, out object? value)
        {
            if (key == "second")
            {
                document.Dispose();
            }

            return TryGetValue(key, out value);
        }
    }
}
