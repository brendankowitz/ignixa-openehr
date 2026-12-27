-- The DIRECTORY of an EHR is a versioned object of kind 3 (FOLDER), next to 1 (COMPOSITION) and 2 (EHR_STATUS). Its
-- versions, contribution entries and audits use the tables every kind uses; a FOLDER has no AQL node rows.
ALTER TABLE dbo.VersionedObject DROP CONSTRAINT CK_VersionedObject_Kind;
ALTER TABLE dbo.VersionedObject ADD CONSTRAINT CK_VersionedObject_Kind CHECK (Kind IN (1, 2, 3));

-- The object row is the EHR's link to its directory, so there is no second record to keep in step. A logical delete
-- appends a version and keeps the row: the EHR stays linked, and only the same object can be restored. The store
-- answers a second directory from its own check under the tenant lock; this index is the guard behind it. ObjectUid is
-- part of the clustered key, so the index covers the lookup.
CREATE UNIQUE NONCLUSTERED INDEX UX_VersionedObject_Directory
    ON dbo.VersionedObject (TenantId, EhrId)
    WHERE Kind = 3;
