// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql;
using Ignixa.OpenEhr.Aql.Ast;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

public sealed class AqlSqlCompilerAdmissionTests
{
    [Fact]
    public void GivenCancelledTokenAndOverBudgetAst_WhenPreflighting_ThenCancellationWins()
    {
        AqlQuery query = Parse("SELECT c/name/value FROM COMPOSITION c ORDER BY c/name/value");
        var budget = new AqlSqlShapeBudget(new SqlServerAqlOptions { MaxProjectedPaths = 1 });
        var cancellationToken = new CancellationToken(canceled: true);

        OperationCanceledException error = Should.Throw<OperationCanceledException>(() => budget.Check(query, cancellationToken));

        error.CancellationToken.ShouldBe(cancellationToken);
    }

    [Theory]
    [InlineData("SELECT e/ehr_id/value FROM EHR e")]
    [InlineData("SELECT COUNT(e) FROM EHR e")]
    [InlineData("SELECT DISTINCT e/ehr_id/value FROM EHR e ORDER BY e/ehr_id/value")]
    [InlineData("SELECT DISTINCT c/name/value FROM EHR e CONTAINS COMPOSITION c ORDER BY c/name/value")]
    public void GivenAnUnsupportedVariableRootPredicate_WhenCompiling_ThenItIsRejectedByAdmission(string statement)
    {
        AqlQuery clean = Parse(statement);
        AqlPosition position = AqlPosition.None;
        var predicate = new AqlPredicate(new AqlNodeId("at0010", position), null, [], position);
        AqlIdentifiedPath WithPredicate(AqlIdentifiedPath path) => new(path.Variable, predicate, path.Path, position);
        AqlQuery query;
        if (clean.OrderBy.IsEmpty)
        {
            IAqlColumnExpression expression = clean.Select.Columns[0].Expression switch
            {
                AqlAggregate count => new AqlAggregate(count.Function, WithPredicate(count.Argument!), count.Distinct, position),
                AqlIdentifiedPath path => WithPredicate(path),
                _ => throw new InvalidOperationException("The test expects a path or COUNT(path)."),
            };
            query = new AqlQuery(new AqlSelect(false, [new AqlColumn(expression, null, position)], position), clean.From, null, [], null, null, position);
        }
        else
        {
            AqlOrderBy sort = clean.OrderBy[0];
            query = new AqlQuery(clean.Select, clean.From, null, [new AqlOrderBy(WithPredicate(sort.Path), sort.Direction, position)], null, null, position);
        }

        // Check admission only. Do not inspect or run the compiled command.
        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(
            () => AqlSqlCompiler.Compile(query, new Dictionary<string, object?>(), tenantId: 1, skip: 0, take: 1));

        error.Message.ShouldContain("predicate on the variable");
    }

    [Fact]
    public void GivenEscapedLikePatternAtTheSqlLimit_WhenCompiling_ThenItIsBoundWithoutLosingEscapes()
    {
        string prefix = string.Concat(Enumerable.Repeat("\U0001F642", 1996));
        AqlQuery query = Parse("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value LIKE $pattern");
        var parameters = new Dictionary<string, object?> { ["pattern"] = prefix + @"%_[\" };

        CompiledAqlQuery compiled = AqlSqlCompiler.Compile(query, parameters, tenantId: 1, skip: 0, take: 1);

        compiled.Parameters.Select(p => p.Value).ShouldContain(prefix + @"\%\_\[\\");
    }

    [Fact]
    public void GivenLikePatternThatExceedsTheSqlLimitOnlyAfterEscaping_WhenCompiling_ThenItIsRejectedByAdmission()
    {
        string prefix = string.Concat(Enumerable.Repeat("\U0001F642", 1996));
        AqlQuery query = Parse("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value LIKE $pattern");
        var parameters = new Dictionary<string, object?> { ["pattern"] = prefix + @"%_[\x" };

        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(
            () => AqlSqlCompiler.Compile(query, parameters, tenantId: 1, skip: 0, take: 1));

        error.Message.ShouldContain("LIKE pattern");
    }
}
