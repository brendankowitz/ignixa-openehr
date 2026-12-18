// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// One SQL Server database seeded once with the EHRbase oracle's seed data, shared by every case in
/// <see cref="SqlServerAqlOracleTests"/>. It owns its own <see cref="SqlServerTestDatabases"/>, which starts no Docker: it
/// connects to the SQL Server named by <c>IGNIXA_OPENEHR_SQLSERVER_TEST_CONNECTION</c> (in CI, the configured container).
/// Like <see cref="SqlServerContractDatabase"/>, it deploys and seeds on first use, never when every test is skipped, so
/// the SQL-free completeness guard runs without a server.
/// </summary>
public sealed class OracleSeededDatabase : IAsyncLifetime
{
    /// <summary>The tenant everything is seeded under and queried as.</summary>
    internal static readonly TenantId Tenant = new(1);

    private readonly SqlServerTestDatabases _databases = new();
    private readonly Lazy<Task<Seeded>> _seeded;

    public OracleSeededDatabase()
    {
        _seeded = new Lazy<Task<Seeded>>(SeedAsync);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => _databases.DisposeAsync();

    /// <summary>Returns the seeded database and the identifiers the seed chose.</summary>
    internal Task<Seeded> GetAsync() => _seeded.Value;

    private async Task<Seeded> SeedAsync()
    {
        string database = await StoreSeedRows.DeployAsync(_databases);
        OracleIdentities identities = await OracleSeeder.SeedAsync(
            new SqlServerOpenEhrStore(_ => database), Tenant, OracleCorpus.LoadSeed(), CancellationToken.None);
        return new Seeded(database, identities);
    }

    /// <summary>A seeded database's connection string and the placeholder values the seed chose.</summary>
    internal sealed record Seeded(string Database, OracleIdentities Identities);
}
