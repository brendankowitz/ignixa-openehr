// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// The T-SQL of the benchmark loader and its independent checks. A batch is a slice of compositions
/// <c>[@fromN, @toN)</c>; every statement inserts set-based, with the rows in clustered-key order.
/// </summary>
/// <remarks>
/// <para>
/// Every row is a copy of a real one: <c>AqlBenchmarkDataset</c> commits one blood pressure composition and one EHR
/// through <see cref="SqlServerOpenEhrStore"/> into a scratch database, so the JSON and the <c>dbo.Node</c> rows have
/// exactly the shape the store writes. Sentinel values in that template (a uid, two times and four magnitudes) are then
/// replaced per composition with <c>REPLACE</c> in the version's DataJson and in every node's JsonFragment.
/// </para>
/// <para>
/// Keys are deterministic guids whose last six bytes hold a counter, which uniqueidentifier compares first, so rows
/// arrive in key order. Bytes 8-9 name the kind: 1 EHR, 2 EHR_STATUS, 3 composition, 4 composition contribution,
/// 5 EHR_STATUS contribution. Counter: the EHR number for kinds 1, 2 and 5, the composition number otherwise.
/// </para>
/// </remarks>
internal static class AqlBenchmarkSql
{
    public const string SetRecoverySimple = "ALTER DATABASE CURRENT SET RECOVERY SIMPLE;";

    public const string LogSize = "SELECT SUM(CONVERT(bigint, size)) * 8192 FROM sys.database_files WHERE type = 1;";

    public const string LogWritten = """
        SELECT SUM(io.num_of_bytes_written)
        FROM sys.dm_io_virtual_file_stats(DB_ID(), NULL) io
        JOIN sys.database_files f ON f.file_id = io.file_id WHERE f.type = 1;
        """;

    public const string CommitCounts = """
        SELECT v.NumericFactsComplete,
            (SELECT COUNT(*) FROM dbo.Node n WHERE n.TenantId = v.TenantId AND n.EhrId = v.EhrId
                AND n.ObjectUid = v.ObjectUid AND n.TrunkVersion = v.TrunkVersion),
            (SELECT COUNT(*) FROM dbo.NumericFact f WHERE f.TenantId = v.TenantId AND f.EhrId = v.EhrId
                AND f.ObjectUid = v.ObjectUid AND f.TrunkVersion = v.TrunkVersion),
            (SELECT COUNT(*) FROM dbo.NumericFact f WHERE f.TenantId = v.TenantId AND f.EhrId = v.EhrId
                AND f.ObjectUid = v.ObjectUid AND f.TrunkVersion = v.TrunkVersion AND f.ExactValue IS NULL)
        FROM dbo.ObjectVersion v WHERE v.TenantId = @tenantId AND v.EhrId = @ehr AND v.ObjectUid = @uid AND v.TrunkVersion = 1;
        """;

    public const string TemplateFacts = """
        SELECT (
            SELECT f.AnchorOrdinal, f.LeafOrdinal, p.Path, n.ArchetypePath, f.ExactValue
            FROM dbo.NumericFact f
            JOIN dbo.NumericPath p ON p.TenantId = f.TenantId AND p.PathId = f.PathId
            JOIN dbo.Node n ON n.TenantId = f.TenantId AND n.EhrId = f.EhrId AND n.ObjectUid = f.ObjectUid
                AND n.TrunkVersion = f.TrunkVersion AND n.Ordinal = f.LeafOrdinal
            WHERE f.TenantId = @tenantId AND f.ObjectUid = @compositionUid
            FOR JSON PATH);
        """;

    // Resolve the four leaf identities against THIS dictionary. Four matches per composition and the
    // fact PK imply set equality: no missing or additional occurrence can hide behind a matching sum.
    public const string FactReference = """
        DECLARE @expected TABLE (LeafOrdinal int PRIMARY KEY, AnchorOrdinal int, PathId int, ArchetypePath nvarchar(max));
        INSERT @expected
        SELECT t.LeafOrdinal, t.AnchorOrdinal, p.PathId, t.ArchetypePath
        FROM OPENJSON(@templateFacts) WITH (LeafOrdinal int, AnchorOrdinal int, Path nvarchar(max), ArchetypePath nvarchar(max)) t
        JOIN dbo.NumericPath p ON p.TenantId = @tenantId AND p.PathHash = HASHBYTES('SHA2_256', t.Path)
            AND p.Path = t.Path COLLATE Latin1_General_100_BIN2 AND DATALENGTH(p.Path) = DATALENGTH(t.Path);
        IF @@ROWCOUNT <> 4 THROW 50001, N'Expected four resolved magnitude paths', 1;

        SELECT
            (SELECT COUNT_BIG(*) FROM dbo.ObjectVersion v JOIN dbo.VersionedObject o
             ON o.TenantId = v.TenantId AND o.EhrId = v.EhrId AND o.ObjectUid = v.ObjectUid
             WHERE v.TenantId = @tenantId AND v.IsLatest = 1 AND v.DataJson IS NOT NULL AND o.Kind = 1 AND v.NumericFactsComplete = 1),
            (SELECT COUNT_BIG(*) FROM dbo.NumericFact WHERE TenantId = @tenantId),
            (SELECT COUNT_BIG(*) FROM dbo.NumericFact WHERE TenantId = @tenantId AND ExactValue IS NULL),
            SUM(g.Matches), SUM(g.Systolic), SUM(g.Hits), COUNT_BIG(CASE WHEN g.Hits > 0 THEN 1 END)
        FROM (
            SELECT COUNT_BIG(*) AS Matches,
                COUNT_BIG(CASE WHEN n.ArchetypePath = @systolicPath THEN 1 END) AS Systolic,
                COUNT_BIG(CASE WHEN n.ArchetypePath = @systolicPath AND f.ExactValue >= @threshold THEN 1 END) AS Hits
            FROM dbo.NumericFact f
            JOIN @expected t ON f.AnchorOrdinal = t.AnchorOrdinal AND f.LeafOrdinal = t.LeafOrdinal AND f.PathId = t.PathId
            JOIN dbo.Node n ON n.TenantId = f.TenantId AND n.EhrId = f.EhrId AND n.ObjectUid = f.ObjectUid
                AND n.TrunkVersion = f.TrunkVersion AND n.Ordinal = f.LeafOrdinal
            WHERE f.TenantId = @tenantId AND f.TrunkVersion = 1
                AND n.ArchetypePath = t.ArchetypePath COLLATE Latin1_General_100_BIN2
                AND DATALENGTH(n.ArchetypePath) = DATALENGTH(t.ArchetypePath)
                AND CONVERT(decimal(38,18), JSON_VALUE(n.JsonFragment, '$.value.magnitude')) = f.ExactValue
            GROUP BY f.EhrId, f.ObjectUid, f.TrunkVersion, f.AnchorOrdinal
        ) g;
        """;

    /// <summary>
    /// Creates the session-scoped temp tables. It takes no parameters, so it runs as a plain batch: a parameterised command
    /// runs under <c>sp_executesql</c>, which would drop the tables when it returns. The loader keeps one connection.
    /// </summary>
    public const string CreateTemporaryTables = """
        CREATE TABLE #Template
        (
            SystemId                         nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
            CompositionUidText               nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
            CompositionVersionUid            nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
            CompositionAuditJson             nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
            CompositionLifecycle             nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
            CompositionDataJson              nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
            CompositionContributionAuditJson nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
            StatusUidText                    nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
            StatusVersionUid                 nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
            StatusAuditJson                  nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
            StatusLifecycle                  nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
            StatusDataJson                   nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
            StatusContributionAuditJson      nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL
        );

        CREATE TABLE #NodeTemplate
        (
            Ordinal         int           NOT NULL PRIMARY KEY,
            ParentOrdinal   int           NULL,
            AncestorPath    varchar(max)  COLLATE Latin1_General_100_BIN2 NOT NULL,
            ArchetypeNodeId nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
            RmType          nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
            ArchetypePath   nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
            JsonFragment    nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL
        );

        CREATE TABLE #FactTemplate
        (
            AnchorOrdinal int            NOT NULL,
            LeafOrdinal   int            NOT NULL PRIMARY KEY,
            Path          nvarchar(max)  COLLATE Latin1_General_100_BIN2 NOT NULL,
            ExactValue    decimal(38,18) NOT NULL,
            PathId        int            NULL
        );

        CREATE TABLE #Batch
        (
            N                         bigint           NOT NULL PRIMARY KEY,
            EhrN                      bigint           NOT NULL,
            Pos                       int              NOT NULL,
            EhrId                     uniqueidentifier NOT NULL,
            StatusUid                 uniqueidentifier NOT NULL,
            CompositionUid            uniqueidentifier NOT NULL,
            CompositionContributionUid uniqueidentifier NOT NULL,
            StatusContributionUid     uniqueidentifier NOT NULL,
            CompositionUidText        nvarchar(36)     COLLATE Latin1_General_100_BIN2 NOT NULL,
            StatusUidText             nvarchar(36)     COLLATE Latin1_General_100_BIN2 NOT NULL,
            T1                        nvarchar(20)     COLLATE Latin1_General_100_BIN2 NOT NULL,
            T2                        nvarchar(20)     COLLATE Latin1_General_100_BIN2 NOT NULL,
            S1                        int              NOT NULL,
            D1                        int              NOT NULL,
            S2                        int              NOT NULL,
            D2                        int              NOT NULL
        );
        """;

    /// <summary>Fills the template tables from the template parameters; run after <see cref="CreateTemporaryTables"/>.</summary>
    public const string LoadTemplate = """
        INSERT INTO #Template
        VALUES (
            @systemId,
            @compositionUidText, @compositionVersionUid, @compositionAuditJson, @compositionLifecycle, @compositionDataJson, @compositionContributionAuditJson,
            @statusUidText, @statusVersionUid, @statusAuditJson, @statusLifecycle, @statusDataJson, @statusContributionAuditJson);

        INSERT INTO #NodeTemplate (Ordinal, ParentOrdinal, AncestorPath, ArchetypeNodeId, RmType, ArchetypePath, JsonFragment)
        SELECT Ordinal, ParentOrdinal, AncestorPath, ArchetypeNodeId, RmType, ArchetypePath, JsonFragment
        FROM OPENJSON(@nodes)
        WITH (
            Ordinal         int           '$.Ordinal',
            ParentOrdinal   int           '$.ParentOrdinal',
            AncestorPath    varchar(max)  '$.AncestorPath',
            ArchetypeNodeId nvarchar(max) '$.ArchetypeNodeId',
            RmType          nvarchar(max) '$.RmType',
            ArchetypePath   nvarchar(max) '$.ArchetypePath',
            JsonFragment    nvarchar(max) '$.JsonFragment');
        """;

    /// <summary>
    /// Inserts compositions <c>[@fromN, @toN)</c>, which must start and end on an EHR boundary (a multiple of 10), with
    /// their EHRs, EHR_STATUS versions, contributions and nodes. The formulas repeat <c>AqlBenchmarkModel</c>.
    /// </summary>
    public static readonly string InsertBatch = BuildInsertBatch(currentSchema: false);

    /// <summary>The progress row of a resumable current-schema load: the first composition not yet loaded, and the load time so far.</summary>
    public const string PrepareCurrentLoad = """
        IF OBJECT_ID(N'dbo.BenchmarkLoad', N'U') IS NULL
            CREATE TABLE dbo.BenchmarkLoad (Id tinyint NOT NULL PRIMARY KEY CHECK (Id = 1), NextN bigint NOT NULL, ElapsedMs bigint NOT NULL);
        -- Apart from the table, so a load that was interrupted between the two statements still resumes.
        IF NOT EXISTS (SELECT 1 FROM dbo.BenchmarkLoad)
            INSERT dbo.BenchmarkLoad VALUES (1, 0, 0);
        """;

    public const string LoadProgress = "SELECT NextN, ElapsedMs FROM dbo.BenchmarkLoad;";

    /// <summary>
    /// Registers the template's numeric paths in this database's dictionary, as the store does on a first commit, and resolves
    /// each template fact to its path id. The sentinel magnitude of a fact says which per-composition value replaces it.
    /// </summary>
    public const string LoadFactTemplate = """
        INSERT #FactTemplate (AnchorOrdinal, LeafOrdinal, Path, ExactValue)
        SELECT AnchorOrdinal, LeafOrdinal, Path, ExactValue
        FROM OPENJSON(@templateFacts) WITH (AnchorOrdinal int, LeafOrdinal int, Path nvarchar(max), ExactValue decimal(38, 18));

        INSERT dbo.NumericPath (TenantId, Path, PathHash)
        SELECT DISTINCT @tenantId, t.Path, HASHBYTES('SHA2_256', t.Path) FROM #FactTemplate AS t
        WHERE NOT EXISTS (
            SELECT 1 FROM dbo.NumericPath AS p
            WHERE p.TenantId = @tenantId AND p.PathHash = HASHBYTES('SHA2_256', t.Path) AND p.Path = t.Path AND DATALENGTH(p.Path) = DATALENGTH(t.Path));

        UPDATE t SET PathId = p.PathId
        FROM #FactTemplate AS t
        JOIN dbo.NumericPath AS p ON p.TenantId = @tenantId AND p.PathHash = HASHBYTES('SHA2_256', t.Path)
            AND p.Path = t.Path AND DATALENGTH(p.Path) = DATALENGTH(t.Path);
        IF (SELECT COUNT(PathId) FROM #FactTemplate) <> 4 THROW 50003, N'Expected four template facts with resolved paths', 1;
        """;

    /// <summary>
    /// <see cref="InsertBatch"/> for the current schema, with the facts, coverage and template references the store writes.
    /// The batch and its progress commit together, so an interrupted load resumes at the first missing batch.
    /// </summary>
    public static readonly string InsertCurrentBatch = $$"""
        SET XACT_ABORT ON;
        DECLARE @started datetime2(7) = SYSUTCDATETIME();
        BEGIN TRANSACTION;
        UPDATE dbo.BenchmarkLoad SET NextN = @toN WHERE NextN = @fromN;
        IF @@ROWCOUNT <> 1 THROW 50004, N'The load progress does not match this batch', 1;

        {{BuildInsertBatch(currentSchema: true)}}

        INSERT INTO dbo.CompositionTemplateReference (TenantId, EhrId, ObjectUid, TrunkVersion, TemplateId)
        SELECT @tenantId, b.EhrId, b.CompositionUid, 1, JSON_VALUE(tp.CompositionDataJson, 'strict $.archetype_details.template_id.value')
        FROM #Batch AS b CROSS JOIN #Template AS tp
        ORDER BY b.EhrId, b.CompositionUid;

        INSERT INTO dbo.NumericFact (TenantId, EhrId, ObjectUid, TrunkVersion, AnchorOrdinal, LeafOrdinal, PathId, ExactValue)
        SELECT @tenantId, b.EhrId, b.CompositionUid, 1, f.AnchorOrdinal, f.LeafOrdinal, f.PathId,
            CASE f.ExactValue
                WHEN CAST(@sentinelSystolic1 AS decimal(38, 18)) THEN b.S1
                WHEN CAST(@sentinelDiastolic1 AS decimal(38, 18)) THEN b.D1
                WHEN CAST(@sentinelSystolic2 AS decimal(38, 18)) THEN b.S2
                WHEN CAST(@sentinelDiastolic2 AS decimal(38, 18)) THEN b.D2 END
        FROM #Batch AS b CROSS JOIN #FactTemplate AS f
        ORDER BY b.EhrId, b.CompositionUid, f.AnchorOrdinal, f.LeafOrdinal, f.PathId;

        UPDATE dbo.BenchmarkLoad SET ElapsedMs += DATEDIFF_BIG(millisecond, @started, SYSUTCDATETIME());
        COMMIT TRANSACTION;
        """;

    private static string BuildInsertBatch(bool currentSchema) => $$"""
        TRUNCATE TABLE #Batch;

        INSERT INTO #Batch
            (N, EhrN, Pos, EhrId, StatusUid, CompositionUid, CompositionContributionUid, StatusContributionUid,
             CompositionUidText, StatusUidText, T1, T2, S1, D1, S2, D2)
        SELECT
            n.N, e.EhrN, e.Pos, g.EhrId, g.StatusUid, g.CompositionUid, g.CompositionContributionUid, g.StatusContributionUid,
            LOWER(CONVERT(nvarchar(36), g.CompositionUid)), LOWER(CONVERT(nvarchar(36), g.StatusUid)),
            CONVERT(nvarchar(19), t.T1At, 126) + N'Z', CONVERT(nvarchar(19), DATEADD(second, 300, t.T1At), 126) + N'Z',
            90 + CAST(n.N * 5 % 91 AS int), 60 + CAST(n.N * 3 % 41 AS int),
            90 + CAST((n.N * 11 + 17) % 91 AS int), 60 + CAST((n.N * 7 + 5) % 41 AS int)
        FROM (
            SELECT TOP (CAST(@toN - @fromN AS int)) @fromN + ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) - 1 AS N
            FROM sys.all_columns AS a CROSS JOIN sys.all_columns AS b) AS n
        CROSS APPLY (SELECT n.N / 10 AS EhrN, CAST(n.N % 10 AS int) AS Pos) AS e
        CROSS APPLY (SELECT
            CONVERT(uniqueidentifier, 0x00000000000000000001 + SUBSTRING(CONVERT(binary(8), e.EhrN), 3, 6)) AS EhrId,
            CONVERT(uniqueidentifier, 0x00000000000000000002 + SUBSTRING(CONVERT(binary(8), e.EhrN), 3, 6)) AS StatusUid,
            CONVERT(uniqueidentifier, 0x00000000000000000003 + SUBSTRING(CONVERT(binary(8), n.N), 3, 6)) AS CompositionUid,
            CONVERT(uniqueidentifier, 0x00000000000000000004 + SUBSTRING(CONVERT(binary(8), n.N), 3, 6)) AS CompositionContributionUid,
            CONVERT(uniqueidentifier, 0x00000000000000000005 + SUBSTRING(CONVERT(binary(8), e.EhrN), 3, 6)) AS StatusContributionUid) AS g
        CROSS APPLY (SELECT DATEADD(second, e.Pos * 86400 + CAST(e.EhrN % 1440 AS int) * 60, CAST('20260101' AS datetime2(0))) AS T1At) AS t;

        INSERT INTO dbo.Ehr (TenantId, EhrId, SystemId, TimeCreated, EhrStatusUid)
        SELECT @tenantId, b.EhrId, tp.SystemId, @baseTime, b.StatusUid
        FROM #Batch AS b CROSS JOIN #Template AS tp
        WHERE b.Pos = 0
        ORDER BY b.EhrId;

        INSERT INTO dbo.VersionedObject (TenantId, EhrId, ObjectUid, Kind, TimeCreated)
        SELECT @tenantId, v.EhrId, v.ObjectUid, v.Kind, @baseTime
        FROM (
            SELECT b.EhrId, b.StatusUid AS ObjectUid, CAST(2 AS tinyint) AS Kind FROM #Batch AS b WHERE b.Pos = 0
            UNION ALL
            SELECT b.EhrId, b.CompositionUid, CAST(1 AS tinyint) FROM #Batch AS b) AS v
        ORDER BY v.EhrId, v.ObjectUid;

        INSERT INTO dbo.Contribution (TenantId, EhrId, ContributionUid, AuditJson, TimeCommitted)
        SELECT @tenantId, c.EhrId, c.ContributionUid, c.AuditJson, @baseTime
        FROM (
            SELECT b.EhrId, b.StatusContributionUid AS ContributionUid, tp.StatusContributionAuditJson AS AuditJson
            FROM #Batch AS b CROSS JOIN #Template AS tp WHERE b.Pos = 0
            UNION ALL
            SELECT b.EhrId, b.CompositionContributionUid, tp.CompositionContributionAuditJson
            FROM #Batch AS b CROSS JOIN #Template AS tp) AS c
        ORDER BY c.EhrId, c.ContributionUid;

        INSERT INTO dbo.ObjectVersion
            (TenantId, EhrId, ObjectUid, TrunkVersion, VersionUid, PrecedingVersionUid, ContributionUid, ContributionOrdinal,
             AuditJson, LifecycleState, TimeCommitted, DataJson, IsLatest{{(currentSchema ? ", NumericFactsComplete, NumericFactsTrusted" : string.Empty)}})
        SELECT @tenantId, v.EhrId, v.ObjectUid, 1, v.VersionUid, NULL, v.ContributionUid, 0,
               v.AuditJson, v.LifecycleState, @baseTime, v.DataJson, 1{{(currentSchema ? ", v.IsComposition, 1" : string.Empty)}}
        FROM (
            SELECT b.EhrId, b.StatusUid AS ObjectUid, b.StatusContributionUid AS ContributionUid,
                   REPLACE(tp.StatusVersionUid, tp.StatusUidText, b.StatusUidText) AS VersionUid,
                   tp.StatusAuditJson AS AuditJson, tp.StatusLifecycle AS LifecycleState,
                   REPLACE(tp.StatusDataJson, tp.StatusUidText, b.StatusUidText) AS DataJson, CAST(0 AS bit) AS IsComposition
            FROM #Batch AS b CROSS JOIN #Template AS tp WHERE b.Pos = 0
            UNION ALL
            SELECT b.EhrId, b.CompositionUid, b.CompositionContributionUid,
                   REPLACE(tp.CompositionVersionUid, tp.CompositionUidText, b.CompositionUidText),
                   tp.CompositionAuditJson, tp.CompositionLifecycle,
                   {{Substitute("tp.CompositionDataJson")}}, CAST(1 AS bit)
            FROM #Batch AS b CROSS JOIN #Template AS tp) AS v
        ORDER BY v.EhrId, v.ObjectUid;

        INSERT INTO dbo.Node
            (TenantId, EhrId, ObjectUid, TrunkVersion, Ordinal, ParentOrdinal, AncestorPath, ArchetypeNodeId, RmType, ArchetypePath, JsonFragment)
        SELECT @tenantId, b.EhrId, b.CompositionUid, 1, t.Ordinal, t.ParentOrdinal, t.AncestorPath, t.ArchetypeNodeId, t.RmType, t.ArchetypePath,
               {{Substitute("t.JsonFragment")}}
        FROM #Batch AS b CROSS JOIN #NodeTemplate AS t CROSS JOIN #Template AS tp
        ORDER BY b.EhrId, b.CompositionUid, t.Ordinal;
        """;

    /// <summary>Refreshes statistics so the first timed query does not pay for, or race, auto-update.</summary>
    public const string Finish = """
        UPDATE STATISTICS dbo.Ehr;
        UPDATE STATISTICS dbo.VersionedObject;
        UPDATE STATISTICS dbo.Contribution;
        UPDATE STATISTICS dbo.ObjectVersion;
        UPDATE STATISTICS dbo.Node;
        CHECKPOINT;
        """;

    /// <summary>
    /// Statistics of the tables schema 5 and later add, and per-query last plans. Clearing this database's plans restarts the
    /// execution counts that prove each indexed sample, for a database an earlier attempt already queried.
    /// </summary>
    public const string FinishCurrent = """
        UPDATE STATISTICS dbo.NumericPath;
        UPDATE STATISTICS dbo.NumericFact;
        UPDATE STATISTICS dbo.CompositionTemplateReference;
        CHECKPOINT;
        ALTER DATABASE SCOPED CONFIGURATION SET LAST_QUERY_PLAN_STATS = ON;
        ALTER DATABASE SCOPED CONFIGURATION CLEAR PROCEDURE_CACHE;
        """;

    /// <summary>Row counts of the loaded tenant: EHRs, live compositions, queryable EHRs and nodes.</summary>
    public const string FixtureCounts = """
        SELECT
            (SELECT COUNT_BIG(*) FROM dbo.Ehr WHERE TenantId = @tenantId),
            (SELECT COUNT_BIG(*)
               FROM dbo.VersionedObject AS o
               JOIN dbo.ObjectVersion AS v
                 ON v.TenantId = o.TenantId AND v.EhrId = o.EhrId AND v.ObjectUid = o.ObjectUid
              WHERE o.TenantId = @tenantId AND o.Kind = 1 AND v.IsLatest = 1 AND v.DataJson IS NOT NULL),
            (SELECT COUNT_BIG(*)
               FROM dbo.Ehr AS e
               JOIN dbo.ObjectVersion AS s
                 ON s.TenantId = e.TenantId AND s.EhrId = e.EhrId AND s.ObjectUid = e.EhrStatusUid AND s.IsLatest = 1
              WHERE e.TenantId = @tenantId AND JSON_VALUE(s.DataJson, '$.is_queryable') = 'true'),
            (SELECT COUNT_BIG(*) FROM dbo.Node WHERE TenantId = @tenantId);
        """;

    /// <summary>
    /// The relational reference for the population query: reads the loaded rows without the AQL compiler, counting the
    /// systolic elements at or above the threshold (column 1) and the live compositions holding at least one (column 2).
    /// </summary>
    public const string HypertensiveReference = """
        SELECT COALESCE(SUM(g.Events), 0), COUNT_BIG(*)
        FROM (
            SELECT COUNT_BIG(*) AS Events
            FROM dbo.Node AS n
            JOIN dbo.ObjectVersion AS v
              ON v.TenantId = n.TenantId AND v.EhrId = n.EhrId AND v.ObjectUid = n.ObjectUid AND v.TrunkVersion = n.TrunkVersion
            WHERE n.TenantId = @tenantId
              AND v.IsLatest = 1 AND v.DataJson IS NOT NULL
              AND n.ArchetypePath = @systolicPath
              AND TRY_CAST(JSON_VALUE(n.JsonFragment, '$.value.magnitude') AS decimal(18, 4)) >= @threshold
            GROUP BY n.EhrId, n.ObjectUid) AS g;
        """;

    /// <summary>Every <c>@stride</c>-th EHR in a fixed pseudo-random order, so scoped samples spread over the table.</summary>
    public const string SampleEhrIds = """
        SELECT x.EhrId
        FROM (SELECT EhrId, ROW_NUMBER() OVER (ORDER BY EhrId) AS Rn FROM dbo.Ehr WHERE TenantId = @tenantId) AS x
        WHERE x.Rn % @stride = 0
        ORDER BY CHECKSUM(x.EhrId);
        """;

    /// <summary>Server and database facts for the report.</summary>
    public const string ServerFacts = """
        SELECT
            @@VERSION,
            (SELECT compatibility_level FROM sys.databases WHERE name = DB_NAME()),
            (SELECT cpu_count FROM sys.dm_os_sys_info),
            (SELECT physical_memory_kb / 1024 FROM sys.dm_os_sys_info),
            (SELECT CAST(value_in_use AS bigint) FROM sys.configurations WHERE name = 'max server memory (MB)'),
            (SELECT SUM(CAST(size AS bigint)) * 8 / 1024 FROM sys.database_files WHERE type = 0);
        """;

    public const string TemplateEhr = "SELECT SystemId, EhrStatusUid FROM dbo.Ehr WHERE TenantId = @tenantId AND EhrId = @ehrId;";

    public const string TemplateVersions = """
        SELECT v.ObjectUid, v.VersionUid, v.AuditJson, v.LifecycleState, v.DataJson, c.AuditJson
        FROM dbo.ObjectVersion AS v
        JOIN dbo.Contribution AS c
          ON c.TenantId = v.TenantId AND c.EhrId = v.EhrId AND c.ContributionUid = v.ContributionUid
        WHERE v.TenantId = @tenantId AND v.EhrId = @ehrId;
        """;

    /// <summary>The template composition's nodes as one JSON array; the subquery keeps it in a single row.</summary>
    public const string TemplateNodes = """
        SELECT (
            SELECT Ordinal, ParentOrdinal, AncestorPath, ArchetypeNodeId, RmType, ArchetypePath, JsonFragment
            FROM dbo.Node
            WHERE TenantId = @tenantId AND ObjectUid = @compositionUid
            ORDER BY Ordinal
            FOR JSON PATH);
        """;

    private static string Substitute(string expression)
    {
        (string Sentinel, string Value)[] pairs =
        [
            ("tp.CompositionUidText", "b.CompositionUidText"),
            ("@sentinelTime1", "b.T1"),
            ("@sentinelTime2", "b.T2"),
            ("@sentinelSystolic1", "CAST(b.S1 AS nvarchar(11))"),
            ("@sentinelDiastolic1", "CAST(b.D1 AS nvarchar(11))"),
            ("@sentinelSystolic2", "CAST(b.S2 AS nvarchar(11))"),
            ("@sentinelDiastolic2", "CAST(b.D2 AS nvarchar(11))"),
        ];

        string sql = expression;
        foreach ((string sentinel, string value) in pairs)
        {
            sql = $"REPLACE({sql}, {sentinel}, {value})";
        }

        return sql;
    }
}
