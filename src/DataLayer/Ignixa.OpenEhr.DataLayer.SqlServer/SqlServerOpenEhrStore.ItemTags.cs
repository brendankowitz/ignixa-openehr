// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Tags;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

public sealed partial class SqlServerOpenEhrStore : IItemTagStore
{
    // Like GetVersionAsync, match the complete UID (not just the trunk number). ItemTagTarget already
    // validates the canonical object-id spelling. Neither latest nor lifecycle state limits taggability.
    private const string ResolveItemTagTargetSql =
        """
        SELECT CAST(CASE WHEN EXISTS (
            SELECT 1
            FROM dbo.VersionedObject AS o
            WHERE o.TenantId = e.TenantId AND o.EhrId = e.EhrId AND o.ObjectUid = @objectUid AND o.Kind = @kind
                AND (@trunkVersion IS NULL OR EXISTS (
                    SELECT 1
                    FROM dbo.ObjectVersion AS v
                    WHERE v.TenantId = o.TenantId AND v.EhrId = o.EhrId AND v.ObjectUid = o.ObjectUid
                        AND v.TrunkVersion = @trunkVersion AND v.VersionUid = @versionUid
                        AND DATALENGTH(v.VersionUid) = DATALENGTH(@versionUid)))
            ) THEN 1 ELSE 0 END AS bit)
        FROM dbo.Ehr AS e
        WHERE e.TenantId = @tenantId AND e.EhrId = @ehrId;
        """;

    private const string ItemTagTargetScopeSql =
        """
        t.TenantId = @tenantId AND t.EhrId = @ehrId AND t.ObjectUid = @objectUid
            AND (t.TrunkVersion = @trunkVersion OR (t.TrunkVersion IS NULL AND @trunkVersion IS NULL))
        """;

    private const string SelectItemTagsSql =
        """
        SELECT o.Kind, t.ObjectUid, v.VersionUid, t.TagKey, t.TagValue, t.TargetPath
        FROM dbo.ItemTag AS t
        JOIN dbo.VersionedObject AS o
            ON o.TenantId = t.TenantId AND o.EhrId = t.EhrId AND o.ObjectUid = t.ObjectUid
        LEFT JOIN dbo.ObjectVersion AS v
            ON v.TenantId = t.TenantId AND v.EhrId = t.EhrId AND v.ObjectUid = t.ObjectUid AND v.TrunkVersion = t.TrunkVersion
        WHERE
        """;

    private const string SelectTargetItemTagsSql = SelectItemTagsSql + " " + ItemTagTargetScopeSql;

    // BIN2 compares ordinally, but SQL equality still pads spaces. Length checks preserve ordinal equality.
    private const string SelectEhrItemTagsSql = SelectItemTagsSql +
        """
         t.TenantId = @tenantId AND t.EhrId = @ehrId
            AND (@key IS NULL OR (t.TagKey = @key AND DATALENGTH(t.TagKey) = DATALENGTH(@key)))
            AND (@value IS NULL OR (t.TagValue = @value AND DATALENGTH(t.TagValue) = DATALENGTH(@value)))
            AND (@path IS NULL OR (t.TargetPath = @path AND DATALENGTH(t.TargetPath) = DATALENGTH(@path)));
        """;

    private const string DeleteTargetItemTagsSql = "DELETE t FROM dbo.ItemTag AS t WHERE " + ItemTagTargetScopeSql;

    private const string DeleteItemTagsByKeySql =
        """
        DELETE t
        OUTPUT @kind, deleted.ObjectUid, @versionUid, deleted.TagKey, deleted.TagValue, deleted.TargetPath
        FROM dbo.ItemTag AS t WHERE
        """ + " " + ItemTagTargetScopeSql +
        """

            AND t.TagKey = @key AND DATALENGTH(t.TagKey) = DATALENGTH(@key);
        """;

    private const string InsertItemTagSql =
        """
        INSERT INTO dbo.ItemTag (TenantId, EhrId, ObjectUid, TrunkVersion, TagKey, TagValue, TargetPath)
        VALUES (@tenantId, @ehrId, @objectUid, @trunkVersion, @key, @value, @path);
        """;

    Task<ItemTagResult> IItemTagStore.ReplaceAsync(
        TenantId tenantId, Guid ehrId, ItemTagTarget target, IReadOnlyList<ItemTag> tags, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(tags);
        if (tags.Count > IItemTagStore.MaxTagsPerTarget)
        {
            throw new ArgumentException($"A target holds at most {IItemTagStore.MaxTagsPerTarget} tags.", nameof(tags));
        }

        // Snapshot the list before taking the lock; the caller's collection need not be immutable.
        ItemTag[] replacement = [.. tags];
        HashSet<(string Key, string? TargetPath)> seen = [];
        foreach (ItemTag tag in replacement)
        {
            ArgumentNullException.ThrowIfNull(tag);
            if (!seen.Add((tag.Key, tag.TargetPath)))
            {
                throw new ArgumentException("Two item tags share a key and target path.", nameof(tags));
            }
        }

        return WithItemTagTargetAsync(
            tenantId, ehrId, target,
            async (transaction, ct) =>
            {
                await using SqlCommand delete = CreateCommand(
                    transaction, tenantId, DeleteTargetItemTagsSql, ItemTagScope(ehrId, target));
                await delete.ExecuteNonQueryAsync(ct);

                SqlParameter key = SqlParameters.NVarCharMax("@key", null);
                SqlParameter value = SqlParameters.NVarCharMax("@value", null);
                SqlParameter path = SqlParameters.NVarCharMax("@path", null);
                await using SqlCommand insert = CreateCommand(
                    transaction, tenantId, InsertItemTagSql, [.. ItemTagScope(ehrId, target), key, value, path]);
                List<ItemTagRecord> records = new(replacement.Length);
                foreach (ItemTag tag in replacement)
                {
                    key.Value = tag.Key;
                    value.Value = (object?)tag.Value ?? DBNull.Value;
                    path.Value = (object?)tag.TargetPath ?? DBNull.Value;
                    await insert.ExecuteNonQueryAsync(ct);
                    records.Add(new ItemTagRecord(ehrId, target, tag));
                }

                records.Sort(ItemTagRecord.CanonicalOrder);
                return new ItemTagResult.TagList(records);
            },
            cancellationToken);
    }

    Task<ItemTagResult> IItemTagStore.ListAsync(
        TenantId tenantId, Guid ehrId, ItemTagTarget target, CancellationToken cancellationToken) =>
        WithItemTagTargetAsync(
            tenantId, ehrId, target,
            async (transaction, ct) =>
            {
                await using SqlCommand command = CreateCommand(
                    transaction, tenantId, SelectTargetItemTagsSql, ItemTagScope(ehrId, target));
                return new ItemTagResult.TagList(await ReadItemTagsAsync(command, ehrId, ct));
            },
            cancellationToken);

    Task<ItemTagResult> IItemTagStore.DeleteAsync(
        TenantId tenantId, Guid ehrId, ItemTagTarget target, string key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        return WithItemTagTargetAsync(
            tenantId, ehrId, target,
            async (transaction, ct) =>
            {
                await using SqlCommand command = CreateCommand(
                    transaction, tenantId, DeleteItemTagsByKeySql,
                    [.. ItemTagTargetParameters(ehrId, target), SqlParameters.NVarCharMax("@key", key)]);
                List<ItemTagRecord> removed = await ReadItemTagsAsync(command, ehrId, ct);
                return removed.Count == 0 ? new ItemTagResult.KeyNotFound() : new ItemTagResult.TagList(removed);
            },
            cancellationToken);
    }

    Task<ItemTagResult> IItemTagStore.ListByEhrAsync(
        TenantId tenantId, Guid ehrId, ItemTagFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return RunInWriteTransactionAsync<ItemTagResult>(
            tenantId,
            async (transaction, ct) =>
            {
                await using SqlCommand ehr = CreateCommand(
                    transaction, tenantId, SelectEhrSql, SqlParameters.UniqueIdentifier("@ehrId", ehrId));
                if (await ehr.ExecuteScalarAsync(ct) is null)
                {
                    return new ItemTagResult.EhrNotFound();
                }

                await using SqlCommand command = CreateCommand(
                    transaction, tenantId, SelectEhrItemTagsSql,
                    SqlParameters.UniqueIdentifier("@ehrId", ehrId),
                    SqlParameters.NVarCharMax("@key", filter.Key),
                    SqlParameters.NVarCharMax("@value", filter.Value),
                    SqlParameters.NVarCharMax("@path", filter.TargetPath));
                return new ItemTagResult.TagList(await ReadItemTagsAsync(command, ehrId, ct));
            },
            cancellationToken);
    }

    private static SqlParameter[] ItemTagScope(Guid ehrId, ItemTagTarget target) =>
    [
        SqlParameters.UniqueIdentifier("@ehrId", ehrId),
        SqlParameters.UniqueIdentifier("@objectUid", target.VersionedObjectUid),
        new SqlParameter("@trunkVersion", SqlDbType.Int) { Value = (object?)target.TrunkVersion ?? DBNull.Value },
    ];

    private static SqlParameter[] ItemTagTargetParameters(Guid ehrId, ItemTagTarget target) =>
    [
        .. ItemTagScope(ehrId, target),
        SqlParameters.TinyInt("@kind", (byte)target.Kind),
        SqlParameters.NVarCharMax("@versionUid", target.VersionUid),
    ];

    private static async Task<List<ItemTagRecord>> ReadItemTagsAsync(
        SqlCommand command, Guid ehrId, CancellationToken cancellationToken)
    {
        await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        List<ItemTagRecord> records = [];
        while (await reader.ReadAsync(cancellationToken))
        {
            var target = new ItemTagTarget((VersionedObjectKind)reader.GetByte(0), reader.GetGuid(1), reader.GetNullableString(2));
            var tag = new ItemTag(reader.GetString(3), reader.GetNullableString(4), reader.GetNullableString(5));
            records.Add(new ItemTagRecord(ehrId, target, tag));
        }

        records.Sort(ItemTagRecord.CanonicalOrder);
        return records;
    }

    private Task<ItemTagResult> WithItemTagTargetAsync(
        TenantId tenantId, Guid ehrId, ItemTagTarget target,
        Func<SqlTransaction, CancellationToken, Task<ItemTagResult>> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        return RunInWriteTransactionAsync(
            tenantId,
            async (transaction, ct) =>
            {
                await using SqlCommand command = CreateCommand(
                    transaction, tenantId, ResolveItemTagTargetSql, ItemTagTargetParameters(ehrId, target));
                return (await command.ExecuteScalarAsync(ct)) switch
                {
                    null => new ItemTagResult.EhrNotFound(),
                    true => await work(transaction, ct),
                    _ => new ItemTagResult.TargetNotFound(),
                };
            },
            cancellationToken);
    }
}
