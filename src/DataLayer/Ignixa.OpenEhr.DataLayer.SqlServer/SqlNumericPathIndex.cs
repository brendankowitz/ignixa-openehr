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
/// stored before the facts existed get theirs from migration 5's backfill (<see cref="BackfillAsync"/>).
/// </para>
/// <para>
/// Paths are identified by exact binary text equality; their SHA-256 only narrows the lookup and is not trusted.
/// Uniqueness of a tenant's paths rests on <see cref="SqlTenantWriteLock"/>: the batch refuses to run unless its
/// transaction holds that tenant's lock exclusively, so a tenant's dictionary has one writer at a time and the
/// lookup needs no range locks, which would span index gaps shared with other tenants.
/// </para>
/// <para>
/// The same batch marks the version's <c>NumericFactsComplete</c>, also when it has no facts, so a version is
/// complete exactly when its facts were written in a committed transaction. It marks only after the payload proved
/// whole (both arrays present with the serialised counts, every fact inserted) and only a version with live data and
/// a root node; otherwise it raises <see cref="PayloadContractError"/>. Versions written otherwise keep the
/// default, incomplete.
/// </para>
/// <para>
/// The same statement sets <c>NumericFactsTrusted</c>, which is what a population count reads: 1 when no node has
/// <see cref="AnomalousShape"/>, otherwise 0, which stops counts from facts. It is a second column, not a narrower
/// meaning of the first, because a server of an earlier release may write to this schema and marks a version of any
/// shape complete.
/// </para>
/// </remarks>
internal static partial class SqlNumericPathIndex
{
    /// <summary>The <c>_type</c> of an anchor.</summary>
    internal const string AnchorType = "OBSERVATION";

    /// <summary>The error number the batch raises when its payload or version breaks the contract of <see cref="FactSet.Payload"/>.</summary>
    internal const int PayloadContractError = 50102;

    /// <summary>
    /// The SQL test for a node that breaks what a count from facts assumes: that each anchor is under exactly one
    /// COMPOSITION, the root. SQL equality ignores the trailing spaces of a padded OBSERVATION, which the extractor
    /// does not take for an anchor. Migration 9 and the README's repair statement hold the same test.
    /// </summary>
    internal static string AnomalousShape(string node) =>
        $"(({node}.Ordinal = 0 AND {node}.RmType <> N'COMPOSITION') "
        + $"OR ({node}.Ordinal <> 0 AND {node}.RmType = N'COMPOSITION') "
        + $"OR ({node}.RmType = N'OBSERVATION' AND DATALENGTH({node}.RmType) <> DATALENGTH(N'OBSERVATION')))";

    // One batch: check the lock and the payload, resolve or add every path, insert every fact, then mark the version
    // complete. The checks THROW, and the row-count checks after the fact INSERT and the mark already stop every
    // statement error reachable today (a failed INSERT counts fewer rows); the CATCH, which rethrows any error, keeps a
    // statement added later from letting the batch run on to the mark, since the session does not set XACT_ABORT. So
    // a version is never marked from a payload that was not stored whole; the caller must roll back what was written.
    // The payload must be exactly {"facts":[...],"paths":[...]} with the counts FactSet.Payload recorded: the
    // top-level arrays are then read lax, because SQL Server refuses 'strict' on an empty array (error 13611), and
    // each element strictly.
    // Internal so the batch's own checks can be run with payloads FactSet.Payload never holds.
    internal static readonly string InsertSql =
        $"""
        BEGIN TRY
            {SqlTenantWriteLock.RequireHeldSql}

            IF ISNULL(ISJSON(@facts), 0) = 0
                THROW {PayloadContractError}, N'The numeric fact payload is not a JSON object.', 1;

            IF (SELECT COUNT(*) FROM OPENJSON(@facts)) <> 2
                OR NOT EXISTS (SELECT 1 FROM OPENJSON(@facts) WHERE [key] = N'facts' AND [type] = 4)
                OR NOT EXISTS (SELECT 1 FROM OPENJSON(@facts) WHERE [key] = N'paths' AND [type] = 4)
                THROW {PayloadContractError}, N'The numeric fact payload is not exactly the arrays "facts" and "paths".', 1;

            IF (SELECT COUNT(*) FROM OPENJSON(@facts, '$.paths')) <> @pathCount
                OR (SELECT COUNT(*) FROM OPENJSON(@facts, '$.facts')) <> @factCount
                THROW {PayloadContractError}, N'The numeric fact payload does not hold the serialised number of paths and facts.', 1;

            DECLARE @paths TABLE (
                Ordinal  int           NOT NULL PRIMARY KEY,
                Path     nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
                PathHash binary(32)    NOT NULL,
                PathId   int           NULL);

            INSERT INTO @paths (Ordinal, Path, PathHash)
            SELECT CONVERT(int, p.[key]), p.[value], HASHBYTES('SHA2_256', p.[value])
            FROM OPENJSON(@facts, '$.paths') AS p
            WHERE p.[type] = 1;

            -- BIN2 equality ignores trailing spaces, so equal lengths are required too.
            IF (SELECT COUNT(*) FROM @paths) <> @pathCount
                OR EXISTS (
                    SELECT 1 FROM @paths AS a
                    JOIN @paths AS b
                        ON b.Ordinal > a.Ordinal AND b.PathHash = a.PathHash AND b.Path = a.Path AND DATALENGTH(b.Path) = DATALENGTH(a.Path))
                THROW {PayloadContractError}, N'The numeric fact payload paths are not distinct strings.', 1;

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

            IF @@ROWCOUNT <> @factCount
                THROW {PayloadContractError}, N'A numeric fact names a path the payload does not hold.', 1;

            UPDATE v SET NumericFactsComplete = 1,
                NumericFactsTrusted = CASE WHEN EXISTS (
                    SELECT 1 FROM dbo.Node AS shape
                    WHERE shape.TenantId = @tenantId AND shape.EhrId = @ehrId AND shape.ObjectUid = @objectUid AND shape.TrunkVersion = @trunkVersion
                        AND {AnomalousShape("shape")}) THEN 0 ELSE 1 END
            FROM dbo.ObjectVersion AS v
            WHERE v.TenantId = @tenantId AND v.EhrId = @ehrId AND v.ObjectUid = @objectUid AND v.TrunkVersion = @trunkVersion
                AND v.DataJson IS NOT NULL
                AND EXISTS (
                    SELECT 1 FROM dbo.Node AS n
                    WHERE n.TenantId = v.TenantId AND n.EhrId = v.EhrId AND n.ObjectUid = v.ObjectUid
                        AND n.TrunkVersion = v.TrunkVersion AND n.Ordinal = 0);

            IF @@ROWCOUNT <> 1
                THROW {PayloadContractError}, N'The version is not stored with live data and a root node, so its numeric facts are not complete.', 1;
        END TRY
        BEGIN CATCH
            THROW;
        END CATCH;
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
    /// Inserts <paramref name="facts"/> for the version <paramref name="objectUid"/>/<paramref name="trunkVersion"/>,
    /// whose <c>dbo.Node</c> rows (at least its root) and live data must already exist in
    /// <paramref name="transaction"/>, and marks the version's facts complete.
    /// </summary>
    /// <exception cref="SqlException">
    /// <paramref name="transaction"/> does not hold <paramref name="tenantId"/>'s exclusive write lock
    /// (<see cref="SqlTenantWriteLock.NotHeldError"/>), the version has no live data or root node
    /// (<see cref="PayloadContractError"/>), or a row is refused. The version is not marked complete, and the caller
    /// must roll back what was written.
    /// </exception>
    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "The statement is assembled once from constants and the fixed lexeme classifier of AqlSqlCompiler; every value is a bound parameter.")]
    public static async Task InsertAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        TenantId tenantId,
        Guid ehrId,
        Guid objectUid,
        int trunkVersion,
        FactSet.Payload facts,
        CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(InsertSql, connection, transaction);
        command.Parameters.Add(SqlTenantWriteLock.ResourceParameter(tenantId));
        command.Parameters.Add(SqlParameters.Int("@tenantId", tenantId.Value));
        command.Parameters.Add(SqlParameters.UniqueIdentifier("@ehrId", ehrId));
        command.Parameters.Add(SqlParameters.UniqueIdentifier("@objectUid", objectUid));
        command.Parameters.Add(SqlParameters.Int("@trunkVersion", trunkVersion));
        command.Parameters.Add(SqlParameters.NVarCharMax("@facts", facts.Json));
        command.Parameters.Add(SqlParameters.Int("@pathCount", facts.PathCount));
        command.Parameters.Add(SqlParameters.Int("@factCount", facts.FactCount));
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
    /// The facts of one version, collected during the node walk and serialised by <see cref="Serialize"/> before any
    /// SQL runs.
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
                throw Payload.TooLarge();
            }
        }

        /// <exception cref="InvalidOperationException">The serialised facts would exceed <see cref="SqlCompositionNodeIndex.MaxPayloadBytes"/>.</exception>
        public Payload Serialize() => Payload.Of(this);

        /// <summary>
        /// A <see cref="FactSet"/> serialised as <c>{"facts":[[pathOrdinal,anchorOrdinal,leafOrdinal,"lexeme"],...],"paths":["path",...]}</c>
        /// with its distinct path count and fact count, which the batch verifies before it marks the version complete.
        /// Built only from a <see cref="FactSet"/>, so the counts always describe the JSON.
        /// </summary>
        internal sealed class Payload
        {
            private Payload(string json, int pathCount, int factCount)
            {
                Json = json;
                PathCount = pathCount;
                FactCount = factCount;
            }

            public string Json { get; }

            public int PathCount { get; }

            public int FactCount { get; }

            internal static Payload Of(FactSet set)
            {
                var buffer = new ArrayBufferWriter<byte>();
                using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
                {
                    writer.WriteStartObject();
                    writer.WriteStartArray("facts");
                    foreach ((int path, int anchor, int leaf, string lexeme) in set._facts)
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
                    foreach (string path in set._paths)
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

                return new Payload(Encoding.UTF8.GetString(buffer.WrittenSpan), set._paths.Count, set._facts.Count);
            }

            internal static InvalidOperationException TooLarge() =>
                new($"The numeric facts of this version would exceed the {SqlCompositionNodeIndex.MaxPayloadBytes}-byte limit; the data is too large to index.");
        }
    }
}
