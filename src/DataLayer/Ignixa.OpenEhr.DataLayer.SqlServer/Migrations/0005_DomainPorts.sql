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
