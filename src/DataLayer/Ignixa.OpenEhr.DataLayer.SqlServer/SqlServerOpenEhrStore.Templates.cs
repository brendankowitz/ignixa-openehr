// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Data;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Templates;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

public sealed partial class SqlServerOpenEhrStore
{
    // The hash seeks the index. The value comparison makes the match exact without relying on the hash being
    // collision-free: '=' under the BIN2 collation compares code points but ignores trailing spaces, so the byte
    // lengths must match too.
    private const string TemplateIdMatches =
        """
        TemplateIdHash = CAST(HASHBYTES('SHA2_256', @templateId) AS binary(32))
            AND TemplateId = @templateId AND DATALENGTH(TemplateId) = DATALENGTH(@templateId)
        """;

    // Both callers check the full id under the tenant write lock before inserting. The unbounded id cannot be
    // a unique index key, and a duplicate Add must return before looking at the discarded OPT.
    private const string InsertTemplateSql =
        """
        INSERT INTO dbo.Template (TenantId, TemplateId, OptXml, Concept, ArchetypeId, CreatedTimestamp, Revision)
        OUTPUT inserted.TemplateKey
        VALUES (@tenantId, @templateId, @optXml, @concept, @archetypeId, @createdTimestamp, @revision);
        """;

    private const string SelectTemplateColumns =
        """
        SELECT TemplateId, OptXml, Concept, ArchetypeId, CreatedTimestamp
        FROM dbo.Template
        WHERE TenantId = @tenantId
        """;

    private const string SelectTemplateSql = SelectTemplateColumns + " AND " + TemplateIdMatches + ";";

    private const string SelectTemplateSummariesSql =
        """
        SELECT TemplateId, Concept, ArchetypeId, CreatedTimestamp
        FROM dbo.Template
        WHERE TenantId = @tenantId;
        """;

    /// <inheritdoc />
    public async Task<bool> AddAsync(TenantId tenantId, TemplateRecord templateRecord, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(templateRecord);
        return await RunInWriteTransactionAsync(
            tenantId,
            async (transaction, ct) =>
            {
                if (await ReadTemplateRevisionAsync(transaction, tenantId, templateRecord.TemplateId, ct) is not null)
                {
                    return false;
                }

                await InsertTemplateAsync(transaction, tenantId, templateRecord, ct);
                return true;
            },
            cancellationToken);
    }

    private static async Task<long> InsertTemplateAsync(
        SqlTransaction transaction, TenantId tenantId, TemplateRecord template, CancellationToken cancellationToken)
    {
        byte[] revision = GetTemplateRevisionBytes(template.OptXml);
        await using SqlCommand command = CreateCommand(
            transaction, tenantId, InsertTemplateSql,
            [SqlParameters.NVarCharMax("@templateId", template.TemplateId), .. TemplatePayloadParameters(template, revision)]);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private static byte[] GetTemplateRevisionBytes(string optXml) => Convert.FromHexString(TemplateRevision.Of(optXml).Value);

    private static SqlParameter[] TemplatePayloadParameters(TemplateRecord template, byte[] revision) =>
    [
        SqlParameters.NVarCharMax("@optXml", template.OptXml),
        SqlParameters.NVarCharMax("@concept", template.Concept),
        SqlParameters.NVarCharMax("@archetypeId", template.ArchetypeId),
        SqlParameters.DateTime2Utc("@createdTimestamp", template.CreatedTimestamp),
        new SqlParameter("@revision", SqlDbType.Binary, 32) { Value = revision },
    ];

    /// <inheritdoc />
    public async Task<TemplateRecord?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(templateId);
        return await QueryFirstOrDefaultAsync(
            tenantId,
            SelectTemplateSql,
            ReadTemplate,
            cancellationToken,
            SqlParameters.NVarCharMax("@templateId", templateId));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TemplateRecord>> ListAsync(TenantId tenantId, CancellationToken cancellationToken)
    {
        // Sorted here: ORDER BY on an nvarchar(max) BIN2 column orders by code point, not by UTF-16 code unit as
        // StringComparer.Ordinal does, so the two differ for supplementary characters.
        List<TemplateRecord> templates = await QueryListAsync(tenantId, SelectTemplateColumns + ";", ReadTemplate, cancellationToken);
        templates.Sort(static (left, right) => string.CompareOrdinal(left.TemplateId, right.TemplateId));
        return templates;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TemplateSummary>> ListSummariesAsync(TenantId tenantId, CancellationToken cancellationToken)
    {
        List<TemplateSummary> summaries = await QueryListAsync(
            tenantId, SelectTemplateSummariesSql, ReadTemplateSummary, cancellationToken);
        // Match ListAsync's UTF-16 ordering; SQL comparisons pad shorter strings with spaces.
        summaries.Sort(static (left, right) => string.CompareOrdinal(left.TemplateId, right.TemplateId));
        return summaries;
    }

    private static TemplateRecord ReadTemplate(SqlDataReader reader) =>
        new(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetNullableString(2),
            reader.GetNullableString(3),
            reader.GetUtcDateTimeOffset(4));

    private static TemplateSummary ReadTemplateSummary(SqlDataReader reader) =>
        new(
            reader.GetString(0),
            reader.GetNullableString(1),
            reader.GetNullableString(2),
            reader.GetUtcDateTimeOffset(3));
}