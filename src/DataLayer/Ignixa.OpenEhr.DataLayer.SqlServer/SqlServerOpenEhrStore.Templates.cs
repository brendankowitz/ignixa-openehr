// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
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

    // Template ids carry no unique index (nvarchar(max) cannot be a key), so the check and the insert run under the
    // tenant write lock taken by RunInWriteTransactionAsync.
    private const string AddTemplateSql =
        """
        IF EXISTS (SELECT 1 FROM dbo.Template WHERE TenantId = @tenantId AND
        """ + " " + TemplateIdMatches +
        """
        )
            SELECT CAST(0 AS bit);
        ELSE
        BEGIN
            INSERT INTO dbo.Template (TenantId, TemplateId, OptXml, Concept, ArchetypeId, CreatedTimestamp)
            VALUES (@tenantId, @templateId, @optXml, @concept, @archetypeId, @createdTimestamp);
            SELECT CAST(1 AS bit);
        END;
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
                await using SqlCommand command = CreateCommand(
                    transaction,
                    tenantId,
                    AddTemplateSql,
                    SqlParameters.NVarCharMax("@templateId", templateRecord.TemplateId),
                    SqlParameters.NVarCharMax("@optXml", templateRecord.OptXml),
                    SqlParameters.NVarCharMax("@concept", templateRecord.Concept),
                    SqlParameters.NVarCharMax("@archetypeId", templateRecord.ArchetypeId),
                    SqlParameters.DateTime2Utc("@createdTimestamp", templateRecord.CreatedTimestamp));
                return (bool)(await command.ExecuteScalarAsync(ct))!;
            },
            cancellationToken);
    }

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