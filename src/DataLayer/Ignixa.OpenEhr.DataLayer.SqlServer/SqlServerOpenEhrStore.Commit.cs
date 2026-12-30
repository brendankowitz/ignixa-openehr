// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <remarks>
/// A commit captures everything it reads from the caller's RM objects before it connects, then checks every
/// precondition and writes every row in one transaction under the tenant's write lock (see
/// <see cref="RunInWriteTransactionAsync{T}"/>): a typed failure is returned before the first write, and anything that
/// throws rolls the whole contribution back. One refusal writes: a purged source's also removes the refused version's
/// unsettled receipt.
/// </remarks>
public sealed partial class SqlServerOpenEhrStore : IEnforcesSubjectLinkIdentity
{
    // A purged object's uid stays taken for good, so nothing new can be mistaken for what was erased.
    private const string VersionedObjectExistsSql =
        """
        SELECT CAST(1 AS bit)
        FROM dbo.VersionedObject
        WHERE TenantId = @tenantId AND ObjectUid = @objectUid
        UNION ALL
        SELECT CAST(1 AS bit)
        FROM dbo.PurgedObject
        WHERE TenantId = @tenantId AND ObjectUid = @objectUid;
        """;

    // A purged EHR's id stays taken, like a purged object's uid.
    private const string PurgedEhrExistsSql =
        """
        SELECT CAST(1 AS bit)
        FROM dbo.PurgeTombstone
        WHERE TenantId = @tenantId AND EhrId = @ehrId AND CompositionUid IS NULL;
        """;

    // A row when the EHR exists, with its creation time and its EHR_STATUS's latest data; an EHR_STATUS is never
    // deleted, so the data is present unless the store is corrupt.
    private const string SelectEhrStateSql =
        """
        SELECT e.TimeCreated, v.DataJson
        FROM dbo.Ehr AS e
        LEFT JOIN dbo.ObjectVersion AS v
            ON v.TenantId = e.TenantId AND v.EhrId = e.EhrId AND v.ObjectUid = e.EhrStatusUid AND v.IsLatest = 1
        WHERE e.TenantId = @tenantId AND e.EhrId = @ehrId;
        """;

    private const string SelectLatestVersionStateSql =
        """
        SELECT o.Kind, v.VersionUid, v.TrunkVersion, v.LifecycleState, v.TimeCommitted
        FROM dbo.VersionedObject AS o
        JOIN dbo.ObjectVersion AS v
            ON v.TenantId = o.TenantId AND v.EhrId = o.EhrId AND v.ObjectUid = o.ObjectUid AND v.IsLatest = 1
        WHERE o.TenantId = @tenantId AND o.EhrId = @ehrId AND o.ObjectUid = @objectUid;
        """;

    private const string InsertEhrSql =
        """
        INSERT INTO dbo.Ehr (TenantId, EhrId, SystemId, TimeCreated, EhrStatusUid)
        VALUES (@tenantId, @ehrId, @systemId, @timeCreated, @ehrStatusUid);
        """;

    private const string InsertContributionSql =
        """
        INSERT INTO dbo.Contribution (TenantId, EhrId, ContributionUid, AuditJson, TimeCommitted)
        VALUES (@tenantId, @ehrId, @contributionUid, @auditJson, @timeCommitted);
        """;

    // Which source a contribution without a receipt came from: without it a purge could not tell what it erased.
    private const string InsertContributionSourceSql =
        $"""
        INSERT INTO dbo.ContributionSource (TenantId, EhrId, ContributionUid, SourceEndpoint, ResourceType, LogicalId)
        VALUES (@tenantId, @ehrId, @contributionUid, {ResourceKeyValues});
        """;

    // A versioned object is created with its first version, whose commit time is the object's creation time.
    private const string InsertVersionedObjectSql =
        """
        INSERT INTO dbo.VersionedObject (TenantId, EhrId, ObjectUid, Kind, TimeCreated)
        VALUES (@tenantId, @ehrId, @objectUid, @kind, @timeCommitted);
        """;

    private const string ClearLatestVersionSql =
        """
        UPDATE dbo.ObjectVersion
        SET IsLatest = 0
        WHERE TenantId = @tenantId AND EhrId = @ehrId AND ObjectUid = @objectUid AND IsLatest = 1;
        """;

    // NumericFactsTrusted = 0 stops population counts from facts. Composition data starts so, until its facts are proved
    // (SqlNumericPathIndex); a version that no count reads never does.
    private const string InsertObjectVersionSql =
        """
        INSERT INTO dbo.ObjectVersion (
            TenantId, EhrId, ObjectUid, TrunkVersion, VersionUid, PrecedingVersionUid, ContributionUid,
            ContributionOrdinal, AuditJson, LifecycleState, TimeCommitted, DataJson, IsLatest, NumericFactsTrusted)
        VALUES (
            @tenantId, @ehrId, @objectUid, @trunkVersion, @versionUid, @precedingVersionUid, @contributionUid,
            @contributionOrdinal, @auditJson, @lifecycleState, @timeCommitted, @dataJson, 1, @numericFactsTrusted);
        """;

    private const string DeleteSubjectLinkSql =
        """
        DELETE FROM dbo.SubjectLink
        WHERE TenantId = @tenantId AND EhrId = @ehrId;
        """;

    private const string InsertSubjectLinkSql =
        """
        INSERT INTO dbo.SubjectLink (TenantId, EhrId, SubjectNamespace, SubjectId)
        VALUES (@tenantId, @ehrId, @subjectNamespace, @subjectId);
        """;

    // A commit keeps the receipt's failed attempts and clears its last error; Attempts counts failures only.
    private const string InsertCommittedReceiptSql =
        $"""
        INSERT INTO dbo.IngestionReceipt (
            TenantId, SourceEndpoint, ResourceType, LogicalId, VersionId, State, Attempts, LastError, ContributionUid)
        VALUES (@tenantId, {ResourceKeyValues}, CAST(@versionId AS nvarchar(max)), @state, 0, NULL, @contributionUid);
        """;

    private const string UpdateCommittedReceiptSql =
        """
        UPDATE dbo.IngestionReceipt
        SET State = @state, LastError = NULL, ContributionUid = @contributionUid
        WHERE TenantId = @tenantId AND ReceiptKey = @receiptKey;
        """;

    private const string UpsertAssociationSql =
        $"""
        UPDATE a
        SET EhrId = @ehrId, VersionedObjectUid = @versionedObjectUid
        FROM dbo.IngestionAssociation AS a {SeekAssociationKey}
        WHERE TenantId = @tenantId AND {ResourceKeyMatches};
        IF @@ROWCOUNT = 0
            INSERT INTO dbo.IngestionAssociation (TenantId, SourceEndpoint, ResourceType, LogicalId, EhrId, VersionedObjectUid)
            VALUES (@tenantId, {ResourceKeyValues}, @ehrId, @versionedObjectUid);
        """;

    private const string UpsertCheckpointSql =
        """
        UPDATE dbo.IngestionCheckpoint
        SET CheckpointTime = @checkpointTime
        WHERE TenantId = @tenantId
            AND SourceEndpointHash = CAST(HASHBYTES('SHA2_256', @sourceEndpoint) AS binary(32))
            AND SourceEndpoint = @sourceEndpoint AND DATALENGTH(SourceEndpoint) = DATALENGTH(@sourceEndpoint);
        IF @@ROWCOUNT = 0
            INSERT INTO dbo.IngestionCheckpoint (TenantId, SourceEndpoint, CheckpointTime)
            VALUES (@tenantId, @sourceEndpoint, @checkpointTime);
        """;

    /// <inheritdoc />
    public async Task<CommitResult> CommitAsync(
        TenantId tenantId, ContributionWrite contribution, IngestionWrite? ingestion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contribution);
        if (contribution.ExpectedSubjectLink is { } expectedLink && contribution.ExpectedSubject != expectedLink.Key)
        {
            throw new ArgumentException("The expected subject must equal the expected subject link's key.", nameof(contribution));
        }

        TenantId.ThrowIfDefault(tenantId);
        SourceAssociation? association = ingestion?.Association;
        if (association is not null && association.EhrId != contribution.EhrId)
        {
            throw new ArgumentException("The association's EHR must match the contribution's EHR.", nameof(ingestion));
        }

        // Everything the commit reads from the caller's RM objects is captured here, once, before connecting: every
        // check and every row then uses the captures, so a change to the caller's objects cannot make a check disagree
        // with what is stored. Capturing outside the lock also means code the caller's objects run while being read
        // (which may itself commit to this store) cannot wait on a lock this commit holds. The result is built here
        // too, so building it cannot fail after rows are written. Writing can still fail (a database error, a lost
        // connection, cancellation, or a composition the node index cannot derive); the transaction then rolls the
        // whole contribution back.
        // Each captured audit's time_committed must name its TimeCommitted (AuditTimeCommitted.Matches), checked on the
        // capture and before connecting, so it wins over every precondition (an unknown EHR included).
        CapturedVersion[] versions = [.. contribution.Versions.Select(CapturedVersion.From)];
        string auditJson = OpenEhrJson.Serialize(contribution.Audit);
        AuditDetails audit = OpenEhrJson.Deserialize<AuditDetails>(auditJson);
        if (!AuditTimeCommitted.Matches(audit, contribution.TimeCommitted))
        {
            throw new ArgumentException(
                "The contribution audit's time_committed does not name the contribution's TimeCommitted to the millisecond.",
                nameof(contribution));
        }

        var committed = new CommitResult.Committed(new ContributionRecord(
            contribution.Uid,
            contribution.EhrId,
            audit,
            versions.Select(v => new ContributionVersionRef(ObjectVersionId.Parse(v.Uid), v.Kind)).ToArray(),
            contribution.TimeCommitted));

        ThrowIfTemplatesNotCovered(contribution, versions);
        return await RunInWriteTransactionAsync(
            tenantId,
            async (transaction, ct) =>
            {
                if (association is not null
                    && !await AssociationTargetExistsAsync(transaction, tenantId, contribution, association, ct))
                {
                    // A programmer error, so it throws rather than returning a typed failure.
                    throw new ArgumentException(
                        "The associated versioned object must belong to the contribution or its EHR.", nameof(ingestion));
                }

                // Before every precondition, so a replay of an erased source is told so whatever else is wrong with it.
                if (await FindPurgedSourceAsync(transaction, tenantId, contribution, versions, ingestion, ct) is { } purged)
                {
                    if (ingestion is not null)
                    {
                        await DeleteUnsettledReceiptAsync(transaction, tenantId, ingestion.Receipt, ct);
                    }

                    return new CommitResult.SourcePurged(purged);
                }

                CommitResult? failure = await CheckContributionAsync(transaction, tenantId, contribution, versions, ct);
                if (failure is not null)
                {
                    return failure;
                }

                StoredReceipt? receipt = ingestion is null
                    ? null
                    : await ReadFirstOrDefaultAsync(
                        transaction, tenantId, SelectReceiptSql, ReadReceipt, ct, ReceiptKeyParameters(ingestion.Receipt));
                if (receipt is { State: ReceiptState.Committed })
                {
                    return new CommitResult.ReceiptAlreadyCommitted(ingestion!.Receipt);
                }

                if (ingestion?.ExpectedAssociation is { } precondition)
                {
                    SourceResourceKey key = ingestion.Receipt.Resource;
                    SourceAssociation? current = await ReadFirstOrDefaultAsync(
                        transaction, tenantId, SelectAssociationSql, reader => ReadAssociation(reader, key),
                        ct, ResourceKeyParameters(key));
                    if (current != precondition.Expected)
                    {
                        return new CommitResult.AssociationConflict(current);
                    }
                }

                if (await CheckTemplateRevisionsAsync(transaction, tenantId, contribution, ct) is { } templateChanged)
                {
                    return templateChanged;
                }

                await WriteContributionAsync(transaction, tenantId, contribution, auditJson, versions, ct);
                await WriteTemplateReferencesAsync(transaction, tenantId, contribution, versions, ct);
                if (ingestion is not null)
                {
                    await WriteIngestionAsync(transaction, tenantId, ingestion, receipt, contribution.Uid, ct);
                }

                return committed;
            },
            cancellationToken);
    }

    private static async Task<bool> AssociationTargetExistsAsync(
        SqlTransaction transaction,
        TenantId tenantId,
        ContributionWrite contribution,
        SourceAssociation association,
        CancellationToken cancellationToken)
    {
        bool inContribution = contribution.Versions.Any(v => v.VersionedObjectUid == association.VersionedObjectUid);
        return inContribution
            || await ExistsAsync(
                transaction,
                tenantId,
                SelectVersionedObjectSql,
                cancellationToken,
                SqlParameters.UniqueIdentifier("@ehrId", contribution.EhrId),
                SqlParameters.UniqueIdentifier("@objectUid", association.VersionedObjectUid));
    }

    /// <summary>
    /// Returns the first of the contribution's sources that a purge erased: the version it ingests, the source it names
    /// without a version, then the patient a FHIR writer's new EHR links. A contribution of no source is not checked, so
    /// it needs no purge key.
    /// </summary>
    /// <exception cref="PurgeKeyUnavailableException">A key the tenant's digests name is no longer available.</exception>
    private async Task<SourceResourceKey?> FindPurgedSourceAsync(
        SqlTransaction transaction,
        TenantId tenantId,
        ContributionWrite contribution,
        CapturedVersion[] versions,
        IngestionWrite? ingestion,
        CancellationToken cancellationToken)
    {
        Task<bool> IsErasedAsync(SourceResourceKey resource, SourceVersionKey? version) =>
            IsSourceErasedAsync(transaction.Connection, transaction, tenantId, resource, version, cancellationToken);

        if (ingestion is not null && await IsErasedAsync(ingestion.Receipt.Resource, ingestion.Receipt))
        {
            return ingestion.Receipt.Resource;
        }

        if (contribution.IngestedSource is { } source && await IsErasedAsync(source, null))
        {
            return source;
        }

        bool fromFhirWriter = ingestion is not null
            || contribution.IngestedSource is not null
            || contribution.ExpectedSubjectLink is not null;
        return fromFhirWriter
            && contribution.NewEhr is not null
            && InitialEhrStatus(versions).SubjectLink?.FhirPatientSource is { } patient
            && await IsErasedAsync(patient, null)
                ? patient
                : null;
    }

    /// <summary>
    /// Checks the contribution's preconditions in port order. Only initial EHR creation checks a status from the
    /// contribution; an existing EHR's latest stored status decides even if this contribution changes it.
    /// </summary>
    private static async Task<CommitResult?> CheckContributionAsync(
        SqlTransaction transaction,
        TenantId tenantId,
        ContributionWrite contribution,
        CapturedVersion[] versions,
        CancellationToken cancellationToken)
    {
        Guid ehrId = contribution.EhrId;
        SubjectKey? expectedSubject = contribution.ExpectedSubject;
        // Keep duplicate-UID precedence for existing callers that do not state a subject precondition.
        if (expectedSubject is null
            && await ContributionUidExistsAsync(transaction, tenantId, contribution.Uid, cancellationToken))
        {
            return new CommitResult.ContributionAlreadyExists(contribution.Uid);
        }

        StoredEhrState? ehr = await ReadFirstOrDefaultAsync(
            transaction,
            tenantId,
            SelectEhrStateSql,
            static reader => new StoredEhrState(reader.GetUtcDateTimeOffset(0), reader.GetNullableString(1)),
            cancellationToken,
            SqlParameters.UniqueIdentifier("@ehrId", ehrId));
        if (contribution.NewEhr is not null)
        {
            if (ehr is not null
                || await ExistsAsync(
                    transaction, tenantId, PurgedEhrExistsSql, cancellationToken, SqlParameters.UniqueIdentifier("@ehrId", ehrId)))
            {
                return new CommitResult.EhrAlreadyExists(ehrId);
            }
        }
        else if (ehr is null)
        {
            return new CommitResult.EhrNotFound(ehrId);
        }

        EhrStatus? storedStatus = null;
        if (expectedSubject is not null)
        {
            storedStatus = ReadStatusForSubjectCheck(ehr?.StatusJson);
            bool matches = contribution.ExpectedSubjectLink is { } expectedLink
                ? ehr is null
                    ? InitialEhrStatus(versions).SubjectLink == expectedLink
                    : storedStatus is not null
                        && SubjectLinkIdentity.TryFromEhrStatus(storedStatus, out SubjectLinkIdentity? currentLink)
                        && currentLink == expectedLink
                : ehr is null
                    ? InitialEhrStatus(versions).Subject == expectedSubject
                    : storedStatus is not null
                        && SubjectKey.TryFromEhrStatus(storedStatus, out SubjectKey? currentSubject)
                        && currentSubject == expectedSubject;
            if (!matches)
            {
                return new CommitResult.SubjectLinkMismatch(ehrId);
            }

            if (await ContributionUidExistsAsync(transaction, tenantId, contribution.Uid, cancellationToken))
            {
                return new CommitResult.ContributionAlreadyExists(contribution.Uid);
            }
        }

        ThrowIfBeforeEhrCreation(contribution, versions, contribution.NewEhr?.TimeCreated ?? ehr!.TimeCreated);

        // The status the EHR had before this contribution decides, even when the contribution changes it; a new EHR has
        // none before, so the captured status it is created with decides.
        if (contribution.RequiresModifiableEhr)
        {
            bool modifiable = ehr is null
                ? InitialEhrStatus(versions).EhrIsModifiable
                : (storedStatus ?? OpenEhrJson.Deserialize<EhrStatus>(
                    ehr.StatusJson ?? throw new InvalidOperationException("The EHR has no stored EHR_STATUS data.")))
                    .IsModifiable == true;
            if (!modifiable)
            {
                return new CommitResult.EhrNotModifiable(ehrId);
            }
        }

        foreach (CapturedVersion version in versions)
        {
            CommitResult? failure = await CheckVersionAsync(transaction, tenantId, contribution, version, cancellationToken);
            if (failure is not null)
            {
                return failure;
            }
        }

        // The subjects are the ones captured with the versions' JSON, so the link checked is the one the stored status names.
        foreach (CapturedVersion version in versions)
        {
            if (version.Subject is not { } subject)
            {
                continue;
            }

            Guid? linkedEhrId = await ReadFirstOrDefaultAsync<Guid?>(
                transaction,
                tenantId,
                FindEhrIdBySubjectSql,
                static reader => reader.GetGuid(0),
                cancellationToken,
                SqlParameters.NVarCharMax("@subjectNamespace", subject.Namespace),
                SqlParameters.NVarCharMax("@subjectId", subject.Id));
            if (linkedEhrId is { } linked && linked != ehrId)
            {
                return new CommitResult.SubjectAlreadyLinked(subject, linked);
            }
        }

        return null;
    }

    private static Task<bool> ContributionUidExistsAsync(
        SqlTransaction transaction, TenantId tenantId, Guid contributionUid, CancellationToken cancellationToken) =>
        ExistsAsync(
            transaction, tenantId, ContributionExistsSql, cancellationToken,
            SqlParameters.UniqueIdentifier("@contributionUid", contributionUid));

    private static CapturedVersion InitialEhrStatus(CapturedVersion[] versions) =>
        versions.Single(v => v.Kind == VersionedObjectKind.EhrStatus && v.Operation == VersionOperation.Create);

    private static EhrStatus? ReadStatusForSubjectCheck(string? statusJson)
    {
        try
        {
            return statusJson is null ? null : OpenEhrJson.Deserialize<EhrStatus>(statusJson);
        }
        catch (OpenEhrJsonException)
        {
            // An unreadable status cannot establish the expected link. Do not expose parser details from stored data.
            return null;
        }
    }

    private static async Task<CommitResult?> CheckVersionAsync(
        SqlTransaction transaction,
        TenantId tenantId,
        ContributionWrite contribution,
        CapturedVersion version,
        CancellationToken cancellationToken)
    {
        if (version.Operation == VersionOperation.Create)
        {
            // Before the uid check, so that creating the directory again with its own uid is also DirectoryAlreadyExists.
            // The tenant lock is held, so no other commit can add a directory between this check and the write.
            if (version.Kind == VersionedObjectKind.Folder
                && await ExistsAsync(
                    transaction,
                    tenantId,
                    SelectDirectoryUidSql,
                    cancellationToken,
                    SqlParameters.UniqueIdentifier("@ehrId", contribution.EhrId)))
            {
                return new CommitResult.DirectoryAlreadyExists(contribution.EhrId);
            }

            // Object uids are unique across the tenant's EHRs.
            return await ExistsAsync(
                transaction,
                tenantId,
                VersionedObjectExistsSql,
                cancellationToken,
                SqlParameters.UniqueIdentifier("@objectUid", version.ObjectUid))
                ? new CommitResult.VersionedObjectAlreadyExists(version.ObjectUid)
                : null;
        }

        LatestVersionState? latest = await ReadFirstOrDefaultAsync(
            transaction,
            tenantId,
            SelectLatestVersionStateSql,
            static reader => new LatestVersionState(
                (VersionedObjectKind)reader.GetByte(0),
                reader.GetString(1),
                reader.GetInt32(2),
                reader.GetString(3),
                reader.GetUtcDateTimeOffset(4)),
            cancellationToken,
            SqlParameters.UniqueIdentifier("@ehrId", contribution.EhrId),
            SqlParameters.UniqueIdentifier("@objectUid", version.ObjectUid));
        if (latest is null)
        {
            return new CommitResult.VersionedObjectNotFound(version.ObjectUid);
        }

        if (latest.Kind != version.Kind)
        {
            return new CommitResult.KindMismatch(version.ObjectUid);
        }

        // Compared here, ordinally, rather than in SQL: the uid is the caller's text, which must match exactly.
        if (!string.Equals(latest.Uid, version.PrecedingUid, StringComparison.Ordinal))
        {
            ObjectVersionId latestUid = ObjectVersionId.Parse(latest.Uid);
            return version.Operation == VersionOperation.Delete
                ? new CommitResult.NotLatest(version.ObjectUid, latestUid)
                : new CommitResult.VersionConflict(version.ObjectUid, latestUid);
        }

        // A programmer error, checked as soon as the predecessor is known to be the latest (so a stale selector is still
        // NotLatest or VersionConflict) and before AlreadyDeleted, so no precondition masks a backdated write. An equal
        // time is allowed (an at-time read tells such versions apart by the higher version).
        if (version.TimeCommitted < latest.TimeCommitted)
        {
            throw new ArgumentException("A version is committed earlier than the version it follows.", nameof(contribution));
        }

        // Only after the stale check: a delete following a version other than the latest is NotLatest even when the
        // latest is a deletion.
        if (version.Operation == VersionOperation.Delete && latest.LifecycleState == OpenEhrTerms.LifecycleDeleted)
        {
            return new CommitResult.AlreadyDeleted(version.ObjectUid, ObjectVersionId.Parse(latest.Uid));
        }

        // A programmer error, not a precondition: the caller built the new uid from the latest version it just matched.
        return version.TrunkVersion == latest.TrunkVersion + 1
            ? null
            : throw new ArgumentException("A version's trunk number must be one more than its predecessor's.", nameof(contribution));
    }

    // A programmer error, checked once the EHR is known: nothing is committed to an EHR before it was created. A new
    // EHR's creation time is the one it is created with; an existing EHR's never changes. Equal is allowed.
    private static void ThrowIfBeforeEhrCreation(
        ContributionWrite contribution, CapturedVersion[] versions, DateTimeOffset ehrCreated)
    {
        if (contribution.TimeCommitted < ehrCreated || versions.Any(v => v.TimeCommitted < ehrCreated))
        {
            throw new ArgumentException(
                "The contribution or one of its versions is committed earlier than its EHR was created.", nameof(contribution));
        }
    }

    private static async Task WriteContributionAsync(
        SqlTransaction transaction,
        TenantId tenantId,
        ContributionWrite contribution,
        string auditJson,
        CapturedVersion[] versions,
        CancellationToken cancellationToken)
    {
        Guid ehrId = contribution.EhrId;
        SqlParameter EhrIdParameter() => SqlParameters.UniqueIdentifier("@ehrId", ehrId);
        if (contribution.NewEhr is { } newEhr)
        {
            Guid statusUid = versions
                .Single(v => v.Kind == VersionedObjectKind.EhrStatus && v.Operation == VersionOperation.Create)
                .ObjectUid;
            await ExecuteAsync(
                transaction,
                tenantId,
                InsertEhrSql,
                cancellationToken,
                EhrIdParameter(),
                SqlParameters.NVarCharMax("@systemId", newEhr.SystemId),
                SqlParameters.DateTime2Utc("@timeCreated", newEhr.TimeCreated),
                SqlParameters.UniqueIdentifier("@ehrStatusUid", statusUid));
        }

        await ExecuteAsync(
            transaction,
            tenantId,
            InsertContributionSql,
            cancellationToken,
            EhrIdParameter(),
            SqlParameters.UniqueIdentifier("@contributionUid", contribution.Uid),
            SqlParameters.NVarCharMax("@auditJson", auditJson),
            SqlParameters.DateTime2Utc("@timeCommitted", contribution.TimeCommitted));

        if (contribution.IngestedSource is { } source)
        {
            await ExecuteAsync(
                transaction,
                tenantId,
                InsertContributionSourceSql,
                cancellationToken,
                [
                    EhrIdParameter(),
                    SqlParameters.UniqueIdentifier("@contributionUid", contribution.Uid),
                    .. ResourceKeyParameters(source),
                ]);
        }

        for (int ordinal = 0; ordinal < versions.Length; ordinal++)
        {
            CapturedVersion version = versions[ordinal];
            SqlParameter ObjectUidParameter() => SqlParameters.UniqueIdentifier("@objectUid", version.ObjectUid);
            await (version.Operation == VersionOperation.Create
                ? ExecuteAsync(
                    transaction,
                    tenantId,
                    InsertVersionedObjectSql,
                    cancellationToken,
                    EhrIdParameter(),
                    ObjectUidParameter(),
                    SqlParameters.TinyInt("@kind", (byte)version.Kind),
                    SqlParameters.DateTime2Utc("@timeCommitted", version.TimeCommitted))
                : ExecuteAsync(transaction, tenantId, ClearLatestVersionSql, cancellationToken, EhrIdParameter(), ObjectUidParameter()));

            await ExecuteAsync(
                transaction,
                tenantId,
                InsertObjectVersionSql,
                cancellationToken,
                EhrIdParameter(),
                ObjectUidParameter(),
                SqlParameters.Int("@trunkVersion", version.TrunkVersion),
                SqlParameters.NVarCharMax("@versionUid", version.Uid),
                SqlParameters.NVarCharMax("@precedingVersionUid", version.PrecedingUid),
                SqlParameters.UniqueIdentifier("@contributionUid", contribution.Uid),
                SqlParameters.Int("@contributionOrdinal", ordinal),
                SqlParameters.NVarCharMax("@auditJson", version.AuditJson),
                SqlParameters.NVarCharMax("@lifecycleState", version.LifecycleState),
                SqlParameters.DateTime2Utc("@timeCommitted", version.TimeCommitted),
                SqlParameters.NVarCharMax("@dataJson", version.DataJson),
                SqlParameters.Bit("@numericFactsTrusted", version is not { Kind: VersionedObjectKind.Composition, DataJson: not null }));

            // AQL reads the node rows of live composition versions; a deletion has no data to index.
            if (version is { Kind: VersionedObjectKind.Composition, DataJson: { } compositionJson })
            {
                await SqlCompositionNodeIndex.InsertAsync(
                    transaction.Connection,
                    transaction,
                    tenantId,
                    ehrId,
                    version.ObjectUid,
                    version.TrunkVersion,
                    compositionJson,
                    cancellationToken);
            }

            // Every EHR_STATUS version replaces the EHR's subject link with the one it names, possibly none.
            if (version.Kind == VersionedObjectKind.EhrStatus)
            {
                await ExecuteAsync(transaction, tenantId, DeleteSubjectLinkSql, cancellationToken, EhrIdParameter());
                if (version.Subject is { } subject)
                {
                    await ExecuteAsync(
                        transaction,
                        tenantId,
                        InsertSubjectLinkSql,
                        cancellationToken,
                        EhrIdParameter(),
                        SqlParameters.NVarCharMax("@subjectNamespace", subject.Namespace),
                        SqlParameters.NVarCharMax("@subjectId", subject.Id));
                }
            }
        }
    }

    private static async Task WriteIngestionAsync(
        SqlTransaction transaction,
        TenantId tenantId,
        IngestionWrite ingestion,
        StoredReceipt? receipt,
        Guid contributionUid,
        CancellationToken cancellationToken)
    {
        SqlParameter[] committedReceipt =
        [
            SqlParameters.TinyInt("@state", (byte)ReceiptState.Committed),
            SqlParameters.UniqueIdentifier("@contributionUid", contributionUid),
        ];
        await (receipt is null
            ? ExecuteAsync(
                transaction,
                tenantId,
                InsertCommittedReceiptSql,
                cancellationToken,
                [.. ReceiptKeyParameters(ingestion.Receipt), .. committedReceipt])
            : ExecuteAsync(
                transaction,
                tenantId,
                UpdateCommittedReceiptSql,
                cancellationToken,
                [SqlParameters.BigInt("@receiptKey", receipt.ReceiptKey), .. committedReceipt]));

        if (ingestion.Association is { } association)
        {
            await ExecuteAsync(
                transaction,
                tenantId,
                UpsertAssociationSql,
                cancellationToken,
                [
                    .. ResourceKeyParameters(association.Key),
                    SqlParameters.UniqueIdentifier("@ehrId", association.EhrId),
                    SqlParameters.UniqueIdentifier("@versionedObjectUid", association.VersionedObjectUid),
                ]);
        }

        if (ingestion.Checkpoint is { } checkpoint)
        {
            await UpsertCheckpointAsync(
                transaction, tenantId, ingestion.Receipt.Resource.SourceEndpoint, checkpoint, cancellationToken);
        }
    }

    private static async Task<bool> ExistsAsync(
        SqlTransaction transaction,
        TenantId tenantId,
        string sql,
        CancellationToken cancellationToken,
        params SqlParameter[] parameters) =>
        await ReadFirstOrDefaultAsync(transaction, tenantId, sql, static _ => true, cancellationToken, parameters);

    /// <summary>Runs a tenant-scoped query in the transaction and maps its first row, or returns the default.</summary>
    private static async Task<T?> ReadFirstOrDefaultAsync<T>(
        SqlTransaction transaction,
        TenantId tenantId,
        string sql,
        Func<SqlDataReader, T> map,
        CancellationToken cancellationToken,
        params SqlParameter[] parameters)
    {
        await using SqlCommand command = CreateCommand(transaction, tenantId, sql, parameters);
        await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? map(reader) : default;
    }

    private static async Task ExecuteAsync(
        SqlTransaction transaction,
        TenantId tenantId,
        string sql,
        CancellationToken cancellationToken,
        params SqlParameter[] parameters)
    {
        await using SqlCommand command = CreateCommand(transaction, tenantId, sql, parameters);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>The latest version of a versioned object, as far as the commit checks need it.</summary>
    private sealed record LatestVersionState(
        VersionedObjectKind Kind, string Uid, int TrunkVersion, string LifecycleState, DateTimeOffset TimeCommitted);

    /// <summary>An existing EHR as the commit checks need it: its creation time and its latest EHR_STATUS data.</summary>
    private sealed record StoredEhrState(DateTimeOffset TimeCreated, string? StatusJson);

    /// <summary>
    /// A version write as the commit stores it: the uids as text and the audit and data as canonical JSON, read from the
    /// caller's objects once. The modifiability and subject are read back from the captured JSON, so the checks and the
    /// subject link agree with the status that is stored.
    /// </summary>
    private sealed record CapturedVersion(
        VersionedObjectKind Kind,
        Guid ObjectUid,
        VersionOperation Operation,
        string Uid,
        int TrunkVersion,
        string? PrecedingUid,
        string AuditJson,
        string LifecycleState,
        DateTimeOffset TimeCommitted,
        string? DataJson,
        bool EhrIsModifiable,
        SubjectKey? Subject,
        SubjectLinkIdentity? SubjectLink)
    {
        /// <exception cref="OpenEhrJsonException">The audit or data has no canonical JSON form.</exception>
        /// <exception cref="ArgumentException">
        /// The captured data's root uid is not an OBJECT_VERSION_ID equal to the version uid; the captured commit audit's
        /// time_committed does not name <see cref="VersionWrite.TimeCommitted"/> (<see cref="AuditTimeCommitted.Matches"/>);
        /// or the status was changed after the write was built so that its subject external reference lacks a namespace or
        /// id value.
        /// </exception>
        public static CapturedVersion From(VersionWrite write)
        {
            // The audit is read once and its time_committed checked on that capture, so the stored audit and the stored
            // TimeCommitted name one instant.
            string auditJson = OpenEhrJson.Serialize(write.CommitAudit);
            if (!AuditTimeCommitted.Matches(OpenEhrJson.Deserialize<AuditDetails>(auditJson), write.TimeCommitted))
            {
                throw new ArgumentException(
                    "The commit audit's time_committed does not name the version's TimeCommitted to the millisecond.",
                    nameof(write));
            }

            Locatable? data = write.Data;
            string? dataJson = data is null ? null : OpenEhrJson.Serialize(data);
            Locatable? snapshot = dataJson is null ? null : ReadData(write.Kind, dataJson);
            ObjectVersionId uid = write.Uid;

            // ADR 2612: the stored content's uid is the version uid; content that disagrees (or names none) is refused.
            if (snapshot is not null
                && !(snapshot.Uid is ObjectVersionId contentUid && string.Equals(contentUid.Value, uid.Value, StringComparison.Ordinal)))
            {
                throw new ArgumentException(
                    "The data's root uid is not the version uid: it must be an OBJECT_VERSION_ID with the same value.",
                    nameof(write));
            }

            EhrStatus? status = snapshot as EhrStatus;
            SubjectKey? subject = null;
            if (status is not null && !SubjectKey.TryFromEhrStatus(status, out subject))
            {
                throw new ArgumentException(
                    "The EHR_STATUS subject external reference was changed after the write was built and no longer has both a namespace and an id value.",
                    nameof(write));
            }

            SubjectLinkIdentity? subjectLink = null;
            if (status is not null && subject is not null)
            {
                SubjectLinkIdentity.TryFromEhrStatus(status, out subjectLink);
            }

            return new(
                write.Kind,
                write.VersionedObjectUid,
                write.Operation,
                uid.Value!,
                uid.TrunkVersion,
                write.ExpectedPrecedingVersionUid?.Value,
                auditJson,
                write.LifecycleState,
                write.TimeCommitted,
                dataJson,
                status is { IsModifiable: true },
                subject,
                subjectLink);
        }
    }
}
