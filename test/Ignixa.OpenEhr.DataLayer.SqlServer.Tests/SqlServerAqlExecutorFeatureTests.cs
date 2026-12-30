// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>Compile refusals stop before any connection, so these need no database.</summary>
public sealed class SqlServerAqlExecutorFeatureTests
{
    private static readonly SqlServerAqlExecutor Executor =
        new(_ => throw new InvalidOperationException("The resolver must not run."));

    [Fact]
    public async Task GivenDisallowedFeatures_WhenExecuting_ThenTheFirstSortedFeatureIsCarriedAndScopeAndReasonAreUnchanged()
    {
        AqlExecutionResult result = await Execute(
            "SELECT TERMINOLOGY('lookup', 'local', 'code=x') FROM COMPOSITION c WHERE c/name/value = c/language/code_string");

        var refused = result.ShouldBeOfType<AqlExecutionResult.NotSupported>();
        refused.Feature.ShouldBe(AqlFeature.PathComparison);
        refused.Scope.ShouldBe(AqlNotSupportedScope.Query);
        refused.Reason.ShouldBe("Unsupported SQL Server AQL features: PathComparison, TerminologyFunction.");
        refused.IsFeaturePublic.ShouldBeTrue();
        refused.IsResultLimit.ShouldBeFalse();
    }

    [Fact]
    public async Task GivenARefusalThatIsNotAFeature_WhenExecuting_ThenFeatureIsNull()
    {
        AqlExecutionResult result = await Execute("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value = NULL");

        var refused = result.ShouldBeOfType<AqlExecutionResult.NotSupported>();
        refused.Feature.ShouldBeNull();
        refused.IsFeaturePublic.ShouldBeFalse();
        refused.IsResultLimit.ShouldBeFalse();
        refused.Scope.ShouldBe(AqlNotSupportedScope.Query);
    }

    // One query per feature the compiler names when a query uses a whole object as something other than a column.
    [Theory]
    [InlineData("SELECT DISTINCT c FROM COMPOSITION c", AqlFeature.SelectDistinct)]
    [InlineData("SELECT c FROM COMPOSITION c ORDER BY c", AqlFeature.OrderBy)]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c = 'zq-secret'", AqlFeature.Comparison)]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c LIKE 'zq-secret*'", AqlFeature.Like)]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c matches {'zq-secret', 'b'}", AqlFeature.MatchesValues)]
    [InlineData("SELECT c FROM COMPOSITION c WHERE CONCAT('zq-secret', 'b') = c", AqlFeature.FunctionComparison)]
    [InlineData("SELECT LENGTH(c) FROM COMPOSITION c", AqlFeature.StringFunction)]
    [InlineData("SELECT ABS(c) FROM COMPOSITION c", AqlFeature.NumericFunction)]
    [InlineData("SELECT MIN(c) FROM COMPOSITION c", AqlFeature.Min)]
    [InlineData("SELECT MAX(c) FROM COMPOSITION c", AqlFeature.Max)]
    [InlineData("SELECT SUM(c) FROM COMPOSITION c", AqlFeature.Sum)]
    [InlineData("SELECT AVG(c) FROM COMPOSITION c", AqlFeature.Avg)]
    [InlineData("SELECT COUNT(DISTINCT s) FROM EHR_STATUS s", AqlFeature.CountDistinct)]
    [InlineData("SELECT DISTINCT e/ehr_status FROM EHR e", AqlFeature.SelectDistinct)]
    [InlineData("SELECT DISTINCT f/details/item/value/accuracy FROM EHR e CONTAINS FOLDER f", AqlFeature.SelectDistinct)]
    [InlineData("SELECT LENGTH(f/details/item/value/accuracy) FROM EHR e CONTAINS FOLDER f", AqlFeature.StringFunction)]
    [InlineData("SELECT MAX(f/details/item/value/accuracy) FROM EHR e CONTAINS FOLDER f", AqlFeature.Max)]
    [InlineData("SELECT e FROM EHR e", AqlFeature.EhrMetadataPath)]
    [InlineData("SELECT v FROM EHR e CONTAINS VERSION v", AqlFeature.Version)]
    [InlineData("SELECT o FROM EHR e CONTAINS VERSIONED_OBJECT o", AqlFeature.VersionedObject)]
    public async Task GivenAWholeObjectUsedAsAnOperand_WhenExecuting_ThenItsFeatureIsPublic(string aql, AqlFeature feature)
    {
        AqlExecutionResult result = await Execute(aql);

        var refused = result.ShouldBeOfType<AqlExecutionResult.NotSupported>();
        refused.Feature.ShouldBe(feature, refused.Reason);
        refused.IsFeaturePublic.ShouldBeTrue();
        refused.IsResultLimit.ShouldBeFalse();
        refused.Scope.ShouldBe(AqlNotSupportedScope.Query);
    }

    [Theory]
    [InlineData("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value = c/language/code_string", AqlFeature.PathComparison)]
    [InlineData("SELECT TERMINOLOGY('lookup', 'local', 'code=x') FROM COMPOSITION c", AqlFeature.TerminologyFunction)]
    public async Task GivenAFeatureTheStoreDoesNotSupportAtAll_WhenExecuting_ThenItIsPublic(string aql, AqlFeature feature)
    {
        AqlExecutionResult result = await Execute(aql);

        var refused = result.ShouldBeOfType<AqlExecutionResult.NotSupported>();
        refused.Feature.ShouldBe(feature);
        refused.IsFeaturePublic.ShouldBeTrue();
    }

    // A repeated attribute was refused before whole objects were supported, by the same features. Its refusal stays private.
    [Theory]
    [InlineData("SELECT c/content FROM COMPOSITION c", AqlFeature.PathColumn)]
    [InlineData("SELECT DISTINCT c/content FROM COMPOSITION c", AqlFeature.PathColumn)]
    [InlineData("SELECT f/folders FROM EHR e CONTAINS FOLDER f", AqlFeature.PathColumn)]
    [InlineData("SELECT c FROM COMPOSITION c ORDER BY c/content", AqlFeature.OrderBy)]
    [InlineData("SELECT LENGTH(c/content) FROM COMPOSITION c", AqlFeature.StringFunction)]
    [InlineData("SELECT c FROM COMPOSITION c WHERE LENGTH(c/content) = 1", AqlFeature.StringFunction)]
    [InlineData("SELECT c FROM COMPOSITION c WHERE CONCAT('zq-secret', 'b') = c/content", AqlFeature.FunctionComparison)]
    [InlineData("SELECT ABS(c/content) FROM COMPOSITION c", AqlFeature.NumericFunction)]
    [InlineData("SELECT MIN(c/content) FROM COMPOSITION c", AqlFeature.Min)]
    [InlineData("SELECT AVG(c/content) FROM COMPOSITION c", AqlFeature.Avg)]
    [InlineData("SELECT COUNT(c/content) FROM COMPOSITION c", AqlFeature.CountPath)]
    [InlineData("SELECT COUNT(DISTINCT c/content) FROM COMPOSITION c", AqlFeature.CountDistinct)]
    public async Task GivenARepeatedAttributeUsedAsAValue_WhenExecuting_ThenItsFeatureIsCarriedButNotPublic(string aql, AqlFeature feature)
    {
        AqlExecutionResult result = await Execute(aql);

        var refused = result.ShouldBeOfType<AqlExecutionResult.NotSupported>();
        refused.Feature.ShouldBe(feature, refused.Reason);
        refused.IsFeaturePublic.ShouldBeFalse();
    }

    // At least one refusal per reason the compiler can give; the ones that need stored values are in the integration tests.
    [Theory]
    [InlineData("SELECT TERMINOLOGY('lookup', 'local', 'code=x') FROM COMPOSITION c", AqlUnsupportedReason.Feature)]
    [InlineData("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value = c/language/code_string", AqlUnsupportedReason.Feature)]
    [InlineData("SELECT x/name/value FROM ZQSECRET x", AqlUnsupportedReason.Containment)]
    [InlineData("SELECT c/name/value FROM OBSERVATION o CONTAINS COMPOSITION c", AqlUnsupportedReason.Containment)]
    [InlineData("SELECT s/uid/value FROM EHR_STATUS s[openEHR-EHR-EHR_STATUS.zq.v1]", AqlUnsupportedReason.Predicate)]
    [InlineData("SELECT c/zqsecret FROM COMPOSITION c", AqlUnsupportedReason.Path)]
    [InlineData("SELECT o/name/value FROM COMPOSITION c CONTAINS (OBSERVATION o OR EVALUATION v)", AqlUnsupportedReason.Path)]
    [InlineData("SELECT c/content FROM COMPOSITION c", AqlUnsupportedReason.RepeatedPath)]
    [InlineData("SELECT LENGTH(c/content) FROM COMPOSITION c", AqlUnsupportedReason.RepeatedPath)]
    [InlineData("SELECT AVG(c/content) FROM COMPOSITION c", AqlUnsupportedReason.RepeatedPath)]
    [InlineData("SELECT c FROM COMPOSITION c ORDER BY c", AqlUnsupportedReason.StructuredValue)]
    [InlineData("SELECT MAX(c) FROM COMPOSITION c", AqlUnsupportedReason.StructuredValue)]
    [InlineData("SELECT e FROM EHR e", AqlUnsupportedReason.StructuredValue)]
    [InlineData("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value > true", AqlUnsupportedReason.Comparison)]
    [InlineData("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value = NULL", AqlUnsupportedReason.Value)]
    [InlineData("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value = $zqsecret", AqlUnsupportedReason.Value)]
    [InlineData("SELECT e/ehr_id/value FROM EHR e WHERE e/ehr_id/value LIKE 'zq-secret*'", AqlUnsupportedReason.LikePattern)]
    [InlineData("SELECT LENGTH(1) FROM COMPOSITION c", AqlUnsupportedReason.Function)]
    [InlineData("SELECT COUNT(*), c/name/value FROM COMPOSITION c", AqlUnsupportedReason.Aggregate)]
    [InlineData("SELECT DISTINCT c/name/value FROM COMPOSITION c ORDER BY c/uid/value", AqlUnsupportedReason.Ordering)]
    [InlineData("SELECT TOP 5 BACKWARD c/name/value FROM COMPOSITION c", AqlUnsupportedReason.Ordering)]
    public async Task GivenARefusedConstruct_WhenExecuting_ThenItsReasonCodeIsReported(string aql, AqlUnsupportedReason reason)
    {
        AqlExecutionResult result = await Execute(aql);

        var refused = result.ShouldBeOfType<AqlExecutionResult.NotSupported>();
        refused.ReasonCode.ShouldBe(reason, refused.Reason);
    }

    [Fact]
    public async Task GivenMoreBoundValuesThanAStatementTakes_WhenExecuting_ThenTheReasonCodeIsComplexity()
    {
        string values = string.Join(", ", Enumerable.Range(0, 3000).Select(i => $"'v{i}'"));

        AqlExecutionResult result = await Execute($"SELECT c/name/value FROM COMPOSITION c WHERE c/name/value matches {{{values}}}");

        result.ShouldBeOfType<AqlExecutionResult.NotSupported>().ReasonCode.ShouldBe(AqlUnsupportedReason.Complexity);
    }

    private static Task<AqlExecutionResult> Execute(string aql) =>
        Executor.ExecuteAsync(new TenantId(1), Parse(aql), new Dictionary<string, object?>(), null, null, CancellationToken.None);
}
