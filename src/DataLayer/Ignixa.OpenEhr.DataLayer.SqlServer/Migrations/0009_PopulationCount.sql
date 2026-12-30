-- What a numeric population count reads instead of the tenant's Nodes and EHR_STATUS documents.
--
--   * ObjectVersion.NumericFactsTrusted is 1 only for a version whose facts are stored
--     (NumericFactsComplete = 1) and whose Nodes have the shape a count from facts assumes: a root
--     that is a COMPOSITION, no COMPOSITION below it, and no space-padded OBSERVATION (SQL equality
--     ignores trailing spaces, the fact extractor does not). The query must not use the facts while a
--     latest live COMPOSITION version of the tenant is untrusted;
--     IX_ObjectVersion_NumericFactsUntrusted finds those. NumericFactsComplete keeps its meaning
--     (the facts were stored, whatever the shape).
--   * It is a separate column that defaults to 0 because a server of an earlier release can run on
--     this schema. That server marks a version of any shape complete, so NumericFactsComplete cannot
--     vouch for the shape. What it writes stays untrusted, and the query then reads the JSON. The
--     README has the statement that trusts such versions afterwards.
--   * Ehr.IsQueryable is 1 exactly when JSON_VALUE(DataJson, '$.is_queryable') = 'true' holds for the
--     EHR's latest EHR_STATUS, the test every other query makes on the document. A missing or odd
--     value is 0. TR_ObjectVersion_IsQueryable keeps it, in the transaction that stores the status
--     version, because only the database can cover a server of an earlier release. It is set-based
--     and returns at once when no inserted row is the latest version of an EHR's status.
--
-- The trigger does not see a bulk copy (unless it asks for triggers) or a direct UPDATE of a stored
-- EHR_STATUS. Nothing in the product does either; whoever does must set IsQueryable too.
--
-- Rows are filled from positive evidence, after migration 5's backfill when both run in one
-- deployment. An EHR_STATUS that is not valid JSON makes the migration fail and roll back, naming the
-- row by its ids only. The deployment's schema locks block every use of dbo.Ehr and dbo.ObjectVersion
-- until it commits, so no version can be written between the fill and the trigger.
--
-- Single batch: the deployer runs this script without GO splitting inside its transaction. A batch is
-- compiled before it adds a column, so statements that name a new one run through EXEC.

-- Ehr before ObjectVersion, the order in which a commit locks them.
ALTER TABLE dbo.Ehr ADD IsQueryable bit NOT NULL CONSTRAINT DF_Ehr_IsQueryable DEFAULT (0);

-- Added as 1 and then cleared, so that only the few versions that are not trusted are rewritten. No
-- other session can insert while the default is 1.
ALTER TABLE dbo.ObjectVersion ADD NumericFactsTrusted bit NOT NULL
    CONSTRAINT DF_ObjectVersion_NumericFactsTrusted DEFAULT (1);

EXEC (N'
UPDATE v SET NumericFactsTrusted = 0
FROM dbo.ObjectVersion AS v
WHERE v.NumericFactsComplete = 0 OR EXISTS (
    SELECT 1 FROM dbo.Node AS shape
    WHERE shape.TenantId = v.TenantId AND shape.EhrId = v.EhrId AND shape.ObjectUid = v.ObjectUid AND shape.TrunkVersion = v.TrunkVersion
        AND ((shape.Ordinal = 0 AND shape.RmType <> N''COMPOSITION'')
            OR (shape.Ordinal <> 0 AND shape.RmType = N''COMPOSITION'')
            OR (shape.RmType = N''OBSERVATION'' AND DATALENGTH(shape.RmType) <> DATALENGTH(N''OBSERVATION''))));');

ALTER TABLE dbo.ObjectVersion DROP CONSTRAINT DF_ObjectVersion_NumericFactsTrusted;
ALTER TABLE dbo.ObjectVersion ADD CONSTRAINT DF_ObjectVersion_NumericFactsTrusted DEFAULT (0) FOR NumericFactsTrusted;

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

    DECLARE @invalidStatus nvarchar(400);
    SELECT TOP (1) @invalidStatus = CONCAT(
        N'Migration 9 cannot read is_queryable: an EHR_STATUS is not valid JSON. Tenant ', s.TenantId,
        N', EHR ', s.EhrId, N', object ', s.ObjectUid, N', version ', s.TrunkVersion, N'.')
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
