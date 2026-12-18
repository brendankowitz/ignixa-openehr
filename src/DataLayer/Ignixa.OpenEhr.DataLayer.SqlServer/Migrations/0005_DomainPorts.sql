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
