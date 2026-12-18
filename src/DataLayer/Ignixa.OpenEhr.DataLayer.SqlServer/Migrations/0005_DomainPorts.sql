-- Stored queries (C-DOMAIN@3): one immutable row per tenant, qualified name and version. The name is at most 255
-- characters of ASCII (QualifiedQueryName), so it can lead the clustered key; BIN2 makes every comparison ordinal.
-- Q and QueryType are nvarchar(max) so the query text is kept character for character.
IF OBJECT_ID(N'dbo.StoredQuery', N'U') IS NULL
    CREATE TABLE dbo.StoredQuery
    (
        TenantId      int           NOT NULL,
        QualifiedName nvarchar(255) COLLATE Latin1_General_100_BIN2 NOT NULL,
        Major         int           NOT NULL,
        Minor         int           NOT NULL,
        Patch         int           NOT NULL,
        QueryType     nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
        Q             nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
        Saved         datetime2(7)  NOT NULL,
        CONSTRAINT PK_StoredQuery PRIMARY KEY CLUSTERED (TenantId, QualifiedName, Major, Minor, Patch),
        CONSTRAINT CK_StoredQuery_TenantId CHECK (TenantId > 0),
        CONSTRAINT CK_StoredQuery_Version CHECK (Major >= 0 AND Minor >= 0 AND Patch >= 0)
    );

-- Item tags are outside change control. NULL trunk names the container; otherwise both the container and the
-- exact version must exist. The store enforces ordinal (key, path) uniqueness under its tenant transaction lock:
-- the bounded tag text is still too wide for a SQL index key, and SQL equality would pad trailing spaces.
IF OBJECT_ID(N'dbo.ItemTag', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ItemTag
    (
        TenantId     int              NOT NULL,
        ItemTagId    bigint           IDENTITY NOT NULL,
        EhrId        uniqueidentifier NOT NULL,
        ObjectUid    uniqueidentifier NOT NULL,
        TrunkVersion int              NULL,
        TagKey       nvarchar(256)  COLLATE Latin1_General_100_BIN2 NOT NULL,
        -- SQL Server's largest non-max nvarchar is 4000; the port accepts 4096 UTF-16 code units.
        TagValue     nvarchar(max)  COLLATE Latin1_General_100_BIN2 NULL,
        TargetPath   nvarchar(2048) COLLATE Latin1_General_100_BIN2 NULL,
        CONSTRAINT PK_ItemTag PRIMARY KEY CLUSTERED (TenantId, ItemTagId),
        CONSTRAINT CK_ItemTag_TenantId CHECK (TenantId > 0),
        CONSTRAINT CK_ItemTag_TagValueLength CHECK (DATALENGTH(TagValue) <= 8192),
        CONSTRAINT FK_ItemTag_VersionedObject FOREIGN KEY (TenantId, EhrId, ObjectUid)
            REFERENCES dbo.VersionedObject (TenantId, EhrId, ObjectUid),
        CONSTRAINT FK_ItemTag_ObjectVersion FOREIGN KEY (TenantId, EhrId, ObjectUid, TrunkVersion)
            REFERENCES dbo.ObjectVersion (TenantId, EhrId, ObjectUid, TrunkVersion)
    );

    CREATE INDEX IX_ItemTag_Target ON dbo.ItemTag (TenantId, EhrId, ObjectUid, TrunkVersion);
END;

-- This deploy and its backfill require quiesced old writers. The deployer applies this batch and the ledger
-- entry in one transaction. UTF-8 conversion alone would silently replace invalid UTF-16 (e.g. lone
-- surrogates); require an exact byte-for-byte, equal-length round trip before accepting its SHA-256.
-- Reconstitute the UTF-16 bytes before applying the UTF-8 collation: a direct column cast on SQL Server
-- 2022 can use the source column's legacy code page, even with an explicit COLLATE in the expression.
ALTER TABLE dbo.Template ADD Revision binary(32) NULL;
EXEC sys.sp_executesql N'
    UPDATE t
    SET Revision = CASE WHEN DATALENGTH(t.OptXml) = DATALENGTH(r.OptXml)
        AND raw.OptUtf16 = CONVERT(varbinary(max), r.OptXml)
        THEN HASHBYTES(''SHA2_256'', CONVERT(varbinary(max), u.OptUtf8)) END
    FROM dbo.Template AS t
    CROSS APPLY (VALUES (CONVERT(varbinary(max), t.OptXml))) AS raw(OptUtf16)
    CROSS APPLY (VALUES (CONVERT(varchar(max), CONVERT(nvarchar(max), raw.OptUtf16) COLLATE Latin1_General_100_BIN2_UTF8))) AS u(OptUtf8)
    CROSS APPLY (VALUES (CONVERT(nvarchar(max), u.OptUtf8))) AS r(OptXml);

    IF EXISTS (SELECT 1 FROM dbo.Template WHERE Revision IS NULL)
        THROW 51005, ''Template revision backfill found OPT text that does not round-trip as strict UTF-8.'', 1;

    ALTER TABLE dbo.Template ALTER COLUMN Revision binary(32) NOT NULL;
';

-- A historical template id may never have had a matching Template row. Only the version is the parent.
CREATE TABLE dbo.CompositionTemplateReference
(
    TenantId       int              NOT NULL,
    EhrId          uniqueidentifier NOT NULL,
    ObjectUid      uniqueidentifier NOT NULL,
    TrunkVersion   int              NOT NULL,
    TemplateId     nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
    TemplateIdHash AS CAST(HASHBYTES('SHA2_256', TemplateId) AS binary(32)) PERSISTED NOT NULL,
    CONSTRAINT PK_CompositionTemplateReference PRIMARY KEY CLUSTERED (TenantId, EhrId, ObjectUid, TrunkVersion),
    CONSTRAINT CK_CompositionTemplateReference_TenantId CHECK (TenantId > 0),
    CONSTRAINT FK_CompositionTemplateReference_ObjectVersion FOREIGN KEY (TenantId, EhrId, ObjectUid, TrunkVersion)
        REFERENCES dbo.ObjectVersion (TenantId, EhrId, ObjectUid, TrunkVersion)
);

-- OPENJSON's default value column is nvarchar(max). Type 1 is a JSON string; do not coerce numeric/boolean ids.
INSERT dbo.CompositionTemplateReference (TenantId, EhrId, ObjectUid, TrunkVersion, TemplateId)
SELECT v.TenantId, v.EhrId, v.ObjectUid, v.TrunkVersion, id.[value]
FROM dbo.ObjectVersion AS v
JOIN dbo.VersionedObject AS o ON (o.TenantId = v.TenantId AND o.EhrId = v.EhrId AND o.ObjectUid = v.ObjectUid)
CROSS APPLY OPENJSON(v.DataJson, '$.archetype_details.template_id') AS id
WHERE o.Kind = 1 AND v.DataJson IS NOT NULL AND id.[type] = 1
    AND id.[key] = N'value' AND DATALENGTH(id.[key]) = DATALENGTH(N'value');

CREATE NONCLUSTERED INDEX IX_CompositionTemplateReference_TemplateId
    ON dbo.CompositionTemplateReference (TenantId, TemplateIdHash);

-- Protection, unlike reference history, can only name a template currently stored in this tenant.
-- Owner ids are unbounded. Store exact UTF-16 code units; the tenant lock owns logical set uniqueness.
CREATE TABLE dbo.TemplateProtection
(
    TenantId      int           NOT NULL,
    TemplateKey   bigint        NOT NULL,
    ProtectionKey bigint        IDENTITY NOT NULL,
    OwnerId       varbinary(max) NOT NULL,
    OwnerIdHash   AS CAST(HASHBYTES('SHA2_256', OwnerId) AS binary(32)) PERSISTED NOT NULL,
    CONSTRAINT PK_TemplateProtection PRIMARY KEY CLUSTERED (TenantId, TemplateKey, ProtectionKey),
    CONSTRAINT CK_TemplateProtection_TenantId CHECK (TenantId > 0),
    CONSTRAINT FK_TemplateProtection_Template FOREIGN KEY (TenantId, TemplateKey)
        REFERENCES dbo.Template (TenantId, TemplateKey)
);

CREATE NONCLUSTERED INDEX IX_TemplateProtection_Owner
    ON dbo.TemplateProtection (TenantId, OwnerIdHash);

-- One database-wide lease. Clearing it on orderly shutdown never resets the fencing generation.
CREATE TABLE dbo.TemplateAuthorityLease
(
    LeaseId              tinyint          NOT NULL,
    OwnerId              uniqueidentifier NULL,
    Generation           bigint           NOT NULL,
    LeaseExpiresUtc      datetime2(7)      NULL,
    TakeoverNotBeforeUtc datetime2(7)      NULL,
    CONSTRAINT PK_TemplateAuthorityLease PRIMARY KEY (LeaseId),
    CONSTRAINT CK_TemplateAuthorityLease_Singleton CHECK (LeaseId = 1 AND Generation >= 0),
    CONSTRAINT CK_TemplateAuthorityLease_Ownership CHECK (
        (OwnerId IS NULL AND LeaseExpiresUtc IS NULL AND TakeoverNotBeforeUtc IS NULL)
        OR (OwnerId IS NOT NULL AND LeaseExpiresUtc IS NOT NULL AND TakeoverNotBeforeUtc IS NOT NULL
            AND TakeoverNotBeforeUtc > LeaseExpiresUtc))
);

INSERT dbo.TemplateAuthorityLease (LeaseId, Generation) VALUES (1, 0);
