// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Whole objects return the exact text of their subtree in the stored version. That text is the canonical writer's for a
/// version the store wrote, and whatever an older writer left for a version whose nodes migration 5 rebuilds.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerAqlObjectFragmentTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string Elements = "SELECT x FROM EHR e CONTAINS COMPOSITION c CONTAINS ELEMENT x ORDER BY x/archetype_node_id";

    private static readonly TenantId Tenant = new(1);

    // The writer fixes the spelling before anything is stored: a client's 1.0 and 1e2 become 1 and 100, and an escaped
    // e-acute or solidus becomes the character itself. Only characters outside the basic plane, and those JSON requires
    // escaped, stay escaped. So these literals are the stored text, not what a client sent.
    [SqlServerFact]
    public async Task GivenACompositionTheStoreWrote_WhenSelectingObjects_ThenEachIsItsExactSubtreeOfTheStoredVersion()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            Tenant,
            Composition(
                "Gr\u00f6\u00dfe",
                Observation(
                    BloodPressure,
                    Event(
                        "2026-01-01T00:00:00Z",
                        Quantity("at0004", "caf\u00e9", 1.0),
                        Quantity("at0005", "a/b <&> \"c\" \\", 1e2),
                        Quantity("at0006", "\U0001F600", 1e21)))));
        string stored = await StoredCompositionAsync(database);

        await ShouldHoldFragmentsOfAsync(database, stored, nodes: 8);
        (await ObjectsAsync(database, "SELECT c FROM EHR e CONTAINS COMPOSITION c")).ShouldBe([stored]);
        (await ObjectsAsync(database, Elements)).ShouldBe(
        [
            """{"_type":"ELEMENT","name":{"_type":"DV_TEXT","value":"café"},"archetype_node_id":"at0004","value":{"_type":"DV_QUANTITY","magnitude":1,"units":"mm[Hg]"}}""",
            """{"_type":"ELEMENT","name":{"_type":"DV_TEXT","value":"a/b <&> \"c\" \\"},"archetype_node_id":"at0005","value":{"_type":"DV_QUANTITY","magnitude":100,"units":"mm[Hg]"}}""",
            """{"_type":"ELEMENT","name":{"_type":"DV_TEXT","value":"\uD83D\uDE00"},"archetype_node_id":"at0006","value":{"_type":"DV_QUANTITY","magnitude":1E+21,"units":"mm[Hg]"}}""",
        ]);
    }

    [SqlServerFact]
    public async Task GivenOlderTextWhoseNodesMigrationFiveRebuilds_WhenSelectingObjects_ThenNumbersEscapesAndWhitespaceKeepTheirSpelling()
    {
        const string One =
            """{"_type":"ELEMENT","name":{"_type":"DV_TEXT","value":"Gr\u00f6\u00DFe \/ \ud83d\ude00"},"archetype_node_id":"at0004","value":{"_type":"DV_QUANTITY","magnitude":1.0,"units":"mm[Hg]"}}""";
        const string Hundred =
            """{ "_type" : "ELEMENT",  "name":{"value":"Größe / 😀 \u0022","_type":"DV_TEXT"},"archetype_node_id":"at0005","""
            + "\r\n\t\"value\": "
            + """{"_type":"DV_QUANTITY","magnitude":1e2,"units":"mm[Hg]"} }""";
        const string Tree =
            """{"_type":"ITEM_TREE","name":{"_type":"DV_TEXT","value":"Tree"},"archetype_node_id":"at0003","items":[ """ + One + " , " + Hundred + " ]}";
        const string PointEvent =
            """{"_type":"POINT_EVENT","name":{"_type":"DV_TEXT","value":"Any event"},"archetype_node_id":"at0006","time":{"_type":"DV_DATE_TIME","value":"2026-01-01T00:00:00Z"},"data":"""
            + Tree + "}";
        const string History =
            """{"_type":"HISTORY","name":{"_type":"DV_TEXT","value":"History"},"archetype_node_id":"at0001","events":[""" + PointEvent + "]}";
        const string Observation =
            """{"_type":"OBSERVATION","name":{"_type":"DV_TEXT","value":"Observation"},"archetype_node_id":"openEHR-EHR-OBSERVATION.blood_pressure.v2","data":"""
            + History + "}";
        const string Older =
            """{"_type":"COMPOSITION", "name":{"_type":"DV_TEXT","value":"Caf\u00E9 é"},"archetype_node_id":"openEHR-EHR-COMPOSITION.encounter.v1","content":["""
            + Observation + "]}";
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, Composition("replaced"));
        await SchemaReverts.ToVersionFourAsync(database);
        await TestSql.ExecuteAsync(
            database,
            "DELETE FROM dbo.Node; UPDATE dbo.ObjectVersion SET DataJson = @data WHERE JSON_VALUE(DataJson, '$._type') = N'COMPOSITION';",
            ("@data", Older));

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await StoredCompositionAsync(database)).ShouldBe(Older);
        (await FragmentsAsync(database)).ShouldBe([Older, Observation, History, PointEvent, Tree, One, Hundred]);
        (await ObjectsAsync(database, "SELECT c FROM EHR e CONTAINS COMPOSITION c")).ShouldBe([Older]);
        (await ObjectsAsync(database, "SELECT o FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o")).ShouldBe([Observation]);
        (await ObjectsAsync(database, Elements)).ShouldBe([One, Hundred]);
        // Escapes decode for comparison without changing what is returned.
        (await ObjectsAsync(database, "SELECT x FROM EHR e CONTAINS COMPOSITION c CONTAINS ELEMENT x WHERE x/name/value = 'Gr\u00f6\u00dfe / \U0001F600'")).ShouldBe([One]);
    }

    private static async Task<IReadOnlyList<string>> ObjectsAsync(string database, string aql) =>
        [.. RowsOf(await QueryAsync(database, aql)).Select(row => TextOf(row.ShouldHaveSingleItem()))];

    private static Task<string> StoredCompositionAsync(string database) =>
        TestSql.ScalarAsync<string>(database, "SELECT DataJson FROM dbo.ObjectVersion WHERE JSON_VALUE(DataJson, '$._type') = N'COMPOSITION';");

    private static Task<IReadOnlyList<string>> FragmentsAsync(string database) =>
        TestSql.StringsAsync(database, "SELECT JsonFragment FROM dbo.Node ORDER BY Ordinal;");

    /// <summary>Asserts that the first node is the whole of <paramref name="stored"/> and every other is a verbatim part of it.</summary>
    private static async Task ShouldHoldFragmentsOfAsync(string database, string stored, int nodes)
    {
        IReadOnlyList<string> fragments = await FragmentsAsync(database);

        fragments.Count.ShouldBe(nodes);
        fragments[0].ShouldBe(stored);
        fragments.ShouldAllBe(fragment => stored.Contains(fragment, StringComparison.Ordinal));
    }
}
