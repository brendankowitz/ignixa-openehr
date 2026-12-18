// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Queries;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>
/// Contract of the optional <see cref="IStoredQueryStore"/> port, which a store implements alongside
/// <see cref="Ignixa.OpenEhr.Domain.Storage.ITemplateStore"/>. A DataLayer subscribes (subclasses this suite) once its
/// store implements the port, and every test then fails if it does not. A DataLayer whose store lacks the port does not
/// subclass it, so it runs none of these tests rather than passing them vacuously: this repository uses xUnit 2, which
/// has no runtime skip (<c>Assert.Skip</c> is xUnit 3), and an early return would be reported as a pass. A store
/// without the port answers 501 for every stored query operation.
/// </summary>
public abstract class StoredQueryStoreContractTests : OpenEhrStoreContractTestBase
{
    private const string SelectEhr = "SELECT e/ehr_id/value FROM EHR e";

    // A whole millisecond, as the store handler produces.
    private static readonly DateTimeOffset SavedAt = new(2026, 12, 11, 1, 2, 3, 4, TimeSpan.Zero);

    [Fact]
    public async Task GivenAStoredQuery_WhenGotByItsExactVersion_ThenItIsReturnedUnchanged()
    {
        IStoredQueryStore queries = await CreateQueriesAsync();
        StoredQueryRecord record = Record("org.openehr::compositions", "1.2.3");

        (await queries.AddAsync(Tenant1, record, CancellationToken.None)).ShouldBeTrue();

        StoredQueryRecord stored = (await queries.GetAsync(
            Tenant1, record.Name, QueryVersionPattern.Exact(record.Version), CancellationToken.None)).ShouldNotBeNull();
        stored.ShouldBe(record);
    }

    [Fact]
    public async Task GivenAnExistingNameAndVersion_WhenAddedAgain_ThenItIsFalseAndTheFirstIsKept()
    {
        IStoredQueryStore queries = await CreateQueriesAsync();
        StoredQueryRecord first = Record("compositions", "1.0.0", "SELECT 1 FROM EHR e");
        StoredQueryRecord second = Record("compositions", "1.0.0", "SELECT 2 FROM EHR e", saved: SavedAt.AddMinutes(1));
        StoredQueryRecord otherVersion = Record("compositions", "1.0.1", "SELECT 3 FROM EHR e");
        (await queries.AddAsync(Tenant1, first, CancellationToken.None)).ShouldBeTrue();

        (await queries.AddAsync(Tenant1, second, CancellationToken.None)).ShouldBeFalse();
        (await queries.AddAsync(Tenant1, otherVersion, CancellationToken.None)).ShouldBeTrue();

        (await queries.GetAsync(Tenant1, first.Name, QueryVersionPattern.Exact(first.Version), CancellationToken.None)).ShouldBe(first);
        (await queries.ListAsync(Tenant1, null, CancellationToken.None)).ShouldBe([first, otherVersion]);
    }

    [Fact]
    public async Task GivenManyVersions_WhenGotByPattern_ThenTheHighestMatchingVersionIsReturnedInNumericOrder()
    {
        IStoredQueryStore queries = await CreateQueriesAsync();
        foreach (string version in (string[])["1.0.0", "1.0.10", "1.0.9", "1.2.0", "2.0.0", "10.0.0", "1.10.0"])
        {
            (await queries.AddAsync(Tenant1, Record("compositions", version), CancellationToken.None)).ShouldBeTrue();
        }

        QualifiedQueryName name = QualifiedQueryName.Parse("compositions");

        (await LatestAsync(queries, Tenant1, name, "")).ShouldBe("10.0.0");
        (await LatestAsync(queries, Tenant1, name, "1")).ShouldBe("1.10.0");
        (await LatestAsync(queries, Tenant1, name, "1.0")).ShouldBe("1.0.10");
        (await LatestAsync(queries, Tenant1, name, "1.2")).ShouldBe("1.2.0");
        (await LatestAsync(queries, Tenant1, name, "2")).ShouldBe("2.0.0");
        (await LatestAsync(queries, Tenant1, name, "10")).ShouldBe("10.0.0");
        (await LatestAsync(queries, Tenant1, name, "1.0.9")).ShouldBe("1.0.9");
    }

    [Fact]
    public async Task GivenNoMatch_WhenGot_ThenItIsNull()
    {
        IStoredQueryStore queries = await CreateQueriesAsync();
        await queries.AddAsync(Tenant1, Record("compositions", "1.0.0"), CancellationToken.None);
        await queries.AddAsync(Tenant1, Record("ns::compositions", "3.0.0"), CancellationToken.None);

        (await LatestAsync(queries, Tenant1, QualifiedQueryName.Parse("unknown"), "")).ShouldBeNull();
        (await LatestAsync(queries, Tenant1, QualifiedQueryName.Parse("compositions"), "1.0.1")).ShouldBeNull();
        (await LatestAsync(queries, Tenant1, QualifiedQueryName.Parse("compositions"), "1.1")).ShouldBeNull();
        (await LatestAsync(queries, Tenant1, QualifiedQueryName.Parse("compositions"), "2")).ShouldBeNull();
        (await LatestAsync(queries, Tenant1, QualifiedQueryName.Parse("other::compositions"), "")).ShouldBeNull();
        (await LatestAsync(queries, Tenant1, QualifiedQueryName.Parse("ns::compositions"), "1")).ShouldBeNull();
    }

    [Fact]
    public async Task GivenQueriesOfSeveralNames_WhenListedWithNoPattern_ThenAllVersionsAreListedByNameThenNumericVersion()
    {
        IStoredQueryStore queries = await CreateQueriesAsync();
        StoredQueryRecord[] records =
        [
            Record("org.openehr::compositions", "10.0.0"),
            Record("org.openehr::compositions", "2.0.0"),
            Record("zeta", "1.0.0"),
            Record("alpha", "1.0.10"),
            Record("alpha", "1.0.9"),
            Record("org.openehr::ehrs", "1.0.0"),
        ];
        foreach (StoredQueryRecord record in records)
        {
            (await queries.AddAsync(Tenant1, record, CancellationToken.None)).ShouldBeTrue();
        }

        IReadOnlyList<StoredQueryRecord> all = await queries.ListAsync(Tenant1, null, CancellationToken.None);

        all.Select(Label).ShouldBe(
        [
            "alpha 1.0.9",
            "alpha 1.0.10",
            "org.openehr::compositions 2.0.0",
            "org.openehr::compositions 10.0.0",
            "org.openehr::ehrs 1.0.0",
            "zeta 1.0.0",
        ]);
        (await queries.ListAsync(Tenant1, string.Empty, CancellationToken.None)).Select(Label).ShouldBe(all.Select(Label));
    }

    [Fact]
    public async Task GivenQueriesOfSeveralNames_WhenListedByAPattern_ThenAPlainPatternIsAPrefixAndANamespacedOneIsExact()
    {
        IStoredQueryStore queries = await CreateQueriesAsync();
        foreach ((string name, string version) in (IEnumerable<(string, string)>)
            [
                ("org.openehr::compositions", "1.0.0"),
                ("org.openehr::compositions", "1.1.0"),
                ("org.openehr::compositions2", "1.0.0"),
                ("org.openehrx", "1.0.0"),
                ("org.example::compositions", "1.0.0"),
                ("compositions", "1.0.0"),
            ])
        {
            await queries.AddAsync(Tenant1, Record(name, version), CancellationToken.None);
        }

        (await ListLabelsAsync(queries, "org.openehr")).ShouldBe(
        [
            "org.openehr::compositions 1.0.0",
            "org.openehr::compositions 1.1.0",
            "org.openehr::compositions2 1.0.0",
            "org.openehrx 1.0.0",
        ]);
        (await ListLabelsAsync(queries, "org.openehr::compositions")).ShouldBe(
            ["org.openehr::compositions 1.0.0", "org.openehr::compositions 1.1.0"]);
        (await ListLabelsAsync(queries, "compositions")).ShouldBe(["compositions 1.0.0"]);
        (await ListLabelsAsync(queries, "org.openehr::")).ShouldBeEmpty();
        (await ListLabelsAsync(queries, "org.openehr::composition")).ShouldBeEmpty();
        (await ListLabelsAsync(queries, "nothing")).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenNamesDifferingOnlyInCase_WhenAddedGotAndListed_ThenTheyAreDifferentQueries()
    {
        IStoredQueryStore queries = await CreateQueriesAsync();
        StoredQueryRecord lower = Record("compositions", "1.0.0", "SELECT 1 FROM EHR e");
        StoredQueryRecord upper = Record("Compositions", "1.0.0", "SELECT 2 FROM EHR e");

        (await queries.AddAsync(Tenant1, lower, CancellationToken.None)).ShouldBeTrue();
        (await queries.AddAsync(Tenant1, upper, CancellationToken.None)).ShouldBeTrue();

        (await queries.GetAsync(Tenant1, lower.Name, QueryVersionPattern.Any, CancellationToken.None)).ShouldBe(lower);
        (await queries.GetAsync(Tenant1, upper.Name, QueryVersionPattern.Any, CancellationToken.None)).ShouldBe(upper);
        (await queries.GetAsync(Tenant1, QualifiedQueryName.Parse("COMPOSITIONS"), QueryVersionPattern.Any, CancellationToken.None)).ShouldBeNull();
        (await queries.ListAsync(Tenant1, "compositions", CancellationToken.None)).ShouldBe([lower]);
        (await queries.ListAsync(Tenant1, "Compositions", CancellationToken.None)).ShouldBe([upper]);
        (await queries.ListAsync(Tenant1, "COMPOSITIONS", CancellationToken.None)).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAQueryTextAndSavedInstant_WhenReadBack_ThenTheyAreExactlyWhatWasAdded()
    {
        IStoredQueryStore queries = await CreateQueriesAsync();
        string q = "SELECT e/ehr_id/value\r\nFROM EHR e\r\nWHERE e/ehr_id/value = 'caf\u00E9 \U0001F600 \u65E5\u672C'  \r\n";
        var saved = new DateTimeOffset(2026, 12, 11, 1, 2, 3, 4, TimeSpan.Zero);
        StoredQueryRecord record = Record("text", "1.0.0", q, saved);
        await queries.AddAsync(Tenant1, record, CancellationToken.None);

        StoredQueryRecord stored = (await queries.GetAsync(Tenant1, record.Name, QueryVersionPattern.Any, CancellationToken.None))
            .ShouldNotBeNull();
        StoredQueryRecord listed = (await queries.ListAsync(Tenant1, "text", CancellationToken.None)).ShouldHaveSingleItem();

        foreach (StoredQueryRecord read in (StoredQueryRecord[])[stored, listed])
        {
            read.Q.ShouldBe(q);
            string.Equals(read.Q, q, StringComparison.Ordinal).ShouldBeTrue();
            read.Saved.ShouldBe(saved);
            read.Saved.Millisecond.ShouldBe(4);
            read.QueryType.ShouldBe("AQL");
            read.Name.Value.ShouldBe("text");
            read.Version.ShouldBe(new QueryVersion(1, 0, 0));
        }
    }

    [Fact]
    public async Task GivenQueriesInOneTenant_WhenReadFromTheOther_ThenNothingCrossesTenants()
    {
        IStoredQueryStore queries = await CreateQueriesAsync();
        StoredQueryRecord one = Record("shared", "1.0.0", "SELECT 1 FROM EHR e");
        await queries.AddAsync(Tenant1, one, CancellationToken.None);

        (await queries.GetAsync(Tenant2, one.Name, QueryVersionPattern.Any, CancellationToken.None)).ShouldBeNull();
        (await queries.ListAsync(Tenant2, null, CancellationToken.None)).ShouldBeEmpty();
        (await queries.ListAsync(Tenant2, "shared", CancellationToken.None)).ShouldBeEmpty();

        // The same name and version is free in the other tenant, and each tenant then keeps its own text.
        StoredQueryRecord two = Record("shared", "1.0.0", "SELECT 2 FROM EHR e", saved: SavedAt.AddMinutes(1));
        (await queries.AddAsync(Tenant2, two, CancellationToken.None)).ShouldBeTrue();
        (await queries.GetAsync(Tenant1, one.Name, QueryVersionPattern.Any, CancellationToken.None)).ShouldBe(one);
        (await queries.GetAsync(Tenant2, one.Name, QueryVersionPattern.Any, CancellationToken.None)).ShouldBe(two);
        (await queries.ListAsync(Tenant1, null, CancellationToken.None)).ShouldBe([one]);
        (await queries.ListAsync(Tenant2, null, CancellationToken.None)).ShouldBe([two]);
    }

    [Fact]
    public async Task GivenDefaultTenantId_WhenAnyMethodIsCalled_ThenItThrowsArgumentException()
    {
        IStoredQueryStore queries = await CreateQueriesAsync();
        TenantId none = default;
        StoredQueryRecord record = Record("t", "1.0.0");
        Dictionary<string, Func<Task>> calls = new()
        {
            ["AddAsync"] = () => queries.AddAsync(none, record, CancellationToken.None),
            ["GetAsync"] = () => queries.GetAsync(none, record.Name, QueryVersionPattern.Any, CancellationToken.None),
            ["ListAsync"] = () => queries.ListAsync(none, null, CancellationToken.None),
        };

        foreach ((string name, Func<Task> call) in calls)
        {
            await Should.ThrowAsync<ArgumentException>(call, name);
        }
    }

    [Fact]
    public async Task GivenNullArguments_WhenAnyMethodIsCalled_ThenItThrowsArgumentNullException()
    {
        IStoredQueryStore queries = await CreateQueriesAsync();
        Dictionary<string, Func<Task>> calls = new()
        {
            ["AddAsync(query)"] = () => queries.AddAsync(Tenant1, null!, CancellationToken.None),
            ["GetAsync(name)"] = () => queries.GetAsync(Tenant1, null!, QueryVersionPattern.Any, CancellationToken.None),
        };

        foreach ((string name, Func<Task> call) in calls)
        {
            await Should.ThrowAsync<ArgumentNullException>(call, name);
        }
    }

    private static StoredQueryRecord Record(string name, string version, string q = SelectEhr, DateTimeOffset? saved = null) =>
        new(QualifiedQueryName.Parse(name), QueryVersion.Parse(version), "AQL", q, saved ?? SavedAt);

    private static string Label(StoredQueryRecord record) => $"{record.Name} {record.Version}";

    private static async Task<string?> LatestAsync(
        IStoredQueryStore queries, TenantId tenantId, QualifiedQueryName name, string pattern) =>
        (await queries.GetAsync(tenantId, name, QueryVersionPattern.Parse(pattern), CancellationToken.None))?.Version.ToString();

    private async Task<string[]> ListLabelsAsync(IStoredQueryStore queries, string pattern) =>
        [.. (await queries.ListAsync(Tenant1, pattern, CancellationToken.None)).Select(Label)];

    private async Task<IStoredQueryStore> CreateQueriesAsync()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        return stores.StoredQueries.ShouldNotBeNull("A DataLayer that runs this suite must implement IStoredQueryStore on its template store.");
    }
}
