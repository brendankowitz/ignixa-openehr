// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// A root <c>EHR[ehr_id/value = ...]</c> answers exactly what the same query filtered by <c>e/ehr_id/value</c> in WHERE
/// answers: the EHR seek each row source repeats narrows where SQL Server looks, never which rows match. A missing
/// optional child stays a null, an id that is not a GUID or names no visible EHR matches nothing.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerAqlExecutorEhrScopeTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string FromBp = " CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure + "]";

    private static readonly TenantId Tenant = new(1);

    [SqlServerFact]
    public async Task GivenTwoEhrsWithEqualContent_WhenScopingEachCorpusQuery_ThenItAnswersAsTheWhereFilterDoes()
    {
        Seed seed = await SeedAsync();

        foreach (EhrScopedAqlCase query in EhrScopedAqlCases.All)
        {
            foreach ((Guid ehrId, string uid) in new[] { (seed.Target, seed.TargetUid), (seed.Other, seed.OtherUid) })
            {
                Dictionary<string, object?> parameters = new() { ["ehrId"] = ehrId.ToString("D"), ["uid"] = uid };

                IReadOnlyList<IReadOnlyList<object?>> scoped = RowsOf(await QueryAsync(seed.Database, query.Scoped, parameters));
                IReadOnlyList<IReadOnlyList<object?>> filtered = RowsOf(await QueryAsync(seed.Database, query.FilteredInWhere, parameters));

                scoped.ShouldNotBeEmpty(query.Name);
                scoped.ShouldBe(filtered, query.Name);
            }
        }
    }

    [SqlServerFact]
    public async Task GivenAnObservationWithoutEvents_WhenScopingProjectedAndWhereLocalChains_ThenItIsKeptWithANullNotFiltered()
    {
        Seed seed = await SeedAsync();
        Dictionary<string, object?> parameters = new() { ["ehrId"] = seed.Target };
        string scoped = "FROM " + EhrScopedAqlCase.ScopedRoot + FromBp;

        RowsOf(await QueryAsync(seed.Database, "SELECT c/name/value, " + EhrScopedAqlCases.EventTime + " " + scoped + " ORDER BY c/name/value, " + EhrScopedAqlCases.EventTime, parameters))
            .ShouldBe(
            [
                ["bp v2", "2026-01-01T10:00:00Z"],
                ["bp v2", "2026-01-01T11:00:00Z"],
                ["noevents", null],
                ["sectioned", "2026-01-01T12:00:00Z"],
            ]);
        RowsOf(await QueryAsync(seed.Database, "SELECT c/name/value " + scoped + " WHERE NOT EXISTS " + EhrScopedAqlCases.Systolic, parameters))
            .ShouldBe([["noevents"]]);
        RowsOf(await QueryAsync(seed.Database, "SELECT COUNT(*) " + scoped + " WHERE " + EhrScopedAqlCases.Systolic + " > 100", parameters))
            .ShouldBe([[2L]]);
    }

    [SqlServerFact]
    public async Task GivenAnIdThatIsNotAGuidOrNamesNoVisibleEhr_WhenScoping_ThenNothingMatches()
    {
        Seed seed = await SeedAsync();
        string select = "SELECT c/name/value FROM " + EhrScopedAqlCase.ScopedRoot + FromBp;
        string count = "SELECT COUNT(*) FROM " + EhrScopedAqlCase.ScopedRoot + FromBp;

        foreach (object ehrId in new object[] { "not-a-guid", Guid.NewGuid(), seed.NotQueryable })
        {
            Dictionary<string, object?> parameters = new() { ["ehrId"] = ehrId };
            RowsOf(await QueryAsync(seed.Database, select, parameters)).ShouldBeEmpty(ehrId.ToString());
            RowsOf(await QueryAsync(seed.Database, count, parameters)).ShouldBe([[0L]], ehrId.ToString());
        }

        AqlExecutionResult otherTenant = await new SqlServerAqlExecutor(_ => seed.Database)
            .ExecuteAsync(new TenantId(2), Parse(select), new Dictionary<string, object?> { ["ehrId"] = seed.Target }, null, null, CancellationToken.None);
        RowsOf(otherTenant).ShouldBeEmpty();
    }

    /// <summary>
    /// Two queryable EHRs with equal content, so a scope that leaked would show the other's rows, and a non-queryable
    /// one. Each holds a blood pressure composition updated to a second version, one with its observation in a section
    /// and one whose observation has no events.
    /// </summary>
    private async Task<Seed> SeedAsync()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        (Guid target, string targetUid) = await NewPopulatedEhrAsync(store, isQueryable: true);
        (Guid other, string otherUid) = await NewPopulatedEhrAsync(store, isQueryable: true);
        (Guid notQueryable, _) = await NewPopulatedEhrAsync(store, isQueryable: false);
        return new Seed(database, target, targetUid, other, otherUid, notQueryable);
    }

    private static async Task<(Guid EhrId, string FirstVersionUid)> NewPopulatedEhrAsync(SqlServerOpenEhrStore store, bool isQueryable)
    {
        var ehrId = Guid.NewGuid();
        await NewEhrAsync(store, Tenant, ehrId, isQueryable);

        var bp = Guid.NewGuid();
        await CommitAsync(store, Tenant, ehrId, bp, Composition("bp v1", BloodPressureObservation(("2026-01-01T09:00:00Z", 110, 70))));
        await CommitAsync(
            store,
            Tenant,
            ehrId,
            bp,
            Composition("bp v2", BloodPressureObservation(("2026-01-01T10:00:00Z", 130, 70), ("2026-01-01T11:00:00Z", 90, 95))),
            trunk: 2);
        await CommitAsync(
            store,
            Tenant,
            ehrId,
            Guid.NewGuid(),
            Composition("sectioned", Section("vitals", BloodPressureObservation(("2026-01-01T12:00:00Z", 150, 80)))));
        await CommitAsync(store, Tenant, ehrId, Guid.NewGuid(), Composition("noevents", BloodPressureObservation()));
        return (ehrId, TestRm.VersionId(bp, 1).Value!);
    }

    private sealed record Seed(string Database, Guid Target, string TargetUid, Guid Other, string OtherUid, Guid NotQueryable);
}
