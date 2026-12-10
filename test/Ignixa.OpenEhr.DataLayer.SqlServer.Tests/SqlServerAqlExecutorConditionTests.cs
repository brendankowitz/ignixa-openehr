// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>Boolean conditions, ordering and data that contains SQL punctuation, run through the AQL executor.</summary>
[Trait("Category", "Integration")]
public sealed class SqlServerAqlExecutorConditionTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string FromComposition = " FROM EHR e CONTAINS COMPOSITION c";
    private const string Name = "c/name/value";

    private static readonly TenantId Tenant = new(1);

    [SqlServerFact]
    public async Task GivenAndOrNotConditions_WhenQuerying_ThenTheyCombineWithTwoValuedLogic()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, Composition("alpha"), Composition("beta"), Composition("gamma"));

        Values(await ExecuteAsync(database, "SELECT " + Name + FromComposition + " WHERE " + Name + " = 'alpha' OR " + Name + " = 'gamma' ORDER BY " + Name))
            .ShouldBe([["alpha"], ["gamma"]]);
        Values(await ExecuteAsync(database, "SELECT " + Name + FromComposition + " WHERE NOT " + Name + " = 'beta' ORDER BY " + Name))
            .ShouldBe([["alpha"], ["gamma"]]);
        Values(await ExecuteAsync(database, "SELECT " + Name + FromComposition + " WHERE " + Name + " != 'beta' AND " + Name + " > 'alpha' ORDER BY " + Name))
            .ShouldBe([["gamma"]]);
    }

    [SqlServerFact]
    public async Task GivenRepeatedOrderByPathAndDistinct_WhenOrderingDescending_ThenRowsAreOrderedWithoutDuplicateKeys()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, Composition("b"), Composition("a"), Composition("b"), Composition("c"));

        Values(await ExecuteAsync(database, "SELECT " + Name + FromComposition + " ORDER BY " + Name + " DESC, " + Name))
            .ShouldBe([["c"], ["b"], ["b"], ["a"]]);
        Values(await ExecuteAsync(database, "SELECT DISTINCT " + Name + FromComposition + " ORDER BY " + Name + " DESC"))
            .ShouldBe([["c"], ["b"], ["a"]]);
    }

    [SqlServerFact]
    public async Task GivenNamesContainingSqlPunctuation_WhenMatchingByLiteralAndParameter_ThenTheyAreOnlyData()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        const string Quoted = "O'Brien; DROP --";
        const string Commented = "x; -- [y] /* z */ \"w\"";
        await NewEhrWithAsync(store, Tenant, Composition(Quoted), Composition(Commented), Composition("plain"));

        Values(await ExecuteAsync(database, "SELECT " + Name + FromComposition + " WHERE " + Name + " = 'x; -- [y] /* z */ \"w\"'"))
            .ShouldBe([[Commented]]);
        Values(await ExecuteAsync(database, "SELECT " + Name + FromComposition + " WHERE " + Name + " = $name", new() { ["name"] = Quoted }))
            .ShouldBe([[Quoted]]);
        Values(await ExecuteAsync(database, "SELECT " + Name + FromComposition + " WHERE " + Name + " = $name", new() { ["name"] = "x' OR '1'='1" }))
            .ShouldBe([]);
    }

    [SqlServerFact]
    public async Task GivenAnEhrWithNoCompositions_WhenCountingAndSelecting_ThenCountIsZeroAndRowsAreEmpty()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant);

        Values(await ExecuteAsync(database, "SELECT COUNT(*)" + FromComposition)).ShouldBe([[0L]]);
        Values(await ExecuteAsync(database, "SELECT " + Name + FromComposition)).ShouldBe([]);
    }

    private static IReadOnlyList<IReadOnlyList<object?>> Values(AqlExecutionResult result) =>
        result.ShouldBeOfType<AqlExecutionResult.Rows>().Values;

    private static Task<AqlExecutionResult> ExecuteAsync(string database, string aql, Dictionary<string, object?>? parameters = null) =>
        new SqlServerAqlExecutor(_ => database).ExecuteAsync(Tenant, Parse(aql), parameters ?? [], null, null, CancellationToken.None);
}
