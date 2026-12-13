-- Baseline openEHR storage. Every storage table is tenant-scoped: TenantId leads each key, index
-- and foreign key, so no row can reference another tenant's row.
--
-- Conventions:
--   * Times are UTC instants in datetime2(7). The Domain compares DateTimeOffset values as instants;
--     the store reads them back with a zero offset.
--   * Every character column is Latin1_General_100_BIN2, so comparisons are by code point and
--     case-sensitive. "=" still ignores trailing spaces, so exact lookups must also compare
--     DATALENGTH.
--   * Identifier strings without a domain length bound are nvarchar(max). Tables keyed by such
--     strings use a surrogate key and a nonunique index over SHA2_256 hashes of the key strings.
--     The hashes only narrow lookups. The store enforces the logical uniqueness of those keys by
--     checking before it writes, while holding the tenant's exclusive, transaction-owned
--     sp_getapplock that every store writer takes.
--   * JSON payloads are written by the store. This script does not parse or validate them.
--
-- Single batch: the deployer runs this script without GO splitting inside its transaction.

CREATE TABLE dbo.Ehr
(
    TenantId     int              NOT NULL,
    EhrId        uniqueidentifier NOT NULL,
    SystemId     nvarchar(max)    COLLATE Latin1_General_100_BIN2 NOT NULL,
    TimeCreated  datetime2(7)     NOT NULL,
    -- No foreign key to VersionedObject: an EHR and its EHR_STATUS object reference each other, and
    -- SQL Server has no deferred constraints. The store writes both in one transaction.
    EhrStatusUid uniqueidentifier NOT NULL,
    CONSTRAINT PK_Ehr PRIMARY KEY CLUSTERED (TenantId, EhrId),
    CONSTRAINT CK_Ehr_TenantId CHECK (TenantId > 0)
);

CREATE TABLE dbo.VersionedObject
(
    TenantId    int              NOT NULL,
    EhrId       uniqueidentifier NOT NULL,
    ObjectUid   uniqueidentifier NOT NULL,
    -- 1 = COMPOSITION, 2 = EHR_STATUS (VersionedObjectKind).
    Kind        tinyint          NOT NULL,
    TimeCreated datetime2(7)     NOT NULL,
    CONSTRAINT PK_VersionedObject PRIMARY KEY CLUSTERED (TenantId, EhrId, ObjectUid),
    -- Object uids are unique within a tenant, not just within an EHR.
    CONSTRAINT UQ_VersionedObject_ObjectUid UNIQUE (TenantId, ObjectUid),
    CONSTRAINT CK_VersionedObject_TenantId CHECK (TenantId > 0),
    CONSTRAINT CK_VersionedObject_Kind CHECK (Kind IN (1, 2)),
    CONSTRAINT FK_VersionedObject_Ehr FOREIGN KEY (TenantId, EhrId) REFERENCES dbo.Ehr (TenantId, EhrId)
);

CREATE TABLE dbo.Contribution
(
    TenantId        int              NOT NULL,
    EhrId           uniqueidentifier NOT NULL,
    ContributionUid uniqueidentifier NOT NULL,
    AuditJson       nvarchar(max)    COLLATE Latin1_General_100_BIN2 NOT NULL,
    TimeCommitted   datetime2(7)     NOT NULL,
    CONSTRAINT PK_Contribution PRIMARY KEY CLUSTERED (TenantId, EhrId, ContributionUid),
    -- Contribution uids are unique within a tenant.
    CONSTRAINT UQ_Contribution_ContributionUid UNIQUE (TenantId, ContributionUid),
    CONSTRAINT CK_Contribution_TenantId CHECK (TenantId > 0),
    CONSTRAINT FK_Contribution_Ehr FOREIGN KEY (TenantId, EhrId) REFERENCES dbo.Ehr (TenantId, EhrId)
);

CREATE TABLE dbo.ObjectVersion
(
    TenantId            int              NOT NULL,
    EhrId               uniqueidentifier NOT NULL,
    ObjectUid           uniqueidentifier NOT NULL,
    TrunkVersion        int              NOT NULL,
    -- Full OBJECT_VERSION_ID text, kept verbatim.
    VersionUid          nvarchar(max)    COLLATE Latin1_General_100_BIN2 NOT NULL,
    PrecedingVersionUid nvarchar(max)    COLLATE Latin1_General_100_BIN2 NULL,
    ContributionUid     uniqueidentifier NOT NULL,
    -- Position of this version in its contribution's input; preserves contribution version order.
    ContributionOrdinal int              NOT NULL,
    AuditJson           nvarchar(max)    COLLATE Latin1_General_100_BIN2 NOT NULL,
    LifecycleState      nvarchar(max)    COLLATE Latin1_General_100_BIN2 NOT NULL,
    TimeCommitted       datetime2(7)     NOT NULL,
    -- NULL when the version carries no data, such as a deletion.
    DataJson            nvarchar(max)    COLLATE Latin1_General_100_BIN2 NULL,
    IsLatest            bit              NOT NULL,
    CONSTRAINT PK_ObjectVersion PRIMARY KEY CLUSTERED (TenantId, EhrId, ObjectUid, TrunkVersion),
    CONSTRAINT UQ_ObjectVersion_ContributionOrdinal UNIQUE (TenantId, EhrId, ContributionUid, ContributionOrdinal),
    CONSTRAINT CK_ObjectVersion_TenantId CHECK (TenantId > 0),
    CONSTRAINT CK_ObjectVersion_TrunkVersion CHECK (TrunkVersion >= 1),
    CONSTRAINT CK_ObjectVersion_ContributionOrdinal CHECK (ContributionOrdinal >= 0),
    CONSTRAINT FK_ObjectVersion_VersionedObject FOREIGN KEY (TenantId, EhrId, ObjectUid)
        REFERENCES dbo.VersionedObject (TenantId, EhrId, ObjectUid),
    CONSTRAINT FK_ObjectVersion_Contribution FOREIGN KEY (TenantId, EhrId, ContributionUid)
        REFERENCES dbo.Contribution (TenantId, EhrId, ContributionUid)
);

-- At most one latest version per object.
CREATE UNIQUE NONCLUSTERED INDEX UX_ObjectVersion_Latest
    ON dbo.ObjectVersion (TenantId, EhrId, ObjectUid)
    WHERE IsLatest = 1;

CREATE TABLE dbo.SubjectLink
(
    TenantId             int              NOT NULL,
    EhrId                uniqueidentifier NOT NULL,
    SubjectNamespace     nvarchar(max)    COLLATE Latin1_General_100_BIN2 NOT NULL,
    SubjectId            nvarchar(max)    COLLATE Latin1_General_100_BIN2 NOT NULL,
    SubjectNamespaceHash AS CAST(HASHBYTES('SHA2_256', SubjectNamespace) AS binary(32)) PERSISTED NOT NULL,
    SubjectIdHash        AS CAST(HASHBYTES('SHA2_256', SubjectId) AS binary(32)) PERSISTED NOT NULL,
    CONSTRAINT PK_SubjectLink PRIMARY KEY CLUSTERED (TenantId, EhrId),
    CONSTRAINT CK_SubjectLink_TenantId CHECK (TenantId > 0),
    CONSTRAINT FK_SubjectLink_Ehr FOREIGN KEY (TenantId, EhrId) REFERENCES dbo.Ehr (TenantId, EhrId)
);

CREATE NONCLUSTERED INDEX IX_SubjectLink_Subject
    ON dbo.SubjectLink (TenantId, SubjectNamespaceHash, SubjectIdHash)
    INCLUDE (EhrId);

CREATE TABLE dbo.Template
(
    TenantId         int           NOT NULL,
    TemplateKey      bigint        IDENTITY(1, 1) NOT NULL,
    TemplateId       nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
    TemplateIdHash   AS CAST(HASHBYTES('SHA2_256', TemplateId) AS binary(32)) PERSISTED NOT NULL,
    -- The OPT text exactly as uploaded; the xml type would normalise it.
    OptXml           nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
    Concept          nvarchar(max) COLLATE Latin1_General_100_BIN2 NULL,
    ArchetypeId      nvarchar(max) COLLATE Latin1_General_100_BIN2 NULL,
    CreatedTimestamp datetime2(7)  NOT NULL,
    CONSTRAINT PK_Template PRIMARY KEY CLUSTERED (TenantId, TemplateKey),
    CONSTRAINT CK_Template_TenantId CHECK (TenantId > 0)
);

CREATE NONCLUSTERED INDEX IX_Template_TemplateId
    ON dbo.Template (TenantId, TemplateIdHash);

CREATE TABLE dbo.IngestionReceipt
(
    TenantId           int           NOT NULL,
    ReceiptKey         bigint        IDENTITY(1, 1) NOT NULL,
    SourceEndpoint     nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
    ResourceType       nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
    LogicalId          nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
    VersionId          nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
    SourceEndpointHash AS CAST(HASHBYTES('SHA2_256', SourceEndpoint) AS binary(32)) PERSISTED NOT NULL,
    ResourceTypeHash   AS CAST(HASHBYTES('SHA2_256', ResourceType) AS binary(32)) PERSISTED NOT NULL,
    LogicalIdHash      AS CAST(HASHBYTES('SHA2_256', LogicalId) AS binary(32)) PERSISTED NOT NULL,
    VersionIdHash      AS CAST(HASHBYTES('SHA2_256', VersionId) AS binary(32)) PERSISTED NOT NULL,
    -- 1 = Pending, 2 = Committed, 3 = Failed (ReceiptState).
    State              tinyint       NOT NULL,
    Attempts           int           NOT NULL,
    LastError          nvarchar(max) COLLATE Latin1_General_100_BIN2 NULL,
    ContributionUid    uniqueidentifier NULL,
    CONSTRAINT PK_IngestionReceipt PRIMARY KEY CLUSTERED (TenantId, ReceiptKey),
    CONSTRAINT CK_IngestionReceipt_TenantId CHECK (TenantId > 0),
    CONSTRAINT CK_IngestionReceipt_State CHECK (State IN (1, 2, 3)),
    CONSTRAINT CK_IngestionReceipt_Attempts CHECK (Attempts >= 0),
    CONSTRAINT FK_IngestionReceipt_Contribution FOREIGN KEY (TenantId, ContributionUid)
        REFERENCES dbo.Contribution (TenantId, ContributionUid)
);

CREATE NONCLUSTERED INDEX IX_IngestionReceipt_Key
    ON dbo.IngestionReceipt (TenantId, SourceEndpointHash, ResourceTypeHash, LogicalIdHash, VersionIdHash);

CREATE TABLE dbo.IngestionAssociation
(
    TenantId           int              NOT NULL,
    AssociationKey     bigint           IDENTITY(1, 1) NOT NULL,
    SourceEndpoint     nvarchar(max)    COLLATE Latin1_General_100_BIN2 NOT NULL,
    ResourceType       nvarchar(max)    COLLATE Latin1_General_100_BIN2 NOT NULL,
    LogicalId          nvarchar(max)    COLLATE Latin1_General_100_BIN2 NOT NULL,
    SourceEndpointHash AS CAST(HASHBYTES('SHA2_256', SourceEndpoint) AS binary(32)) PERSISTED NOT NULL,
    ResourceTypeHash   AS CAST(HASHBYTES('SHA2_256', ResourceType) AS binary(32)) PERSISTED NOT NULL,
    LogicalIdHash      AS CAST(HASHBYTES('SHA2_256', LogicalId) AS binary(32)) PERSISTED NOT NULL,
    EhrId              uniqueidentifier NOT NULL,
    VersionedObjectUid uniqueidentifier NOT NULL,
    CONSTRAINT PK_IngestionAssociation PRIMARY KEY CLUSTERED (TenantId, AssociationKey),
    CONSTRAINT CK_IngestionAssociation_TenantId CHECK (TenantId > 0),
    CONSTRAINT FK_IngestionAssociation_VersionedObject FOREIGN KEY (TenantId, EhrId, VersionedObjectUid)
        REFERENCES dbo.VersionedObject (TenantId, EhrId, ObjectUid)
);

CREATE NONCLUSTERED INDEX IX_IngestionAssociation_Key
    ON dbo.IngestionAssociation (TenantId, SourceEndpointHash, ResourceTypeHash, LogicalIdHash);

CREATE TABLE dbo.IngestionCheckpoint
(
    TenantId           int           NOT NULL,
    CheckpointKey      bigint        IDENTITY(1, 1) NOT NULL,
    SourceEndpoint     nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
    SourceEndpointHash AS CAST(HASHBYTES('SHA2_256', SourceEndpoint) AS binary(32)) PERSISTED NOT NULL,
    CheckpointTime     datetime2(7)  NOT NULL,
    CONSTRAINT PK_IngestionCheckpoint PRIMARY KEY CLUSTERED (TenantId, CheckpointKey),
    CONSTRAINT CK_IngestionCheckpoint_TenantId CHECK (TenantId > 0)
);

CREATE NONCLUSTERED INDEX IX_IngestionCheckpoint_SourceEndpoint
    ON dbo.IngestionCheckpoint (TenantId, SourceEndpointHash);
