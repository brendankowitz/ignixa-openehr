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
    [Theory]
    [InlineData("SELECT SUM(c/name/value) FROM COMPOSITION c", "SUM")]
    [InlineData("SELECT AVG(c/name/value) FROM COMPOSITION c", "AVG")]
    [InlineData("SELECT TOP 1 c/name/value FROM COMPOSITION c", "TOP")]
    [InlineData("SELECT LENGTH(c/name/value) FROM COMPOSITION c", nameof(AqlFeature.StringFunction))]
    [InlineData("SELECT ABS(-1) FROM COMPOSITION c", nameof(AqlFeature.NumericFunction))]
    [InlineData("SELECT CURRENT_DATE() FROM COMPOSITION c", nameof(AqlFeature.TemporalFunction))]
    [InlineData("SELECT TERMINOLOGY('lookup', 'local', 'code=x') FROM COMPOSITION c", nameof(AqlFeature.TerminologyFunction))]
    [InlineData("SELECT MOD(3, 2) FROM COMPOSITION c", nameof(AqlFeature.FunctionColumn))]
    [InlineData("SELECT c/name/value FROM COMPOSITION c WHERE LENGTH(c/name/value) = 1", nameof(AqlFeature.FunctionComparison))]
    [InlineData("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value = CURRENT_DATE()", nameof(AqlFeature.FunctionComparison))]
    [InlineData("SELECT 'sample' FROM COMPOSITION c", nameof(AqlFeature.LiteralColumn))]
    [InlineData("SELECT NULL FROM COMPOSITION c", nameof(AqlFeature.NullLiteral))]
    [InlineData("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value MATCHES {1, NULL}", nameof(AqlFeature.NullLiteral))]
    [InlineData("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value MATCHES {terminology://local/codes}", nameof(AqlFeature.MatchesUri))]
    [InlineData("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value MATCHES TERMINOLOGY('expand', 'local', 'set=x')", nameof(AqlFeature.MatchesTerminology))]
    [InlineData("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value MATCHES {'x', TERMINOLOGY('expand', 'local', 'set=x')}", nameof(AqlFeature.MatchesTerminology))]
    [InlineData("SELECT c/name/value FROM COMPOSITION c[uid/value=$uid]", nameof(AqlFeature.ClassPredicate))]
    [InlineData("SELECT v/uid/value FROM VERSION v[commit_audit/time_committed/value > $t]", nameof(AqlFeature.VersionPredicate))]
    [InlineData("SELECT v/uid/value FROM VERSION v", nameof(AqlFeature.Version))]
    [InlineData("SELECT v/uid/value FROM VERSIONED_OBJECT v", nameof(AqlFeature.VersionedObject))]
    [InlineData("SELECT v/uid/value FROM EHR e CONTAINS VERSION v[LATEST_VERSION]", nameof(AqlFeature.LatestVersion))]
    [InlineData("SELECT v/uid/value FROM EHR e CONTAINS VERSION v[ALL_VERSIONS]", nameof(AqlFeature.AllVersions))]
    [InlineData("SELECT e/time_created/value FROM EHR e", nameof(AqlFeature.EhrMetadataPath))]
    [InlineData("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value = c/language/code_string", nameof(AqlFeature.PathComparison))]
    public void GivenAnUnsupportedFeature_WhenCompiling_ThenItIsRefusedByName(string statement, string feature)
    {
        AqlQuery query = Parse(statement);

        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(
            () => AqlSqlCompiler.Compile(query, new Dictionary<string, object?>(), tenantId: 1, skip: 0, take: 100));

        error.Message.ShouldContain(feature, Case.Insensitive);
    }

    [Fact]
    public void GivenUnsupportedTopAndOverBudgetAst_WhenCompiling_ThenTheFeatureIsRefusedFirst()
    {
        AqlQuery query = Parse("SELECT TOP 1 c/name/value, c/uid/value FROM COMPOSITION c");
        var options = new SqlServerAqlOptions { MaxProjectedPaths = 1 };

        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(
            () => AqlSqlCompiler.Compile(query, new Dictionary<string, object?>(), tenantId: 1, skip: 0, take: 100, options));

        error.Message.ShouldContain("Top", Case.Insensitive);
    }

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
    [InlineData("SELECT e/ehr_id/value FROM EHR e", nameof(AqlFeature.EhrMetadataPath))]
    [InlineData("SELECT COUNT(e) FROM EHR e", nameof(AqlFeature.EhrMetadataPath))]
    [InlineData("SELECT DISTINCT e/ehr_id/value FROM EHR e ORDER BY e/ehr_id/value", nameof(AqlFeature.EhrMetadataPath))]
    [InlineData("SELECT DISTINCT c/name/value FROM EHR e CONTAINS COMPOSITION c ORDER BY c/name/value", "predicate on the variable")]
    public void GivenAnUnsupportedVariableRootPredicate_WhenCompiling_ThenItIsRejectedByAdmission(string statement, string reason)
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

        error.Message.ShouldContain(reason);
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
