-- What a numeric population count reads instead of the tenant's Nodes and EHR_STATUS documents.
--
--   * ObjectVersion.NumericFactsTrusted says whether a latest live version stops a count from facts:
--         0     it does. The version is a COMPOSITION whose facts are not known to be stored with the
--               shape a count assumes.
--         1     it does not. The writer proved it: the facts are stored (NumericFactsComplete = 1), the
--               root Node is a COMPOSITION, there is no COMPOSITION below it, and no space-padded
--               OBSERVATION (SQL equality ignores trailing spaces, the fact extractor does not). Or no
--               count reads the version: it is not a COMPOSITION, or it is a deletion.
--         NULL  it does not. The version is older than this migration, which found nothing against it.
--     IX_ObjectVersion_NumericFactsUntrusted finds the zeros. The query also tests the kind, because a
--     server of an earlier release leaves an EHR_STATUS at 0.
--   * The default is 0, so a version written without the column, as such a server does, stops counts
--     until it is checked. NumericFactsComplete cannot stand in: that server marks any shape complete.
--     The README has the statement that checks such versions afterwards.
--   * NULL is only what ADD leaves in the rows that exist, so that no edition of SQL Server rewrites
--     them. Nothing may write NULL: it would vouch for a version that nobody checked.
--   * Ehr.IsQueryable is 1 exactly when JSON_VALUE(DataJson, '$.is_queryable') = 'true' holds for the
--     EHR's latest EHR_STATUS, the test every other query makes on the document. A missing or odd
--     value is 0. TR_ObjectVersion_IsQueryable keeps it, in the transaction that stores the status
--     version, because only the database can cover a server of an earlier release. It is set-based
--     and returns at once when no inserted row is the latest version of an EHR's status.
--
-- The trigger does not see a bulk copy (unless it asks for triggers) or a direct UPDATE of a stored
-- EHR_STATUS. Nothing in the product does either; whoever does must set IsQueryable too.
--
-- Rows are checked and filled after migration 5's backfill when both run in one deployment. An
-- EHR_STATUS that is not valid JSON makes the migration fail and roll back, naming a row by its ids
-- only. The deployment's schema locks block every use of dbo.Ehr and dbo.ObjectVersion until it
-- commits, so no version can be written between a check or fill and the trigger.
--
-- Single batch: the deployer runs this script without GO splitting inside its transaction. A batch is
-- compiled before it adds a column, so statements that name a new one run through EXEC.

-- Ehr before ObjectVersion, the order in which a commit locks them.
ALTER TABLE dbo.Ehr ADD IsQueryable bit NOT NULL CONSTRAINT DF_Ehr_IsQueryable DEFAULT (0);

-- Nullable and without WITH VALUES: the rows that exist stay NULL and are not rewritten.
ALTER TABLE dbo.ObjectVersion ADD NumericFactsTrusted bit NULL
    CONSTRAINT DF_ObjectVersion_NumericFactsTrusted DEFAULT (0);

-- Two statements: with the tests joined by OR, SQL Server seeks the Nodes of one version after another.
EXEC (N'
UPDATE v SET NumericFactsTrusted = 0
FROM dbo.ObjectVersion AS v
JOIN dbo.VersionedObject AS o ON o.TenantId = v.TenantId AND o.EhrId = v.EhrId AND o.ObjectUid = v.ObjectUid
WHERE o.Kind = 1 AND v.DataJson IS NOT NULL AND v.NumericFactsComplete = 0;');

EXEC (N'
UPDATE v SET NumericFactsTrusted = 0
FROM dbo.ObjectVersion AS v
JOIN dbo.VersionedObject AS o ON o.TenantId = v.TenantId AND o.EhrId = v.EhrId AND o.ObjectUid = v.ObjectUid
WHERE o.Kind = 1 AND v.DataJson IS NOT NULL AND EXISTS (
    SELECT 1 FROM dbo.Node AS shape
    WHERE shape.TenantId = v.TenantId AND shape.EhrId = v.EhrId AND shape.ObjectUid = v.ObjectUid AND shape.TrunkVersion = v.TrunkVersion
        AND ((shape.Ordinal = 0 AND shape.RmType <> N''COMPOSITION'')
            OR (shape.Ordinal <> 0 AND shape.RmType = N''COMPOSITION'')
            OR (shape.RmType = N''OBSERVATION'' AND DATALENGTH(shape.RmType) <> DATALENGTH(N''OBSERVATION''))));');

EXEC (N'
CREATE NONCLUSTERED INDEX IX_ObjectVersion_NumericFactsUntrusted
    ON dbo.ObjectVersion (TenantId, EhrId, ObjectUid, TrunkVersion)
    WHERE IsLatest = 1 AND DataJson IS NOT NULL AND NumericFactsTrusted = 0;');

BEGIN TRY
    EXEC (N'
    UPDATE e SET IsQueryable = 1
    FROM dbo.Ehr AS e
    JOIN dbo.ObjectVersion AS s
        ON s.TenantId = e.TenantId AND s.EhrId = e.EhrId AND s.ObjectUid = e.EhrStatusUid AND s.IsLatest = 1
    WHERE JSON_VALUE(s.DataJson, ''$.is_queryable'') = ''true'';');
END TRY
BEGIN CATCH
    -- 13609: the text is not valid JSON. Its message quotes the document, so it is replaced.
    IF ERROR_NUMBER() <> 13609
        THROW;

    -- ISJSON is stricter than JSON_VALUE, so the row it finds first need not be the one that failed.
    DECLARE @invalidStatus nvarchar(1000);
    SELECT TOP (1) @invalidStatus = CONCAT(
        N'Migration 9 cannot read is_queryable. EHR_STATUS documents that are not valid JSON: ', COUNT(*) OVER (),
        N'. The first is tenant ', s.TenantId, N', EHR ', s.EhrId, N', object ', s.ObjectUid, N', version ', s.TrunkVersion,
        N'; if there are more, any of them may be the one that stopped the migration.')
    FROM dbo.Ehr AS e
    JOIN dbo.ObjectVersion AS s
        ON s.TenantId = e.TenantId AND s.EhrId = e.EhrId AND s.ObjectUid = e.EhrStatusUid AND s.IsLatest = 1
    WHERE ISJSON(s.DataJson) = 0
    ORDER BY s.TenantId, s.EhrId;
    SET @invalidStatus = ISNULL(@invalidStatus, N'Migration 9 cannot read is_queryable: an EHR_STATUS is not valid JSON.');
    THROW 50103, @invalidStatus, 1;
END CATCH;

EXEC (N'
CREATE TRIGGER dbo.TR_ObjectVersion_IsQueryable ON dbo.ObjectVersion AFTER INSERT AS
BEGIN
    SET NOCOUNT ON;

    IF NOT EXISTS (
        SELECT 1 FROM inserted AS s
        JOIN dbo.Ehr AS e ON e.TenantId = s.TenantId AND e.EhrId = s.EhrId AND e.EhrStatusUid = s.ObjectUid
        WHERE s.IsLatest = 1)
        RETURN;

    UPDATE e SET IsQueryable = CASE WHEN JSON_VALUE(s.DataJson, ''$.is_queryable'') = ''true'' THEN 1 ELSE 0 END
    FROM dbo.Ehr AS e
    JOIN inserted AS s ON s.TenantId = e.TenantId AND s.EhrId = e.EhrId AND s.ObjectUid = e.EhrStatusUid
    WHERE s.IsLatest = 1;
END;');
