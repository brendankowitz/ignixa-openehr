// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Domain;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

internal static partial class SqlNumericPathIndex
{
    /// <summary>The most composition versions one backfill page reads.</summary>
    internal const int BackfillPageRows = 256;

    /// <summary>The most bytes of stored data one backfill page reads, unless its first version alone is larger.</summary>
    internal const int BackfillPageBytes = 8 * 1024 * 1024;

    // Versions are written in batches of at most this many characters of derived rows, unless one version alone is
    // larger: the same bound as one version's node rows.
    private const int BackfillBatchChars = SqlCompositionNodeIndex.MaxPayloadBytes;

    private const int MaxReportedRefusals = 10;

    private const string CompositionRmType = "COMPOSITION";

    // Each command runs without a timeout, as the deployer's own do; the caller's cancellation token bounds the run.
    private const int NoTimeout = 0;

    private const string NextTenantSql =
        "SELECT TOP (1) TenantId FROM dbo.ObjectVersion WHERE TenantId > @lastTenantId ORDER BY TenantId;";

    // The next page after the keyset (@ehrId, @objectUid, @trunkVersion) of the tenant's live composition versions
    // without facts: at most @pageRows versions, whose stored data totals at most @pageBytes, except that the first
    // version is always read. Data longer than @maxDataChars characters can never be indexed, so it is not read
    // (NULL) and adds nothing to the page's bytes. The inner query reads no data, only its length.
    private const string PageSql =
        """
        SELECT p.EhrId, p.ObjectUid, p.TrunkVersion, CASE WHEN p.Readable = 1 THEN o.DataJson END AS DataJson
        FROM (
            SELECT TOP (@pageRows) v.EhrId, v.ObjectUid, v.TrunkVersion, s.Readable,
                ROW_NUMBER() OVER (ORDER BY v.EhrId, v.ObjectUid, v.TrunkVersion) AS RowNumber,
                SUM(CASE WHEN s.Readable = 1 THEN s.Bytes ELSE 0 END)
                    OVER (ORDER BY v.EhrId, v.ObjectUid, v.TrunkVersion ROWS UNBOUNDED PRECEDING) AS BytesThrough
            FROM dbo.ObjectVersion AS v
            JOIN dbo.VersionedObject AS vo ON vo.TenantId = v.TenantId AND vo.EhrId = v.EhrId AND vo.ObjectUid = v.ObjectUid
            CROSS APPLY (
                SELECT CONVERT(bigint, DATALENGTH(v.DataJson)) AS Bytes,
                    CASE WHEN DATALENGTH(v.DataJson) / 2 <= @maxDataChars THEN 1 ELSE 0 END AS Readable) AS s
            WHERE v.TenantId = @tenantId AND vo.Kind = @compositionKind AND v.DataJson IS NOT NULL AND v.NumericFactsComplete = 0
                AND v.EhrId >= @ehrId
                AND (v.EhrId > @ehrId
                    OR (v.EhrId = @ehrId AND (v.ObjectUid > @objectUid OR (v.ObjectUid = @objectUid AND v.TrunkVersion > @trunkVersion))))
            ORDER BY v.EhrId, v.ObjectUid, v.TrunkVersion) AS p
        JOIN dbo.ObjectVersion AS o
            ON o.TenantId = @tenantId AND o.EhrId = p.EhrId AND o.ObjectUid = p.ObjectUid AND o.TrunkVersion = p.TrunkVersion
        WHERE p.RowNumber = 1 OR p.BytesThrough <= @pageBytes
        ORDER BY p.EhrId, p.ObjectUid, p.TrunkVersion;
        """;

    private const string IncompleteSql =
        """
        SELECT COUNT_BIG(*)
        FROM dbo.ObjectVersion AS v
        JOIN dbo.VersionedObject AS vo ON vo.TenantId = v.TenantId AND vo.EhrId = v.EhrId AND vo.ObjectUid = v.ObjectUid
        WHERE vo.Kind = @compositionKind AND v.DataJson IS NOT NULL AND v.NumericFactsComplete = 0;
        """;

    // One batch of a tenant's versions, each with the node rows and facts its canonical data derives (the same
    // payloads the contribution writer sends). A version without any node rows gets the derived ones. A version is
    // verified when its persisted tree is exactly the derived one: the same row count, and every derived row
    // persisted at its ordinal with the same parent and the same text in every column (BIN2 equality ignores trailing
    // spaces, so equal lengths are required too). Only verified versions get facts and are marked complete, after
    // their persisted facts are checked against the derived ones. The batch returns which versions had nodes and which
    // were verified; an unverified version is left untouched for the caller to refuse. Every broken payload contract
    // raises PayloadContractError, and the CATCH rethrows any error.
    private static readonly string BackfillBatchSql =
        $"""
        BEGIN TRY
            {SqlTenantWriteLock.RequireHeldSql}

            DECLARE @versions TABLE (
                Item         int              NOT NULL PRIMARY KEY,
                EhrId        uniqueidentifier NOT NULL,
                ObjectUid    uniqueidentifier NOT NULL,
                TrunkVersion int              NOT NULL,
                Nodes        nvarchar(max)    NOT NULL,
                Facts        nvarchar(max)    NOT NULL,
                PathCount    int              NOT NULL,
                FactCount    int              NOT NULL,
                NodeCount    int              NOT NULL DEFAULT 0,
                HadNodes     bit              NOT NULL DEFAULT 0,
                Verified     bit              NOT NULL DEFAULT 0);

            INSERT INTO @versions (Item, EhrId, ObjectUid, TrunkVersion, Nodes, Facts, PathCount, FactCount)
            SELECT b.Item, b.EhrId, b.ObjectUid, b.TrunkVersion, b.Nodes, b.Facts, b.PathCount, b.FactCount
            FROM OPENJSON(@batch) WITH (
                Item int 'strict $.i',
                EhrId uniqueidentifier 'strict $.e',
                ObjectUid uniqueidentifier 'strict $.u',
                TrunkVersion int 'strict $.v',
                Nodes nvarchar(max) 'strict $.n' AS JSON,
                Facts nvarchar(max) 'strict $.x' AS JSON,
                PathCount int 'strict $.pc',
                FactCount int 'strict $.fc') AS b;

            IF @@ROWCOUNT <> @count
                THROW {PayloadContractError}, N'The backfill batch does not hold the serialised number of versions.', 1;

            DECLARE @nodes TABLE (
                Item            int           NOT NULL,
                Ordinal         int           NOT NULL,
                ParentOrdinal   int           NULL,
                AncestorPath    varchar(max)  COLLATE Latin1_General_100_BIN2 NOT NULL,
                ArchetypeNodeId nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
                RmType          nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
                ArchetypePath   nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
                JsonFragment    nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
                PRIMARY KEY (Item, Ordinal));

            INSERT INTO @nodes (Item, Ordinal, ParentOrdinal, AncestorPath, ArchetypeNodeId, RmType, ArchetypePath, JsonFragment)
            SELECT v.Item, n.Ordinal, n.ParentOrdinal, n.AncestorPath, n.ArchetypeNodeId, n.RmType, n.ArchetypePath, n.JsonFragment
            FROM @versions AS v
            CROSS APPLY OPENJSON(v.Nodes) WITH (
                Ordinal int 'strict $.o',
                ParentOrdinal int 'strict $.p',
                AncestorPath varchar(max) 'strict $.a',
                ArchetypeNodeId nvarchar(max) 'strict $.n',
                RmType nvarchar(max) 'strict $.t',
                ArchetypePath nvarchar(max) 'strict $.ap',
                JsonFragment nvarchar(max) 'strict $.f') AS n;

            UPDATE v SET
                NodeCount = (SELECT COUNT(*) FROM @nodes AS n WHERE n.Item = v.Item),
                HadNodes = CASE WHEN EXISTS (
                    SELECT 1 FROM dbo.Node AS d
                    WHERE d.TenantId = @tenantId AND d.EhrId = v.EhrId AND d.ObjectUid = v.ObjectUid AND d.TrunkVersion = v.TrunkVersion)
                    THEN 1 ELSE 0 END
            FROM @versions AS v;

            INSERT INTO dbo.Node
                (TenantId, EhrId, ObjectUid, TrunkVersion, Ordinal, ParentOrdinal, AncestorPath, ArchetypeNodeId, RmType, ArchetypePath, JsonFragment)
            SELECT @tenantId, v.EhrId, v.ObjectUid, v.TrunkVersion,
                   n.Ordinal, n.ParentOrdinal, n.AncestorPath, n.ArchetypeNodeId, n.RmType, n.ArchetypePath, n.JsonFragment
            FROM @versions AS v
            JOIN @nodes AS n ON n.Item = v.Item
            WHERE v.HadNodes = 0;

            UPDATE v SET Verified = 1
            FROM @versions AS v
            WHERE v.NodeCount = (
                    SELECT COUNT(*) FROM dbo.Node AS d
                    WHERE d.TenantId = @tenantId AND d.EhrId = v.EhrId AND d.ObjectUid = v.ObjectUid AND d.TrunkVersion = v.TrunkVersion)
                AND NOT EXISTS (
                    SELECT 1 FROM @nodes AS n
                    WHERE n.Item = v.Item
                        AND NOT EXISTS (
                            SELECT 1 FROM dbo.Node AS d
                            WHERE d.TenantId = @tenantId AND d.EhrId = v.EhrId AND d.ObjectUid = v.ObjectUid
                                AND d.TrunkVersion = v.TrunkVersion AND d.Ordinal = n.Ordinal
                                AND (d.ParentOrdinal = n.ParentOrdinal OR (d.ParentOrdinal IS NULL AND n.ParentOrdinal IS NULL))
                                AND d.AncestorPath = n.AncestorPath AND DATALENGTH(d.AncestorPath) = DATALENGTH(n.AncestorPath)
                                AND d.ArchetypeNodeId = n.ArchetypeNodeId AND DATALENGTH(d.ArchetypeNodeId) = DATALENGTH(n.ArchetypeNodeId)
                                AND d.RmType = n.RmType AND DATALENGTH(d.RmType) = DATALENGTH(n.RmType)
                                AND d.ArchetypePath = n.ArchetypePath AND DATALENGTH(d.ArchetypePath) = DATALENGTH(n.ArchetypePath)
                                AND d.JsonFragment = n.JsonFragment AND DATALENGTH(d.JsonFragment) = DATALENGTH(n.JsonFragment)));

            DECLARE @paths TABLE (
                Item     int           NOT NULL,
                Ordinal  int           NOT NULL,
                Path     nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
                PathHash binary(32)    NOT NULL,
                PathId   int           NULL,
                PRIMARY KEY (Item, Ordinal),
                INDEX IX_PathHash (PathHash));

            INSERT INTO @paths (Item, Ordinal, Path, PathHash)
            SELECT v.Item, CONVERT(int, p.[key]), p.[value], HASHBYTES('SHA2_256', p.[value])
            FROM @versions AS v
            CROSS APPLY OPENJSON(v.Facts, '$.paths') AS p
            WHERE v.Verified = 1 AND p.[type] = 1;

            IF @@ROWCOUNT <> (SELECT ISNULL(SUM(PathCount), 0) FROM @versions WHERE Verified = 1)
                THROW {PayloadContractError}, N'The backfill batch does not hold the serialised number of paths.', 1;

            UPDATE p SET PathId = d.PathId
            FROM @paths AS p
            JOIN dbo.NumericPath AS d
                ON d.TenantId = @tenantId AND d.PathHash = p.PathHash AND d.Path = p.Path AND DATALENGTH(d.Path) = DATALENGTH(p.Path);

            -- Versions of a batch share paths: each new path is added once, from its first occurrence.
            INSERT INTO dbo.NumericPath (TenantId, Path, PathHash)
            SELECT @tenantId, p.Path, p.PathHash
            FROM @paths AS p
            WHERE p.PathId IS NULL
                AND NOT EXISTS (
                    SELECT 1 FROM @paths AS e
                    WHERE e.PathHash = p.PathHash AND e.Path = p.Path AND DATALENGTH(e.Path) = DATALENGTH(p.Path)
                        AND (e.Item < p.Item OR (e.Item = p.Item AND e.Ordinal < p.Ordinal)))
            ORDER BY p.Item, p.Ordinal;

            UPDATE p SET PathId = d.PathId
            FROM @paths AS p
            JOIN dbo.NumericPath AS d
                ON d.TenantId = @tenantId AND d.PathHash = p.PathHash AND d.Path = p.Path AND DATALENGTH(d.Path) = DATALENGTH(p.Path)
            WHERE p.PathId IS NULL;

            DECLARE @facts TABLE (
                Item          int  NOT NULL,
                AnchorOrdinal int  NOT NULL,
                LeafOrdinal   int  NOT NULL,
                PathId        int  NOT NULL,
                ExactValue    {AqlSqlCompiler.ExactNumberType} NULL);

            INSERT INTO @facts (Item, AnchorOrdinal, LeafOrdinal, PathId, ExactValue)
            SELECT v.Item, f.AnchorOrdinal, f.LeafOrdinal, p.PathId,
                   CASE WHEN {AqlSqlCompiler.ExactNumberLexeme("f.Lexeme")} THEN CONVERT({AqlSqlCompiler.ExactNumberType}, f.Lexeme) END
            FROM @versions AS v
            CROSS APPLY OPENJSON(v.Facts, '$.facts') WITH (
                PathOrdinal int 'strict $[0]',
                AnchorOrdinal int 'strict $[1]',
                LeafOrdinal int 'strict $[2]',
                Lexeme nvarchar(max) 'strict $[3]') AS f
            JOIN @paths AS p ON p.Item = v.Item AND p.Ordinal = f.PathOrdinal
            WHERE v.Verified = 1 AND p.PathId IS NOT NULL;

            IF @@ROWCOUNT <> (SELECT ISNULL(SUM(FactCount), 0) FROM @versions WHERE Verified = 1)
                THROW {PayloadContractError}, N'A numeric fact of the backfill batch names a path the batch does not hold.', 1;

            INSERT INTO dbo.NumericFact (TenantId, EhrId, ObjectUid, TrunkVersion, AnchorOrdinal, LeafOrdinal, PathId, ExactValue)
            SELECT @tenantId, v.EhrId, v.ObjectUid, v.TrunkVersion, f.AnchorOrdinal, f.LeafOrdinal, f.PathId, f.ExactValue
            FROM @facts AS f
            JOIN @versions AS v ON v.Item = f.Item;

            IF @@ROWCOUNT <> (SELECT COUNT(*) FROM @facts)
                THROW {PayloadContractError}, N'The backfill did not store every numeric fact of the batch.', 1;

            IF EXISTS (
                    SELECT 1 FROM @versions AS v
                    WHERE v.Verified = 1
                        AND v.FactCount <> (
                            SELECT COUNT(*) FROM dbo.NumericFact AS d
                            WHERE d.TenantId = @tenantId AND d.EhrId = v.EhrId AND d.ObjectUid = v.ObjectUid AND d.TrunkVersion = v.TrunkVersion))
                OR EXISTS (
                    SELECT 1 FROM @facts AS f
                    JOIN @versions AS v ON v.Item = f.Item
                    WHERE NOT EXISTS (
                        SELECT 1 FROM dbo.NumericFact AS d
                        WHERE d.TenantId = @tenantId AND d.EhrId = v.EhrId AND d.ObjectUid = v.ObjectUid AND d.TrunkVersion = v.TrunkVersion
                            AND d.AnchorOrdinal = f.AnchorOrdinal AND d.LeafOrdinal = f.LeafOrdinal AND d.PathId = f.PathId
                            AND (d.ExactValue = f.ExactValue OR (d.ExactValue IS NULL AND f.ExactValue IS NULL))))
                THROW {PayloadContractError}, N'The persisted numeric facts of the backfill batch are not exactly the derived ones.', 1;

            UPDATE o SET NumericFactsComplete = 1
            FROM dbo.ObjectVersion AS o
            JOIN @versions AS v
                ON o.TenantId = @tenantId AND o.EhrId = v.EhrId AND o.ObjectUid = v.ObjectUid AND o.TrunkVersion = v.TrunkVersion
            WHERE v.Verified = 1 AND o.DataJson IS NOT NULL AND o.NumericFactsComplete = 0;

            IF @@ROWCOUNT <> (SELECT COUNT(*) FROM @versions WHERE Verified = 1)
                THROW {PayloadContractError}, N'A verified version of the backfill batch is not live and incomplete, so it was not marked complete.', 1;

            SELECT Item, HadNodes, Verified FROM @versions ORDER BY Item;
        END TRY
        BEGIN CATCH
            THROW;
        END CATCH;
        """;

    /// <summary>
    /// Gives every live composition version stored before schema version 5 its node rows, when it has none, and its
    /// numeric facts, and marks it complete, in <paramref name="transaction"/>: part of migration 5, after its script
    /// and before its ledger row. Writers must be quiesced; the run holds each tenant's
    /// <see cref="SqlTenantWriteLock"/> it visits until the transaction ends.
    /// </summary>
    /// <remarks>
    /// Tenants are visited in order, and each tenant's versions in key order, in pages of at most
    /// <see cref="BackfillPageRows"/> versions whose stored data totals at most <see cref="BackfillPageBytes"/>, unless
    /// the first version alone is larger; each page is read whole before it is written. Data longer than
    /// <see cref="SqlCompositionNodeIndex.MaxPayloadBytes"/> characters, which the node index never accepts, is not
    /// read at all. A version's rows come from <see cref="SqlCompositionNodeIndex.DeriveRows"/>, the contribution
    /// writer's own traversal. A version is marked complete only when its persisted node tree is exactly the derived
    /// one and its persisted facts exactly the derived facts. A version whose data is too long, not well-formed UTF-16
    /// or not canonical COMPOSITION JSON, or whose node tree is partial or differs, is refused and left as it was. The
    /// run continues so the diagnostic counts every version, then fails when any version was refused or any live
    /// composition version is still incomplete.
    /// </remarks>
    /// <exception cref="InvalidOperationException">A version was refused or left incomplete. The message holds counts and at most <c>10</c> object UIDs, never stored data; the caller must roll back.</exception>
    /// <exception cref="SqlException">A batch broke its payload contract (<see cref="PayloadContractError"/>), or SQL Server refused a statement; the caller must roll back.</exception>
    internal static async Task BackfillAsync(SqlConnection connection, SqlTransaction transaction, CancellationToken cancellationToken)
    {
        var run = new Backfill(connection, transaction);
        await run.RunAsync(cancellationToken);
    }

    /// <summary>The rows of <paramref name="dataJson"/>, or null when it is not canonical COMPOSITION JSON.</summary>
    private static SqlCompositionNodeIndex.NodeIndexRows? DeriveComposition(string dataJson, CancellationToken cancellationToken)
    {
        // SQL Server stores any UTF-16 code units and SqlClient returns them unchanged, so legacy data can hold a lone
        // surrogate, which the JSON parser rejects with ArgumentException. Checked here so that no catch is broader
        // than the traversal's documented failures.
        if (!IsWellFormedUtf16(dataJson))
        {
            return null;
        }

        try
        {
            SqlCompositionNodeIndex.NodeIndexRows rows = SqlCompositionNodeIndex.DeriveRows(dataJson, cancellationToken);
            return rows.RootRmType == CompositionRmType ? rows : null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException)
        {
            // Deliberately not reported: the message can quote stored clinical data. The object UID identifies it.
            return null;
        }
    }

    /// <summary>Whether every surrogate in <paramref name="text"/> is half of a high-then-low pair.</summary>
    private static bool IsWellFormedUtf16(ReadOnlySpan<char> text)
    {
        int surrogate;
        while ((surrogate = text.IndexOfAnyInRange('\uD800', '\uDFFF')) >= 0)
        {
            if (!char.IsHighSurrogate(text[surrogate]) || surrogate + 1 == text.Length || !char.IsLowSurrogate(text[surrogate + 1]))
            {
                return false;
            }

            text = text[(surrogate + 2)..];
        }

        return true;
    }

    /// <summary>One backfill run's commands and counts.</summary>
    private sealed class Backfill(SqlConnection connection, SqlTransaction transaction)
    {
        private readonly List<Guid> _refused = [];
        private int _read;
        private int _rebuilt;
        private int _invalid;
        private int _inconsistent;

        public async Task RunAsync(CancellationToken cancellationToken)
        {
            int lastTenantId = 0;
            while (await NextTenantAsync(lastTenantId, cancellationToken) is int tenantValue)
            {
                var tenantId = new TenantId(tenantValue);
                await SqlTenantWriteLock.AcquireAsync(transaction, tenantId, NoTimeout, cancellationToken);
                await BackfillTenantAsync(tenantId, cancellationToken);
                lastTenantId = tenantValue;
            }

            long incomplete = await CountIncompleteAsync(cancellationToken);
            if (_invalid + _inconsistent > 0 || incomplete > 0)
            {
                string refused = _refused.Count == 0
                    ? "none"
                    : string.Join(", ", _refused.Select(uid => uid.ToString("D", CultureInfo.InvariantCulture)));
                throw new InvalidOperationException(
                    $"Schema migration 5 could not backfill numeric facts, so it was not applied: {_read} composition versions read, "
                    + $"{_rebuilt} missing node trees rebuilt, {_invalid} refused for invalid canonical data, {_inconsistent} refused for "
                    + $"a partial or inconsistent node tree, {incomplete} left incomplete. First refused object UIDs: {refused}. "
                    + "See 'Upgrading to schema version 5' in the SQL Server data layer README.");
            }
        }

        private async Task BackfillTenantAsync(TenantId tenantId, CancellationToken cancellationToken)
        {
            (Guid EhrId, Guid ObjectUid, int TrunkVersion) after = (Guid.Empty, Guid.Empty, 0);
            while (true)
            {
                List<StoredVersion> page = await ReadPageAsync(tenantId, after, cancellationToken);
                if (page.Count == 0)
                {
                    return;
                }

                List<(StoredVersion Version, SqlCompositionNodeIndex.NodeIndexRows Rows)> batch = [];
                long batchChars = 0;
                foreach (StoredVersion version in page)
                {
                    _read++;
                    SqlCompositionNodeIndex.NodeIndexRows? rows = version.DataJson is null
                        ? null
                        : DeriveComposition(version.DataJson, cancellationToken);
                    if (rows is null)
                    {
                        _invalid++;
                        Refuse(version.ObjectUid);
                        continue;
                    }

                    long chars = rows.Nodes.Length + rows.Facts.Json.Length;
                    if (batch.Count > 0 && batchChars + chars > BackfillBatchChars)
                    {
                        await WriteBatchAsync(tenantId, batch, cancellationToken);
                        batch.Clear();
                        batchChars = 0;
                    }

                    batch.Add((version, rows));
                    batchChars += chars;
                }

                if (batch.Count > 0)
                {
                    await WriteBatchAsync(tenantId, batch, cancellationToken);
                }

                after = (page[^1].EhrId, page[^1].ObjectUid, page[^1].TrunkVersion);
            }
        }

        private async Task<int?> NextTenantAsync(int lastTenantId, CancellationToken cancellationToken)
        {
            await using SqlCommand command = Command(NextTenantSql);
            command.Parameters.Add(SqlParameters.Int("@lastTenantId", lastTenantId));
            return await command.ExecuteScalarAsync(cancellationToken) is int tenantId ? tenantId : null;
        }

        private async Task<List<StoredVersion>> ReadPageAsync(
            TenantId tenantId, (Guid EhrId, Guid ObjectUid, int TrunkVersion) after, CancellationToken cancellationToken)
        {
            await using SqlCommand command = Command(PageSql);
            command.Parameters.Add(SqlParameters.Int("@tenantId", tenantId.Value));
            command.Parameters.Add(SqlParameters.TinyInt("@compositionKind", (byte)VersionedObjectKind.Composition));
            command.Parameters.Add(SqlParameters.UniqueIdentifier("@ehrId", after.EhrId));
            command.Parameters.Add(SqlParameters.UniqueIdentifier("@objectUid", after.ObjectUid));
            command.Parameters.Add(SqlParameters.Int("@trunkVersion", after.TrunkVersion));
            command.Parameters.Add(SqlParameters.Int("@pageRows", BackfillPageRows));
            command.Parameters.Add(SqlParameters.BigInt("@pageBytes", BackfillPageBytes));
            command.Parameters.Add(SqlParameters.BigInt("@maxDataChars", SqlCompositionNodeIndex.MaxPayloadBytes));

            // Read whole and closed before the page is written: the connection runs one command at a time.
            List<StoredVersion> page = [];
            await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                page.Add(new StoredVersion(
                    reader.GetGuid(0), reader.GetGuid(1), reader.GetInt32(2), reader.GetNullableString(3)));
            }

            return page;
        }

        private async Task WriteBatchAsync(
            TenantId tenantId,
            List<(StoredVersion Version, SqlCompositionNodeIndex.NodeIndexRows Rows)> batch,
            CancellationToken cancellationToken)
        {
            // The node and fact payloads are already JSON, so they are embedded as they are; every other value is a
            // number or a GUID, which need no escaping.
            var json = new StringBuilder("[");
            for (int item = 0; item < batch.Count; item++)
            {
                (StoredVersion version, SqlCompositionNodeIndex.NodeIndexRows rows) = batch[item];
                json.Append(item == 0 ? "{" : ",{")
                    .Append(CultureInfo.InvariantCulture, $"\"i\":{item},\"e\":\"{version.EhrId:D}\",\"u\":\"{version.ObjectUid:D}\",\"v\":{version.TrunkVersion},")
                    .Append("\"n\":").Append(rows.Nodes)
                    .Append(",\"x\":").Append(rows.Facts.Json)
                    .Append(CultureInfo.InvariantCulture, $",\"pc\":{rows.Facts.PathCount},\"fc\":{rows.Facts.FactCount}}}");
            }

            json.Append(']');

            await using SqlCommand command = Command(BackfillBatchSql);
            command.Parameters.Add(SqlTenantWriteLock.ResourceParameter(tenantId));
            command.Parameters.Add(SqlParameters.Int("@tenantId", tenantId.Value));
            command.Parameters.Add(SqlParameters.Int("@count", batch.Count));
            command.Parameters.Add(SqlParameters.NVarCharMax("@batch", json.ToString()));
            await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                StoredVersion version = batch[reader.GetInt32(0)].Version;
                bool hadNodes = reader.GetBoolean(1);
                if (!reader.GetBoolean(2))
                {
                    _inconsistent++;
                    Refuse(version.ObjectUid);
                }
                else if (!hadNodes)
                {
                    _rebuilt++;
                }
            }
        }

        private async Task<long> CountIncompleteAsync(CancellationToken cancellationToken)
        {
            await using SqlCommand command = Command(IncompleteSql);
            command.Parameters.Add(SqlParameters.TinyInt("@compositionKind", (byte)VersionedObjectKind.Composition));
            return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
        }

        private void Refuse(Guid objectUid)
        {
            if (_refused.Count < MaxReportedRefusals && !_refused.Contains(objectUid))
            {
                _refused.Add(objectUid);
            }
        }

        [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Every statement is a constant of this class, assembled once from constants and the fixed lexeme classifier of AqlSqlCompiler; every value is a bound parameter.")]
        private SqlCommand Command(string sql) => new(sql, connection, transaction) { CommandTimeout = NoTimeout };
    }

    /// <summary>
    /// A stored version's key and data, as one backfill page read it. <see cref="DataJson"/> is null when the data is
    /// longer than <see cref="SqlCompositionNodeIndex.MaxPayloadBytes"/> characters, which the node index never
    /// accepts, so it was not read.
    /// </summary>
    private sealed record StoredVersion(Guid EhrId, Guid ObjectUid, int TrunkVersion, string? DataJson);
}
