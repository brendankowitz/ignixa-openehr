// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>What the executor does with the rest of a result, and with its connection, once it has refused the result.</summary>
public sealed class SqlServerAqlExecutorCleanupTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string Names = "SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c";

    /// <summary>
    /// The first name is over the limit. Closing a reader reads what is left of its result, so the statement must be
    /// cancelled first. What was on its way by then still arrives, which is why the result is large.
    /// </summary>
    [SqlServerFact]
    [Trait("Category", "Integration")]
    public async Task GivenALargeResult_WhenItIsRefusedAtItsFirstRow_ThenTheRestIsNotRead()
    {
        const int Rows = 40;
        const int NameLength = 1_000_000;
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, new TenantId(1), [.. Enumerable.Range(0, Rows).Select(_ => Composition(new string('n', NameLength)))]);
        await using var proxy = new StallingSqlProxy(database, int.MaxValue);

        AqlExecutionResult result = await RunAsync(proxy.ConnectionString);

        result.ShouldBeOfType<AqlExecutionResult.NotSupported>().IsResultLimit.ShouldBeTrue();
        proxy.Received.ShouldBeLessThan(Rows * NameLength * sizeof(char) / 2L);
    }

    [SqlServerFact]
    [Trait("Category", "Integration")]
    public async Task GivenAConnectionThatCannotBeClosed_WhenTheResultIsRefused_ThenTheRefusalDecides()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, new TenantId(1), Composition(new string('n', 2_000)));

        // The observer finds connections by their server, and the proxy has an address of its own.
        await using var proxy = new StallingSqlProxy(database, int.MaxValue);
        using var connections = new SqlConnectionObserver(proxy.ConnectionString);
        connections.FailNextClose(new InvalidOperationException());
        using var activity = new Activity("test");
        activity.Start();

        AqlExecutionResult result = await RunAsync(proxy.ConnectionString);

        result.ShouldBeOfType<AqlExecutionResult.NotSupported>().IsResultLimit.ShouldBeTrue();
        ActivityEvent failure = activity.Events.ShouldHaveSingleItem();
        failure.Name.ShouldBe("ignixa.openehr.sql.cleanup_failed");
        failure.Tags.ShouldBe([new("exception.type", typeof(InvalidOperationException).FullName)]);
        await connections.Connection.DisposeAsync();
    }

    private static Task<AqlExecutionResult> RunAsync(string database) =>
        new SqlServerAqlExecutor(_ => database, new SqlServerAqlOptions { MaxResultBytes = 1_000 }).ExecuteAsync(
            new TenantId(1), Parse(Names), new Dictionary<string, object?>(), null, null, CancellationToken.None);
}
