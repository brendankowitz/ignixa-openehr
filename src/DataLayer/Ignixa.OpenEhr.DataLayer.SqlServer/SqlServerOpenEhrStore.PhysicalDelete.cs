// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

// Physical delete. The write paths keep an erased id or source from coming back: CommitAsync refuses both, and
// RecordFailureAsync refuses a source.
public sealed partial class SqlServerOpenEhrStore
{
    // Whether a row s and a row k name the same source resource: the hashes narrow the seek, the text decides, ordinally.
    private const string SourceMatches =
        """
        s.SourceEndpointHash = k.SourceEndpointHash
            AND s.ResourceTypeHash = k.ResourceTypeHash
            AND s.LogicalIdHash = k.LogicalIdHash
            AND s.SourceEndpoint = k.SourceEndpoint AND DATALENGTH(s.SourceEndpoint) = DATALENGTH(k.SourceEndpoint)
            AND s.ResourceType = k.ResourceType AND DATALENGTH(s.ResourceType) = DATALENGTH(k.ResourceType)
            AND s.LogicalId = k.LogicalId AND DATALENGTH(s.LogicalId) = DATALENGTH(k.LogicalId)
        """;

    // The plan: what goes, by key. A source is a resource the purge may erase, owned when data that stays still names it.
    // The tables are dropped before the transaction commits, and by its rollback otherwise; see DropPurgePlanAsync.
    private const string CreatePurgePlanSql =
        """
        CREATE TABLE #PurgeObject (ObjectUid uniqueidentifier NOT NULL PRIMARY KEY, Kind tinyint NOT NULL);
        CREATE TABLE #PurgeContribution (ContributionUid uniqueidentifier NOT NULL PRIMARY KEY, Removed bit NOT NULL);
        CREATE TABLE #PurgeAssociation (AssociationKey bigint NOT NULL PRIMARY KEY);
        CREATE TABLE #PurgeReceipt (ReceiptKey bigint NOT NULL PRIMARY KEY);
        CREATE TABLE #PurgeSource
        (
            SourceEndpoint     nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
            ResourceType       nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
            LogicalId          nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
            SourceEndpointHash AS CAST(HASHBYTES('SHA2_256', SourceEndpoint) AS binary(32)) PERSISTED NOT NULL,
            ResourceTypeHash   AS CAST(HASHBYTES('SHA2_256', ResourceType) AS binary(32)) PERSISTED NOT NULL,
            LogicalIdHash      AS CAST(HASHBYTES('SHA2_256', LogicalId) AS binary(32)) PERSISTED NOT NULL,
            Owned              bit NOT NULL DEFAULT 0
        );
        """;

    private const string DropPurgePlanSql =
        """
        DROP TABLE IF EXISTS #PurgeSource;
        DROP TABLE IF EXISTS #PurgeReceipt;
        DROP TABLE IF EXISTS #PurgeAssociation;
        DROP TABLE IF EXISTS #PurgeContribution;
        DROP TABLE IF EXISTS #PurgeObject;
        """;

    private const string PurgeEhrExistsSql = "SELECT 1 FROM dbo.Ehr WHERE TenantId = @tenantId AND EhrId = @ehrId;";

    private const string StagePurgeObjectsSql =
        """
        INSERT INTO #PurgeObject (ObjectUid, Kind)
        SELECT ObjectUid, Kind
        FROM dbo.VersionedObject
        WHERE TenantId = @tenantId AND EhrId = @ehrId
            AND (@compositionUid IS NULL OR (ObjectUid = @compositionUid AND Kind = 1))
        OPTION (RECOMPILE);
        """;

    // The associations into the objects, and the receipts of their sources that have no contribution to attribute them by.
    private const string StagePurgeAssociationsSql =
        $"""
        INSERT INTO #PurgeAssociation (AssociationKey)
        SELECT a.AssociationKey
        FROM #PurgeObject AS o
        INNER JOIN dbo.IngestionAssociation AS a
            ON a.TenantId = @tenantId AND a.EhrId = @ehrId AND a.VersionedObjectUid = o.ObjectUid;

        INSERT INTO #PurgeReceipt (ReceiptKey)
        SELECT DISTINCT s.ReceiptKey
        FROM #PurgeAssociation AS p
        INNER JOIN dbo.IngestionAssociation AS k ON k.TenantId = @tenantId AND k.AssociationKey = p.AssociationKey
        INNER JOIN dbo.IngestionReceipt AS s
            WITH (FORCESEEK (IX_IngestionReceipt_Key (TenantId, SourceEndpointHash, ResourceTypeHash, LogicalIdHash)))
            ON s.TenantId = @tenantId AND {SourceMatches}
        WHERE s.State <> 2;
        """;

    private const string PurgeHasPendingReceiptSql =
        """
        SELECT TOP (1) 1
        FROM #PurgeReceipt AS p
        INNER JOIN dbo.IngestionReceipt AS r ON r.TenantId = @tenantId AND r.ReceiptKey = p.ReceiptKey
        WHERE r.State = 1;
        """;

    // A contribution belongs to one EHR, so an EHR takes all of its own. A composition takes those of its versions; one
    // that also holds another object's version is trimmed: it keeps that version, and the version its ordinal. Without the
    // hint SQL Server may look for that version by scanning those of every tenant.
    private const string StagePurgeContributionsSql =
        """
        IF @compositionUid IS NULL
            INSERT INTO #PurgeContribution (ContributionUid, Removed)
            SELECT ContributionUid, 1
            FROM dbo.Contribution
            WHERE TenantId = @tenantId AND EhrId = @ehrId;
        ELSE
            INSERT INTO #PurgeContribution (ContributionUid, Removed)
            SELECT touched.ContributionUid,
                CASE WHEN EXISTS (
                    SELECT 1
                    FROM dbo.ObjectVersion AS other WITH (FORCESEEK)
                    WHERE other.TenantId = @tenantId AND other.EhrId = @ehrId
                        AND other.ContributionUid = touched.ContributionUid AND other.ObjectUid <> @compositionUid)
                THEN 0 ELSE 1 END
            FROM (
                SELECT DISTINCT ContributionUid
                FROM dbo.ObjectVersion
                WHERE TenantId = @tenantId AND EhrId = @ehrId AND ObjectUid = @compositionUid) AS touched;

        INSERT INTO #PurgeReceipt (ReceiptKey)
        SELECT r.ReceiptKey
        FROM #PurgeContribution AS c
        INNER JOIN dbo.IngestionReceipt AS r ON r.TenantId = @tenantId AND r.ContributionUid = c.ContributionUid
        WHERE r.State = 2;
        """;

    // DATALENGTH groups apart the keys the collation holds equal, those that differ in trailing spaces.
    private const string StagePurgeSourcesSql =
        """
        INSERT INTO #PurgeSource (SourceEndpoint, ResourceType, LogicalId)
        SELECT c.SourceEndpoint, c.ResourceType, c.LogicalId
        FROM (
            SELECT a.SourceEndpoint, a.ResourceType, a.LogicalId
            FROM #PurgeAssociation AS p
            INNER JOIN dbo.IngestionAssociation AS a ON a.TenantId = @tenantId AND a.AssociationKey = p.AssociationKey
            UNION ALL
            SELECT r.SourceEndpoint, r.ResourceType, r.LogicalId
            FROM #PurgeReceipt AS p
            INNER JOIN dbo.IngestionReceipt AS r ON r.TenantId = @tenantId AND r.ReceiptKey = p.ReceiptKey
            WHERE r.State = 2
            UNION ALL
            SELECT s.SourceEndpoint, s.ResourceType, s.LogicalId
            FROM #PurgeContribution AS p
            INNER JOIN dbo.ContributionSource AS s
                ON s.TenantId = @tenantId AND s.EhrId = @ehrId AND s.ContributionUid = p.ContributionUid) AS c
        GROUP BY c.SourceEndpoint, DATALENGTH(c.SourceEndpoint), c.ResourceType, DATALENGTH(c.ResourceType),
            c.LogicalId, DATALENGTH(c.LogicalId);
        """;

    private const string UnreadableStatusMessage = "A stored EHR_STATUS cannot be read, so the purge cannot tell which sources it erases.";

    private const string SelectPurgeStatusesSql =
        """
        SELECT v.DataJson
        FROM #PurgeObject AS o
        INNER JOIN dbo.ObjectVersion AS v ON v.TenantId = @tenantId AND v.EhrId = @ehrId AND v.ObjectUid = o.ObjectUid
        WHERE o.Kind = 2;
        """;

    private const string InsertPurgeSourceSql =
        $"INSERT INTO #PurgeSource (SourceEndpoint, ResourceType, LogicalId) VALUES ({ResourceKeyValues});";

    // A source is owned by an association, a committed receipt or a versionless contribution that stays or, for a Patient,
    // by a subject link that stays, whatever its scheme. A source without an owner is erased, and its receipts that have
    // no contribution go with it. Without the hints SQL Server scans whole tables here, and so waits for other tenants.
    private const string ResolvePurgeOwnersSql =
        $"""
        UPDATE k
        SET Owned = 1
        FROM #PurgeSource AS k
        WHERE EXISTS (
                SELECT 1
                FROM dbo.IngestionAssociation AS s
                    WITH (FORCESEEK (IX_IngestionAssociation_Key (TenantId, SourceEndpointHash, ResourceTypeHash, LogicalIdHash)))
                WHERE s.TenantId = @tenantId AND {SourceMatches}
                    AND NOT EXISTS (SELECT 1 FROM #PurgeAssociation AS p WHERE p.AssociationKey = s.AssociationKey))
            OR EXISTS (
                SELECT 1
                FROM dbo.IngestionReceipt AS s
                    WITH (FORCESEEK (IX_IngestionReceipt_Key (TenantId, SourceEndpointHash, ResourceTypeHash, LogicalIdHash)))
                WHERE s.TenantId = @tenantId AND s.State = 2 AND {SourceMatches}
                    AND NOT EXISTS (SELECT 1 FROM #PurgeReceipt AS p WHERE p.ReceiptKey = s.ReceiptKey))
            OR EXISTS (
                SELECT 1
                FROM dbo.ContributionSource AS s
                    WITH (FORCESEEK (IX_ContributionSource_Key (TenantId, SourceEndpointHash, ResourceTypeHash, LogicalIdHash)))
                WHERE s.TenantId = @tenantId AND {SourceMatches}
                    AND NOT EXISTS (SELECT 1 FROM #PurgeContribution AS p WHERE p.ContributionUid = s.ContributionUid))
            OR (k.ResourceType = @patientType AND DATALENGTH(k.ResourceType) = DATALENGTH(@patientType)
                AND EXISTS (
                    SELECT 1
                    FROM dbo.SubjectLink AS l
                        WITH (FORCESEEK (IX_SubjectLink_Subject (TenantId, SubjectNamespaceHash, SubjectIdHash)))
                    WHERE l.TenantId = @tenantId
                        AND l.SubjectNamespaceHash = k.SourceEndpointHash AND l.SubjectIdHash = k.LogicalIdHash
                        AND l.SubjectNamespace = k.SourceEndpoint AND DATALENGTH(l.SubjectNamespace) = DATALENGTH(k.SourceEndpoint)
                        AND l.SubjectId = k.LogicalId AND DATALENGTH(l.SubjectId) = DATALENGTH(k.LogicalId)
                        AND (@compositionUid IS NOT NULL OR l.EhrId <> @ehrId)));

        INSERT INTO #PurgeReceipt (ReceiptKey)
        SELECT DISTINCT s.ReceiptKey
        FROM #PurgeSource AS k
        INNER JOIN dbo.IngestionReceipt AS s
            WITH (FORCESEEK (IX_IngestionReceipt_Key (TenantId, SourceEndpointHash, ResourceTypeHash, LogicalIdHash)))
            ON s.TenantId = @tenantId AND {SourceMatches}
        WHERE k.Owned = 0 AND s.State <> 2
            AND NOT EXISTS (SELECT 1 FROM #PurgeReceipt AS p WHERE p.ReceiptKey = s.ReceiptKey);
        """;

    // An EHR has at most one FOLDER object, its directory, and a composition purge stages none.
    private const string CountPurgeSql =
        """
        SELECT
            (SELECT COUNT(*)
                FROM #PurgeObject AS o
                INNER JOIN dbo.ObjectVersion AS v ON v.TenantId = @tenantId AND v.EhrId = @ehrId AND v.ObjectUid = o.ObjectUid),
            (SELECT COUNT(*) FROM #PurgeObject),
            (SELECT COUNT(*) FROM #PurgeContribution WHERE Removed = 1),
            (SELECT COUNT(*) FROM #PurgeContribution WHERE Removed = 0),
            (SELECT COUNT(*)
                FROM #PurgeObject AS o
                INNER JOIN dbo.ItemTag AS t ON t.TenantId = @tenantId AND t.EhrId = @ehrId AND t.ObjectUid = o.ObjectUid),
            (SELECT COUNT(*) FROM #PurgeReceipt),
            (SELECT COUNT(*) FROM #PurgeAssociation),
            (SELECT COUNT(*) FROM #PurgeObject WHERE Kind = 3),
            (SELECT COUNT(*) FROM dbo.SubjectLink WHERE TenantId = @tenantId AND EhrId = @ehrId AND @compositionUid IS NULL);
        """;

    private const string SelectErasedSourcesSql =
        """
        SELECT CAST(SourceEndpoint AS varbinary(max)), CAST(ResourceType AS varbinary(max)), CAST(LogicalId AS varbinary(max))
        FROM #PurgeSource
        WHERE Owned = 0;
        """;

    private const string SelectErasedSourceVersionsSql =
        """
        SELECT CAST(r.SourceEndpoint AS varbinary(max)), CAST(r.ResourceType AS varbinary(max)),
            CAST(r.LogicalId AS varbinary(max)), CAST(r.VersionId AS varbinary(max))
        FROM #PurgeReceipt AS p
        INNER JOIN dbo.IngestionReceipt AS r ON r.TenantId = @tenantId AND r.ReceiptKey = p.ReceiptKey
        WHERE r.State = 2;
        """;

    private const string InsertPurgeTombstoneSql =
        """
        INSERT INTO dbo.PurgeTombstone (TenantId, EhrId, CompositionUid, DeletedAt, ActorId, Reason)
        VALUES (@tenantId, @ehrId, @compositionUid, @deletedAt, @actorId, @reason);

        SELECT CAST(SCOPE_IDENTITY() AS bigint);
        """;

    // SQL Server checks a foreign key with a join of its own, which no table hint reaches. Left alone it may scan the rows of
    // every tenant, and so wait for another tenant's purge. These two make it plan for a single changed row and the full cost
    // of a scan, so that seeking the key is always cheaper. TOP (@all) limits nothing.
    private const string DeclareAll = "DECLARE @all bigint = 9223372036854775807;";
    private const string SeekForeignKeys =
        "OPTION (LOOP JOIN, OPTIMIZE FOR (@all = 1), USE HINT ('DISABLE_OPTIMIZER_ROWGOAL'))";

    private const string InsertPurgedObjectsSql =
        $"""
        {DeclareAll}
        INSERT INTO dbo.PurgedObject (TenantId, ObjectUid, EhrId, Kind, TombstoneId)
        SELECT TOP (@all) @tenantId, ObjectUid, @ehrId, Kind, @tombstoneId
        FROM #PurgeObject
        {SeekForeignKeys};
        """;

    private const string InsertPurgeDigestsSql =
        $"""
        {DeclareAll}
        INSERT INTO dbo.PurgeDigest (TenantId, TombstoneId, Kind, KeyId, Digest)
        SELECT TOP (@all) @tenantId, @tombstoneId, @kind, @keyId, CONVERT(binary(32), value, 2)
        FROM OPENJSON(@digests)
        {SeekForeignKeys};
        """;

    private const string DeletePurgedTagsSql =
        """
        DELETE t
        FROM dbo.ItemTag AS t
        INNER JOIN #PurgeObject AS o ON o.ObjectUid = t.ObjectUid
        WHERE t.TenantId = @tenantId AND t.EhrId = @ehrId;
        """;

    private const string DeletePurgedReceiptsSql =
        """
        DELETE r
        FROM dbo.IngestionReceipt AS r
        INNER JOIN #PurgeReceipt AS p ON p.ReceiptKey = r.ReceiptKey
        WHERE r.TenantId = @tenantId;
        """;

    private const string DeletePurgedAssociationsSql =
        """
        DELETE a
        FROM dbo.IngestionAssociation AS a
        INNER JOIN #PurgeAssociation AS p ON p.AssociationKey = a.AssociationKey
        WHERE a.TenantId = @tenantId;
        """;

    // The rows no count reports. A trimmed contribution loses its source too: it named the versions that go. One statement
    // takes whole node forests, as the foreign key from a node to its parent requires.
    private const string DeletePurgedDerivedRowsSql =
        $"""
        DELETE s
        FROM dbo.ContributionSource AS s
        INNER JOIN #PurgeContribution AS c ON c.ContributionUid = s.ContributionUid
        WHERE s.TenantId = @tenantId AND s.EhrId = @ehrId;

        DELETE f
        FROM dbo.NumericFact AS f
        INNER JOIN #PurgeObject AS o ON o.ObjectUid = f.ObjectUid
        WHERE f.TenantId = @tenantId AND f.EhrId = @ehrId;

        {DeclareAll}
        DELETE TOP (@all) n
        FROM dbo.Node AS n
        INNER JOIN #PurgeObject AS o ON o.ObjectUid = n.ObjectUid
        WHERE n.TenantId = @tenantId AND n.EhrId = @ehrId
        {SeekForeignKeys};

        DELETE t
        FROM dbo.CompositionTemplateReference AS t
        INNER JOIN #PurgeObject AS o ON o.ObjectUid = t.ObjectUid
        WHERE t.TenantId = @tenantId AND t.EhrId = @ehrId;
        """;

    private const string DeletePurgedVersionsSql =
        $"""
        {DeclareAll}
        DELETE TOP (@all) v
        FROM dbo.ObjectVersion AS v
        INNER JOIN #PurgeObject AS o ON o.ObjectUid = v.ObjectUid
        WHERE v.TenantId = @tenantId AND v.EhrId = @ehrId
        {SeekForeignKeys};
        """;

    private const string DeletePurgedContributionsSql =
        $"""
        {DeclareAll}
        DELETE TOP (@all) c
        FROM dbo.Contribution AS c
        INNER JOIN #PurgeContribution AS p ON p.ContributionUid = c.ContributionUid
        WHERE c.TenantId = @tenantId AND c.EhrId = @ehrId AND p.Removed = 1
        {SeekForeignKeys};
        """;

    private const string DeletePurgedObjectsSql =
        $"""
        {DeclareAll}
        DELETE TOP (@all) v
        FROM dbo.VersionedObject AS v
        INNER JOIN #PurgeObject AS o ON o.ObjectUid = v.ObjectUid
        WHERE v.TenantId = @tenantId AND v.EhrId = @ehrId
        {SeekForeignKeys};
        """;

    private const string DeletePurgedSubjectLinkSql = "DELETE FROM dbo.SubjectLink WHERE TenantId = @tenantId AND EhrId = @ehrId;";

    private const string DeletePurgedEhrSql = "DELETE FROM dbo.Ehr WHERE TenantId = @tenantId AND EhrId = @ehrId;";

    /// <inheritdoc />
    /// <remarks>
    /// It runs in one transaction under the tenant's write lock: the audit is written and everything planned goes, or
    /// nothing changes. Like every ordinary write it waits for the lock up to the command timeout, and it never takes
    /// the template authority. A stored EHR_STATUS that cannot be read, or that has no document, fails the purge of its
    /// EHR, whose former subjects it may name.
    /// </remarks>
    public async Task<PurgeResult> PurgeAsync(
        TenantId tenantId, PurgeTarget target, PurgeAudit audit, int maxRows, CancellationToken cancellationToken)
    {
        TenantId.ThrowIfDefault(tenantId);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRows);

        return await RunInWriteTransactionAsync(
            tenantId,
            async (transaction, ct) =>
            {
                PurgeResult result = await PurgeLockedAsync(new PurgeScope(transaction, tenantId, target), audit, maxRows, ct);
                await DropPurgePlanAsync(transaction, ct);
                return result;
            },
            cancellationToken);
    }

    private async Task<PurgeResult> PurgeLockedAsync(
        PurgeScope scope, PurgeAudit audit, int maxRows, CancellationToken cancellationToken)
    {
        // One key makes every digest of this purge, even if the host rotates it meanwhile.
        string keyId = _sourceKeyDigester.CurrentKeyId(scope.TenantId)
            ?? throw new PurgeKeyUnavailableException("The tenant has no purge key configured.");
        if (await ReadTombstoneAsync(
                scope.Transaction.Connection, scope.Transaction, scope.TenantId, scope.Target, cancellationToken) is { } existing)
        {
            return new PurgeResult.AlreadyPurged(existing);
        }

        if (!await scope.AnyAsync(PurgeEhrExistsSql, cancellationToken))
        {
            return new PurgeResult.EhrNotFound();
        }

        await CreatePurgePlanAsync(scope.Transaction, cancellationToken);
        int objects = await scope.ExecuteAsync(StagePurgeObjectsSql, cancellationToken);
        if (!scope.Target.IsEhr && objects == 0)
        {
            return new PurgeResult.CompositionNotFound();
        }

        await scope.ExecuteAsync(StagePurgeAssociationsSql, cancellationToken);
        if (await scope.AnyAsync(PurgeHasPendingReceiptSql, cancellationToken))
        {
            return new PurgeResult.PendingReceipt();
        }

        await scope.ExecuteAsync(StagePurgeContributionsSql, cancellationToken);
        await scope.ExecuteAsync(StagePurgeSourcesSql, cancellationToken);
        if (scope.Target.IsEhr)
        {
            await StagePatientSourcesAsync(scope, cancellationToken);
        }

        await scope.ExecuteAsync(
            ResolvePurgeOwnersSql,
            cancellationToken,
            SqlParameters.NVarCharMax("@patientType", SubjectLinkIdentity.FhirPatientResourceType));

        PurgeCounts counts = (await scope.ReadAsync(CountPurgeSql, reader => ReadCounts(reader, scope.Target), cancellationToken))[0];
        if (counts.Rows > maxRows)
        {
            return new PurgeResult.LimitExceeded(counts);
        }

        List<SourceKeyDigest> sourceKeys = await scope.ReadAsync(
            SelectErasedSourcesSql,
            reader => _sourceKeyDigester.Digest(scope.TenantId, ReadSourceResource(reader), keyId),
            cancellationToken);
        List<SourceKeyDigest> sourceVersionKeys = await scope.ReadAsync(
            SelectErasedSourceVersionsSql,
            reader => _sourceKeyDigester.Digest(scope.TenantId, ReadSourceVersion(reader), keyId),
            cancellationToken);
        var tombstone = new PurgeTombstone(
            scope.TenantId,
            scope.Target,
            PurgeTombstone.DeletionTimeOf(_timeProvider.GetUtcNow()),
            audit,
            sourceKeys,
            sourceVersionKeys);

        await InsertTombstoneAsync(scope, tombstone, keyId, counts.VersionedObjects, cancellationToken);
        await DeletePurgedRowsAsync(scope, counts, cancellationToken);
        return new PurgeResult.Purged(tombstone, counts);
    }

    // The plan's tables are created inside the write transaction, so a purge that ends in an error or a cancellation
    // rolls them back with the rest. One that returns commits, and a table created in a committed transaction would stay
    // with the pooled connection, holding the ids it planned to erase, until the pool next resets the session. So it
    // drops them before it commits: if the drop fails, the purge fails and the rollback leaves no table either.
    private static async Task DropPurgePlanAsync(SqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(DropPurgePlanSql, transaction.Connection, transaction);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    // Without a parameter, so the batch runs in the session itself: SQL Server runs a parameterised one as a procedure,
    // and drops the temporary tables it created when it returns.
    private static async Task CreatePurgePlanAsync(SqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(CreatePurgePlanSql, transaction.Connection, transaction);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    // The FHIR Patients the EHR's subject links named, now and before: every EHR_STATUS version is read.
    private static async Task StagePatientSourcesAsync(PurgeScope scope, CancellationToken cancellationToken)
    {
        List<SourceResourceKey?> patients = await scope.ReadAsync(
            SelectPurgeStatusesSql, static reader => ReadPatientSource(reader.IsDBNull(0) ? null : reader.GetString(0)), cancellationToken);
        foreach (SourceResourceKey patient in patients.OfType<SourceResourceKey>().Distinct())
        {
            await scope.ExecuteAsync(InsertPurgeSourceSql, cancellationToken, ResourceKeyParameters(patient));
        }
    }

    private static SourceResourceKey? ReadPatientSource(string? statusJson)
    {
        // An EHR_STATUS version is never deleted, so a missing document is damage, as an unparsable one is.
        if (statusJson is null)
        {
            throw new InvalidOperationException(UnreadableStatusMessage);
        }

        EhrStatus status;
        try
        {
            status = OpenEhrJson.Deserialize<EhrStatus>(statusJson);
        }
        catch (OpenEhrJsonException)
        {
            // Do not expose parser details from stored data, not even as an inner exception.
            throw new InvalidOperationException(UnreadableStatusMessage);
        }

        return SubjectLinkIdentity.TryFromEhrStatus(status, out SubjectLinkIdentity? link) ? link?.FhirPatientSource : null;
    }

    private static PurgeCounts ReadCounts(SqlDataReader reader, PurgeTarget target) =>
        new(
            Versions: reader.GetInt32(0),
            VersionedObjects: reader.GetInt32(1),
            ContributionsRemoved: reader.GetInt32(2),
            ContributionsTrimmed: reader.GetInt32(3),
            ItemTags: reader.GetInt32(4),
            Receipts: reader.GetInt32(5),
            Associations: reader.GetInt32(6),
            Ehrs: target.IsEhr ? 1 : 0,
            DirectoryLinks: reader.GetInt32(7),
            SubjectLinks: reader.GetInt32(8));

    private static async Task InsertTombstoneAsync(
        PurgeScope scope, PurgeTombstone tombstone, string keyId, int objects, CancellationToken cancellationToken)
    {
        long tombstoneId = (await scope.ReadAsync(
            InsertPurgeTombstoneSql,
            static reader => reader.GetInt64(0),
            cancellationToken,
            SqlParameters.DateTime2Utc("@deletedAt", tombstone.DeletedAt),
            SqlParameters.NVarCharMax("@actorId", tombstone.Audit.ActorId),
            SqlParameters.TinyInt("@reason", (byte)tombstone.Audit.Reason)))[0];
        await scope.ExecuteExactlyAsync(
            InsertPurgedObjectsSql, objects, cancellationToken, SqlParameters.BigInt("@tombstoneId", tombstoneId));
        await InsertDigestsAsync(scope, tombstoneId, ResourceDigestKind, keyId, tombstone.SourceKeys, cancellationToken);
        await InsertDigestsAsync(scope, tombstoneId, VersionDigestKind, keyId, tombstone.SourceVersionKeys, cancellationToken);
    }

    // JSON carries the digests, hexadecimal text, unchanged. Raw source keys never go this way.
    private static Task InsertDigestsAsync(
        PurgeScope scope,
        long tombstoneId,
        byte kind,
        string keyId,
        IReadOnlyList<SourceKeyDigest> digests,
        CancellationToken cancellationToken) =>
        scope.ExecuteExactlyAsync(
            InsertPurgeDigestsSql,
            digests.Count,
            cancellationToken,
            SqlParameters.BigInt("@tombstoneId", tombstoneId),
            SqlParameters.TinyInt("@kind", kind),
            SqlParameters.PurgeKeyId("@keyId", keyId),
            SqlParameters.NVarCharMax("@digests", JsonSerializer.Serialize(digests.Select(digest => digest.Hmac))));

    // Children before the rows they reference. Templates and their protections, the numeric path dictionary, stored
    // queries and checkpoints belong to the tenant, so they stay.
    private static async Task DeletePurgedRowsAsync(PurgeScope scope, PurgeCounts counts, CancellationToken cancellationToken)
    {
        await scope.ExecuteExactlyAsync(DeletePurgedTagsSql, counts.ItemTags, cancellationToken);
        await scope.ExecuteExactlyAsync(DeletePurgedReceiptsSql, counts.Receipts, cancellationToken);
        await scope.ExecuteExactlyAsync(DeletePurgedAssociationsSql, counts.Associations, cancellationToken);
        await scope.ExecuteAsync(DeletePurgedDerivedRowsSql, cancellationToken);
        await scope.ExecuteExactlyAsync(DeletePurgedVersionsSql, counts.Versions, cancellationToken);
        await scope.ExecuteExactlyAsync(DeletePurgedContributionsSql, counts.ContributionsRemoved, cancellationToken);
        await scope.ExecuteExactlyAsync(DeletePurgedObjectsSql, counts.VersionedObjects, cancellationToken);
        if (scope.Target.IsEhr)
        {
            await scope.ExecuteExactlyAsync(DeletePurgedSubjectLinkSql, counts.SubjectLinks, cancellationToken);
            await scope.ExecuteExactlyAsync(DeletePurgedEhrSql, counts.Ehrs, cancellationToken);
        }
    }

    /// <summary>One purge's transaction and target. Every statement binds the tenant, the EHR and the composition, if any.</summary>
    private sealed record PurgeScope(SqlTransaction Transaction, TenantId TenantId, PurgeTarget Target)
    {
        public async Task<bool> AnyAsync(string sql, CancellationToken cancellationToken) =>
            (await ReadAsync(sql, static _ => true, cancellationToken)).Count > 0;

        public async Task<List<T>> ReadAsync<T>(
            string sql, Func<SqlDataReader, T> map, CancellationToken cancellationToken, params SqlParameter[] parameters)
        {
            await using SqlCommand command = CreateScopedCommand(sql, parameters);
            await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            List<T> rows = [];
            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add(map(reader));
            }

            return rows;
        }

        public async Task<int> ExecuteAsync(string sql, CancellationToken cancellationToken, params SqlParameter[] parameters)
        {
            await using SqlCommand command = CreateScopedCommand(sql, parameters);
            return await command.ExecuteNonQueryAsync(cancellationToken);
        }

        /// <summary>Runs a statement that must change exactly the planned number of rows; any other number fails the purge.</summary>
        public async Task ExecuteExactlyAsync(
            string sql, int rows, CancellationToken cancellationToken, params SqlParameter[] parameters)
        {
            if (await ExecuteAsync(sql, cancellationToken, parameters) != rows)
            {
                throw new InvalidOperationException("The purge did not change exactly the rows it planned, so nothing was purged.");
            }
        }

        private SqlCommand CreateScopedCommand(string sql, SqlParameter[] parameters) =>
            CreateCommand(
                Transaction,
                TenantId,
                sql,
                [
                    SqlParameters.UniqueIdentifier("@ehrId", Target.EhrId),
                    SqlParameters.UniqueIdentifier("@compositionUid", Target.CompositionUid),
                    .. parameters,
                ]);
    }
}
