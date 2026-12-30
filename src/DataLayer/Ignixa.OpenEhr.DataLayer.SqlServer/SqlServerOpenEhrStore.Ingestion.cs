// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Purge;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

public sealed partial class SqlServerOpenEhrStore : IIngestionCheckpointStore, IIngestionReceiptQuery
{
    // Each key component matches ordinally. The hashes seek the index; the value comparisons make the match exact without
    // relying on the hashes being collision-free: '=' under the BIN2 collation compares code points but ignores trailing
    // spaces, so the byte lengths must match too. The parameters hold UTF-16 code units, whose hash and length are those of
    // the text; only they are cast, so the columns stay seekable.
    private const string ResourceKeyMatches =
        """
        SourceEndpointHash = CAST(HASHBYTES('SHA2_256', @sourceEndpoint) AS binary(32))
            AND ResourceTypeHash = CAST(HASHBYTES('SHA2_256', @resourceType) AS binary(32))
            AND LogicalIdHash = CAST(HASHBYTES('SHA2_256', @logicalId) AS binary(32))
            AND SourceEndpoint = CAST(@sourceEndpoint AS nvarchar(max)) AND DATALENGTH(SourceEndpoint) = DATALENGTH(@sourceEndpoint)
            AND ResourceType = CAST(@resourceType AS nvarchar(max)) AND DATALENGTH(ResourceType) = DATALENGTH(@resourceType)
            AND LogicalId = CAST(@logicalId AS nvarchar(max)) AND DATALENGTH(LogicalId) = DATALENGTH(@logicalId)
        """;

    // The values an insert gives SourceEndpoint, ResourceType and LogicalId.
    private const string ResourceKeyValues =
        "CAST(@sourceEndpoint AS nvarchar(max)), CAST(@resourceType AS nvarchar(max)), CAST(@logicalId AS nvarchar(max))";

    private const string ReceiptKeyMatches =
        ResourceKeyMatches +
        """

            AND VersionIdHash = CAST(HASHBYTES('SHA2_256', @versionId) AS binary(32))
            AND VersionId = CAST(@versionId AS nvarchar(max)) AND DATALENGTH(VersionId) = DATALENGTH(@versionId)
        """;

    // Without these hints SQL Server scans the whole table while it is small, and so waits for other tenants, or deadlocks
    // with one that commits at the same time.
    private const string SeekReceiptKey =
        "WITH (FORCESEEK (IX_IngestionReceipt_Key (TenantId, SourceEndpointHash, ResourceTypeHash, LogicalIdHash)))";

    private const string SeekAssociationKey =
        "WITH (FORCESEEK (IX_IngestionAssociation_Key (TenantId, SourceEndpointHash, ResourceTypeHash, LogicalIdHash)))";

    private const string SelectReceiptSql =
        $"""
        SELECT ReceiptKey, State, Attempts, LastError, ContributionUid
        FROM dbo.IngestionReceipt {SeekReceiptKey}
        WHERE TenantId = @tenantId AND {ReceiptKeyMatches};
        """;

    private const string DeleteUnsettledReceiptSql =
        $"""
        DELETE r
        FROM dbo.IngestionReceipt AS r {SeekReceiptKey}
        WHERE TenantId = @tenantId AND {ReceiptKeyMatches} AND State <> @committed;
        """;

    // The same encoding drives the exclusive cursor and ORDER BY, including keys that are not
    // present. Recompile so SQL can remove unused predicates for the four filter/cursor shapes.
    private const string ListReceiptsSql =
        """
        SELECT TOP (@limit) CAST(r.SourceEndpoint AS varbinary(max)), CAST(r.ResourceType AS varbinary(max)),
                            CAST(r.LogicalId AS varbinary(max)), CAST(r.VersionId AS varbinary(max)),
                            r.State, r.Attempts, r.LastError, r.ContributionUid
        FROM dbo.IngestionReceipt AS r
        CROSS APPLY (VALUES (dbo.ReceiptOrdinalKey(r.SourceEndpoint), dbo.ReceiptOrdinalKey(r.ResourceType),
                             dbo.ReceiptOrdinalKey(r.LogicalId), dbo.ReceiptOrdinalKey(r.VersionId)))
            AS k(EndpointKey, TypeKey, IdKey, VersionKey)
        CROSS APPLY (VALUES (dbo.ReceiptOrdinalKey(CAST(@afterEndpoint AS nvarchar(max))),
                             dbo.ReceiptOrdinalKey(CAST(@afterType AS nvarchar(max))),
                             dbo.ReceiptOrdinalKey(CAST(@afterId AS nvarchar(max))),
                             dbo.ReceiptOrdinalKey(CAST(@afterVersion AS nvarchar(max)))))
            AS a(EndpointKey, TypeKey, IdKey, VersionKey)
        WHERE r.TenantId = @tenantId AND r.State = @state
          AND (@sourceEndpoint IS NULL OR (
              r.SourceEndpointHash = CAST(HASHBYTES('SHA2_256', @sourceEndpoint) AS binary(32))
              AND CONVERT(varbinary(max), r.SourceEndpoint) = @sourceEndpoint
              AND DATALENGTH(r.SourceEndpoint) = DATALENGTH(@sourceEndpoint)))
          AND (@afterEndpoint IS NULL
               OR k.EndpointKey > a.EndpointKey
               OR (k.EndpointKey = a.EndpointKey AND k.TypeKey > a.TypeKey)
               OR (k.EndpointKey = a.EndpointKey AND k.TypeKey = a.TypeKey AND k.IdKey > a.IdKey)
               OR (k.EndpointKey = a.EndpointKey AND k.TypeKey = a.TypeKey AND k.IdKey = a.IdKey AND k.VersionKey > a.VersionKey))
        ORDER BY k.EndpointKey, k.TypeKey, k.IdKey, k.VersionKey
        OPTION (RECOMPILE);
        """;

    private const string InsertReceiptSql =
        $"""
        INSERT INTO dbo.IngestionReceipt (TenantId, SourceEndpoint, ResourceType, LogicalId, VersionId, State, Attempts, LastError)
        VALUES (@tenantId, {ResourceKeyValues}, CAST(@versionId AS nvarchar(max)), @state, @attempts, @lastError);
        """;

    private const string UpdateReceiptSql =
        """
        UPDATE dbo.IngestionReceipt
        SET State = @state, Attempts = @attempts, LastError = @lastError, ContributionUid = NULL
        WHERE TenantId = @tenantId AND ReceiptKey = @receiptKey;
        """;

    private const string SelectAssociationSql =
        $"""
        SELECT EhrId, VersionedObjectUid
        FROM dbo.IngestionAssociation {SeekAssociationKey}
        WHERE TenantId = @tenantId AND {ResourceKeyMatches};
        """;

    private const string SelectCheckpointSql =
        """
        SELECT CheckpointTime
        FROM dbo.IngestionCheckpoint
        WHERE TenantId = @tenantId
            AND SourceEndpointHash = CAST(HASHBYTES('SHA2_256', @sourceEndpoint) AS binary(32))
            AND SourceEndpoint = @sourceEndpoint AND DATALENGTH(SourceEndpoint) = DATALENGTH(@sourceEndpoint);
        """;

    /// <inheritdoc />
    public async Task<SourceReceipt?> GetReceiptAsync(
        TenantId tenantId, SourceVersionKey key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        StoredReceipt? stored = await QueryFirstOrDefaultAsync(
            tenantId, SelectReceiptSql, ReadReceipt, cancellationToken, ReceiptKeyParameters(key));
        return stored?.ToReceipt(key);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SourceReceipt>> ListReceiptsAsync(
        TenantId tenantId, ReceiptState state, string? sourceEndpoint, int limit, SourceVersionKey? after,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, IIngestionReceiptQuery.MaxLimit);

        return await QueryListAsync(
            tenantId, ListReceiptsSql, ReadListedReceipt, cancellationToken,
            SqlParameters.Int("@state", (int)state),
            SqlParameters.Int("@limit", limit),
            SqlParameters.Utf16CodeUnits("@sourceEndpoint", sourceEndpoint),
            SqlParameters.Utf16CodeUnits("@afterEndpoint", after?.Resource.SourceEndpoint),
            SqlParameters.Utf16CodeUnits("@afterType", after?.Resource.ResourceType),
            SqlParameters.Utf16CodeUnits("@afterId", after?.Resource.LogicalId),
            SqlParameters.Utf16CodeUnits("@afterVersion", after?.VersionId));
    }

    private static SourceReceipt ReadListedReceipt(SqlDataReader reader) =>
        new(
            ReadSourceVersion(reader),
            (ReceiptState)reader.GetByte(4),
            reader.GetInt32(5),
            reader.GetNullableString(6),
            reader.IsDBNull(7) ? null : reader.GetGuid(7));

    /// <inheritdoc />
    public async Task<SourceReceipt> RecordFailureAsync(
        TenantId tenantId,
        SourceVersionKey key,
        string errorMessage,
        int maxAttempts,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(errorMessage);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);

        // Receipt keys carry no unique index (nvarchar(max) cannot be a key), so the read, the count and the write run
        // under the tenant write lock: concurrent failures of one key each count once, on one receipt.
        SourceReceipt? recorded = await RunInWriteTransactionAsync<SourceReceipt?>(
            tenantId,
            async (transaction, ct) =>
            {
                if (await IsSourceErasedAsync(transaction.Connection, transaction, tenantId, key.Resource, key, ct))
                {
                    // Reported by a result, not thrown here, so that the removal commits.
                    await DeleteUnsettledReceiptAsync(transaction, tenantId, key, ct);
                    return null;
                }

                StoredReceipt? existing;
                await using (SqlCommand select = CreateCommand(transaction, tenantId, SelectReceiptSql, ReceiptKeyParameters(key)))
                await using (SqlDataReader reader = await select.ExecuteReaderAsync(ct))
                {
                    existing = await reader.ReadAsync(ct) ? ReadReceipt(reader) : null;
                }

                if (existing is { State: ReceiptState.Committed })
                {
                    return existing.ToReceipt(key);
                }

                int attempts = (existing?.Attempts ?? 0) + 1;
                ReceiptState state = attempts >= maxAttempts ? ReceiptState.Failed : ReceiptState.Pending;
                SqlParameter[] values =
                [
                    SqlParameters.TinyInt("@state", (byte)state),
                    SqlParameters.Int("@attempts", attempts),
                    SqlParameters.NVarCharMax("@lastError", errorMessage),
                ];

                await using SqlCommand write = existing is null
                    ? CreateCommand(transaction, tenantId, InsertReceiptSql, [.. ReceiptKeyParameters(key), .. values])
                    : CreateCommand(transaction, tenantId, UpdateReceiptSql, [SqlParameters.BigInt("@receiptKey", existing.ReceiptKey), .. values]);
                await write.ExecuteNonQueryAsync(ct);
                return new SourceReceipt(key, state, attempts, errorMessage, null);
            },
            cancellationToken);
        return recorded ?? throw new SourcePurgedException();
    }

    // An erased version's own receipt names its source, so a refusal must not leave it behind. A committed receipt belongs
    // to a contribution that still exists.
    private static Task DeleteUnsettledReceiptAsync(
        SqlTransaction transaction, TenantId tenantId, SourceVersionKey key, CancellationToken cancellationToken) =>
        ExecuteAsync(
            transaction,
            tenantId,
            DeleteUnsettledReceiptSql,
            cancellationToken,
            [.. ReceiptKeyParameters(key), SqlParameters.TinyInt("@committed", (byte)ReceiptState.Committed)]);

    /// <inheritdoc />
    public async Task<SourceAssociation?> GetAssociationAsync(
        TenantId tenantId, SourceResourceKey key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        return await QueryFirstOrDefaultAsync(
            tenantId,
            SelectAssociationSql,
            reader => ReadAssociation(reader, key),
            cancellationToken,
            ResourceKeyParameters(key));
    }

    private static SourceAssociation ReadAssociation(SqlDataReader reader, SourceResourceKey key) =>
        new(key, reader.GetGuid(0), reader.GetGuid(1));

    /// <inheritdoc />
    public async Task<DateTimeOffset?> GetCheckpointAsync(
        TenantId tenantId, string sourceEndpoint, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceEndpoint);
        return await QueryFirstOrDefaultAsync<DateTimeOffset?>(
            tenantId,
            SelectCheckpointSql,
            static reader => reader.GetUtcDateTimeOffset(0),
            cancellationToken,
            SqlParameters.NVarCharMax("@sourceEndpoint", sourceEndpoint));
    }

    /// <inheritdoc />
    public async Task<bool> TryAdvanceCheckpointAsync(
        TenantId tenantId,
        string sourceEndpoint,
        DateTimeOffset? expected,
        DateTimeOffset nextCheckpoint,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceEndpoint);
        return await RunInWriteTransactionAsync(
            tenantId,
            async (transaction, ct) =>
            {
                DateTimeOffset? current = await ReadFirstOrDefaultAsync<DateTimeOffset?>(
                    transaction, tenantId, SelectCheckpointSql, static reader => reader.GetUtcDateTimeOffset(0),
                    ct, SqlParameters.NVarCharMax("@sourceEndpoint", sourceEndpoint));
                if (current != expected || (current is { } previous && nextCheckpoint <= previous))
                {
                    return false;
                }

                await UpsertCheckpointAsync(transaction, tenantId, sourceEndpoint, nextCheckpoint, ct);
                return true;
            },
            cancellationToken);
    }

    private static Task UpsertCheckpointAsync(
        SqlTransaction transaction, TenantId tenantId, string sourceEndpoint, DateTimeOffset checkpoint,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            transaction, tenantId, UpsertCheckpointSql, cancellationToken,
            SqlParameters.NVarCharMax("@sourceEndpoint", sourceEndpoint),
            SqlParameters.DateTime2Utc("@checkpointTime", checkpoint));

    private static SqlParameter[] ResourceKeyParameters(SourceResourceKey key) =>
    [
        SqlParameters.Utf16CodeUnits("@sourceEndpoint", key.SourceEndpoint),
        SqlParameters.Utf16CodeUnits("@resourceType", key.ResourceType),
        SqlParameters.Utf16CodeUnits("@logicalId", key.LogicalId),
    ];

    private static SqlParameter[] ReceiptKeyParameters(SourceVersionKey key) =>
        [.. ResourceKeyParameters(key.Resource), SqlParameters.Utf16CodeUnits("@versionId", key.VersionId)];

    // The first columns of the row are the key's, each cast to varbinary(max).
    private static SourceResourceKey ReadSourceResource(SqlDataReader reader) =>
        new(reader.GetUtf16CodeUnits(0), reader.GetUtf16CodeUnits(1), reader.GetUtf16CodeUnits(2));

    private static SourceVersionKey ReadSourceVersion(SqlDataReader reader) =>
        new(ReadSourceResource(reader), reader.GetUtf16CodeUnits(3));

    /// <summary>Maps a row of <see cref="SelectReceiptSql"/>.</summary>
    private static StoredReceipt ReadReceipt(SqlDataReader reader) =>
        new(
            reader.GetInt64(0),
            (ReceiptState)reader.GetByte(1),
            reader.GetInt32(2),
            reader.GetNullableString(3),
            reader.IsDBNull(4) ? null : reader.GetGuid(4));

    /// <summary>A receipt row with its surrogate key, which a failure updates in place.</summary>
    private sealed record StoredReceipt(long ReceiptKey, ReceiptState State, int Attempts, string? LastError, Guid? ContributionUid)
    {
        public SourceReceipt ToReceipt(SourceVersionKey key) => new(key, State, Attempts, LastError, ContributionUid);
    }
}