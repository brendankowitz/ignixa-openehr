// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

public sealed partial class SqlServerOpenEhrStore
{
    private const string SelectEhrSql =
        """
        SELECT SystemId, TimeCreated, EhrStatusUid
        FROM dbo.Ehr
        WHERE TenantId = @tenantId AND EhrId = @ehrId;
        """;

    // Exact ordinal match of both parts; see TemplateIdMatches for why the hash and the value are both compared.
    private const string FindEhrIdBySubjectSql =
        """
        SELECT EhrId
        FROM dbo.SubjectLink
        WHERE TenantId = @tenantId
            AND SubjectNamespaceHash = CAST(HASHBYTES('SHA2_256', @subjectNamespace) AS binary(32))
            AND SubjectIdHash = CAST(HASHBYTES('SHA2_256', @subjectId) AS binary(32))
            AND SubjectNamespace = @subjectNamespace AND DATALENGTH(SubjectNamespace) = DATALENGTH(@subjectNamespace)
            AND SubjectId = @subjectId AND DATALENGTH(SubjectId) = DATALENGTH(@subjectId);
        """;

    /// <inheritdoc />
    public Task<EhrRecord?> GetAsync(TenantId tenantId, Guid ehrId, CancellationToken cancellationToken) =>
        QueryFirstOrDefaultAsync(
            tenantId,
            SelectEhrSql,
            reader => new EhrRecord(ehrId, reader.GetString(0), reader.GetUtcDateTimeOffset(1), reader.GetGuid(2)),
            cancellationToken,
            SqlParameters.UniqueIdentifier("@ehrId", ehrId));

    /// <inheritdoc />
    public async Task<Guid?> FindEhrIdAsync(TenantId tenantId, SubjectKey subject, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(subject);
        return await QueryFirstOrDefaultAsync<Guid?>(
            tenantId,
            FindEhrIdBySubjectSql,
            reader => reader.GetGuid(0),
            cancellationToken,
            SqlParameters.NVarCharMax("@subjectNamespace", subject.Namespace),
            SqlParameters.NVarCharMax("@subjectId", subject.Id));
    }
}