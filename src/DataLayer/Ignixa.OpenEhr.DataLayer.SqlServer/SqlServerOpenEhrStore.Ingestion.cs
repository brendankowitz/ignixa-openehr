// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

public sealed partial class SqlServerOpenEhrStore : IIngestionCheckpointStore
{
    // Each key component matches ordinally. The hashes seek the index; the value comparisons make the match exact without
    // relying on the hashes being collision-free: '=' under the BIN2 collation compares code points but ignores trailing
    // spaces, so the byte lengths must match too.
    private const string ResourceKeyMatches =
        """
        SourceEndpointHash = CAST(HASHBYTES('SHA2_256', @sourceEndpoint) AS binary(32))
            AND ResourceTypeHash = CAST(HASHBYTES('SHA2_256', @resourceType) AS binary(32))
            AND LogicalIdHash = CAST(HASHBYTES('SHA2_256', @logicalId) AS binary(32))
            AND SourceEndpoint = @sourceEndpoint AND DATALENGTH(SourceEndpoint) = DATALENGTH(@sourceEndpoint)
            AND ResourceType = @resourceType AND DATALENGTH(ResourceType) = DATALENGTH(@resourceType)
            AND LogicalId = @logicalId AND DATALENGTH(LogicalId) = DATALENGTH(@logicalId)
        """;

    private const string SelectReceiptSql =
        """
        SELECT ReceiptKey, State, Attempts, LastError, ContributionUid
        FROM dbo.IngestionReceipt
        WHERE TenantId = @tenantId AND
        """ + " " + ResourceKeyMatches +
        """

            AND VersionIdHash = CAST(HASHBYTES('SHA2_256', @versionId) AS binary(32))
            AND VersionId = @versionId AND DATALENGTH(VersionId) = DATALENGTH(@versionId);
        """;

    private const string InsertReceiptSql =
        """
        INSERT INTO dbo.IngestionReceipt (TenantId, SourceEndpoint, ResourceType, LogicalId, VersionId, State, Attempts, LastError)
        VALUES (@tenantId, @sourceEndpoint, @resourceType, @logicalId, @versionId, @state, @attempts, @lastError);
        """;

    private const string UpdateReceiptSql =
        """
        UPDATE dbo.IngestionReceipt
        SET State = @state, Attempts = @attempts, LastError = @lastError, ContributionUid = NULL
        WHERE TenantId = @tenantId AND ReceiptKey = @receiptKey;
        """;

    private const string SelectAssociationSql =
        """
        SELECT EhrId, VersionedObjectUid
        FROM dbo.IngestionAssociation
        WHERE TenantId = @tenantId AND
        """ + " " + ResourceKeyMatches + ";";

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
        return await RunInWriteTransactionAsync(
            tenantId,
            async (transaction, ct) =>
            {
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
    }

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
        SqlParameters.NVarCharMax("@sourceEndpoint", key.SourceEndpoint),
        SqlParameters.NVarCharMax("@resourceType", key.ResourceType),
        SqlParameters.NVarCharMax("@logicalId", key.LogicalId),
    ];

    private static SqlParameter[] ReceiptKeyParameters(SourceVersionKey key) =>
        [.. ResourceKeyParameters(key.Resource), SqlParameters.NVarCharMax("@versionId", key.VersionId)];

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