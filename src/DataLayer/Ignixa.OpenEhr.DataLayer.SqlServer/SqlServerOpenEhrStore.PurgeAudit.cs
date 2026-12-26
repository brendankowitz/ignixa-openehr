// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Purge;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

// Reads the audit physical deletes leave: their tombstones, and whether one erased a source.
public sealed partial class SqlServerOpenEhrStore
{
    // PurgeDigest.Kind.
    private const byte ResourceDigestKind = 1;
    private const byte VersionDigestKind = 2;

    // An EHR's own tombstone, or the one that covers a composition: its own, or its EHR's. Another kind's uid is covered by
    // none. A committed tombstone never changes, so the digests read after its row belong to it.
    private const string SelectTombstoneSql =
        """
        DECLARE @tombstoneId bigint;
        IF @compositionUid IS NULL
            SELECT @tombstoneId = TombstoneId
            FROM dbo.PurgeTombstone
            WHERE TenantId = @tenantId AND EhrId = @ehrId AND CompositionUid IS NULL;
        ELSE
            SELECT @tombstoneId = TombstoneId
            FROM dbo.PurgedObject
            WHERE TenantId = @tenantId AND ObjectUid = @compositionUid AND EhrId = @ehrId AND Kind = 1;

        SELECT EhrId, CompositionUid, DeletedAt, ActorId, Reason
        FROM dbo.PurgeTombstone
        WHERE TenantId = @tenantId AND TombstoneId = @tombstoneId;

        SELECT Kind, KeyId, Digest
        FROM dbo.PurgeDigest
        WHERE TenantId = @tenantId AND TombstoneId = @tombstoneId;
        """;

    // Seeks from one distinct key id to the next: a tenant keeps many digests, made with few keys.
    private const string SelectDigestKeyIdsSql =
        """
        SET NOCOUNT ON;
        DECLARE @keyIds TABLE (KeyId nvarchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL PRIMARY KEY);
        DECLARE @keyId nvarchar(64) = N'';
        WHILE 1 = 1
        BEGIN
            SELECT @keyId = MIN(following.KeyId)
            FROM (VALUES (CAST(1 AS tinyint)), (CAST(2 AS tinyint))) AS kinds (Kind)
            CROSS APPLY (
                SELECT TOP (1) d.KeyId
                FROM dbo.PurgeDigest AS d
                WHERE d.TenantId = @tenantId AND d.Kind = kinds.Kind AND d.KeyId > @keyId
                ORDER BY d.KeyId) AS following;
            IF @keyId IS NULL BREAK;
            INSERT INTO @keyIds (KeyId) VALUES (@keyId);
        END;

        SELECT KeyId FROM @keyIds;
        """;

    private const string DigestExistsSql =
        """
        SELECT TOP (1) 1
        FROM dbo.PurgeDigest
        WHERE TenantId = @tenantId AND Kind = @kind AND KeyId = @keyId AND Digest = @digest;
        """;

    /// <summary>The tombstone covering <paramref name="target"/>, as <see cref="IPhysicalDelete.GetTombstoneAsync"/> specifies.</summary>
    internal async Task<PurgeTombstone?> GetTombstoneAsync(
        TenantId tenantId, PurgeTarget target, CancellationToken cancellationToken)
    {
        TenantId.ThrowIfDefault(tenantId);
        ArgumentNullException.ThrowIfNull(target);
        await using SqlConnection connection = await OpenConnectionAsync(tenantId, cancellationToken);
        return await ReadTombstoneAsync(connection, null, tenantId, target, cancellationToken);
    }

    /// <summary>Whether a purge erased the source, as <see cref="IPhysicalDelete.IsSourceTombstonedAsync"/> specifies.</summary>
    internal async Task<bool> IsSourceTombstonedAsync(
        TenantId tenantId, SourceResourceKey key, CancellationToken cancellationToken)
    {
        TenantId.ThrowIfDefault(tenantId);
        ArgumentNullException.ThrowIfNull(key);
        await using SqlConnection connection = await OpenConnectionAsync(tenantId, cancellationToken);
        return await IsSourceErasedAsync(connection, null, tenantId, key, null, cancellationToken);
    }

    /// <summary>
    /// Whether a purge erased the source version or its whole source, as
    /// <see cref="IPhysicalDelete.IsSourceVersionTombstonedAsync"/> specifies.
    /// </summary>
    internal async Task<bool> IsSourceVersionTombstonedAsync(
        TenantId tenantId, SourceVersionKey key, CancellationToken cancellationToken)
    {
        TenantId.ThrowIfDefault(tenantId);
        ArgumentNullException.ThrowIfNull(key);
        await using SqlConnection connection = await OpenConnectionAsync(tenantId, cancellationToken);
        return await IsSourceErasedAsync(connection, null, tenantId, key.Resource, key, cancellationToken);
    }

    private static async Task<PurgeTombstone?> ReadTombstoneAsync(
        SqlConnection connection,
        SqlTransaction? transaction,
        TenantId tenantId,
        PurgeTarget target,
        CancellationToken cancellationToken)
    {
        await using SqlCommand command = CreateCommand(
            connection,
            transaction,
            tenantId,
            SelectTombstoneSql,
            [
                SqlParameters.UniqueIdentifier("@ehrId", target.EhrId),
                SqlParameters.UniqueIdentifier("@compositionUid", target.CompositionUid),
            ]);
        await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var purged = new PurgeTarget(reader.GetGuid(0), await reader.IsDBNullAsync(1, cancellationToken) ? null : reader.GetGuid(1));
        DateTimeOffset deletedAt = reader.GetUtcDateTimeOffset(2);
        var audit = new PurgeAudit(reader.GetString(3), (PurgeReason)reader.GetByte(4));
        List<SourceKeyDigest> sourceKeys = [];
        List<SourceKeyDigest> sourceVersionKeys = [];
        await reader.NextResultAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            List<SourceKeyDigest> digests = reader.GetByte(0) == ResourceDigestKind ? sourceKeys : sourceVersionKeys;
            digests.Add(new SourceKeyDigest(reader.GetString(1), Convert.ToHexStringLower(reader.GetSqlBinary(2).Value)));
        }

        return new PurgeTombstone(tenantId, purged, deletedAt, audit, sourceKeys, sourceVersionKeys);
    }

    /// <summary>
    /// Whether the tenant keeps a digest of <paramref name="resource"/> or, when given, of its <paramref name="version"/>.
    /// The candidates are made with every key the tenant's digests name before any is looked up, so a missing key always
    /// fails the question. With no digest, no key is asked for.
    /// </summary>
    /// <exception cref="PurgeKeyUnavailableException">A key the tenant's digests name is no longer available.</exception>
    private async Task<bool> IsSourceErasedAsync(
        SqlConnection connection,
        SqlTransaction? transaction,
        TenantId tenantId,
        SourceResourceKey resource,
        SourceVersionKey? version,
        CancellationToken cancellationToken)
    {
        SourceResourceKey storedResource = AsStored(resource);
        SourceVersionKey? storedVersion = version is null ? null : new(AsStored(version.Resource), AsStored(version.VersionId));
        List<(byte Kind, SourceKeyDigest Digest)> candidates = [];
        await using (SqlCommand command = CreateCommand(connection, transaction, tenantId, SelectDigestKeyIdsSql, []))
        await using (SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                string keyId = reader.GetString(0);
                candidates.Add((ResourceDigestKind, _sourceKeyDigester.Digest(tenantId, storedResource, keyId)));
                if (storedVersion is not null)
                {
                    candidates.Add((VersionDigestKind, _sourceKeyDigester.Digest(tenantId, storedVersion, keyId)));
                }
            }
        }

        foreach ((byte kind, SourceKeyDigest digest) in candidates)
        {
            await using SqlCommand command = CreateCommand(
                connection,
                transaction,
                tenantId,
                DigestExistsSql,
                [
                    SqlParameters.TinyInt("@kind", kind),
                    SqlParameters.PurgeKeyId("@keyId", digest.KeyId),
                    SqlParameters.Sha256("@digest", Convert.FromHexString(digest.Hmac)),
                ]);
            if (await command.ExecuteScalarAsync(cancellationToken) is not null)
            {
                return true;
            }
        }

        return false;
    }

    // A purge digests the keys its rows hold, and a parameter stores an unpaired surrogate as U+FFFD. The digest keeps such
    // texts apart, so a key must be digested as its rows would hold it, or its erased source would not be found. Every key
    // that rows would hold as the same text therefore gets the same answer.
    private static SourceResourceKey AsStored(SourceResourceKey key) =>
        new(AsStored(key.SourceEndpoint), AsStored(key.ResourceType), AsStored(key.LogicalId));

    private static string AsStored(string text) => Encoding.Unicode.GetString(Encoding.Unicode.GetBytes(text));
}
