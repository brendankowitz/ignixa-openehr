// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// Derives the <c>dbo.Node</c> rows of one stored version from its canonical JSON and inserts them in the caller's
/// transaction.
/// </summary>
/// <remarks>
/// <para>
/// Every LOCATABLE object in the document is one row, numbered in pre-order document order from the root's
/// ordinal 0. Non-LOCATABLE objects (EVENT_CONTEXT, data values, ...) produce no row but are traversed, so a
/// LOCATABLE under them is found; their attribute names still appear in the archetype path. Each row records its
/// nearest LOCATABLE ancestor as parent, the ordinals from the root to itself (<c>/0/3/7/</c>), the standard
/// archetype path (<c>/</c>, <c>/content[openEHR-EHR-OBSERVATION.x.v1]/data[at0001]</c>), and its own JSON
/// exactly as it occurs in the canonical document. Distinct occurrences of the same archetype node share the
/// archetype path; ordinals and ancestor paths are unique.
/// </para>
/// <para>
/// The document must be canonical RM JSON (every object carries a registered <c>_type</c>; every other property
/// is an attribute of that type, no object repeats a property name, and every nonempty <c>archetype_node_id</c> is
/// one valid node id), otherwise <see cref="InvalidOperationException"/> (or <see cref="JsonException"/> for a
/// repeated name) is thrown before any SQL runs. The same exception reports encoded rows
/// beyond <see cref="MaxPayloadBytes"/>, and cancellation is observed while the rows are built, so a failure never
/// leaves partial nodes: nothing is sent to SQL Server, and the caller's transaction rolls back its other work.
/// Hash attributes are JSON objects keyed by the hash key; only their values are traversed, so keys are never
/// mistaken for RM attributes.
/// </para>
/// <para>
/// The same walk collects the version's numeric facts, written by <see cref="SqlNumericPathIndex"/> after the nodes
/// they reference.
/// </para>
/// </remarks>
internal static class SqlCompositionNodeIndex
{
    // The canonical writer's own nesting limit (RmJson.MaxDepth); every canonical document fits within it.
    private const int MaxDepth = 256;

    /// <summary>
    /// The most UTF-8 bytes of encoded node rows (the JSON sent to SQL Server for one version) that are built. Each
    /// row repeats its whole subtree as <c>JsonFragment</c>, so the rows are about the input size times the nesting
    /// depth. This limits the payload only, not process memory: the rows are also held as UTF-16 (the fragment's
    /// raw text and the final parameter string), and the output buffer grows by doubling, so a write can transiently
    /// use a multiple of this size.
    /// </summary>
    internal const int MaxPayloadBytes = 32 * 1024 * 1024;

    // Characters written, then measured, at a time for a fragment: small enough to stop promptly at the limit or on
    // cancellation, large enough that the per-piece checks are negligible.
    private const int FragmentPieceChars = 16 * 1024;

    private const string TypeProperty = "_type";
    private const string ArchetypeNodeIdProperty = "archetype_node_id";

    // One statement for the whole tree: a single round trip and one cached plan whatever the node count. The
    // self-referencing FK_Node_Parent is checked when the statement completes, so a parent and its children
    // inserted together are valid regardless of row order. OPENJSON needs database compatibility level 130+.
    // SQL Server checks both foreign keys with joins of its own. While there are few rows it would scan the versions or the
    // nodes of every tenant for them, and two tenants that commit at once would deadlock. LOOP JOIN alone does not prevent
    // that: the inner side can still be a scan. The other two make it plan for a single row and the full cost of a scan, so
    // that seeking the key is always cheaper, as in a physical delete. TOP (@all) limits nothing.
    private const string InsertSql =
        """
        DECLARE @all bigint = 9223372036854775807;
        INSERT INTO dbo.Node
            (TenantId, EhrId, ObjectUid, TrunkVersion, Ordinal, ParentOrdinal, AncestorPath, ArchetypeNodeId, RmType, ArchetypePath, JsonFragment)
        SELECT TOP (@all) @tenantId, @ehrId, @objectUid, @trunkVersion,
               n.Ordinal, n.ParentOrdinal, n.AncestorPath, n.ArchetypeNodeId, n.RmType, n.ArchetypePath, n.JsonFragment
        FROM OPENJSON(@nodes) WITH (
            Ordinal int 'strict $.o',
            ParentOrdinal int 'strict $.p',
            AncestorPath varchar(max) 'strict $.a',
            ArchetypeNodeId nvarchar(max) 'strict $.n',
            RmType nvarchar(max) 'strict $.t',
            ArchetypePath nvarchar(max) 'strict $.ap',
            JsonFragment nvarchar(max) 'strict $.f') AS n
        OPTION (LOOP JOIN, OPTIMIZE FOR (@all = 1), USE HINT ('DISABLE_OPTIMIZER_ROWGOAL'));
        """;

    // Duplicate property names are refused: a name has one value, so a document whose nodes and numeric facts could
    // each read a different one of two values is not stored.
    private static readonly JsonDocumentOptions DocumentOptions = new() { MaxDepth = MaxDepth, AllowDuplicateProperties = false };

    // Fragments are JSON text embedded as string values; relaxed escaping keeps them compact, and OPENJSON
    // unescapes any form back to the exact fragment.
    private static readonly JsonWriterOptions PayloadOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// Inserts the node rows of the version <paramref name="objectUid"/>/<paramref name="trunkVersion"/>, whose
    /// <c>dbo.ObjectVersion</c> row must already exist in <paramref name="transaction"/>, then its numeric facts.
    /// <paramref name="transaction"/> must hold <paramref name="tenantId"/>'s exclusive <see cref="SqlTenantWriteLock"/>.
    /// </summary>
    /// <param name="canonicalJson">The version's data exactly as stored: canonical JSON of a LOCATABLE.</param>
    /// <exception cref="InvalidOperationException"><paramref name="canonicalJson"/> is not canonical RM JSON of a LOCATABLE, or its node rows would exceed <see cref="MaxPayloadBytes"/>.</exception>
    /// <exception cref="JsonException"><paramref name="canonicalJson"/> is not JSON, or an object in it repeats a property name.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested; observed while the rows are built, before any SQL runs, and by the insert.</exception>
    /// <exception cref="SqlException">The tenant's write lock is not held (<see cref="SqlTenantWriteLock.NotHeldError"/>), or the facts were not stored whole (<see cref="SqlNumericPathIndex.PayloadContractError"/>); the caller must roll back the node rows already sent.</exception>
    public static async Task InsertAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        TenantId tenantId,
        Guid ehrId,
        Guid objectUid,
        int trunkVersion,
        string canonicalJson,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(canonicalJson);
        TenantId.ThrowIfDefault(tenantId);

        NodeIndexRows rows = DeriveRows(canonicalJson, cancellationToken);

        await using (var command = new SqlCommand(InsertSql, connection, transaction))
        {
            command.Parameters.Add(SqlParameters.Int("@tenantId", tenantId.Value));
            command.Parameters.Add(SqlParameters.UniqueIdentifier("@ehrId", ehrId));
            command.Parameters.Add(SqlParameters.UniqueIdentifier("@objectUid", objectUid));
            command.Parameters.Add(SqlParameters.Int("@trunkVersion", trunkVersion));
            command.Parameters.Add(SqlParameters.NVarCharMax("@nodes", rows.Nodes));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        // After the nodes: each fact references its anchor and leaf node. Run even without facts, because it also
        // records that the version's facts are complete.
        await SqlNumericPathIndex.InsertAsync(connection, transaction, tenantId, ehrId, objectUid, trunkVersion, rows.Facts, cancellationToken);
    }

    /// <summary>
    /// Derives the node rows and numeric facts of a version from its canonical JSON, before any SQL runs. This is the
    /// one traversal both the contribution writer and the schema 5 backfill use, so their rows are identical.
    /// </summary>
    /// <exception cref="InvalidOperationException"><paramref name="canonicalJson"/> is not canonical RM JSON of a LOCATABLE, or its node rows or facts would exceed <see cref="MaxPayloadBytes"/>.</exception>
    /// <exception cref="JsonException"><paramref name="canonicalJson"/> is not JSON, or an object in it repeats a property name.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested while the rows were being built.</exception>
    internal static NodeIndexRows DeriveRows(string canonicalJson, CancellationToken cancellationToken)
    {
        var facts = new SqlNumericPathIndex.FactSet();
        (string nodes, string rootRmType) = SerializeNodes(canonicalJson, facts, cancellationToken);
        return new NodeIndexRows(nodes, facts.Serialize(), rootRmType);
    }

    /// <summary>
    /// Returns the node rows as a JSON array of <c>{o, p, a, n, t, ap, f}</c> objects in ordinal order, with the
    /// root's RM type, and adds the version's numeric facts to <paramref name="facts"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The encoded rows or facts would exceed <see cref="MaxPayloadBytes"/>.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested while the rows were being built.</exception>
    private static (string Nodes, string RootRmType) SerializeNodes(string canonicalJson, SqlNumericPathIndex.FactSet facts, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // The root's fragment is the whole input, so an input past the limit cannot fit; refuse it before parsing.
        // Canonical JSON is compact, so this does not reject a legitimate document.
        if (canonicalJson.Length > MaxPayloadBytes)
        {
            throw PayloadTooLarge();
        }

        using JsonDocument document = JsonDocument.Parse(canonicalJson, DocumentOptions);
        JsonElement root = document.RootElement;
        RmTypeInfo rootType = RmTypeOf(root);
        if (!rootType.Conforms("LOCATABLE"))
        {
            throw new InvalidOperationException($"The stored data is a {rootType.RmName}, not a LOCATABLE, so it has no node index.");
        }

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, PayloadOptions))
        {
            writer.WriteStartArray();
            int nextOrdinal = 0;
            VisitObject(writer, facts, root, rootType, parentOrdinal: null, parentAncestorPath: "/", archetypePath: string.Empty, NumericScope.None, ref nextOrdinal, cancellationToken);
            writer.WriteEndArray();
        }

        return (Encoding.UTF8.GetString(buffer.WrittenSpan), rootType.RmName);
    }

    private static InvalidOperationException PayloadTooLarge() =>
        new($"The node index of this version would exceed the {MaxPayloadBytes}-byte limit; the data is too large to index.");

    /// <param name="parentOrdinal">The nearest LOCATABLE ancestor's ordinal; null only above the root.</param>
    /// <param name="parentAncestorPath">That ancestor's ancestor path; <c>/</c> above the root.</param>
    /// <param name="archetypePath">The path to this object, without its own node-id predicate; empty for the root.</param>
    /// <param name="scope">What a number under this object is a numeric fact of.</param>
    private static void VisitObject(
        Utf8JsonWriter writer,
        SqlNumericPathIndex.FactSet facts,
        JsonElement value,
        RmTypeInfo type,
        int? parentOrdinal,
        string parentAncestorPath,
        string archetypePath,
        NumericScope scope,
        ref int nextOrdinal,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (type.Conforms("LOCATABLE"))
        {
            int ordinal = nextOrdinal++;
            string ancestorPath = parentAncestorPath + ordinal.ToString(CultureInfo.InvariantCulture) + "/";
            string archetypeNodeId = ArchetypeNodeId(value);
            string rmType = value.GetProperty(TypeProperty).GetString()!;

            // The root is addressed as "/"; its archetype id names the document, not a step.
            bool isRoot = parentOrdinal is null;
            if (!isRoot && archetypeNodeId.Length > 0)
            {
                archetypePath += "[" + archetypeNodeId + "]";
            }

            // The fragment's character count is a lower bound of its encoded size, so a fragment that cannot fit is
            // refused before it is encoded; the actual size is checked after, as escaping can enlarge it.
            string fragment = value.GetRawText();
            EnsureWithinLimit(writer, fragment.Length);

            writer.WriteStartObject();
            writer.WriteNumber("o", ordinal);
            if (parentOrdinal is { } parent)
            {
                writer.WriteNumber("p", parent);
            }
            else
            {
                writer.WriteNull("p");
            }

            writer.WriteString("a", ancestorPath);
            writer.WriteString("n", archetypeNodeId);
            writer.WriteString("t", rmType);
            writer.WriteString("ap", isRoot ? "/" : archetypePath);
            WriteFragment(writer, fragment, cancellationToken);
            writer.WriteEndObject();
            EnsureWithinLimit(writer, 0);

            parentOrdinal = ordinal;
            parentAncestorPath = ancestorPath;
            scope = scope.EnterLocatable(ordinal, archetypePath, rmType, archetypeNodeId);
        }

        foreach (JsonProperty property in value.EnumerateObject())
        {
            if (property.NameEquals(TypeProperty))
            {
                continue;
            }

            RmAttributeInfo attribute = type.FindAttribute(property.Name)
                ?? throw new InvalidOperationException($"'{property.Name}' is not an attribute of {type.RmName}; the stored data is not canonical RM JSON.");
            string attributePath = archetypePath + "/" + property.Name;

            if (attribute.ContainerType == "Hash")
            {
                foreach (JsonProperty entry in property.Value.EnumerateObject())
                {
                    VisitValue(writer, facts, entry.Value, parentOrdinal, parentAncestorPath, attributePath, scope.Detached, ref nextOrdinal, cancellationToken);
                }
            }
            else if (property.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in property.Value.EnumerateArray())
                {
                    VisitValue(writer, facts, item, parentOrdinal, parentAncestorPath, attributePath, scope.Detached, ref nextOrdinal, cancellationToken);
                }
            }
            else if (attribute.IsContainer)
            {
                VisitValue(writer, facts, property.Value, parentOrdinal, parentAncestorPath, attributePath, scope.Detached, ref nextOrdinal, cancellationToken);
            }
            else
            {
                if (property.Value.ValueKind == JsonValueKind.Number)
                {
                    scope.AddFacts(facts, property.Name, property.Value.GetRawText());
                }

                VisitValue(writer, facts, property.Value, parentOrdinal, parentAncestorPath, attributePath, scope.Into(property.Name), ref nextOrdinal, cancellationToken);
            }
        }
    }

    /// <summary>
    /// Writes <paramref name="fragment"/> as the row's <c>f</c> string in pieces, checking the actual escaped size
    /// and cancellation after each. Escaping can multiply a piece by up to six, so measuring after one whole-string
    /// write would first escape the entire fragment into a scratch buffer; piecewise, the escaped bytes are counted
    /// as they are produced and a payload past the limit stops within one piece of crossing it, with no separate
    /// escaped copy and no rejection of a row whose real size fits.
    /// </summary>
    private static void WriteFragment(Utf8JsonWriter writer, string fragment, CancellationToken cancellationToken)
    {
        writer.WritePropertyName("f");
        ReadOnlySpan<char> remaining = fragment;
        do
        {
            // A surrogate pair split between pieces is carried over by the writer.
            ReadOnlySpan<char> piece = remaining[..Math.Min(remaining.Length, FragmentPieceChars)];
            remaining = remaining[piece.Length..];
            writer.WriteStringValueSegment(piece, isFinalSegment: remaining.IsEmpty);
            EnsureWithinLimit(writer, 0);
            cancellationToken.ThrowIfCancellationRequested();
        }
        while (!remaining.IsEmpty);
    }

    private static void EnsureWithinLimit(Utf8JsonWriter writer, int additionalBytes)
    {
        if (writer.BytesCommitted + writer.BytesPending + additionalBytes > MaxPayloadBytes)
        {
            throw PayloadTooLarge();
        }
    }

    /// <summary>Visits an attribute value; primitives (strings, numbers, booleans) hold no RM objects.</summary>
    private static void VisitValue(
        Utf8JsonWriter writer,
        SqlNumericPathIndex.FactSet facts,
        JsonElement value,
        int? parentOrdinal,
        string parentAncestorPath,
        string archetypePath,
        NumericScope scope,
        ref int nextOrdinal,
        CancellationToken cancellationToken)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            VisitObject(writer, facts, value, RmTypeOf(value), parentOrdinal, parentAncestorPath, archetypePath, scope, ref nextOrdinal, cancellationToken);
        }
    }

    private static RmTypeInfo RmTypeOf(JsonElement value) =>
        value.ValueKind == JsonValueKind.Object
        && value.TryGetProperty(TypeProperty, out JsonElement typeName)
        && typeName.ValueKind == JsonValueKind.String
        && RmTypeRegistry.TryGet(typeName.GetString()!, out RmTypeInfo? type)
            ? type
            : throw new InvalidOperationException("An object has no registered RM '_type'; the stored data is not canonical RM JSON.");

    /// <summary>
    /// Returns the node's <c>archetype_node_id</c>, or empty when a structurally incomplete payload omits it: the
    /// column is NOT NULL and an empty string is never a valid node id, so it stays distinguishable and adds no
    /// path predicate. A present, nonempty value must be one whole node id of the archetype path grammar; it is
    /// stored as written, never rewritten, because it is interpolated into <c>ArchetypePath</c> and matched exactly by
    /// AQL.
    /// </summary>
    /// <exception cref="InvalidOperationException">The value is not exactly one node id.</exception>
    private static string ArchetypeNodeId(JsonElement locatable)
    {
        if (!locatable.TryGetProperty(ArchetypeNodeIdProperty, out JsonElement nodeId) || nodeId.ValueKind != JsonValueKind.String)
        {
            return string.Empty;
        }

        string value = nodeId.GetString()!;
        if (value.Length > 0 && !SqlArchetypeNodeId.IsValid(value))
        {
            throw new InvalidOperationException(
                $"The {ArchetypeNodeIdProperty} of a {locatable.GetProperty(TypeProperty).GetString()} is not a valid node id; the stored data is not canonical RM JSON.");
        }

        return value;
    }

    /// <summary>
    /// An OBSERVATION anchor above the current object, with the step from each LOCATABLE below it to the next, down to
    /// the current object's nearest LOCATABLE: each step is the exact suffix that LOCATABLE adds to its parent
    /// LOCATABLE's archetype path (<c>/data[at0001]</c>, or <c>/items</c> without a node id).
    /// </summary>
    private sealed record NumericChain(int AnchorOrdinal, string ArchetypeId, ImmutableList<string> Steps);

    /// <summary>
    /// What a number under the current object is a fact of: the anchors above it, its nearest LOCATABLE (the fact's
    /// leaf) with that LOCATABLE's archetype path (empty for the root), and the attribute names from the leaf to the
    /// current object, or null when an array, hash or container attribute lies between them.
    /// </summary>
    private readonly record struct NumericScope(ImmutableList<NumericChain> Chains, int LeafOrdinal, string LeafPath, ImmutableList<string>? Tail)
    {
        public static NumericScope None => new([], -1, string.Empty, null);

        public NumericScope Detached => this with { Tail = null };

        /// <param name="path">The LOCATABLE's archetype path with its own node-id predicate; empty for the root.</param>
        public NumericScope EnterLocatable(int ordinal, string path, string rmType, string archetypeNodeId)
        {
            string step = path[LeafPath.Length..];
            ImmutableList<NumericChain> chains = Chains.ConvertAll(chain => chain with { Steps = chain.Steps.Add(step) });
            if (rmType == SqlNumericPathIndex.AnchorType && archetypeNodeId.Length > 0)
            {
                chains = chains.Add(new NumericChain(ordinal, archetypeNodeId, []));
            }

            return new NumericScope(chains, ordinal, path, []);
        }

        /// <summary>The scope of a single-valued attribute's value. Without anchors the tail is irrelevant until the next LOCATABLE.</summary>
        public NumericScope Into(string attribute) =>
            Chains.IsEmpty || Tail is null ? this : this with { Tail = Tail.Add(attribute) };

        /// <summary>Adds the facts of the number <paramref name="lexeme"/> held by the single-valued attribute <paramref name="attribute"/>.</summary>
        public void AddFacts(SqlNumericPathIndex.FactSet facts, string attribute, string lexeme)
        {
            if (Chains.IsEmpty || Tail is null)
            {
                return;
            }

            ImmutableList<string> tail = Tail.Add(attribute);
            foreach (NumericChain chain in Chains)
            {
                facts.Add(SqlNumericPathIndex.EncodePath(chain.ArchetypeId, chain.Steps, tail), chain.AnchorOrdinal, LeafOrdinal, lexeme);
            }
        }
    }

    /// <summary>
    /// The rows <see cref="DeriveRows"/> derived from one version: its node rows (see <see cref="SerializeNodes"/>),
    /// its numeric facts, and its root's RM type.
    /// </summary>
    internal sealed record NodeIndexRows(string Nodes, SqlNumericPathIndex.FactSet.Payload Facts, string RootRmType);
}
