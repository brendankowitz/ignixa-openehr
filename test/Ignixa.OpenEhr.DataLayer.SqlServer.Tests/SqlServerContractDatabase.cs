// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// The one deployed database the SQL Server contract suites share. It is created on the first allocation, never when
/// every contract test is skipped, and each allocation hands out two tenants no earlier allocation used, so the tests
/// see only their own data.
/// </summary>
public sealed class SqlServerContractDatabase : IAsyncLifetime
{
    private readonly SqlServerTestDatabases _databases = new();
    private readonly Lazy<Task<string>> _database;
    private int _allocations;

    public SqlServerContractDatabase()
    {
        _database = new Lazy<Task<string>>(() => StoreSeedRows.DeployAsync(_databases));
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => _databases.DisposeAsync();

    /// <summary>Returns the shared store with two tenants that are empty and belong to the caller alone.</summary>
    public async Task<OpenEhrStoreSet> AllocateStoresAsync()
    {
        string database = await _database.Value;
        int allocation = Interlocked.Increment(ref _allocations);
        var store = new SqlServerOpenEhrStore(_ => database);
        return new OpenEhrStoreSet(
            store, store, store, store, store, store, store, new TenantId((2 * allocation) - 1), new TenantId(2 * allocation))
        {
            Aql = new SqlServerAqlExecutor(_ => database),
        };
    }
}
