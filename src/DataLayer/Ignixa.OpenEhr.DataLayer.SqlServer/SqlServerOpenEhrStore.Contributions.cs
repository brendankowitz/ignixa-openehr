// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

public sealed partial class SqlServerOpenEhrStore
{
    // Two result sets: the contribution, then its versions in commit order. The versions are filtered by the EHR too,
    // so a contribution read through another EHR returns nothing from either.
    private const string SelectContributionSql =
        """
        SELECT AuditJson, TimeCommitted
        FROM dbo.Contribution
        WHERE TenantId = @tenantId AND EhrId = @ehrId AND ContributionUid = @contributionUid;

        SELECT v.VersionUid, o.Kind
        FROM dbo.ObjectVersion AS v
        JOIN dbo.VersionedObject AS o
            ON o.TenantId = v.TenantId AND o.EhrId = v.EhrId AND o.ObjectUid = v.ObjectUid
        WHERE v.TenantId = @tenantId AND v.EhrId = @ehrId AND v.ContributionUid = @contributionUid
        ORDER BY v.ContributionOrdinal;
        """;

    private const string ContributionExistsSql =
        """
        SELECT CAST(1 AS bit)
        FROM dbo.Contribution
        WHERE TenantId = @tenantId AND ContributionUid = @contributionUid;
        """;

    /// <inheritdoc />
    public async Task<ContributionRecord?> GetAsync(
        TenantId tenantId, Guid ehrId, Guid contributionUid, CancellationToken cancellationToken)
    {
        await using SqlConnection connection = await OpenConnectionAsync(tenantId, cancellationToken);
        await using SqlCommand command = CreateCommand(
            connection,
            null,
            tenantId,
            SelectContributionSql,
            [SqlParameters.UniqueIdentifier("@ehrId", ehrId), SqlParameters.UniqueIdentifier("@contributionUid", contributionUid)]);
        await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        AuditDetails audit = OpenEhrJson.Deserialize<AuditDetails>(reader.GetString(0));
        DateTimeOffset timeCommitted = reader.GetUtcDateTimeOffset(1);

        await reader.NextResultAsync(cancellationToken);
        List<ContributionVersionRef> versions = [];
        while (await reader.ReadAsync(cancellationToken))
        {
            versions.Add(new ContributionVersionRef(ObjectVersionId.Parse(reader.GetString(0)), (VersionedObjectKind)reader.GetByte(1)));
        }

        return new ContributionRecord(contributionUid, ehrId, audit, versions, timeCommitted);
    }

    /// <inheritdoc />
    public async Task<bool> ExistsAsync(TenantId tenantId, Guid contributionUid, CancellationToken cancellationToken) =>
        await QueryFirstOrDefaultAsync(
            tenantId,
            ContributionExistsSql,
            static reader => reader.GetBoolean(0),
            cancellationToken,
            SqlParameters.UniqueIdentifier("@contributionUid", contributionUid));
}