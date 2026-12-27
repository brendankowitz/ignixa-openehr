-- The audit a physical delete (ADR 2613) keeps after the data is gone. It references no live row and holds no source
-- key and no clinical text: only ids, the actor, the reason and keyed digests of the erased source keys.
--
-- Upgrade: nothing is backfilled and no stored row changes. Which source a contribution ingested without a version id
-- came from was never stored before this version, so it cannot be recovered. Its absence does not block a purge, and
-- after that purge the source can be ingested again: a purge protects only what the stored rows name, which includes
-- versionless sources from this version on.

-- One row per purge, of an EHR (no composition) or of one composition. An EHR purged after one of its compositions has
-- its own row next to the composition's.
CREATE TABLE dbo.PurgeTombstone
(
    TenantId       int              NOT NULL,
    TombstoneId    bigint           IDENTITY NOT NULL,
    EhrId          uniqueidentifier NOT NULL,
    CompositionUid uniqueidentifier NULL,
    DeletedAt      datetime2(7)     NOT NULL,
    ActorId        nvarchar(256) COLLATE Latin1_General_100_BIN2 NOT NULL,
    -- 1 GDPR erasure, 2 administrative correction.
    Reason         tinyint          NOT NULL,
    CONSTRAINT PK_PurgeTombstone PRIMARY KEY CLUSTERED (TenantId, TombstoneId),
    CONSTRAINT CK_PurgeTombstone_TenantId CHECK (TenantId > 0),
    CONSTRAINT CK_PurgeTombstone_Reason CHECK (Reason IN (1, 2))
);

CREATE UNIQUE NONCLUSTERED INDEX UX_PurgeTombstone_Ehr
    ON dbo.PurgeTombstone (TenantId, EhrId)
    WHERE CompositionUid IS NULL;

CREATE UNIQUE NONCLUSTERED INDEX UX_PurgeTombstone_Composition
    ON dbo.PurgeTombstone (TenantId, CompositionUid)
    WHERE CompositionUid IS NOT NULL;

-- The uid of every versioned object a purge removed, reserved for the tenant: it is never used again. Kind is
-- VersionedObject's, 1 (COMPOSITION), 2 (EHR_STATUS) or 3 (FOLDER).
CREATE TABLE dbo.PurgedObject
(
    TenantId    int              NOT NULL,
    ObjectUid   uniqueidentifier NOT NULL,
    EhrId       uniqueidentifier NOT NULL,
    Kind        tinyint          NOT NULL,
    TombstoneId bigint           NOT NULL,
    CONSTRAINT PK_PurgedObject PRIMARY KEY CLUSTERED (TenantId, ObjectUid),
    CONSTRAINT CK_PurgedObject_TenantId CHECK (TenantId > 0),
    CONSTRAINT CK_PurgedObject_Kind CHECK (Kind IN (1, 2, 3)),
    CONSTRAINT FK_PurgedObject_PurgeTombstone FOREIGN KEY (TenantId, TombstoneId)
        REFERENCES dbo.PurgeTombstone (TenantId, TombstoneId)
);

-- HMAC-SHA-256 digests of erased source keys: Kind 1 is a source resource, 2 one source version. KeyId names the key
-- that made the digest, never the key itself.
CREATE TABLE dbo.PurgeDigest
(
    TenantId    int          NOT NULL,
    TombstoneId bigint       NOT NULL,
    Kind        tinyint      NOT NULL,
    KeyId       nvarchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
    Digest      binary(32)   NOT NULL,
    CONSTRAINT PK_PurgeDigest PRIMARY KEY CLUSTERED (TenantId, TombstoneId, Kind, KeyId, Digest),
    CONSTRAINT CK_PurgeDigest_TenantId CHECK (TenantId > 0),
    CONSTRAINT CK_PurgeDigest_Kind CHECK (Kind IN (1, 2)),
    CONSTRAINT FK_PurgeDigest_PurgeTombstone FOREIGN KEY (TenantId, TombstoneId)
        REFERENCES dbo.PurgeTombstone (TenantId, TombstoneId)
);

-- Seeks a digest, and steps from one distinct key id to the next. Not unique: several purges may erase one source.
CREATE NONCLUSTERED INDEX IX_PurgeDigest_Lookup
    ON dbo.PurgeDigest (TenantId, Kind, KeyId, Digest);

-- The source of a contribution ingested without a version id, which has no receipt to name it.
CREATE TABLE dbo.ContributionSource
(
    TenantId           int              NOT NULL,
    EhrId              uniqueidentifier NOT NULL,
    ContributionUid    uniqueidentifier NOT NULL,
    SourceEndpoint     nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
    ResourceType       nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
    LogicalId          nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
    SourceEndpointHash AS CAST(HASHBYTES('SHA2_256', SourceEndpoint) AS binary(32)) PERSISTED NOT NULL,
    ResourceTypeHash   AS CAST(HASHBYTES('SHA2_256', ResourceType) AS binary(32)) PERSISTED NOT NULL,
    LogicalIdHash      AS CAST(HASHBYTES('SHA2_256', LogicalId) AS binary(32)) PERSISTED NOT NULL,
    CONSTRAINT PK_ContributionSource PRIMARY KEY CLUSTERED (TenantId, EhrId, ContributionUid),
    CONSTRAINT CK_ContributionSource_TenantId CHECK (TenantId > 0),
    CONSTRAINT FK_ContributionSource_Contribution FOREIGN KEY (TenantId, EhrId, ContributionUid)
        REFERENCES dbo.Contribution (TenantId, EhrId, ContributionUid)
);

CREATE NONCLUSTERED INDEX IX_ContributionSource_Key
    ON dbo.ContributionSource (TenantId, SourceEndpointHash, ResourceTypeHash, LogicalIdHash);

-- A purge finds the receipts of the contributions it touches, and the associations into the objects it removes. They
-- also support the foreign key checks of those deletions.
CREATE NONCLUSTERED INDEX IX_IngestionReceipt_Contribution
    ON dbo.IngestionReceipt (TenantId, ContributionUid);

CREATE NONCLUSTERED INDEX IX_IngestionAssociation_VersionedObject
    ON dbo.IngestionAssociation (TenantId, EhrId, VersionedObjectUid);
