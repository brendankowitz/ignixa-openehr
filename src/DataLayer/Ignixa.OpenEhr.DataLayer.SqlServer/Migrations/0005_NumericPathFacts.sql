-- Exact numeric occurrence facts, for AQL numeric predicates rooted at an OBSERVATION.
--
--   * NumericPath is a per-tenant dictionary of anchor-relative paths, each the JSON text
--     ["OBSERVATION","<archetype id>",[<named node steps>],[<attribute tail>]] written by
--     SqlNumericPathIndex.EncodePath. A path is identified only by exact binary equality of Path
--     (with equal DATALENGTH, as BIN2 equality ignores trailing spaces); PathHash only narrows the
--     lookup and is not trusted, so IX_NumericPath_Hash is not unique. Each tenant's writers hold
--     the tenant's exclusive contribution applock and read the dictionary under UPDLOCK, HOLDLOCK,
--     so one exact path gets one row.
--   * NumericFact is one JSON number in a stored live version: the OBSERVATION anchor Node, the
--     nearest LOCATABLE Node owning the number, the path between them, and the exact decimal
--     value. ExactValue is NULL when the number has no exact decimal(38, 18) value (exponent,
--     out of range, or a nonzero digit past the 18th fractional one); the query must then fall
--     back to the JSON, which raises, rather than treat the fact as absent.
--   * Facts are written with the version's Node rows in the contribution transaction; a logical
--     deletion stores no data, so it has no facts, and a superseded version keeps its own.
--     A physical deletion must delete a version's facts before its Nodes.
--   * No backfill: versions stored before this migration have Node rows but no facts, so the
--     query must not use the facts for them until they are backfilled.
--
-- IX_ObjectVersion_LatestLive finds the latest live versions of a scope for the fact join.
--
-- Single batch: the deployer runs this script without GO splitting inside its transaction.

CREATE TABLE dbo.NumericPath
(
    TenantId int           NOT NULL,
    PathId   int           IDENTITY(1, 1) NOT NULL,
    Path     nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
    PathHash binary(32)    NOT NULL,
    CONSTRAINT PK_NumericPath PRIMARY KEY CLUSTERED (TenantId, PathId),
    CONSTRAINT CK_NumericPath_TenantId CHECK (TenantId > 0)
);

CREATE NONCLUSTERED INDEX IX_NumericPath_Hash ON dbo.NumericPath (TenantId, PathHash);

CREATE TABLE dbo.NumericFact
(
    TenantId      int              NOT NULL,
    EhrId         uniqueidentifier NOT NULL,
    ObjectUid     uniqueidentifier NOT NULL,
    TrunkVersion  int              NOT NULL,
    AnchorOrdinal int              NOT NULL,
    LeafOrdinal   int              NOT NULL,
    PathId        int              NOT NULL,
    ExactValue    decimal(38, 18)  NULL,
    CONSTRAINT PK_NumericFact PRIMARY KEY CLUSTERED (TenantId, EhrId, ObjectUid, TrunkVersion, AnchorOrdinal, LeafOrdinal, PathId),
    CONSTRAINT CK_NumericFact_TenantId CHECK (TenantId > 0),
    CONSTRAINT FK_NumericFact_Anchor FOREIGN KEY (TenantId, EhrId, ObjectUid, TrunkVersion, AnchorOrdinal)
        REFERENCES dbo.Node (TenantId, EhrId, ObjectUid, TrunkVersion, Ordinal),
    CONSTRAINT FK_NumericFact_Leaf FOREIGN KEY (TenantId, EhrId, ObjectUid, TrunkVersion, LeafOrdinal)
        REFERENCES dbo.Node (TenantId, EhrId, ObjectUid, TrunkVersion, Ordinal),
    CONSTRAINT FK_NumericFact_Path FOREIGN KEY (TenantId, PathId)
        REFERENCES dbo.NumericPath (TenantId, PathId)
);

CREATE NONCLUSTERED INDEX IX_NumericFact_PathValue ON dbo.NumericFact (TenantId, PathId, ExactValue);

CREATE NONCLUSTERED INDEX IX_ObjectVersion_LatestLive ON dbo.ObjectVersion (TenantId, EhrId, ObjectUid, TrunkVersion)
    WHERE IsLatest = 1 AND DataJson IS NOT NULL;
