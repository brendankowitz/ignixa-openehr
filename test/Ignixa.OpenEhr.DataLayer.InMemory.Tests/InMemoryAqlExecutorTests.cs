// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.DataLayer.InMemory.Tests;

public sealed class InMemoryAqlExecutorTests
{
    private static readonly IReadOnlyDictionary<string, object?> NoParameters = new Dictionary<string, object?>();

    [Fact]
    public async Task GivenAnyQuery_WhenExecuted_ThenNotSupportedWithAReason()
    {
        var executor = new InMemoryAqlExecutor();
        AqlQuery query = AqlParser.Parse("SELECT e/ehr_id/value FROM EHR e").Query.ShouldNotBeNull();

        AqlExecutionResult result = await executor.ExecuteAsync(
            new TenantId(1), query, NoParameters, null, null, CancellationToken.None);

        result.ShouldBe(new AqlExecutionResult.NotSupported("AQL is not supported by the in-memory store."));
    }

    [Fact]
    public async Task GivenDefaultTenantId_WhenExecuted_ThenThrows()
    {
        var executor = new InMemoryAqlExecutor();
        AqlQuery query = AqlParser.Parse("SELECT e/ehr_id/value FROM EHR e").Query.ShouldNotBeNull();

        await Should.ThrowAsync<ArgumentException>(
            () => executor.ExecuteAsync(default, query, NoParameters, null, null, CancellationToken.None));
    }
}
