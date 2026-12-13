-- One row per LOCATABLE node of a stored version's data, for AQL. Keyed by the version's structural
-- key plus Ordinal, the node's position in a pre-order walk with the root at 0.
--
--   * ParentOrdinal is the nearest LOCATABLE ancestor; NULL only for the root. Pre-order numbering
--     puts every parent before its children, so ParentOrdinal < Ordinal and the parent chain is
--     acyclic.
--   * AncestorPath lists the ordinals from the root to this node, inclusive, in hierarchyid
--     canonical text form, for example '/0/3/7/'. Descendants share its prefix.
--   * JsonFragment is the node serialised by the store.
--
-- Single batch: the deployer runs this script without GO splitting inside its transaction.

CREATE TABLE dbo.Node
(
    TenantId        int              NOT NULL,
    EhrId           uniqueidentifier NOT NULL,
    ObjectUid       uniqueidentifier NOT NULL,
    TrunkVersion    int              NOT NULL,
    Ordinal         int              NOT NULL,
    ParentOrdinal   int              NULL,
    AncestorPath    varchar(max)     COLLATE Latin1_General_100_BIN2 NOT NULL,
    ArchetypeNodeId nvarchar(max)    COLLATE Latin1_General_100_BIN2 NOT NULL,
    RmType          nvarchar(max)    COLLATE Latin1_General_100_BIN2 NOT NULL,
    ArchetypePath   nvarchar(max)    COLLATE Latin1_General_100_BIN2 NOT NULL,
    JsonFragment    nvarchar(max)    COLLATE Latin1_General_100_BIN2 NOT NULL,
    CONSTRAINT PK_Node PRIMARY KEY CLUSTERED (TenantId, EhrId, ObjectUid, TrunkVersion, Ordinal),
    CONSTRAINT CK_Node_TenantId CHECK (TenantId > 0),
    -- IS NOT NULL is explicit: a CHECK only rejects FALSE, and comparisons with NULL are UNKNOWN.
    CONSTRAINT CK_Node_Parent CHECK (
        (Ordinal = 0 AND ParentOrdinal IS NULL)
        OR (Ordinal > 0 AND ParentOrdinal IS NOT NULL AND ParentOrdinal >= 0 AND ParentOrdinal < Ordinal)),
    CONSTRAINT FK_Node_ObjectVersion FOREIGN KEY (TenantId, EhrId, ObjectUid, TrunkVersion)
        REFERENCES dbo.ObjectVersion (TenantId, EhrId, ObjectUid, TrunkVersion),
    CONSTRAINT FK_Node_Parent FOREIGN KEY (TenantId, EhrId, ObjectUid, TrunkVersion, ParentOrdinal)
        REFERENCES dbo.Node (TenantId, EhrId, ObjectUid, TrunkVersion, Ordinal)
);
