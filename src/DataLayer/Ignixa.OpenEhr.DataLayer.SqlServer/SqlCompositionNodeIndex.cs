// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Paths;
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
/// is an attribute of that type, and every nonempty <c>archetype_node_id</c> is one valid node id), otherwise
/// <see cref="InvalidOperationException"/> is thrown before any SQL runs.
/// Hash attributes are JSON objects keyed by the hash key; only their values are traversed, so keys are never
/// mistaken for RM attributes.
/// </para>
/// </remarks>
internal static class SqlCompositionNodeIndex
{
    // The canonical writer's own nesting limit (RmJson.MaxDepth); every canonical document fits within it.
    private const int MaxDepth = 256;

    private const string TypeProperty = "_type";
    private const string ArchetypeNodeIdProperty = "archetype_node_id";

    // One statement for the whole tree: a single round trip and one cached plan whatever the node count. The
    // self-referencing FK_Node_Parent is checked when the statement completes, so a parent and its children
    // inserted together are valid regardless of row order. OPENJSON needs database compatibility level 130+.
    private const string InsertSql =
        """
        INSERT INTO dbo.Node
            (TenantId, EhrId, ObjectUid, TrunkVersion, Ordinal, ParentOrdinal, AncestorPath, ArchetypeNodeId, RmType, ArchetypePath, JsonFragment)
        SELECT @tenantId, @ehrId, @objectUid, @trunkVersion,
               n.Ordinal, n.ParentOrdinal, n.AncestorPath, n.ArchetypeNodeId, n.RmType, n.ArchetypePath, n.JsonFragment
        FROM OPENJSON(@nodes) WITH (
            Ordinal int 'strict $.o',
            ParentOrdinal int 'strict $.p',
            AncestorPath varchar(max) 'strict $.a',
            ArchetypeNodeId nvarchar(max) 'strict $.n',
            RmType nvarchar(max) 'strict $.t',
            ArchetypePath nvarchar(max) 'strict $.ap',
            JsonFragment nvarchar(max) 'strict $.f') AS n;
        """;

    private static readonly JsonDocumentOptions DocumentOptions = new() { MaxDepth = MaxDepth };

    // Fragments are JSON text embedded as string values; relaxed escaping keeps them compact, and OPENJSON
    // unescapes any form back to the exact fragment.
    private static readonly JsonWriterOptions PayloadOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// Inserts the node rows of the version <paramref name="objectUid"/>/<paramref name="trunkVersion"/>, whose
    /// <c>dbo.ObjectVersion</c> row must already exist in <paramref name="transaction"/>.
    /// </summary>
    /// <param name="canonicalJson">The version's data exactly as stored: canonical JSON of a LOCATABLE.</param>
    /// <exception cref="InvalidOperationException"><paramref name="canonicalJson"/> is not canonical RM JSON of a LOCATABLE.</exception>
    /// <exception cref="JsonException"><paramref name="canonicalJson"/> is not JSON.</exception>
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

        string nodes = SerializeNodes(canonicalJson);

        await using var command = new SqlCommand(InsertSql, connection, transaction);
        command.Parameters.Add(SqlParameters.Int("@tenantId", tenantId.Value));
        command.Parameters.Add(SqlParameters.UniqueIdentifier("@ehrId", ehrId));
        command.Parameters.Add(SqlParameters.UniqueIdentifier("@objectUid", objectUid));
        command.Parameters.Add(SqlParameters.Int("@trunkVersion", trunkVersion));
        command.Parameters.Add(SqlParameters.NVarCharMax("@nodes", nodes));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Returns the node rows as a JSON array of <c>{o, p, a, n, t, ap, f}</c> objects in ordinal order.</summary>
    private static string SerializeNodes(string canonicalJson)
    {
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
            VisitObject(writer, root, rootType, parentOrdinal: null, parentAncestorPath: "/", archetypePath: string.Empty, ref nextOrdinal);
            writer.WriteEndArray();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <param name="parentOrdinal">The nearest LOCATABLE ancestor's ordinal; null only above the root.</param>
    /// <param name="parentAncestorPath">That ancestor's ancestor path; <c>/</c> above the root.</param>
    /// <param name="archetypePath">The path to this object, without its own node-id predicate; empty for the root.</param>
    private static void VisitObject(
        Utf8JsonWriter writer,
        JsonElement value,
        RmTypeInfo type,
        int? parentOrdinal,
        string parentAncestorPath,
        string archetypePath,
        ref int nextOrdinal)
    {
        if (type.Conforms("LOCATABLE"))
        {
            int ordinal = nextOrdinal++;
            string ancestorPath = parentAncestorPath + ordinal.ToString(CultureInfo.InvariantCulture) + "/";
            string archetypeNodeId = ArchetypeNodeId(value);

            // The root is addressed as "/"; its archetype id names the document, not a step.
            bool isRoot = parentOrdinal is null;
            if (!isRoot && archetypeNodeId.Length > 0)
            {
                archetypePath += "[" + archetypeNodeId + "]";
            }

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
            writer.WriteString("t", value.GetProperty(TypeProperty).GetString());
            writer.WriteString("ap", isRoot ? "/" : archetypePath);
            writer.WriteString("f", value.GetRawText());
            writer.WriteEndObject();

            parentOrdinal = ordinal;
            parentAncestorPath = ancestorPath;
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
                    VisitValue(writer, entry.Value, parentOrdinal, parentAncestorPath, attributePath, ref nextOrdinal);
                }
            }
            else if (property.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in property.Value.EnumerateArray())
                {
                    VisitValue(writer, item, parentOrdinal, parentAncestorPath, attributePath, ref nextOrdinal);
                }
            }
            else
            {
                VisitValue(writer, property.Value, parentOrdinal, parentAncestorPath, attributePath, ref nextOrdinal);
            }
        }
    }

    /// <summary>Visits an attribute value; primitives (strings, numbers, booleans) hold no RM objects.</summary>
    private static void VisitValue(
        Utf8JsonWriter writer,
        JsonElement value,
        int? parentOrdinal,
        string parentAncestorPath,
        string archetypePath,
        ref int nextOrdinal)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            VisitObject(writer, value, RmTypeOf(value), parentOrdinal, parentAncestorPath, archetypePath, ref nextOrdinal);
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
        if (value.Length > 0 && !IsNodeId(value))
        {
            throw new InvalidOperationException(
                $"The {ArchetypeNodeIdProperty} of a {locatable.GetProperty(TypeProperty).GetString()} is not a valid node id; the stored data is not canonical RM JSON.");
        }

        return value;
    }

    // The path grammar's own parser decides: the value is a node id exactly when a one-step path built around it
    // parses to a single segment whose only predicate is that node id, which rejects text that closes the bracket
    // early, adds name/position predicates or surrounds the id with other characters.
    private static bool IsNodeId(string value) =>
        ArchetypePath.TryParse("/n[" + value + "]", out ArchetypePath? path)
        && path.Segments is [{ Attribute: "n", Predicates: [NodeIdPredicate predicate] }]
        && string.Equals(predicate.Value, value, StringComparison.Ordinal);
}
