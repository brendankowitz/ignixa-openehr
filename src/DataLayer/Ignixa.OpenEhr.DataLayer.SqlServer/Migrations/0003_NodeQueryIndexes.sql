-- Index for the AQL compiler's parent-to-child step. A chain step filters dbo.Node by the version's
-- structural key (TenantId, EhrId, ObjectUid, TrunkVersion), then ParentOrdinal = <parent>.Ordinal, then
-- ArchetypePath; this index serves the first four equalities plus ParentOrdinal. The clustered key adds
-- Ordinal, so a child lookup does not touch the whole version's rows.
--
-- This is the only index added. The other columns the compiler compares (RmType, ArchetypeNodeId,
-- ArchetypePath, AncestorPath) are nvarchar(max) or varchar(max), which SQL Server cannot use as index keys,
-- and AncestorPath is matched by a LIKE prefix over the ancestor's own value, which no index on these
-- columns can serve. Indexing them needs a column or format change, a contract change for the node index.
--
-- Index only: no row is rewritten, so existing nodes need no rebuild. Single batch: the deployer runs this
-- script without GO splitting inside its transaction.

CREATE NONCLUSTERED INDEX IX_Node_Parent
    ON dbo.Node (TenantId, EhrId, ObjectUid, TrunkVersion, ParentOrdinal);
