// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Which stored versions whole objects come from. Every expectation is read from <c>dbo.ObjectVersion</c>, not from the
/// node index. EHR A of tenant 1 holds composition X (x1, then x2), Y (y1, then deleted) and V (v1), and two versions of
/// its status. EHR B of tenant 1 is not queryable. Tenant 2 has an EHR with A's id and a composition with X's.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerAqlObjectProjectionTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string Systolic = "data[at0001]/events[at0006]/data[at0003]/items[at0004]/value/magnitude";

    private static readonly TenantId Tenant1 = new(1);
    private static readonly TenantId Tenant2 = new(2);

    [SqlServerFact]
    public async Task GivenVersionsTombstonesAndOtherOwners_WhenSelectingWholeCompositions_ThenOnlyTheVisibleVersionsReturnTheirOwnText()
    {
        Seeded seed = await SeedAsync();

        await ShouldReturnAsync(seed, "SELECT c FROM EHR e CONTAINS COMPOSITION c", "x2", "v1");
        await ShouldReturnAsync(seed, "SELECT c FROM EHR e CONTAINS VERSION v CONTAINS COMPOSITION c", "x2", "v1");
        await ShouldReturnAsync(seed, "SELECT c FROM EHR e CONTAINS VERSION v[ALL_VERSIONS] CONTAINS COMPOSITION c", "x1", "x2", "y1", "v1");

        AqlExecutionResult other = await new SqlServerAqlExecutor(_ => seed.Database).ExecuteAsync(
            Tenant2, Parse("SELECT c FROM EHR e CONTAINS COMPOSITION c"), new Dictionary<string, object?>(), null, null, CancellationToken.None);
        Texts(other).ShouldBe([seed.Stored["t2"]]);
    }

    [SqlServerFact]
    public async Task GivenVersionsTombstonesAndOtherOwners_WhenSelectingContainedObjects_ThenEachIsTheSubtreeOfItsOwnVersion()
    {
        Seeded seed = await SeedAsync();

        await ShouldReturnAsync(seed, "SELECT o FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o", "v1/content/0/items/0");
        await ShouldReturnAsync(
            seed,
            "SELECT o FROM EHR e CONTAINS VERSION v[ALL_VERSIONS] CONTAINS COMPOSITION c CONTAINS OBSERVATION o",
            "x1/content/0",
            "y1/content/0",
            "v1/content/0/items/0");
        await ShouldReturnAsync(seed, "SELECT o/data[at0001] FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o", "v1/content/0/items/0/data");
    }

    [SqlServerFact]
    public async Task GivenTwoStatusVersions_WhenSelectingTheWholeStatus_ThenLatestAndHistoryReturnTheirOwnText()
    {
        Seeded seed = await SeedAsync();

        await ShouldReturnAsync(seed, "SELECT s FROM EHR e CONTAINS EHR_STATUS s", "status2");
        await ShouldReturnAsync(seed, "SELECT e/ehr_status FROM EHR e", "status2");
        await ShouldReturnAsync(seed, "SELECT s FROM EHR e CONTAINS VERSION v[ALL_VERSIONS] CONTAINS EHR_STATUS s", "status1", "status2");
    }

    // x2 holds only an ADMIN_ENTRY, which is an ENTRY but not a CARE_ENTRY.
    [SqlServerTheory]
    [InlineData("CARE_ENTRY", "v1/content/0/items/0", "v1/content/0/items/1")]
    [InlineData("ENTRY", "x2/content/0", "v1/content/0/items/0", "v1/content/0/items/1")]
    [InlineData("CONTENT_ITEM", "x2/content/0", "v1/content/0", "v1/content/0/items/0", "v1/content/0/items/1")]
    public async Task GivenAnAbstractClass_WhenSelectingIt_ThenEveryConformingObjectOfTheLatestVersionsReturns(string type, params string[] expected)
    {
        Seeded seed = await SeedAsync();

        await ShouldReturnAsync(seed, $"SELECT x FROM EHR e CONTAINS COMPOSITION c CONTAINS {type} x", expected);
    }

    // v1 holds two CARE_ENTRY objects; containment that binds no variable does not repeat its composition.
    [SqlServerFact]
    public async Task GivenAnUnboundAbstractClass_WhenSelectingItsComposition_ThenEachMatchingVersionReturnsOnce()
    {
        Seeded seed = await SeedAsync();

        await ShouldReturnAsync(seed, "SELECT c FROM EHR e CONTAINS COMPOSITION c CONTAINS CARE_ENTRY", "v1");
        await ShouldReturnAsync(
            seed, "SELECT c FROM EHR e CONTAINS VERSION v[ALL_VERSIONS] CONTAINS COMPOSITION c CONTAINS CARE_ENTRY", "x1", "y1", "v1");
    }

    [SqlServerFact]
    public async Task GivenMatchesAndBoundParameters_WhenSelectingObjects_ThenTheyFilterTheObjectsReturned()
    {
        Seeded seed = await SeedAsync();
        const string FromObservations = " FROM EHR e CONTAINS VERSION v[ALL_VERSIONS] CONTAINS COMPOSITION c CONTAINS OBSERVATION o WHERE o/" + Systolic;

        await ShouldReturnAsync(seed, "SELECT o" + FromObservations + " matches {120, 130, 999}", "x1/content/0", "y1/content/0");
        await ShouldReturnAsync(seed, "SELECT c" + FromObservations + " matches {150}", "v1");

        IReadOnlyList<object?> row = RowsOf(await QueryAsync(
            seed.Database,
            "SELECT c, e/ehr_id FROM EHR e[ehr_id/value=$ehr] CONTAINS COMPOSITION c WHERE c/name/value = $name",
            new() { ["ehr"] = seed.A.ToString("D"), ["name"] = "x2" })).ShouldHaveSingleItem();
        TextOf(row[0]).ShouldBe(seed.Stored["x2"]);
        TextOf(row[1]).ShouldBe($$"""{"_type":"HIER_OBJECT_ID","value":"{{seed.A:D}}"}""");
    }

    private static async Task ShouldReturnAsync(Seeded seed, string aql, params string[] expected) =>
        Texts(await QueryAsync(seed.Database, aql)).ShouldBe(expected.Select(seed.TextAt), ignoreOrder: true, aql);

    private static IEnumerable<string> Texts(AqlExecutionResult result) => RowsOf(result).Select(row => TextOf(row.ShouldHaveSingleItem()));

    private static Observation Pressure(double systolic) => BloodPressureObservation(("2026-01-01T00:00:00Z", systolic, null));

    private static ItemSingle Single(string value) =>
        new() { Name = new DvText { Value = "Single" }, ArchetypeNodeId = "at0002", Item = Text("at0003", "Item", value) };

    private async Task<Seeded> SeedAsync()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var x = Guid.NewGuid();
        var y = Guid.NewGuid();
        var v = Guid.NewGuid();
        var admin = new AdminEntry { Name = new DvText { Value = "Admin" }, ArchetypeNodeId = "openEHR-EHR-ADMIN_ENTRY.admin.v1", Data = Single("admitted") };
        var evaluation = new Evaluation { Name = new DvText { Value = "Problem" }, ArchetypeNodeId = "openEHR-EHR-EVALUATION.problem.v1", Data = Single("none") };

        await NewEhrAsync(store, Tenant1, a);
        await CommitAsync(store, Tenant1, a, x, Composition("x1", Pressure(120)));
        await CommitAsync(store, Tenant1, a, x, Composition("x2", admin), trunk: 2);
        await CommitAsync(store, Tenant1, a, y, Composition("y1", Pressure(130)));
        await store.CommitAsync(Tenant1, TestWrites.DeleteComposition(a, y, 2, TestRm.At(3)), null, CancellationToken.None);
        await CommitAsync(store, Tenant1, a, v, Composition("v1", Section("Findings", Pressure(150), evaluation)));
        Guid status = await TestSql.ScalarAsync<Guid>(
            database, "SELECT ObjectUid FROM dbo.VersionedObject WHERE TenantId = 1 AND EhrId = @ehr AND Kind = 2;", ("@ehr", a));
        await store.CommitAsync(
            Tenant1, TestWrites.UpdateEhrStatus(a, status, 2, null, TestRm.At(4)), null, CancellationToken.None);

        await NewEhrAsync(store, Tenant1, b, isQueryable: false);
        await CommitAsync(store, Tenant1, b, Guid.NewGuid(), Composition("b1", Pressure(120)));

        await NewEhrAsync(store, Tenant2, a);
        await CommitAsync(store, Tenant2, a, x, Composition("t2", Pressure(120)));

        async Task<string> StoredAsync(int tenant, Guid uid, int trunk) => await TestSql.ScalarAsync<string>(
            database,
            "SELECT DataJson FROM dbo.ObjectVersion WHERE TenantId = @tenant AND ObjectUid = @uid AND TrunkVersion = @trunk;",
            ("@tenant", tenant),
            ("@uid", uid),
            ("@trunk", trunk));

        return new Seeded(
            database,
            a,
            new Dictionary<string, string>
            {
                ["x1"] = await StoredAsync(1, x, 1),
                ["x2"] = await StoredAsync(1, x, 2),
                ["y1"] = await StoredAsync(1, y, 1),
                ["v1"] = await StoredAsync(1, v, 1),
                ["status1"] = await StoredAsync(1, status, 1),
                ["status2"] = await StoredAsync(1, status, 2),
                ["t2"] = await StoredAsync(2, x, 1),
            });
    }

    private sealed record Seeded(string Database, Guid A, IReadOnlyDictionary<string, string> Stored)
    {
        /// <summary>The raw text at <paramref name="path"/>: a stored version's name, then the members and indexes below it.</summary>
        public string TextAt(string path)
        {
            string[] steps = path.Split('/');
            using JsonDocument document = JsonDocument.Parse(Stored[steps[0]]);
            JsonElement at = document.RootElement;
            foreach (string step in steps.Skip(1))
            {
                at = at.ValueKind == JsonValueKind.Array ? at[int.Parse(step, CultureInfo.InvariantCulture)] : at.GetProperty(step);
            }

            return at.GetRawText();
        }
    }
}
