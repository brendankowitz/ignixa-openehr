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
    }

    [Fact]
    public async Task GivenARefusalThatIsNotAFeature_WhenExecuting_ThenFeatureIsNull()
    {
        AqlExecutionResult result = await Execute("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value = NULL");

        var refused = result.ShouldBeOfType<AqlExecutionResult.NotSupported>();
        refused.Feature.ShouldBeNull();
        refused.Scope.ShouldBe(AqlNotSupportedScope.Query);
    }

    private static Task<AqlExecutionResult> Execute(string aql) =>
        Executor.ExecuteAsync(new TenantId(1), Parse(aql), new Dictionary<string, object?>(), null, null, CancellationToken.None);
}
