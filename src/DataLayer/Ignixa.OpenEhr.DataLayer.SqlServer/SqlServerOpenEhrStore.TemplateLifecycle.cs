// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Templates;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

public sealed partial class SqlServerOpenEhrStore : ITemplateLifecycle
{
    // Both predicates are selective regardless of the total number of versions. The forced seek also prevents
    // a plan compiled for a very common template from falling back to scanning the historical reference index.
    internal const string IsTemplateInUseSql =
        """
        SELECT CAST(CASE WHEN EXISTS (
            SELECT 1 FROM dbo.CompositionTemplateReference
                WITH (FORCESEEK (IX_CompositionTemplateReference_TemplateId (TenantId, TemplateIdHash)))
            WHERE TenantId = @tenantId AND
        """ + " " + TemplateIdMatches +
        """
        ) OR EXISTS (
            SELECT 1 FROM dbo.TemplateProtection WHERE TenantId = @tenantId AND TemplateKey = @templateKey
        ) THEN 1 ELSE 0 END AS bit);
        """;

    private const string SelectTemplateForChangeSql =
        """
        SELECT TemplateId, OptXml, Concept, ArchetypeId, CreatedTimestamp, TemplateKey
        FROM dbo.Template WHERE TenantId = @tenantId AND
        """ + " " + TemplateIdMatches + ";";

    private const string UpdateTemplateSql =
        """
        UPDATE dbo.Template
        SET OptXml = @optXml, Concept = @concept, ArchetypeId = @archetypeId,
            CreatedTimestamp = @createdTimestamp, Revision = @revision
        WHERE TenantId = @tenantId AND TemplateKey = @templateKey;
        """;

    private const string DeleteTemplateSql =
        "DELETE FROM dbo.Template WHERE TenantId = @tenantId AND TemplateKey = @templateKey;";

    /// <inheritdoc />
    public async Task<TemplateChangeResult> ReplaceAsync(
        TenantId tenantId, TemplateRecord replacement, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(replacement);
        return await ChangeTemplateAsync(tenantId, replacement.TemplateId, replacement, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<TemplateChangeResult> DeleteAsync(
        TenantId tenantId, string templateId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(templateId);
        return await ChangeTemplateAsync(tenantId, templateId, null, cancellationToken);
    }

    private Task<TemplateChangeResult> ChangeTemplateAsync(
        TenantId tenantId, string templateId, TemplateRecord? replacement, CancellationToken cancellationToken) =>
        RunInWriteTransactionAsync<TemplateChangeResult>(
            tenantId,
            async (transaction, ct) =>
            {
                var existing = await ReadTemplateForChangeAsync(transaction, tenantId, templateId, ct);
                if (existing is not { } current)
                {
                    return new TemplateChangeResult.NotFound();
                }

                if (replacement is not null && string.Equals(current.Record.OptXml, replacement.OptXml, StringComparison.Ordinal))
                {
                    return new TemplateChangeResult.Unchanged(current.Record);
                }

                SqlParameter key = SqlParameters.BigInt("@templateKey", current.Key);
                await using (SqlCommand inUse = CreateCommand(
                    transaction, tenantId, IsTemplateInUseSql,
                    SqlParameters.BigInt("@templateKey", current.Key), SqlParameters.NVarCharMax("@templateId", templateId)))
                {
                    if ((bool)(await inUse.ExecuteScalarAsync(ct))!)
                    {
                        return new TemplateChangeResult.Referenced();
                    }
                }

                if (replacement is null)
                {
                    await using SqlCommand delete = CreateCommand(transaction, tenantId, DeleteTemplateSql, key);
                    await delete.ExecuteNonQueryAsync(ct);
                    return new TemplateChangeResult.Deleted(current.Record);
                }

                byte[] revision = GetTemplateRevisionBytes(replacement.OptXml);
                await using SqlCommand update = CreateCommand(
                    transaction, tenantId, UpdateTemplateSql, [key, .. TemplatePayloadParameters(replacement, revision)]);
                await update.ExecuteNonQueryAsync(ct);
                return new TemplateChangeResult.Replaced(current.Record);
            },
            cancellationToken);

    private static async Task<(TemplateRecord Record, long Key)?> ReadTemplateForChangeAsync(
        SqlTransaction transaction, TenantId tenantId, string templateId, CancellationToken cancellationToken)
    {
        await using SqlCommand command = CreateCommand(
            transaction, tenantId, SelectTemplateForChangeSql, SqlParameters.NVarCharMax("@templateId", templateId));
        await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? (ReadTemplate(reader), reader.GetInt64(5)) : null;
    }
}
