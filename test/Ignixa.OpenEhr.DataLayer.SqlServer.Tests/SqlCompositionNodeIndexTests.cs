// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Pins the <c>dbo.Node</c> rows derived from one canonical COMPOSITION: pre-order ordinals over LOCATABLE nodes,
/// nearest-LOCATABLE parents, ancestor keys, archetype paths and exact canonical JSON fragments.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlCompositionNodeIndexTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const int TenantNumber = 7;
    private const string CompositionArchetype = "openEHR-EHR-COMPOSITION.test.v1";
    private const string ObservationArchetype = "openEHR-EHR-OBSERVATION.test.v1";
    private const string ObservationPath = "/content[" + ObservationArchetype + "]";
    private const string HistoryPath = ObservationPath + "/data[at0001]";
    private const string EventPath = HistoryPath + "/events[at0002]";
    private const string EventDataPath = EventPath + "/data[at0003]";

    private static readonly TenantId Tenant = new(TenantNumber);

    [SqlServerFact]
    public async Task GivenMinimalComposition_WhenInserting_ThenOnlyTheRootRowIsStored()
    {
        Composition composition = OpenEhrTestRm.Composition();
        string canonicalJson = OpenEhrJson.Serialize(composition);
        StoredVersion version = await StoredVersionAsync();

        await InsertCommittedAsync(version, canonicalJson);

        NodeRow root = (await NodesAsync(version)).ShouldHaveSingleItem();
        root.ShouldBe(new NodeRow(0, null, "/0/", CompositionArchetype, "COMPOSITION", "/", canonicalJson));
    }

    [SqlServerFact]
    public async Task GivenNestedComposition_WhenInserting_ThenEachLocatableHasItsPreOrderTreePosition()
    {
        string canonicalJson = OpenEhrJson.Serialize(NestedComposition().Composition);
        StoredVersion version = await StoredVersionAsync();

        await InsertCommittedAsync(version, canonicalJson);

        IReadOnlyList<NodeRow> nodes = await NodesAsync(version);
        nodes.Select(n => (n.Ordinal, n.ParentOrdinal, n.AncestorPath, n.ArchetypeNodeId, n.RmType, n.ArchetypePath)).ShouldBe(
        [
            (0, null, "/0/", CompositionArchetype, "COMPOSITION", "/"),
            (1, 0, "/0/1/", "at0100", "ITEM_TREE", "/context/other_context[at0100]"),
            (2, 1, "/0/1/2/", string.Empty, "ELEMENT", "/context/other_context[at0100]/items"),
            (3, 0, "/0/3/", ObservationArchetype, "OBSERVATION", ObservationPath),
            (4, 3, "/0/3/4/", "at0001", "HISTORY", HistoryPath),
            (5, 4, "/0/3/4/5/", "at0002", "POINT_EVENT", EventPath),
            (6, 5, "/0/3/4/5/6/", "at0003", "ITEM_TREE", EventDataPath),
            (7, 6, "/0/3/4/5/6/7/", "at0004", "ELEMENT", EventDataPath + "/items[at0004]"),
            (8, 4, "/0/3/4/8/", "at0002", "POINT_EVENT", EventPath),
            (9, 8, "/0/3/4/8/9/", "at0003", "ITEM_TREE", EventDataPath),
            (10, 9, "/0/3/4/8/9/10/", "at0004", "ELEMENT", EventDataPath + "/items[at0004]"),
        ]);
    }

    [SqlServerFact]
    public async Task GivenNestedComposition_WhenInserting_ThenEachFragmentIsTheNodesOwnCanonicalJson()
    {
        NestedRm rm = NestedComposition();
        string canonicalJson = OpenEhrJson.Serialize(rm.Composition);
        StoredVersion version = await StoredVersionAsync();

        await InsertCommittedAsync(version, canonicalJson);

        IReadOnlyList<NodeRow> nodes = await NodesAsync(version);
        nodes.Select(n => n.JsonFragment).ShouldBe(rm.PreOrderLocatables.Select(OpenEhrJson.Serialize));
        nodes[0].JsonFragment.ShouldBe(canonicalJson);
        nodes.ShouldAllBe(n => canonicalJson.Contains(n.JsonFragment, StringComparison.Ordinal));
    }

    [SqlServerFact]
    public async Task GivenHashAttributeWhoseKeysLookLikeRmProperties_WhenInserting_ThenHashKeysAreNotReadAsAnRmObject()
    {
        const string itemArchetype = "openEHR-EHR-GENERIC_CONTENT_ITEM.test.v1";
        var item = new GenericContentItem
        {
            Name = new DvText { Value = "Generic item" },
            ArchetypeNodeId = itemArchetype,
            OtherDetails = new Dictionary<string, string>
            {
                ["_type"] = "ELEMENT",
                ["archetype_node_id"] = "at0001",
                ["name"] = "Not a DV_TEXT",
            },
        };
        string canonicalJson = OpenEhrJson.Serialize(item);
        StoredVersion version = await StoredVersionAsync();

        await InsertCommittedAsync(version, canonicalJson);

        NodeRow root = (await NodesAsync(version)).ShouldHaveSingleItem();
        root.ShouldBe(new NodeRow(0, null, "/0/", itemArchetype, "GENERIC_CONTENT_ITEM", "/", canonicalJson));
    }

    [SqlServerFact]
    public async Task GivenCallerTransactionRollsBack_WhenInserted_ThenNoNodeRowsRemain()
    {
        string canonicalJson = OpenEhrJson.Serialize(NestedComposition().Composition);
        StoredVersion version = await StoredVersionAsync();

        await using (var connection = new SqlConnection(version.Database))
        {
            await connection.OpenAsync();
            await using SqlTransaction transaction = (SqlTransaction)await connection.BeginTransactionAsync();
            await SqlCompositionNodeIndex.InsertAsync(
                connection, transaction, Tenant, version.EhrId, version.ObjectUid, 1, canonicalJson, CancellationToken.None);
            (await CountNodesAsync(connection, transaction, version)).ShouldBe(11);
            await transaction.RollbackAsync();
        }

        (await NodesAsync(version)).ShouldBeEmpty();
    }

    [SqlServerFact]
    public async Task GivenObjectWithoutRmType_WhenInserting_ThenItIsRejectedAsNonCanonicalAndNothingIsStored()
    {
        const string canonicalJson = """{"_type":"COMPOSITION","archetype_node_id":"x","content":[{"archetype_node_id":"y"}]}""";
        StoredVersion version = await StoredVersionAsync();

        await Should.ThrowAsync<InvalidOperationException>(() => InsertCommittedAsync(version, canonicalJson));

        (await NodesAsync(version)).ShouldBeEmpty();
    }

    [SqlServerFact]
    public async Task GivenNonLocatableRoot_WhenInserting_ThenItIsRejected()
    {
        string canonicalJson = OpenEhrJson.Serialize(new DvText { Value = "not a composition" });
        StoredVersion version = await StoredVersionAsync();

        await Should.ThrowAsync<InvalidOperationException>(() => InsertCommittedAsync(version, canonicalJson));

        (await NodesAsync(version)).ShouldBeEmpty();
    }

    [SqlServerTheory]
    [InlineData("at0001")]
    [InlineData("at0001.1")]
    [InlineData("id5")]
    [InlineData("openEHR-EHR-OBSERVATION.test-x.v1.2")]
    [InlineData("org.openehr::openEHR-EHR-OBSERVATION.test.v1")]
    public async Task GivenValidNodeId_WhenInserting_ThenItIsStoredVerbatimInTheColumnAndThePath(string nodeId)
    {
        StoredVersion version = await StoredVersionAsync();

        await InsertCommittedAsync(version, CompositionWithContentNodeId(nodeId));

        NodeRow content = (await NodesAsync(version)).Single(n => n.Ordinal == 1);
        content.ArchetypeNodeId.ShouldBe(nodeId);
        content.ArchetypePath.ShouldBe($"/content[{nodeId}]");
    }

    [SqlServerTheory]
    [InlineData("at0001]/events[at0002")]
    [InlineData("at0001][2")]
    [InlineData("at0001 and name/value='x'")]
    [InlineData("at0001,'x'")]
    [InlineData("at0001 ")]
    [InlineData(" at0001")]
    [InlineData("at0001\n")]
    [InlineData("[at0001]")]
    [InlineData("at 0001")]
    [InlineData("at0001/x")]
    [InlineData("at0001'")]
    [InlineData("openEHR-EHR-OBSERVATION.test")]
    [InlineData("OBSERVATION")]
    public async Task GivenInvalidNonEmptyNodeId_WhenInserting_ThenItIsRejectedAndNothingIsStored(string nodeId)
    {
        StoredVersion version = await StoredVersionAsync();

        InvalidOperationException ex = await Should.ThrowAsync<InvalidOperationException>(
            () => InsertCommittedAsync(version, CompositionWithContentNodeId(nodeId)));

        ex.Message.ShouldContain("archetype_node_id");
        (await NodesAsync(version)).ShouldBeEmpty();
    }

    [SqlServerFact]
    public async Task GivenInvalidNonEmptyRootNodeId_WhenInserting_ThenItIsRejectedAndNothingIsStored()
    {
        const string canonicalJson = """{"_type":"COMPOSITION","archetype_node_id":"not a node id"}""";
        StoredVersion version = await StoredVersionAsync();

        InvalidOperationException ex = await Should.ThrowAsync<InvalidOperationException>(() => InsertCommittedAsync(version, canonicalJson));

        ex.Message.ShouldContain("archetype_node_id");
        (await NodesAsync(version)).ShouldBeEmpty();
    }

    [SqlServerFact]
    public async Task GivenInvalidNodeIdAfterRowsWereInserted_WhenTheTransactionRollsBack_ThenNoPartialNodesRemain()
    {
        string valid = OpenEhrJson.Serialize(NestedComposition().Composition);
        StoredVersion version = await StoredVersionAsync();

        await using (var connection = new SqlConnection(version.Database))
        {
            await connection.OpenAsync();
            await using SqlTransaction transaction = (SqlTransaction)await connection.BeginTransactionAsync();
            await SqlCompositionNodeIndex.InsertAsync(
                connection, transaction, Tenant, version.EhrId, version.ObjectUid, 1, valid, CancellationToken.None);

            await Should.ThrowAsync<InvalidOperationException>(
                () => SqlCompositionNodeIndex.InsertAsync(
                    connection, transaction, Tenant, version.EhrId, version.ObjectUid, 2, CompositionWithContentNodeId("bad id"), CancellationToken.None));

            (await CountNodesAsync(connection, transaction, version)).ShouldBe(11);
            await transaction.RollbackAsync();
        }

        (await NodesAsync(version)).ShouldBeEmpty();
    }

    [SqlServerFact]
    public async Task GivenInputLargerThanThePayloadLimit_WhenInserting_ThenItIsRejectedBeforeAnySqlAndNothingIsStored()
    {
        string canonicalJson = CompositionWithName(new string('a', SqlCompositionNodeIndex.MaxPayloadBytes));
        StoredVersion version = await StoredVersionAsync();
        using SqlCommandRecorder recorder = SqlCommandRecorder.Start(version.Database);

        InvalidOperationException ex = await Should.ThrowAsync<InvalidOperationException>(() => InsertCommittedAsync(version, canonicalJson));

        ex.Message.ShouldContain("limit");
        recorder.Commands.ShouldNotContain(c => c.Text.Contains("dbo.Node", StringComparison.Ordinal));
        (await NodesAsync(version)).ShouldBeEmpty();
    }

    [SqlServerFact]
    public async Task GivenSmallInputWhoseNodeFragmentsExpandPastThePayloadLimit_WhenInserting_ThenItIsRejectedAndNothingIsStored()
    {
        // Every nested LOCATABLE repeats the innermost one's name in its own fragment, so the encoded rows are about
        // (depth x leaf size) while the input is only about one leaf size.
        const int depth = 60;
        int leafSize = (SqlCompositionNodeIndex.MaxPayloadBytes / depth) + (1024 * 1024);
        string canonicalJson = NestedSections(depth, new string('a', leafSize));
        canonicalJson.Length.ShouldBeLessThan(SqlCompositionNodeIndex.MaxPayloadBytes / 8);
        StoredVersion version = await StoredVersionAsync();
        using SqlCommandRecorder recorder = SqlCommandRecorder.Start(version.Database);

        InvalidOperationException ex = await Should.ThrowAsync<InvalidOperationException>(() => InsertCommittedAsync(version, canonicalJson));

        ex.Message.ShouldContain("limit");
        recorder.Commands.ShouldNotContain(c => c.Text.Contains("dbo.Node", StringComparison.Ordinal));
        (await NodesAsync(version)).ShouldBeEmpty();
    }

    [SqlServerFact]
    public async Task GivenDeepCompositionWithinThePayloadLimit_WhenInserting_ThenEveryNodeIsStored()
    {
        const int depth = 60;
        StoredVersion version = await StoredVersionAsync();

        await InsertCommittedAsync(version, NestedSections(depth, new string('a', 1024)));

        (await NodesAsync(version)).Count.ShouldBe(depth + 1);
    }

    [SqlServerFact]
    public async Task GivenCanceledToken_WhenInserting_ThenItIsObservedBeforeAnySqlAndNothingIsStored()
    {
        string canonicalJson = OpenEhrJson.Serialize(NestedComposition().Composition);
        StoredVersion version = await StoredVersionAsync();
        using SqlCommandRecorder recorder = SqlCommandRecorder.Start(version.Database);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        await using (var connection = new SqlConnection(version.Database))
        {
            await connection.OpenAsync();
            await using SqlTransaction transaction = (SqlTransaction)await connection.BeginTransactionAsync();
            await Should.ThrowAsync<OperationCanceledException>(
                () => SqlCompositionNodeIndex.InsertAsync(
                    connection, transaction, Tenant, version.EhrId, version.ObjectUid, 1, canonicalJson, canceled.Token));
            await transaction.RollbackAsync();
        }

        recorder.Commands.ShouldNotContain(c => c.Text.Contains("dbo.Node", StringComparison.Ordinal));
        (await NodesAsync(version)).ShouldBeEmpty();
    }

    [SqlServerFact]
    public async Task GivenQuoteHeavyCompositionWhoseEscapedRowFitsTheLimit_WhenInserting_ThenItIsStoredVerbatim()
    {
        // Each quote in the stored JSON is escaped again in the payload, so the row is a few times the input size; a
        // bound assuming the worst-case escape for every character (6 bytes) would reject this legitimate composition.
        string canonicalJson = CompositionWithName(QuoteHeavyText(quotes: 2 * 1024 * 1024));
        canonicalJson.Length.ShouldBeGreaterThan(SqlCompositionNodeIndex.MaxPayloadBytes / 8);
        StoredVersion version = await StoredVersionAsync();

        await InsertCommittedAsync(version, canonicalJson);

        NodeRow root = (await NodesAsync(version)).ShouldHaveSingleItem();
        root.JsonFragment.ShouldBe(canonicalJson);
    }

    [SqlServerFact]
    public async Task GivenQuoteHeavyCompositionWhoseEscapedRowExceedsTheLimit_WhenInserting_ThenItIsRejectedAndNothingIsStored()
    {
        // The input is under the limit in characters, but its escaped row is over it.
        string canonicalJson = CompositionWithName(QuoteHeavyText(quotes: 9 * 1024 * 1024));
        canonicalJson.Length.ShouldBeLessThan(SqlCompositionNodeIndex.MaxPayloadBytes);
        StoredVersion version = await StoredVersionAsync();
        using SqlCommandRecorder recorder = SqlCommandRecorder.Start(version.Database);

        InvalidOperationException ex = await Should.ThrowAsync<InvalidOperationException>(() => InsertCommittedAsync(version, canonicalJson));

        ex.Message.ShouldContain("limit");
        recorder.Commands.ShouldNotContain(c => c.Text.Contains("dbo.Node", StringComparison.Ordinal));
        (await NodesAsync(version)).ShouldBeEmpty();
    }

    [SqlServerFact]
    public async Task GivenOneLargeFragmentWithinTheLimit_WhenBuildingTheRows_ThenNoEscapedCopyOfTheWholeFragmentIsMade()
    {
        // A whole-string write escapes into a scratch buffer sized for the worst case (6 bytes per character) before
        // anything can be measured; the rows are built in bounded pieces, so the work is about the payload itself.
        const int characters = 8 * 1024 * 1024;
        string canonicalJson = CompositionWithName(new string('a', characters));
        StoredVersion version = await StoredVersionAsync();
        await using var connection = new SqlConnection(version.Database);
        await connection.OpenAsync();
        await using SqlTransaction transaction = (SqlTransaction)await connection.BeginTransactionAsync();

        // The rows are built synchronously before the first SQL await, so the caller's thread allocation up to the
        // call's return covers the whole serialization.
        long before = GC.GetAllocatedBytesForCurrentThread();
#pragma warning disable CA2025 // The task is awaited below, before the connection and transaction are disposed; it is held only to measure the synchronous prefix.
        Task insert = SqlCompositionNodeIndex.InsertAsync(
            connection, transaction, Tenant, version.EhrId, version.ObjectUid, 1, canonicalJson, CancellationToken.None);
#pragma warning restore CA2025
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        await insert;
        await transaction.CommitAsync();

        // Measured: about 13 bytes per character piecewise (raw text, document, doubling buffer, final string), against
        // about 29 when the whole fragment is escaped into a worst-case scratch buffer first. The bound sits between,
        // with room for runtime and allocator variation.
        allocated.ShouldBeLessThan(characters * 20L);
    }

    [Fact]
    public void GivenTheCanonicalWriterEncoder_WhenWritingASupplementaryCharacter_ThenItIsEscapedAsASurrogatePair()
    {
        // OpenEhrJson uses this encoder (UnsafeRelaxedJsonEscaping), whose allowed ranges are the Basic Multilingual
        // Plane only. So canonical output carries supplementary characters as \uD83D\uDE00 escapes, never as literal
        // surrogate pairs; the literal-pair test below therefore uses a valid, canonical-like raw fixture.
        var output = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStringValue("\U0001F600");
        }

        Encoding.UTF8.GetString(output.WrittenSpan).ShouldBe("\"\\uD83D\\uDE00\"");
    }

    // The node index writes each fragment in 16,384-character pieces (SqlCompositionNodeIndex.FragmentPieceChars).
    // The root's fragment is the whole input, so a unit placed at a given offset of the input is cut there.
    [SqlServerTheory]
    [InlineData(16383)] // the high surrogate ends the first piece, the low surrogate starts the second
    [InlineData(16382)] // the pair ends exactly at the boundary
    [InlineData(16384)] // the pair starts exactly at the boundary
    [InlineData(32767)] // the same split at the second boundary
    public async Task GivenLiteralSurrogatePairAcrossAPieceBoundary_WhenInserting_ThenItIsStoredVerbatim(int pairStart)
    {
        // Valid JSON that holds the character literally, as non-canonical writers may; the canonical writer would escape it.
        const string pair = "\U0001F600";
        string canonicalJson = CompositionWithName(TextWithUnitAt(pair + "\u00E9", pairStart));
        canonicalJson.IndexOf(pair, StringComparison.Ordinal).ShouldBe(pairStart);
        StoredVersion version = await StoredVersionAsync();

        await InsertCommittedAsync(version, canonicalJson);

        NodeRow root = (await NodesAsync(version)).Single(n => n.Ordinal == 0);
        root.JsonFragment.ShouldBe(canonicalJson);
    }

    [SqlServerTheory]
    [InlineData(16383)] // the backslash of the first escape ends the first piece
    [InlineData(16386)] // the cut falls inside the \uXXXX digits of the high surrogate escape
    [InlineData(16389)] // the cut falls between the high and low surrogate escapes
    public async Task GivenEscapedSurrogatePairAcrossAPieceBoundary_WhenInserting_ThenItIsStoredVerbatim(int escapeStart)
    {
        // The canonical form of a supplementary character: two six-character escapes in the stored text.
        const string escapedPair = "\\ud83d\\ude00";
        string canonicalJson = CompositionWithName(TextWithUnitAt(escapedPair, escapeStart));
        canonicalJson.IndexOf(escapedPair, StringComparison.Ordinal).ShouldBe(escapeStart);
        StoredVersion version = await StoredVersionAsync();

        await InsertCommittedAsync(version, canonicalJson);

        NodeRow root = (await NodesAsync(version)).Single(n => n.Ordinal == 0);
        root.JsonFragment.ShouldBe(canonicalJson);
    }

    /// <summary>
    /// Name text that places <paramref name="unit"/> at character <paramref name="offset"/> of the whole
    /// <see cref="CompositionWithName"/> document.
    /// </summary>
    private static string TextWithUnitAt(string unit, int offset)
    {
        int textStart = CompositionWithName("~").IndexOf('~', StringComparison.Ordinal);
        return new string('a', offset - textStart) + unit;
    }

    /// <summary>JSON string content of <paramref name="quotes"/> escaped quotes (two characters each).</summary>
    private static string QuoteHeavyText(int quotes) => string.Concat(Enumerable.Repeat("\\\"", quotes));

    /// <summary>A COMPOSITION whose own name text is <paramref name="text"/>.</summary>
    private static string CompositionWithName(string text) =>
        $$$"""{"_type":"COMPOSITION","archetype_node_id":"{{{CompositionArchetype}}}","name":{"_type":"DV_TEXT","value":"{{{text}}}"}}""";

    /// <summary>
    /// A COMPOSITION holding <paramref name="depth"/> SECTIONs nested one inside the next; the innermost is named
    /// <paramref name="leafText"/>.
    /// </summary>
    private static string NestedSections(int depth, string leafText)
    {
        var json = new StringBuilder($$"""{"_type":"COMPOSITION","archetype_node_id":"{{CompositionArchetype}}","content":[""");
        for (int level = 1; level < depth; level++)
        {
            json.Append("""{"_type":"SECTION","archetype_node_id":"at0001","items":[""");
        }

        json.Append($$$"""{"_type":"SECTION","archetype_node_id":"at0001","name":{"_type":"DV_TEXT","value":"{{{leafText}}}"}}""");
        for (int level = 1; level < depth; level++)
        {
            json.Append("]}");
        }

        return json.Append("]}").ToString();
    }

    /// <summary>A COMPOSITION with one content ELEMENT-like node whose archetype_node_id is exactly <paramref name="nodeId"/>.</summary>
    private static string CompositionWithContentNodeId(string nodeId) =>
        $$"""{"_type":"COMPOSITION","archetype_node_id":"{{CompositionArchetype}}","content":[{"_type":"SECTION","archetype_node_id":{{JsonSerializer.Serialize(nodeId)}}}]}""";

    /// <summary>
    /// A COMPOSITION whose context holds a LOCATABLE under the non-LOCATABLE EVENT_CONTEXT, and whose OBSERVATION
    /// repeats the same event shape twice. Names carry characters the canonical writer escapes or passes through.
    /// </summary>
    private static NestedRm NestedComposition()
    {
        var contextElement = new Element { Name = new DvText { Value = "No node id" } };
        var contextTree = new ItemTree { Name = new DvText { Value = "Context" }, ArchetypeNodeId = "at0100", Items = [contextElement] };
        var firstElement = new Element { Name = new DvText { Value = "Größe \"quoted\" <&> \U0001F600" }, ArchetypeNodeId = "at0004" };
        var firstData = new ItemTree { Name = new DvText { Value = "Tree" }, ArchetypeNodeId = "at0003", Items = [firstElement] };
        var firstEvent = new PointEvent<ItemStructure> { Name = new DvText { Value = "Event" }, ArchetypeNodeId = "at0002", Data = firstData };
        var secondElement = new Element { Name = new DvText { Value = "Line\nbreak\ttab" }, ArchetypeNodeId = "at0004" };
        var secondData = new ItemTree { Name = new DvText { Value = "Tree" }, ArchetypeNodeId = "at0003", Items = [secondElement] };
        var secondEvent = new PointEvent<ItemStructure> { Name = new DvText { Value = "Event" }, ArchetypeNodeId = "at0002", Data = secondData };
        var history = new History<ItemStructure> { Name = new DvText { Value = "History" }, ArchetypeNodeId = "at0001", Events = [firstEvent, secondEvent] };
        var observation = new Observation { Name = new DvText { Value = "Observation" }, ArchetypeNodeId = ObservationArchetype, Data = history };

        Composition composition = OpenEhrTestRm.Composition("Composition \u00e9");
        composition.Context = new EventContext { OtherContext = contextTree };
        composition.Content = [observation];

        return new NestedRm(
            composition,
            [composition, contextTree, contextElement, observation, history, firstEvent, firstData, firstElement, secondEvent, secondData, secondElement]);
    }

    private static async Task InsertCommittedAsync(StoredVersion version, string canonicalJson)
    {
        await using var connection = new SqlConnection(version.Database);
        await connection.OpenAsync();
        await using SqlTransaction transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        await SqlCompositionNodeIndex.InsertAsync(
            connection, transaction, Tenant, version.EhrId, version.ObjectUid, 1, canonicalJson, CancellationToken.None);
        await transaction.CommitAsync();
    }

    private static async Task<int> CountNodesAsync(SqlConnection connection, SqlTransaction transaction, StoredVersion version)
    {
        await using var command = new SqlCommand(
            "SELECT COUNT(*) FROM dbo.Node WHERE TenantId = @tenantId AND EhrId = @ehrId AND ObjectUid = @objectUid;",
            connection,
            transaction);
        command.Parameters.AddWithValue("@tenantId", TenantNumber);
        command.Parameters.AddWithValue("@ehrId", version.EhrId);
        command.Parameters.AddWithValue("@objectUid", version.ObjectUid);
        return (int)(await command.ExecuteScalarAsync())!;
    }

    private static Task<IReadOnlyList<NodeRow>> NodesAsync(StoredVersion version) =>
        TestSql.QueryAsync(
            version.Database,
            """
            SELECT Ordinal, ParentOrdinal, AncestorPath, ArchetypeNodeId, RmType, ArchetypePath, JsonFragment
            FROM dbo.Node
            WHERE TenantId = @tenantId AND EhrId = @ehrId AND ObjectUid = @objectUid AND TrunkVersion = 1
            ORDER BY Ordinal;
            """,
            reader => new NodeRow(
                reader.GetInt32(0),
                reader.IsDBNull(1) ? null : reader.GetInt32(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetString(6)),
            ("@tenantId", TenantNumber),
            ("@ehrId", version.EhrId),
            ("@objectUid", version.ObjectUid));

    private async Task<StoredVersion> StoredVersionAsync()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, CancellationToken.None);
        var version = new StoredVersion(database, Guid.NewGuid(), Guid.NewGuid());
        await StorageRows.InsertFirstVersionAsync(database, TenantNumber, version.EhrId, version.ObjectUid);
        return version;
    }

    private sealed record StoredVersion(string Database, Guid EhrId, Guid ObjectUid);

    private sealed record NestedRm(Composition Composition, IReadOnlyList<Locatable> PreOrderLocatables);

    private sealed record NodeRow(
        int Ordinal,
        int? ParentOrdinal,
        string AncestorPath,
        string ArchetypeNodeId,
        string RmType,
        string ArchetypePath,
        string JsonFragment);
}
