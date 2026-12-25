// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using System.Data.SqlTypes;
using Ignixa.OpenEhr.Aql;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain.Aql;
using Microsoft.Data.SqlClient;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

public sealed class AqlSqlCompilerAdmissionTests
{
    [Theory]
    [InlineData("SELECT TERMINOLOGY('lookup', 'local', 'code=x') FROM COMPOSITION c", nameof(AqlFeature.TerminologyFunction))]
    [InlineData("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value = TERMINOLOGY('lookup', 'local', 'code=x')", nameof(AqlFeature.TerminologyFunction))]
    [InlineData("SELECT LENGTH(TERMINOLOGY('lookup', 'local', 'code=x')) FROM COMPOSITION c", nameof(AqlFeature.TerminologyFunction))]
    [InlineData("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value MATCHES {terminology://local/codes}", nameof(AqlFeature.MatchesUri))]
    [InlineData("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value MATCHES TERMINOLOGY('expand', 'local', 'set=x')", nameof(AqlFeature.MatchesTerminology))]
    [InlineData("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value MATCHES {'x', TERMINOLOGY('expand', 'local', 'set=x')}", nameof(AqlFeature.MatchesTerminology))]
    [InlineData("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value = c/language/code_string", nameof(AqlFeature.PathComparison))]
    public void GivenAnUnsupportedFeature_WhenCompiling_ThenItIsRefusedByName(string statement, string feature)
    {
        AqlQuery query = Parse(statement);

        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(
            () => AqlSqlCompiler.Compile(query, new Dictionary<string, object?>(), tenantId: 1, skip: 0, take: 100));

        error.Message.ShouldContain(feature, Case.Insensitive);
    }

    [Fact]
    public void GivenOneDisallowedFeature_WhenCompiling_ThenTheRefusalCarriesIt()
    {
        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(() => AqlSqlCompiler.Compile(
            Parse("SELECT TERMINOLOGY('lookup', 'local', 'code=x') FROM COMPOSITION c"),
            new Dictionary<string, object?>(), tenantId: 1, skip: 0, take: 100));

        error.Feature.ShouldBe(AqlFeature.TerminologyFunction);
    }

    [Fact]
    public void GivenSeveralDisallowedFeatures_WhenCompiling_ThenTheRefusalCarriesTheFirstInSortedOrder()
    {
        // PathComparison sorts before TerminologyFunction, though the terminology call is written first.
        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(() => AqlSqlCompiler.Compile(
            Parse("SELECT TERMINOLOGY('lookup', 'local', 'code=x') FROM COMPOSITION c WHERE c/name/value = c/language/code_string"),
            new Dictionary<string, object?>(), tenantId: 1, skip: 0, take: 100));

        error.Feature.ShouldBe(AqlFeature.PathComparison);
        error.Message.ShouldBe("Unsupported SQL Server AQL features: PathComparison, TerminologyFunction.");
    }

    [Fact]
    public void GivenARefusalThatIsNotAFeature_WhenCompiling_ThenItCarriesNoFeature()
    {
        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(() => AqlSqlCompiler.Compile(
            Parse("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value = NULL"),
            new Dictionary<string, object?>(), tenantId: 1, skip: 0, take: 100));

        error.Feature.ShouldBeNull();
    }

    [Fact]
    public void GivenUnsupportedFeatureAndOverBudgetAst_WhenCompiling_ThenTheFeatureIsRefusedFirst()
    {
        AqlQuery query = Parse("SELECT TERMINOLOGY('lookup', 'local', 'code=x'), c/uid/value FROM COMPOSITION c");
        var options = new SqlServerAqlOptions { MaxProjectedPaths = 1 };

        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(
            () => AqlSqlCompiler.Compile(query, new Dictionary<string, object?>(), tenantId: 1, skip: 0, take: 100, options));

        error.Message.ShouldContain(nameof(AqlFeature.TerminologyFunction));
    }

    [Fact]
    public void GivenLiteralColumns_WhenCompiling_ThenEachIsATypedParameterAndNoLiteralOrAliasIsStatementText()
    {
        AqlQuery query = Parse(
            "SELECT 'zq-literal' AS zq_text, 4242 AS zq_integer, 2.50 AS zq_real, true AS zq_boolean, NULL AS zq_null, "
            + "'2026-01-01T10:00:00Z' AS zq_instant, '2026-01-02' AS zq_date, c/name/value FROM COMPOSITION c");

        CompiledAqlQuery compiled = AqlSqlCompiler.Compile(query, new Dictionary<string, object?>(), tenantId: 1, skip: 0, take: 100);

        // The statement text is fixed SQL: no literal value, lexeme or user alias reaches it.
        foreach (string fragment in new[] { "zq", "4242", "2.5", "2026" })
        {
            compiled.Sql.ShouldNotContain(fragment, Case.Insensitive);
        }

        // Decimals are bound as SqlDecimal at the exact (38,18) domain, so compare their numeric value.
        SqlParameter Bound(object value) =>
            compiled.Parameters.Single(p => Equals(p.Value is SqlDecimal exact ? exact.Value : p.Value, value));
        Bound("zq-literal").SqlDbType.ShouldBe(SqlDbType.NVarChar);
        Bound(4242L).SqlDbType.ShouldBe(SqlDbType.BigInt);
        Bound(2.5m).SqlDbType.ShouldBe(SqlDbType.Decimal);
        Bound(true).SqlDbType.ShouldBe(SqlDbType.Bit);
        Bound("2026-01-01T10:00:00Z").SqlDbType.ShouldBe(SqlDbType.NVarChar);
        Bound("2026-01-02").SqlDbType.ShouldBe(SqlDbType.NVarChar);
        Bound(DBNull.Value).SqlDbType.ShouldBe(SqlDbType.NVarChar);
        compiled.Columns.ShouldBe([
            new AqlResultColumn("zq_text", null), new AqlResultColumn("zq_integer", null), new AqlResultColumn("zq_real", null),
            new AqlResultColumn("zq_boolean", null), new AqlResultColumn("zq_null", null), new AqlResultColumn("zq_instant", null),
            new AqlResultColumn("zq_date", null), new AqlResultColumn("#7", "/name/value")]);
    }

    [Theory]
    [InlineData("SELECT TOP 3 BACKWARD c/name/value FROM COMPOSITION c ORDER BY c/name/value")]
    [InlineData("SELECT DISTINCT TOP 3 BACKWARD c/name/value FROM COMPOSITION c ORDER BY c/name/value DESC")]
    public void GivenOrderedTopBackward_WhenCompiling_ThenTheCountIsABoundParameter(string statement)
    {
        CompiledAqlQuery compiled = AqlSqlCompiler.Compile(Parse(statement), new Dictionary<string, object?>(), tenantId: 1, skip: 0, take: 100);

        compiled.Parameters.ShouldContain(p => p.SqlDbType == SqlDbType.BigInt && Equals(p.Value, 3L));
    }

    [Theory]
    [InlineData("SELECT TOP 3 BACKWARD c/name/value FROM COMPOSITION c")]
    [InlineData("SELECT DISTINCT TOP 3 BACKWARD c/name/value FROM COMPOSITION c")]
    [InlineData("SELECT TOP 1 BACKWARD COUNT(*) FROM COMPOSITION c")]
    public void GivenUnorderedTopBackward_WhenCompiling_ThenItIsRefusedBecauseNoLastRowsAreDefined(string statement)
    {
        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(
            () => AqlSqlCompiler.Compile(Parse(statement), new Dictionary<string, object?>(), tenantId: 1, skip: 0, take: 100));

        error.Message.ShouldContain("BACKWARD");
        error.Message.ShouldContain("ORDER BY");
    }

    [Theory]
    [InlineData("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value = NULL")]
    [InlineData("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value != NULL")]
    [InlineData("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value MATCHES {1, NULL}")]
    public void GivenNullInAComparison_WhenCompiling_ThenItIsRefusedAsTwoValuedLogicHasNoNull(string statement)
    {
        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(
            () => AqlSqlCompiler.Compile(Parse(statement), new Dictionary<string, object?>(), tenantId: 1, skip: 0, take: 100));

        error.Message.ShouldContain("NULL cannot be compared");
    }

    [Fact]
    public void GivenARealLiteralColumnOutsideTheExactDecimalRange_WhenCompiling_ThenItIsRefused()
    {
        AqlQuery query = Parse("SELECT 123456789012345678901.5 FROM COMPOSITION c");

        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(
            () => AqlSqlCompiler.Compile(query, new Dictionary<string, object?>(), tenantId: 1, skip: 0, take: 100));

        error.Message.ShouldContain("1e20");
    }

    /// <summary>
    /// Defence in depth (M1-F11): the gate admits class and version predicates, VERSION and VERSIONED_OBJECT, so each
    /// predicate, path or shape below reaches the lowering itself. Lowering only part of it would drop a constraint and
    /// widen the matched rows, so each must be refused by name instead.
    /// </summary>
    [Theory]
    [InlineData("SELECT o/name/value FROM EHR e CONTAINS OBSERVATION o[name/value=$x]", "standard predicate on OBSERVATION")]
    [InlineData("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c[name/value=$x]", "standard predicate on COMPOSITION")]
    [InlineData("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c[uid/value=$x and name/value=$x]", "standard predicate on COMPOSITION")]
    [InlineData("SELECT c/name/value FROM COMPOSITION c[uid=$x]", "standard predicate on COMPOSITION")]
    [InlineData("SELECT e/ehr_id/value FROM EHR e CONTAINS (COMPOSITION c[name/value=$x] OR OBSERVATION o)", "standard predicate on COMPOSITION")]
    [InlineData("SELECT o/name/value FROM EHR e CONTAINS COMPOSITION[name/value=$x] CONTAINS OBSERVATION o", "standard predicate on COMPOSITION")]
    [InlineData("SELECT v/uid/value FROM EHR e CONTAINS VERSION v[data/name/value=$x]", "data/name/value")]
    [InlineData("SELECT e/ehr_id/value FROM EHR e CONTAINS VERSION[data/name/value=$x]", "data/name/value")]
    [InlineData("SELECT v/uid/value FROM EHR e CONTAINS VERSION v[commit_audit/no_such_attribute=$x]", "no_such_attribute")]
    [InlineData("SELECT v/uid/value FROM EHR e CONTAINS VERSION v[lifecycle_state/value=$x]", "lifecycle_state/value")]
    [InlineData("SELECT v/uid/value FROM EHR e CONTAINS VERSIONED_OBJECT o[time_created=$x] CONTAINS VERSION v", "time_created")]
    [InlineData("SELECT v/lifecycle_state/value FROM EHR e CONTAINS VERSION v", "lifecycle_state/value")]
    [InlineData("SELECT v/lifecycle_state/defining_code/terminology_id/value FROM EHR e CONTAINS VERSION v", "lifecycle_state/defining_code/terminology_id/value")]
    [InlineData("SELECT v/owner_id/id/value FROM EHR e CONTAINS VERSION v", "owner_id/id/value")]
    [InlineData("SELECT v/commit_audit FROM EHR e CONTAINS VERSION v", "commit_audit")]
    [InlineData("SELECT v/commit_audit/committer[at0001]/name FROM EHR e CONTAINS VERSION v", "predicate")]
    [InlineData("SELECT v FROM EHR e CONTAINS VERSION v", "as a whole")]
    [InlineData("SELECT COUNT(v) FROM EHR e CONTAINS VERSION v", "as a whole")]
    [InlineData("SELECT o FROM EHR e CONTAINS VERSIONED_OBJECT o", "as a whole")]
    [InlineData("SELECT v/uid/value FROM EHR e CONTAINS VERSIONED_OBJECT o[openEHR-EHR-COMPOSITION.x.v1] CONTAINS VERSION v", "archetype")]
    [InlineData("SELECT c/name/value FROM EHR e CONTAINS VERSIONED_OBJECT o CONTAINS COMPOSITION c", "VERSIONED_OBJECT may only contain VERSION")]
    [InlineData("SELECT o/uid/value FROM EHR e CONTAINS VERSIONED_OBJECT o CONTAINS OBSERVATION b", "VERSIONED_OBJECT may only contain VERSION")]
    [InlineData("SELECT v/uid/value FROM EHR e CONTAINS COMPOSITION c CONTAINS VERSION v", "A VERSION may only be contained")]
    [InlineData("SELECT w/uid/value FROM EHR e CONTAINS VERSION v CONTAINS VERSION w", "A VERSION may only be contained")]
    [InlineData("SELECT o/uid/value FROM EHR e CONTAINS VERSION v CONTAINS VERSIONED_OBJECT o", "A VERSIONED_OBJECT may only be contained")]
    [InlineData("SELECT e/ehr_id/value FROM EHR e WHERE e/ehr_id/value LIKE 'a*'", "LIKE on the EHR id")]
    [InlineData("SELECT e/system_id FROM EHR e", "system_id")]
    [InlineData("SELECT e/time_created[at0001]/value FROM EHR e", "predicate")]
    [InlineData("SELECT MIN(e/ehr_id/value) FROM EHR e", "MIN of the EHR")]
    public void GivenAnUnloweredClassPredicatePathOrShape_WhenCompiling_ThenTheLoweringRefusesItByName(string statement, string named)
    {
        var parameters = new Dictionary<string, object?> { ["x"] = "zq-value" };

        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(
            () => AqlSqlCompiler.Compile(Parse(statement), parameters, tenantId: 1, skip: 0, take: 100));

        error.Message.ShouldContain(named);
    }

    [Fact]
    public void GivenVersionAndClassPredicateValues_WhenCompiling_ThenEachValueAndAttributeIsABoundParameter()
    {
        AqlQuery query = Parse(
            "SELECT v/commit_audit/committer/name, o/uid/value FROM EHR e CONTAINS VERSIONED_OBJECT o[uid/value=$object] "
            + "CONTAINS VERSION v[commit_audit/committer/name=$who and preceding_version_uid/value!='zq-preceding'] "
            + "CONTAINS COMPOSITION c[uid/value=$uid] WHERE e/system_id/value = $system");
        var parameters = new Dictionary<string, object?>
        {
            ["object"] = "zq-object", ["who"] = "zq-committer", ["uid"] = "zq-uid::zq::1", ["system"] = "zq-system",
        };

        CompiledAqlQuery compiled = AqlSqlCompiler.Compile(query, parameters, tenantId: 1, skip: 0, take: 100);

        foreach (string fragment in new[] { "zq", "committer" })
        {
            compiled.Sql.ShouldNotContain(fragment, Case.Insensitive);
        }

        compiled.Parameters.Select(p => p.Value).ShouldContain("zq-object");
        compiled.Parameters.Select(p => p.Value).ShouldContain("zq-committer");
        compiled.Parameters.Select(p => p.Value).ShouldContain("zq-uid::zq::1");
        compiled.Parameters.Select(p => p.Value).ShouldContain("zq-preceding");
        compiled.Parameters.Select(p => p.Value).ShouldContain("zq-system");
        compiled.Parameters.Select(p => p.Value).ShouldContain("$.committer");
    }

    [Fact]
    public void GivenAClassPredicateOverThePredicateTermBudget_WhenCompiling_ThenItIsRefusedBeforeLowering()
    {
        AqlQuery query = Parse("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c[uid/value=$x and uid/value!=$x]");
        var options = new SqlServerAqlOptions { MaxPredicateTerms = 1 };
        var parameters = new Dictionary<string, object?> { ["x"] = "zq-value" };

        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(
            () => AqlSqlCompiler.Compile(query, parameters, tenantId: 1, skip: 0, take: 100, options));

        error.Message.ShouldContain("predicate terms");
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
    [InlineData("SELECT e/ehr_id/value FROM EHR e", "predicate on the variable")]
    [InlineData("SELECT COUNT(e) FROM EHR e", "predicate on the variable")]
    [InlineData("SELECT DISTINCT e/ehr_id/value FROM EHR e ORDER BY e/ehr_id/value", "predicate on the variable")]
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
