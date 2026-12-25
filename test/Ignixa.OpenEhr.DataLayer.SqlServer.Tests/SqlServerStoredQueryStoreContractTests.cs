// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Queries;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

[Collection(SqlServerContractSuites.Name)]
[Trait("Category", "Integration")]
public sealed class SqlServerStoredQueryStoreContractTests(SqlServerContractDatabase database) : StoredQueryStoreContractTests
{
    private static readonly DateTimeOffset Saved = new(2026, 12, 11, 1, 2, 3, 4, TimeSpan.Zero);

    protected override Task<OpenEhrStoreSet> AllocateStoresAsync() => database.AllocateStoresAsync();

    [SqlServerFact]
    public async Task GivenManyConcurrentAddsOfOneNameAndVersion_WhenRun_ThenExactlyOneWinsAndItsTextIsKept()
    {
        OpenEhrStoreSet stores = await database.AllocateStoresAsync();
        IStoredQueryStore queries = stores.StoredQueries.ShouldNotBeNull();
        StoredQueryRecord[] attempts =
        [
            .. Enumerable.Range(0, 8).Select(i => Record("race", "1.0.0", "SELECT " + i + " FROM EHR e")),
        ];

        bool[] results = await Task.WhenAll(
            attempts.Select(attempt => Task.Run(() => queries.AddAsync(stores.Tenant1, attempt, CancellationToken.None))));

        results.Count(added => added).ShouldBe(1);
        StoredQueryRecord stored = (await queries.GetAsync(
            stores.Tenant1, attempts[0].Name, QueryVersionPattern.Any, CancellationToken.None)).ShouldNotBeNull();
        stored.ShouldBe(attempts[results.ToList().IndexOf(true)]);
        (await queries.ListAsync(stores.Tenant1, "race", CancellationToken.None)).ShouldHaveSingleItem();
    }

    [SqlServerFact]
    public async Task GivenPatternsWithWildcardCharactersOrTrailingSpaces_WhenListed_ThenTheyMatchLiterally()
    {
        OpenEhrStoreSet stores = await database.AllocateStoresAsync();
        IStoredQueryStore queries = stores.StoredQueries.ShouldNotBeNull();
        foreach (string name in (string[])["a_b", "axb", "a-b", "a_b.c", "a_b::a_b"])
        {
            await queries.AddAsync(stores.Tenant1, Record(name, "1.0.0"), CancellationToken.None);
        }

        // '_', '%' and '[' are not LIKE wildcards here: "a_" selects only names that begin with those two characters.
        (await queries.ListAsync(stores.Tenant1, "a_", CancellationToken.None))
            .Select(record => record.Name.Value).ShouldBe(["a_b", "a_b.c", "a_b::a_b"]);
        (await queries.ListAsync(stores.Tenant1, "a%", CancellationToken.None)).ShouldBeEmpty();
        (await queries.ListAsync(stores.Tenant1, "a[x-z]b", CancellationToken.None)).ShouldBeEmpty();

        // SQL string comparison pads with spaces, so a pattern with trailing spaces would equal the unpadded name
        // without the byte-length guard.
        (await queries.ListAsync(stores.Tenant1, "a_b ", CancellationToken.None)).ShouldBeEmpty();
        (await queries.ListAsync(stores.Tenant1, "a_b::a_b", CancellationToken.None))
            .Select(record => record.Name.Value).ShouldBe(["a_b::a_b"]);
        (await queries.ListAsync(stores.Tenant1, "a_b::a_b ", CancellationToken.None)).ShouldBeEmpty();
    }

    private static StoredQueryRecord Record(string name, string version, string q = "SELECT e/ehr_id/value FROM EHR e") =>
        new(QualifiedQueryName.Parse(name), QueryVersion.Parse(version), "AQL", q, Saved);
}
