// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers.Binary;
using System.Data;
using System.Text;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Templates;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

public sealed partial class SqlServerOpenEhrStore
{
    private const string SelectTemplateRevisionSql =
        "SELECT TemplateKey, Revision FROM dbo.Template WHERE TenantId = @tenantId AND " + TemplateIdMatches + ";";

    private const string OwnerMatchesSql =
        """
        OwnerIdHash = CAST(HASHBYTES('SHA2_256', @ownerId) AS binary(32))
            AND OwnerId = @ownerId AND DATALENGTH(OwnerId) = DATALENGTH(@ownerId)
        """;

    private const string SelectOwnerProtectionsSql =
        "SELECT TemplateKey FROM dbo.TemplateProtection WHERE TenantId = @tenantId AND " + OwnerMatchesSql + ";";

    private const string DeleteOwnerProtectionsSql =
        "DELETE FROM dbo.TemplateProtection WHERE TenantId = @tenantId AND " + OwnerMatchesSql + ";";

    private const string InsertProtectionSql =
        "INSERT INTO dbo.TemplateProtection (TenantId, TemplateKey, OwnerId) VALUES (@tenantId, @templateKey, @ownerId);";

    /// <inheritdoc />
    public async Task<TemplateProtectionResult> ProtectAsync(
        TenantId tenantId, string owner, IReadOnlyDictionary<string, TemplateRevision> templates, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(owner);
        ArgumentNullException.ThrowIfNull(templates);
        var revisions = new Dictionary<string, TemplateRevision>(templates, StringComparer.Ordinal);
        if (revisions.Values.Any(revision => revision is null))
        {
            throw new ArgumentNullException(nameof(templates), "A template revision to protect must not be null.");
        }

        if (revisions.Count == 0 && IsHostedPendingRelease(owner))
        {
            bool canRecover = _authority!.PreviouslyHeld;
            try
            {
                await ReleaseKnownEndedAsync(tenantId, owner, cancellationToken);
            }
            catch (Exception exception) when (canRecover && !cancellationToken.IsCancellationRequested
                && SqlTemplateAuthority.IsOperationFailure(exception))
            {
                // ReleaseKnownEndedAsync already reported the fault. The active host retries this exact owner;
                // if authority was lost, its successor reconciles the reservation before serving.
            }

            return TemplateProtectionResult.Protected;
        }

        byte[] ownerId = EncodeProtectionOwner(owner);
        return await RunInTemplateProtectionTransactionAsync(
            tenantId,
            async (transaction, ct) =>
            {
                HashSet<long> desired = [];
                List<string> mismatches = [];
                foreach ((string templateId, TemplateRevision revision) in revisions)
                {
                    var stored = await ReadTemplateRevisionAsync(transaction, tenantId, templateId, ct);
                    if (stored is { } current && current.Revision.AsSpan().SequenceEqual(Convert.FromHexString(revision.Value)))
                    {
                        desired.Add(current.Key);
                    }
                    else
                    {
                        mismatches.Add(templateId);
                    }
                }

                if (mismatches.Count != 0)
                {
                    return new TemplateProtectionResult(mismatches);
                }

                HashSet<long> previous = await ReadOwnerProtectionsAsync(transaction, tenantId, ownerId, ct);
                if (!previous.SetEquals(desired))
                {
                    await using SqlCommand delete = CreateCommand(
                        transaction, tenantId, DeleteOwnerProtectionsSql, OwnerParameter(ownerId));
                    await delete.ExecuteNonQueryAsync(ct);
                    foreach (long key in desired)
                    {
                        await InsertProtectionAsync(transaction, tenantId, key, ownerId, ct);
                    }
                }

                return TemplateProtectionResult.Protected;
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<TemplateProvisionResult> ProvisionAsync(
        TenantId tenantId, string owner, IReadOnlyList<TemplateRecord> templates, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(owner);
        ArgumentNullException.ThrowIfNull(templates);
        TemplateRecord[] records = [.. templates];
        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (TemplateRecord record in records)
        {
            ArgumentNullException.ThrowIfNull(record, nameof(templates));
            if (!ids.Add(record.TemplateId))
            {
                throw new ArgumentException("A template id must not be provisioned twice in one call.", nameof(templates));
            }
        }

        byte[] ownerId = EncodeProtectionOwner(owner);
        return await RunInTemplateProtectionTransactionAsync(
            tenantId,
            async (transaction, ct) =>
            {
                HashSet<long> reserved = await ReadOwnerProtectionsAsync(transaction, tenantId, ownerId, ct);
                List<TemplateProvisionOutcome> outcomes = new(records.Length);
                for (int i = 0; i < records.Length; i++)
                {
                    var stored = await ReadTemplateRevisionAsync(transaction, tenantId, records[i].TemplateId, ct);
                    long key;
                    if (stored is not { } current)
                    {
                        key = await InsertTemplateAsync(transaction, tenantId, records[i], ct);
                        outcomes.Add(TemplateProvisionOutcome.Added);
                    }
                    else if (MatchesProvisionRevision(records[i].OptXml, current.Revision))
                    {
                        key = current.Key;
                        outcomes.Add(TemplateProvisionOutcome.Existing);
                    }
                    else
                    {
                        outcomes.Add(TemplateProvisionOutcome.Differs);
                        continue;
                    }

                    if (reserved.Add(key))
                    {
                        await InsertProtectionAsync(transaction, tenantId, key, ownerId, ct);
                    }
                }

                return new TemplateProvisionResult(outcomes);
            },
            cancellationToken);
    }

    private static bool MatchesProvisionRevision(string optXml, byte[] storedRevision)
    {
        try
        {
            return storedRevision.AsSpan().SequenceEqual(GetTemplateRevisionBytes(optXml));
        }
        catch (EncoderFallbackException)
        {
            // An unencodable candidate cannot match an existing revision. It is not being stored, so this
            // outcome does not invalidate the other reservations. Insertion still requires strict encoding.
            return false;
        }
    }

    private Task<T> RunInTemplateProtectionTransactionAsync<T>(
        TenantId tenantId, Func<SqlTransaction, CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        if (_authority is not { } authority)
        {
            return RunInWriteTransactionAsync(tenantId, work, cancellationToken);
        }

        if (Volatile.Read(ref _reconciled) != 1)
        {
            throw new InvalidOperationException("SQL template protection is not reconciled.");
        }

        return RunOnAuthorityAsync(authority, tenantId, work, cancellationToken);
    }

    private static async Task<(long Key, byte[] Revision)?> ReadTemplateRevisionAsync(
        SqlTransaction transaction, TenantId tenantId, string templateId, CancellationToken cancellationToken)
    {
        await using SqlCommand command = CreateCommand(
            transaction, tenantId, SelectTemplateRevisionSql, SqlParameters.NVarCharMax("@templateId", templateId));
        await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? (reader.GetInt64(0), await reader.GetFieldValueAsync<byte[]>(1, cancellationToken))
            : null;
    }

    private static async Task<HashSet<long>> ReadOwnerProtectionsAsync(
        SqlTransaction transaction, TenantId tenantId, byte[] ownerId, CancellationToken cancellationToken)
    {
        await using SqlCommand command = CreateCommand(transaction, tenantId, SelectOwnerProtectionsSql, OwnerParameter(ownerId));
        await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        HashSet<long> keys = [];
        while (await reader.ReadAsync(cancellationToken))
        {
            keys.Add(reader.GetInt64(0));
        }

        return keys;
    }

    private static async Task InsertProtectionAsync(
        SqlTransaction transaction, TenantId tenantId, long templateKey, byte[] ownerId, CancellationToken cancellationToken)
    {
        await using SqlCommand command = CreateCommand(
            transaction, tenantId, InsertProtectionSql, SqlParameters.BigInt("@templateKey", templateKey), OwnerParameter(ownerId));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static SqlParameter OwnerParameter(byte[] ownerId) => new("@ownerId", SqlDbType.VarBinary, -1) { Value = ownerId };

    private static byte[] EncodeProtectionOwner(string owner)
    {
        // Encode code units, not scalars: string.Ordinal also distinguishes unpaired surrogates.
        byte[] bytes = new byte[checked(owner.Length * sizeof(char))];
        for (int i = 0; i < owner.Length; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(i * sizeof(char)), owner[i]);
        }

        return bytes;
    }
}
