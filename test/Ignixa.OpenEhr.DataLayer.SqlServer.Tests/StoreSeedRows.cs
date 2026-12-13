// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Seeds storage rows with typed parameters, so instants keep their full <c>datetime2(7)</c> precision, for reading
/// back through <see cref="SqlServerOpenEhrStore"/> before the store can commit them itself.
/// </summary>
internal static class StoreSeedRows
{
    public static async Task<string> DeployAsync(SqlServerTestDatabases databases)
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, CancellationToken.None);
        return database;
    }

    public static Task InsertEhrAsync(
        string database, int tenantId, Guid ehrId, string systemId, DateTimeOffset timeCreated, Guid ehrStatusUid) =>
        ExecuteAsync(
            database,
            """
            INSERT INTO dbo.Ehr (TenantId, EhrId, SystemId, TimeCreated, EhrStatusUid)
            VALUES (@tenantId, @ehrId, @systemId, @timeCreated, @ehrStatusUid);
            """,
            Int("@tenantId", tenantId),
            Guid("@ehrId", ehrId),
            Text("@systemId", systemId),
            Time("@timeCreated", timeCreated),
            Guid("@ehrStatusUid", ehrStatusUid));

    public static Task InsertSubjectLinkAsync(string database, int tenantId, Guid ehrId, string subjectNamespace, string subjectId) =>
        ExecuteAsync(
            database,
            """
            INSERT INTO dbo.SubjectLink (TenantId, EhrId, SubjectNamespace, SubjectId)
            VALUES (@tenantId, @ehrId, @namespace, @id);
            """,
            Int("@tenantId", tenantId),
            Guid("@ehrId", ehrId),
            Text("@namespace", subjectNamespace),
            Text("@id", subjectId));

    public static Task InsertVersionedObjectAsync(
        string database, int tenantId, Guid ehrId, Guid objectUid, byte kind, DateTimeOffset timeCreated) =>
        ExecuteAsync(
            database,
            """
            INSERT INTO dbo.VersionedObject (TenantId, EhrId, ObjectUid, Kind, TimeCreated)
            VALUES (@tenantId, @ehrId, @objectUid, @kind, @timeCreated);
            """,
            Int("@tenantId", tenantId),
            Guid("@ehrId", ehrId),
            Guid("@objectUid", objectUid),
            new SqlParameter("@kind", SqlDbType.TinyInt) { Value = kind },
            Time("@timeCreated", timeCreated));

    public static Task InsertContributionAsync(
        string database, int tenantId, Guid ehrId, Guid contributionUid, string auditJson, DateTimeOffset timeCommitted) =>
        ExecuteAsync(
            database,
            """
            INSERT INTO dbo.Contribution (TenantId, EhrId, ContributionUid, AuditJson, TimeCommitted)
            VALUES (@tenantId, @ehrId, @contributionUid, @auditJson, @timeCommitted);
            """,
            Int("@tenantId", tenantId),
            Guid("@ehrId", ehrId),
            Guid("@contributionUid", contributionUid),
            Text("@auditJson", auditJson),
            Time("@timeCommitted", timeCommitted));

    public static Task InsertVersionAsync(string database, int tenantId, Guid ehrId, SeededVersion version) =>
        ExecuteAsync(
            database,
            """
            INSERT INTO dbo.ObjectVersion
                (TenantId, EhrId, ObjectUid, TrunkVersion, VersionUid, PrecedingVersionUid, ContributionUid,
                 ContributionOrdinal, AuditJson, LifecycleState, TimeCommitted, DataJson, IsLatest)
            VALUES
                (@tenantId, @ehrId, @objectUid, @trunkVersion, @versionUid, @precedingVersionUid, @contributionUid,
                 @contributionOrdinal, @auditJson, @lifecycleState, @timeCommitted, @dataJson, @isLatest);
            """,
            Int("@tenantId", tenantId),
            Guid("@ehrId", ehrId),
            Guid("@objectUid", version.ObjectUid),
            Int("@trunkVersion", version.TrunkVersion),
            Text("@versionUid", version.VersionUid),
            Text("@precedingVersionUid", version.PrecedingVersionUid),
            Guid("@contributionUid", version.ContributionUid),
            Int("@contributionOrdinal", version.ContributionOrdinal),
            Text("@auditJson", version.AuditJson),
            Text("@lifecycleState", version.LifecycleState),
            Time("@timeCommitted", version.TimeCommitted),
            Text("@dataJson", version.DataJson),
            new SqlParameter("@isLatest", SqlDbType.Bit) { Value = version.IsLatest });

    public static Task InsertReceiptAsync(
        string database,
        int tenantId,
        (string Endpoint, string ResourceType, string LogicalId, string VersionId) key,
        byte state,
        int attempts,
        string? lastError,
        Guid? contributionUid) =>
        ExecuteAsync(
            database,
            """
            INSERT INTO dbo.IngestionReceipt
                (TenantId, SourceEndpoint, ResourceType, LogicalId, VersionId, State, Attempts, LastError, ContributionUid)
            VALUES (@tenantId, @endpoint, @resourceType, @logicalId, @versionId, @state, @attempts, @lastError, @contributionUid);
            """,
            Int("@tenantId", tenantId),
            Text("@endpoint", key.Endpoint),
            Text("@resourceType", key.ResourceType),
            Text("@logicalId", key.LogicalId),
            Text("@versionId", key.VersionId),
            new SqlParameter("@state", SqlDbType.TinyInt) { Value = state },
            Int("@attempts", attempts),
            Text("@lastError", lastError),
            new SqlParameter("@contributionUid", SqlDbType.UniqueIdentifier) { Value = (object?)contributionUid ?? DBNull.Value });

    public static Task InsertAssociationAsync(
        string database,
        int tenantId,
        (string Endpoint, string ResourceType, string LogicalId) key,
        Guid ehrId,
        Guid versionedObjectUid) =>
        ExecuteAsync(
            database,
            """
            INSERT INTO dbo.IngestionAssociation (TenantId, SourceEndpoint, ResourceType, LogicalId, EhrId, VersionedObjectUid)
            VALUES (@tenantId, @endpoint, @resourceType, @logicalId, @ehrId, @versionedObjectUid);
            """,
            Int("@tenantId", tenantId),
            Text("@endpoint", key.Endpoint),
            Text("@resourceType", key.ResourceType),
            Text("@logicalId", key.LogicalId),
            Guid("@ehrId", ehrId),
            Guid("@versionedObjectUid", versionedObjectUid));

    public static Task InsertCheckpointAsync(string database, int tenantId, string sourceEndpoint, DateTimeOffset checkpointTime) =>
        ExecuteAsync(
            database,
            """
            INSERT INTO dbo.IngestionCheckpoint (TenantId, SourceEndpoint, CheckpointTime)
            VALUES (@tenantId, @endpoint, @checkpointTime);
            """,
            Int("@tenantId", tenantId),
            Text("@endpoint", sourceEndpoint),
            Time("@checkpointTime", checkpointTime));

    private static SqlParameter Int(string name, int value) => new(name, SqlDbType.Int) { Value = value };

    private static SqlParameter Guid(string name, Guid value) => new(name, SqlDbType.UniqueIdentifier) { Value = value };

    private static SqlParameter Text(string name, string? value) =>
        new(name, SqlDbType.NVarChar, -1) { Value = (object?)value ?? DBNull.Value };

    private static SqlParameter Time(string name, DateTimeOffset value) =>
        new(name, SqlDbType.DateTime2) { Scale = 7, Value = value.UtcDateTime };

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test-only helper; every caller passes constant SQL and binds values as typed parameters.")]
    private static async Task ExecuteAsync(string database, string sql, params SqlParameter[] parameters)
    {
        await using var connection = new SqlConnection(database);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.AddRange(parameters);
        await command.ExecuteNonQueryAsync();
    }
}
