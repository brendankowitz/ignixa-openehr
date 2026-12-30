DECLARE @snapshot bit = CASE WHEN EXISTS (
    SELECT 1 FROM sys.databases AS db
    WHERE db.name = DB_NAME() AND db.is_read_committed_snapshot_on = 1
      AND EXISTS (SELECT 1 FROM sys.dm_exec_sessions AS session
                  WHERE session.session_id = @@SPID AND session.transaction_isolation_level = 2)) THEN 1 ELSE 0 END;
DECLARE @count bigint;
WITH paths AS (
    SELECT p.PathId FROM dbo.NumericPath AS p
    WHERE p.TenantId = @tenantId AND p.PathHash = HASHBYTES('SHA2_256', @numericPath)
        AND p.Path COLLATE Latin1_General_100_BIN2 = @numericPath AND DATALENGTH(p.Path) = DATALENGTH(@numericPath)
)
SELECT @count = CASE WHEN @snapshot = 1
  AND NOT EXISTS (
    SELECT 1 FROM dbo.ObjectVersion AS v
    JOIN dbo.VersionedObject AS vo ON vo.TenantId = @tenantId AND vo.EhrId = v.EhrId AND vo.ObjectUid = v.ObjectUid
    WHERE v.TenantId = @tenantId AND v.IsLatest = 1 AND v.DataJson IS NOT NULL AND v.NumericFactsComplete = 0 AND vo.Kind = 1)
  AND NOT EXISTS (
    SELECT 1 FROM dbo.NumericFact AS m JOIN paths AS p ON p.PathId = m.PathId
    WHERE m.TenantId = @tenantId AND m.ExactValue IS NULL)
THEN (
    SELECT COALESCE(SUM(counted.Anchors), 0) FROM (
        SELECT hits.EhrId, COUNT_BIG(*) AS Anchors FROM (
        SELECT DISTINCT f.TenantId, f.EhrId, f.ObjectUid, f.TrunkVersion, f.AnchorOrdinal
        FROM dbo.NumericFact AS f
        WHERE f.TenantId = @tenantId AND f.PathId = (SELECT p.PathId FROM paths AS p) AND f.ExactValue {comparison}
    ) AS hits
    INNER HASH JOIN dbo.ObjectVersion AS live ON live.TenantId = @tenantId AND live.EhrId = hits.EhrId AND live.ObjectUid = hits.ObjectUid
        AND live.TrunkVersion = hits.TrunkVersion AND live.IsLatest = 1 AND live.DataJson IS NOT NULL
        GROUP BY hits.EhrId
    ) AS counted
    JOIN dbo.Ehr AS e1 ON e1.TenantId = @tenantId AND e1.EhrId = counted.EhrId AND e1.IsQueryable = 1
) END;
IF @count IS NOT NULL SELECT @count ELSE {json};
