// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>Inserts minimal literal rows into the deployed storage tables.</summary>
internal static class StorageRows
{
    private static readonly DateTime Instant = new(2025, 1, 2, 3, 4, 5, 678, DateTimeKind.Utc);

    public static Task InsertEhrAsync(string connectionString, int tenantId, Guid ehrId) =>
        TestSql.ExecuteAsync(
            connectionString,
            """
            INSERT INTO dbo.Ehr (TenantId, EhrId, SystemId, TimeCreated, EhrStatusUid)
            VALUES (@tenantId, @ehrId, N'test.system', @time, NEWID());
            """,
            ("@tenantId", tenantId),
            ("@ehrId", ehrId),
            ("@time", Instant));

    public static Task InsertVersionedObjectAsync(string connectionString, int tenantId, Guid ehrId, Guid objectUid) =>
        TestSql.ExecuteAsync(
            connectionString,
            """
            INSERT INTO dbo.VersionedObject (TenantId, EhrId, ObjectUid, Kind, TimeCreated)
            VALUES (@tenantId, @ehrId, @objectUid, 1, @time);
            """,
            ("@tenantId", tenantId),
            ("@ehrId", ehrId),
            ("@objectUid", objectUid),
            ("@time", Instant));

    public static Task InsertContributionAsync(string connectionString, int tenantId, Guid ehrId, Guid contributionUid) =>
        TestSql.ExecuteAsync(
            connectionString,
            """
            INSERT INTO dbo.Contribution (TenantId, EhrId, ContributionUid, AuditJson, TimeCommitted)
            VALUES (@tenantId, @ehrId, @contributionUid, N'{}', @time);
            """,
            ("@tenantId", tenantId),
            ("@ehrId", ehrId),
            ("@contributionUid", contributionUid),
            ("@time", Instant));

    public static Task InsertObjectVersionAsync(
        string connectionString,
        int tenantId,
        Guid ehrId,
        Guid objectUid,
        int trunkVersion,
        Guid contributionUid,
        int contributionOrdinal,
        bool isLatest) =>
        TestSql.ExecuteAsync(
            connectionString,
            """
            INSERT INTO dbo.ObjectVersion
                (TenantId, EhrId, ObjectUid, TrunkVersion, VersionUid, PrecedingVersionUid, ContributionUid,
                 ContributionOrdinal, AuditJson, LifecycleState, TimeCommitted, DataJson, IsLatest)
            VALUES
                (@tenantId, @ehrId, @objectUid, @trunkVersion, @versionUid, NULL, @contributionUid,
                 @contributionOrdinal, N'{}', N'532', @time, N'{}', @isLatest);
            """,
            ("@tenantId", tenantId),
            ("@ehrId", ehrId),
            ("@objectUid", objectUid),
            ("@trunkVersion", trunkVersion),
            ("@versionUid", $"{objectUid}::test.system::{trunkVersion}"),
            ("@contributionUid", contributionUid),
            ("@contributionOrdinal", contributionOrdinal),
            ("@time", Instant),
            ("@isLatest", isLatest));

    /// <summary>Inserts an EHR, one object, one contribution and version 1 of that object.</summary>
    public static async Task InsertFirstVersionAsync(string connectionString, int tenantId, Guid ehrId, Guid objectUid)
    {
        var contributionUid = Guid.NewGuid();
        await InsertEhrAsync(connectionString, tenantId, ehrId);
        await InsertVersionedObjectAsync(connectionString, tenantId, ehrId, objectUid);
        await InsertContributionAsync(connectionString, tenantId, ehrId, contributionUid);
        await InsertObjectVersionAsync(connectionString, tenantId, ehrId, objectUid, 1, contributionUid, 0, isLatest: true);
    }

    public static Task InsertNodeAsync(
        string connectionString,
        int tenantId,
        Guid ehrId,
        Guid objectUid,
        int ordinal,
        int? parentOrdinal,
        string ancestorPath) =>
        TestSql.ExecuteAsync(
            connectionString,
            """
            INSERT INTO dbo.Node
                (TenantId, EhrId, ObjectUid, TrunkVersion, Ordinal, ParentOrdinal, AncestorPath,
                 ArchetypeNodeId, RmType, ArchetypePath, JsonFragment)
            VALUES
                (@tenantId, @ehrId, @objectUid, 1, @ordinal, @parentOrdinal, @ancestorPath,
                 N'openEHR-EHR-COMPOSITION.encounter.v1', N'COMPOSITION', N'/', N'{}');
            """,
            ("@tenantId", tenantId),
            ("@ehrId", ehrId),
            ("@objectUid", objectUid),
            ("@ordinal", ordinal),
            ("@parentOrdinal", parentOrdinal),
            ("@ancestorPath", ancestorPath));
}
