// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Ignixa.OpenEhr.Domain;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// Writes the <c>dbo.NumericFact</c> rows of one stored version, and the <c>dbo.NumericPath</c> dictionary rows they
/// reference, in the caller's transaction after the version's <c>dbo.Node</c> rows.
/// </summary>
/// <remarks>
/// <para>
/// A fact is one JSON number reached from an OBSERVATION anchor (a LOCATABLE whose <c>_type</c> is exactly
/// <c>OBSERVATION</c>, with an <c>archetype_node_id</c>) through LOCATABLEs and single-valued attributes only. Its
/// path is <see cref="EncodePath"/> of the anchor's archetype id, the step from each LOCATABLE below the anchor to
/// the next (the exact suffix of the stored <c>Node.ArchetypePath</c>, named or not), and the attribute names from
/// the number's nearest LOCATABLE (the fact's leaf) to the number. Numbers in arrays, in hash or container
/// attributes, or below such an attribute until the next LOCATABLE, have no fact. The facts are a superset of
/// what a query may use: the query decides which encoded paths are eligible.
/// </para>
/// <para>
/// <c>ExactValue</c> is the number as <c>decimal(38, 18)</c> when <see cref="AqlSqlCompiler.ExactNumberLexeme"/>
/// accepts its lexeme, the same classifier the query's JSON fallback uses; otherwise it is NULL, a witness that the
/// query must not answer from the facts. Only live versions are written, so a logical deletion has no facts; a
/// superseded version keeps its own. A physical deletion must delete a version's facts before its nodes. Versions
/// stored before the facts existed have none until backfilled.
/// </para>
/// <para>
/// Paths are identified by exact binary text equality; their SHA-256 only narrows the lookup and is not trusted.
/// Uniqueness of a tenant's paths rests on <see cref="SqlTenantWriteLock"/>: the batch refuses to run unless its
/// transaction holds that tenant's lock exclusively, so a tenant's dictionary has one writer at a time and the
/// lookup needs no range locks, which would span index gaps shared with other tenants.
/// </para>
/// <para>
/// The same batch marks the version's <c>NumericFactsComplete</c>, also when it has no facts, so a version is
/// complete exactly when its facts were written in a committed transaction. Versions written otherwise keep the
/// default, incomplete.
/// </para>
/// </remarks>
internal static class SqlNumericPathIndex
{
    /// <summary>The <c>_type</c> of an anchor.</summary>
    internal const string AnchorType = "OBSERVATION";

    // One batch: check the lock, resolve or add every path, insert every fact, then mark the version complete. The
    // paths of one version are distinct. The top-level arrays are read lax because SQL Server refuses 'strict' on an
    // empty array (error 13611); FactSet.Serialize always writes both, and each element is still read strictly.
    private static readonly string InsertSql =
        $"""
        {SqlTenantWriteLock.RequireHeldSql}

        DECLARE @paths TABLE (
            Ordinal  int           NOT NULL PRIMARY KEY,
            Path     nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
            PathHash binary(32)    NOT NULL,
            PathId   int           NULL);

        INSERT INTO @paths (Ordinal, Path, PathHash)
        SELECT CONVERT(int, p.[key]), p.[value], HASHBYTES('SHA2_256', p.[value])
        FROM OPENJSON(@facts, '$.paths') AS p;

        -- BIN2 equality ignores trailing spaces, so equal lengths are required too.
        UPDATE p SET PathId = d.PathId
        FROM @paths AS p
        JOIN dbo.NumericPath AS d
            ON d.TenantId = @tenantId AND d.PathHash = p.PathHash AND d.Path = p.Path AND DATALENGTH(d.Path) = DATALENGTH(p.Path);

        INSERT INTO dbo.NumericPath (TenantId, Path, PathHash)
        SELECT @tenantId, p.Path, p.PathHash
        FROM @paths AS p
        WHERE p.PathId IS NULL
        ORDER BY p.Ordinal;

        UPDATE p SET PathId = d.PathId
        FROM @paths AS p
        JOIN dbo.NumericPath AS d
            ON d.TenantId = @tenantId AND d.PathHash = p.PathHash AND d.Path = p.Path AND DATALENGTH(d.Path) = DATALENGTH(p.Path)
        WHERE p.PathId IS NULL;

        INSERT INTO dbo.NumericFact (TenantId, EhrId, ObjectUid, TrunkVersion, AnchorOrdinal, LeafOrdinal, PathId, ExactValue)
        SELECT @tenantId, @ehrId, @objectUid, @trunkVersion, f.AnchorOrdinal, f.LeafOrdinal, p.PathId,
               CASE WHEN {AqlSqlCompiler.ExactNumberLexeme("f.Lexeme")} THEN CONVERT({AqlSqlCompiler.ExactNumberType}, f.Lexeme) END
        FROM OPENJSON(@facts, '$.facts') WITH (
            PathOrdinal int 'strict $[0]',
            AnchorOrdinal int 'strict $[1]',
            LeafOrdinal int 'strict $[2]',
            Lexeme nvarchar(max) 'strict $[3]') AS f
        JOIN @paths AS p ON p.Ordinal = f.PathOrdinal;

        UPDATE dbo.ObjectVersion SET NumericFactsComplete = 1
        WHERE TenantId = @tenantId AND EhrId = @ehrId AND ObjectUid = @objectUid AND TrunkVersion = @trunkVersion;
        """;

    /// <summary>
    /// Returns the path text <c>["OBSERVATION","&lt;archetypeId&gt;",[steps...],[tail...]]</c>: JSON with no
    /// whitespace, escaping only <c>"</c>, <c>\</c> and control characters (as lowercase <c>\u00xx</c>). The text is
    /// the dictionary identity, so this encoding must never change for stored paths.
    /// </summary>
    internal static string EncodePath(string archetypeId, IReadOnlyList<string> steps, IReadOnlyList<string> tail)
    {
        var text = new StringBuilder("[\"").Append(AnchorType).Append("\",");
        AppendString(text, archetypeId);
        text.Append(',');
        AppendArray(text, steps);
        text.Append(',');
        AppendArray(text, tail);
        return text.Append(']').ToString();
    }

    /// <summary>
    /// Inserts the facts serialised by <see cref="FactSet.Serialize"/> for the version
    /// <paramref name="objectUid"/>/<paramref name="trunkVersion"/>, whose <c>dbo.Node</c> rows must already exist in
    /// <paramref name="transaction"/>, and marks the version's facts complete.
    /// </summary>
    /// <exception cref="SqlException">
    /// <paramref name="transaction"/> does not hold <paramref name="tenantId"/>'s exclusive write lock
    /// (<see cref="SqlTenantWriteLock.NotHeldError"/>); nothing is written.
    /// </exception>
    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "The statement is assembled once from constants and the fixed lexeme classifier of AqlSqlCompiler; every value is a bound parameter.")]
    public static async Task InsertAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        TenantId tenantId,
        Guid ehrId,
        Guid objectUid,
        int trunkVersion,
        string facts,
        CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(InsertSql, connection, transaction);
        command.Parameters.Add(SqlTenantWriteLock.ResourceParameter(tenantId));
        command.Parameters.Add(SqlParameters.Int("@tenantId", tenantId.Value));
        command.Parameters.Add(SqlParameters.UniqueIdentifier("@ehrId", ehrId));
        command.Parameters.Add(SqlParameters.UniqueIdentifier("@objectUid", objectUid));
        command.Parameters.Add(SqlParameters.Int("@trunkVersion", trunkVersion));
        command.Parameters.Add(SqlParameters.NVarCharMax("@facts", facts));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void AppendArray(StringBuilder text, IReadOnlyList<string> values)
    {
        text.Append('[');
        for (int i = 0; i < values.Count; i++)
        {
            if (i > 0)
            {
                text.Append(',');
            }

            AppendString(text, values[i]);
        }

        text.Append(']');
    }

    private static void AppendString(StringBuilder text, string value)
    {
        text.Append('"');
        foreach (char c in value)
        {
            switch (c)
            {
                case '"':
                    text.Append("\\\"");
                    break;
                case '\\':
                    text.Append("\\\\");
                    break;
                case < ' ':
                    text.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    break;
                default:
                    text.Append(c);
                    break;
            }
        }

        text.Append('"');
    }

    /// <summary>
    /// The facts of one version, collected during the node walk and serialised before any SQL runs as
    /// <c>{"facts":[[pathOrdinal,anchorOrdinal,leafOrdinal,"lexeme"],...],"paths":["path",...]}</c>.
    /// </summary>
    internal sealed class FactSet
    {
        private readonly Dictionary<string, int> _pathOrdinals = new(StringComparer.Ordinal);
        private readonly List<string> _paths = [];
        private readonly List<(int Path, int Anchor, int Leaf, string Lexeme)> _facts = [];

        // A lower bound of the serialised size (one byte per character), so a set that cannot fit is refused while it
        // is collected rather than after it is held whole.
        private long _minimumBytes;

        /// <exception cref="InvalidOperationException">The serialised facts would exceed <see cref="SqlCompositionNodeIndex.MaxPayloadBytes"/>.</exception>
        public void Add(string path, int anchorOrdinal, int leafOrdinal, string lexeme)
        {
            if (!_pathOrdinals.TryGetValue(path, out int pathOrdinal))
            {
                pathOrdinal = _paths.Count;
                _pathOrdinals.Add(path, pathOrdinal);
                _paths.Add(path);
                _minimumBytes += path.Length + 3;
            }

            _facts.Add((pathOrdinal, anchorOrdinal, leafOrdinal, lexeme));
            _minimumBytes += lexeme.Length + 8;
            if (_minimumBytes > SqlCompositionNodeIndex.MaxPayloadBytes)
            {
                throw TooLarge();
            }
        }

        /// <exception cref="InvalidOperationException">The serialised facts would exceed <see cref="SqlCompositionNodeIndex.MaxPayloadBytes"/>.</exception>
        public string Serialize()
        {
            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                writer.WriteStartObject();
                writer.WriteStartArray("facts");
                foreach ((int path, int anchor, int leaf, string lexeme) in _facts)
                {
                    writer.WriteStartArray();
                    writer.WriteNumberValue(path);
                    writer.WriteNumberValue(anchor);
                    writer.WriteNumberValue(leaf);
                    writer.WriteStringValue(lexeme);
                    writer.WriteEndArray();
                }

                writer.WriteEndArray();
                writer.WriteStartArray("paths");
                foreach (string path in _paths)
                {
                    writer.WriteStringValue(path);
                    if (writer.BytesCommitted + writer.BytesPending > SqlCompositionNodeIndex.MaxPayloadBytes)
                    {
                        throw TooLarge();
                    }
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            if (buffer.WrittenCount > SqlCompositionNodeIndex.MaxPayloadBytes)
            {
                throw TooLarge();
            }

            return Encoding.UTF8.GetString(buffer.WrittenSpan);
        }

        private static InvalidOperationException TooLarge() =>
            new($"The numeric facts of this version would exceed the {SqlCompositionNodeIndex.MaxPayloadBytes}-byte limit; the data is too large to index.");
    }
}
