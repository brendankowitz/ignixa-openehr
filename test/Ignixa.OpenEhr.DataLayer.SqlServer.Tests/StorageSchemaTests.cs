// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Pins the deployed storage schema: tenant scoping, exact string identity, the latest-version
/// index, contribution order and the Node tree constraints.
/// </summary>
[Trait("Category", "Integration")]
public sealed class StorageSchemaTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const int ConstraintViolation = 547;
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    private static readonly string[] StorageTables =
    [
        "CompositionTemplateReference",
        "Contribution",
        "ContributionSource",
        "Ehr",
        "IngestionAssociation",
        "IngestionCheckpoint",
        "IngestionReceipt",
        "ItemTag",
        "Node",
        "NumericFact",
        "NumericPath",
        "ObjectVersion",
        "PurgeDigest",
        "PurgedObject",
        "PurgeTombstone",
        "StoredQuery",
        "SubjectLink",
        "Template",
        "TemplateProtection",
        "VersionedObject",
    ];

    [SqlServerFact]
    public async Task GivenDeployedSchema_WhenInspectingIndexes_ThenEveryStorageIndexLeadsWithTenantId()
    {
        string database = await DeployedDatabaseAsync();

        IReadOnlyList<string> tablesWithTenantPrimaryKey = await TestSql.StringsAsync(
            database,
            """
            SELECT t.name
            FROM sys.tables AS t
            JOIN sys.indexes AS i ON i.object_id = t.object_id AND i.is_primary_key = 1
            JOIN sys.index_columns AS ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.key_ordinal = 1
            WHERE COL_NAME(ic.object_id, ic.column_id) = N'TenantId'
            ORDER BY t.name;
            """);
        IReadOnlyList<string> indexesLeadingWithOtherColumns = await TestSql.StringsAsync(
            database,
            """
            SELECT CONCAT(t.name, N'.', i.name)
            FROM sys.tables AS t
            JOIN sys.indexes AS i ON i.object_id = t.object_id AND i.index_id > 0
            JOIN sys.index_columns AS ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.key_ordinal = 1
            WHERE t.name NOT IN (N'SchemaVersion', N'TemplateAuthorityLease') AND COL_NAME(ic.object_id, ic.column_id) <> N'TenantId'
            ORDER BY 1;
            """);

        tablesWithTenantPrimaryKey.ShouldBe(StorageTables);
        indexesLeadingWithOtherColumns.ShouldBeEmpty();
    }

    [SqlServerFact]
    public async Task GivenDeployedSchema_WhenInspectingForeignKeys_ThenEachJoinsTenantIdToTenantId()
    {
        string database = await DeployedDatabaseAsync();

        IReadOnlyList<string> tenantScopedForeignKeys = await TestSql.StringsAsync(
            database,
            """
            SELECT CONCAT(OBJECT_NAME(fk.parent_object_id), N'->', OBJECT_NAME(fk.referenced_object_id))
            FROM sys.foreign_keys AS fk
            WHERE EXISTS (
                SELECT 1
                FROM sys.foreign_key_columns AS fkc
                WHERE fkc.constraint_object_id = fk.object_id
                    AND COL_NAME(fkc.parent_object_id, fkc.parent_column_id) = N'TenantId'
                    AND COL_NAME(fkc.referenced_object_id, fkc.referenced_column_id) = N'TenantId')
            ORDER BY 1;
            """);

        tenantScopedForeignKeys.ShouldBe(
        [
            "CompositionTemplateReference->ObjectVersion",
            "Contribution->Ehr",
            "ContributionSource->Contribution",
            "IngestionAssociation->VersionedObject",
            "IngestionReceipt->Contribution",
            "ItemTag->ObjectVersion",
            "ItemTag->VersionedObject",
            "Node->Node",
            "Node->ObjectVersion",
            "NumericFact->Node",
            "NumericFact->Node",
            "NumericFact->NumericPath",
            "ObjectVersion->Contribution",
            "ObjectVersion->VersionedObject",
            "PurgeDigest->PurgeTombstone",
            "PurgedObject->PurgeTombstone",
            "SubjectLink->Ehr",
            "TemplateProtection->Template",
            "VersionedObject->Ehr",
        ]);
    }

    [SqlServerFact]
    public async Task GivenDeployedSchema_WhenInspectingChecks_ThenEveryStorageTableRequiresAPositiveTenantId()
    {
        string database = await DeployedDatabaseAsync();

        IReadOnlyList<string> tablesWithCheck = await TestSql.StringsAsync(
            database,
            """
            SELECT t.name
            FROM sys.tables AS t
            WHERE EXISTS (
                SELECT 1 FROM sys.check_constraints AS cc
                WHERE cc.parent_object_id = t.object_id AND cc.definition = N'([TenantId]>(0))')
            ORDER BY t.name;
            """);

        tablesWithCheck.ShouldBe(StorageTables);
    }

    [SqlServerFact]
    public async Task GivenDeployedSchema_WhenInspectingCharacterColumns_ThenEveryOneIsBinaryCollated()
    {
        string database = await DeployedDatabaseAsync();

        IReadOnlyList<string> characterColumns = await TestSql.StringsAsync(
            database,
            """
            SELECT CONCAT(OBJECT_NAME(c.object_id), N'.', c.name, N' ', c.collation_name)
            FROM sys.columns AS c
            JOIN sys.tables AS t ON t.object_id = c.object_id
            WHERE c.collation_name IS NOT NULL
            ORDER BY 1;
            """);

        characterColumns.ShouldBe(
        [
            "CompositionTemplateReference.TemplateId Latin1_General_100_BIN2",
            "Contribution.AuditJson Latin1_General_100_BIN2",
            "ContributionSource.LogicalId Latin1_General_100_BIN2",
            "ContributionSource.ResourceType Latin1_General_100_BIN2",
            "ContributionSource.SourceEndpoint Latin1_General_100_BIN2",
            "Ehr.SystemId Latin1_General_100_BIN2",
            "IngestionAssociation.LogicalId Latin1_General_100_BIN2",
            "IngestionAssociation.ResourceType Latin1_General_100_BIN2",
            "IngestionAssociation.SourceEndpoint Latin1_General_100_BIN2",
            "IngestionCheckpoint.SourceEndpoint Latin1_General_100_BIN2",
            "IngestionReceipt.LastError Latin1_General_100_BIN2",
            "IngestionReceipt.LogicalId Latin1_General_100_BIN2",
            "IngestionReceipt.ResourceType Latin1_General_100_BIN2",
            "IngestionReceipt.SourceEndpoint Latin1_General_100_BIN2",
            "IngestionReceipt.VersionId Latin1_General_100_BIN2",
            "ItemTag.TagKey Latin1_General_100_BIN2",
            "ItemTag.TagValue Latin1_General_100_BIN2",
            "ItemTag.TargetPath Latin1_General_100_BIN2",
            "Node.AncestorPath Latin1_General_100_BIN2",
            "Node.ArchetypeNodeId Latin1_General_100_BIN2",
            "Node.ArchetypePath Latin1_General_100_BIN2",
            "Node.JsonFragment Latin1_General_100_BIN2",
            "Node.RmType Latin1_General_100_BIN2",
            "NumericPath.Path Latin1_General_100_BIN2",
            "ObjectVersion.AuditJson Latin1_General_100_BIN2",
            "ObjectVersion.DataJson Latin1_General_100_BIN2",
            "ObjectVersion.LifecycleState Latin1_General_100_BIN2",
            "ObjectVersion.PrecedingVersionUid Latin1_General_100_BIN2",
            "ObjectVersion.VersionUid Latin1_General_100_BIN2",
            "PurgeDigest.KeyId Latin1_General_100_BIN2",
            "PurgeTombstone.ActorId Latin1_General_100_BIN2",
            "SchemaVersion.Name Latin1_General_100_BIN2",
            "StoredQuery.Q Latin1_General_100_BIN2",
            "StoredQuery.QualifiedName Latin1_General_100_BIN2",
            "StoredQuery.QueryType Latin1_General_100_BIN2",
            "SubjectLink.SubjectId Latin1_General_100_BIN2",
            "SubjectLink.SubjectNamespace Latin1_General_100_BIN2",
            "Template.ArchetypeId Latin1_General_100_BIN2",
            "Template.Concept Latin1_General_100_BIN2",
            "Template.OptXml Latin1_General_100_BIN2",
            "Template.TemplateId Latin1_General_100_BIN2",
        ]);
    }

    [SqlServerFact]
    public async Task GivenDeployedSchema_WhenInspectingNumericFactAccessPaths_ThenEachHasItsLookupShape()
    {
        string database = await DeployedDatabaseAsync();

        IReadOnlyList<string> indexes = await TestSql.StringsAsync(
            database,
            """
            SELECT CONCAT(
                OBJECT_NAME(i.object_id) COLLATE DATABASE_DEFAULT, N'.', i.name COLLATE DATABASE_DEFAULT, N'|',
                i.type_desc COLLATE DATABASE_DEFAULT, N'|', CONVERT(int, i.is_unique), N'|',
                (SELECT STRING_AGG(COL_NAME(ic.object_id, ic.column_id) COLLATE DATABASE_DEFAULT, N',') WITHIN GROUP (ORDER BY ic.key_ordinal)
                 FROM sys.index_columns AS ic
                 WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.key_ordinal > 0),
                N'|', i.filter_definition COLLATE DATABASE_DEFAULT)
            FROM sys.indexes AS i
            WHERE i.object_id IN (OBJECT_ID(N'dbo.NumericPath'), OBJECT_ID(N'dbo.NumericFact'))
                OR (i.object_id = OBJECT_ID(N'dbo.ObjectVersion')
                    AND i.name IN (N'IX_ObjectVersion_LatestLive', N'IX_ObjectVersion_NumericFactsIncomplete', N'IX_ObjectVersion_NumericFactsUntrusted'))
            ORDER BY 1;
            """);

        indexes.ShouldBe(
        [
            "NumericFact.IX_NumericFact_PathValue|NONCLUSTERED|0|TenantId,PathId,ExactValue|",
            "NumericFact.PK_NumericFact|CLUSTERED|1|TenantId,EhrId,ObjectUid,TrunkVersion,AnchorOrdinal,LeafOrdinal,PathId|",
            "NumericPath.IX_NumericPath_Hash|NONCLUSTERED|0|TenantId,PathHash|",
            "NumericPath.PK_NumericPath|CLUSTERED|1|TenantId,PathId|",
            "ObjectVersion.IX_ObjectVersion_LatestLive|NONCLUSTERED|0|TenantId,EhrId,ObjectUid,TrunkVersion|([IsLatest]=(1) AND [DataJson] IS NOT NULL)",
            "ObjectVersion.IX_ObjectVersion_NumericFactsIncomplete|NONCLUSTERED|0|TenantId,EhrId,ObjectUid,TrunkVersion|([IsLatest]=(1) AND [DataJson] IS NOT NULL AND [NumericFactsComplete]=(0))",
            "ObjectVersion.IX_ObjectVersion_NumericFactsUntrusted|NONCLUSTERED|0|TenantId,EhrId,ObjectUid,TrunkVersion|([IsLatest]=(1) AND [DataJson] IS NOT NULL AND [NumericFactsTrusted]=(0))",
        ]);
    }

    [SqlServerFact]
    public async Task GivenDeployedSchema_WhenInspectingPhysicalDeleteAccessPaths_ThenEachHasItsLookupShape()
    {
        string database = await DeployedDatabaseAsync();

        IReadOnlyList<string> indexes = await TestSql.StringsAsync(
            database,
            """
            SELECT CONCAT(
                OBJECT_NAME(i.object_id) COLLATE DATABASE_DEFAULT, N'.', i.name COLLATE DATABASE_DEFAULT, N'|', CONVERT(int, i.is_unique), N'|',
                (SELECT STRING_AGG(COL_NAME(ic.object_id, ic.column_id) COLLATE DATABASE_DEFAULT, N',') WITHIN GROUP (ORDER BY ic.key_ordinal)
                 FROM sys.index_columns AS ic
                 WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.key_ordinal > 0),
                N'|', i.filter_definition COLLATE DATABASE_DEFAULT)
            FROM sys.indexes AS i
            WHERE i.object_id IN (
                    OBJECT_ID(N'dbo.PurgeTombstone'), OBJECT_ID(N'dbo.PurgedObject'), OBJECT_ID(N'dbo.PurgeDigest'), OBJECT_ID(N'dbo.ContributionSource'))
                OR i.name IN (N'IX_IngestionReceipt_Contribution', N'IX_IngestionAssociation_VersionedObject')
            ORDER BY 1;
            """);

        indexes.ShouldBe(
        [
            "ContributionSource.IX_ContributionSource_Key|0|TenantId,SourceEndpointHash,ResourceTypeHash,LogicalIdHash|",
            "ContributionSource.PK_ContributionSource|1|TenantId,EhrId,ContributionUid|",
            "IngestionAssociation.IX_IngestionAssociation_VersionedObject|0|TenantId,EhrId,VersionedObjectUid|",
            "IngestionReceipt.IX_IngestionReceipt_Contribution|0|TenantId,ContributionUid|",
            "PurgeDigest.IX_PurgeDigest_Lookup|0|TenantId,Kind,KeyId,Digest|",
            "PurgeDigest.PK_PurgeDigest|1|TenantId,TombstoneId,Kind,KeyId,Digest|",
            "PurgedObject.PK_PurgedObject|1|TenantId,ObjectUid|",
            "PurgeTombstone.PK_PurgeTombstone|1|TenantId,TombstoneId|",
            "PurgeTombstone.UX_PurgeTombstone_Composition|1|TenantId,CompositionUid|([CompositionUid] IS NOT NULL)",
            "PurgeTombstone.UX_PurgeTombstone_Ehr|1|TenantId,EhrId|([CompositionUid] IS NULL)",
        ]);
    }

    // The audit outlives the data it describes, so it references only itself, and it holds no source key, only digests.
    [SqlServerFact]
    public async Task GivenDeployedSchema_WhenInspectingTheAuditTables_ThenNoColumnCanHoldASourceKeyOrClinicalText()
    {
        string database = await DeployedDatabaseAsync();

        IReadOnlyList<string> columns = await TestSql.StringsAsync(
            database,
            """
            SELECT CONCAT(OBJECT_NAME(c.object_id) COLLATE DATABASE_DEFAULT, N'.', c.name COLLATE DATABASE_DEFAULT, N' ',
                TYPE_NAME(c.user_type_id) COLLATE DATABASE_DEFAULT, N'(', c.max_length, N')')
            FROM sys.columns AS c
            WHERE c.object_id IN (OBJECT_ID(N'dbo.PurgeTombstone'), OBJECT_ID(N'dbo.PurgedObject'), OBJECT_ID(N'dbo.PurgeDigest'))
                AND TYPE_NAME(c.user_type_id) IN (N'nvarchar', N'varchar', N'nchar', N'char', N'varbinary', N'binary', N'xml')
            ORDER BY 1;
            """);

        columns.ShouldBe(["PurgeDigest.Digest binary(32)", "PurgeDigest.KeyId nvarchar(128)", "PurgeTombstone.ActorId nvarchar(512)"]);
    }

    [SqlServerFact]
    public async Task GivenDeployedSchema_WhenInspectingThePopulationCountColumns_ThenEachIsANotNullBitDefaultingToZero()
    {
        string database = await DeployedDatabaseAsync();

        IReadOnlyList<string> coverage = await TestSql.StringsAsync(
            database,
            """
            SELECT CONCAT(
                TYPE_NAME(c.user_type_id), N'|', CONVERT(int, c.is_nullable), N'|',
                d.name COLLATE DATABASE_DEFAULT, N'|', d.definition COLLATE DATABASE_DEFAULT)
            FROM sys.columns AS c
            LEFT JOIN sys.default_constraints AS d ON d.object_id = c.default_object_id
            WHERE (c.object_id = OBJECT_ID(N'dbo.ObjectVersion') AND c.name IN (N'NumericFactsComplete', N'NumericFactsTrusted'))
                OR (c.object_id = OBJECT_ID(N'dbo.Ehr') AND c.name = N'IsQueryable')
            ORDER BY 1;
            """);

        coverage.ShouldBe(
        [
            "bit|0|DF_Ehr_IsQueryable|((0))",
            "bit|0|DF_ObjectVersion_NumericFactsComplete|((0))",
            "bit|0|DF_ObjectVersion_NumericFactsTrusted|((0))",
        ]);
    }

    [SqlServerFact]
    public async Task GivenDeployedSchema_WhenInspectingTemporalColumns_ThenEveryOneIsDateTime2WithFullPrecision()
    {
        string database = await DeployedDatabaseAsync();

        IReadOnlyList<string> temporalColumns = await TestSql.StringsAsync(
            database,
            """
            SELECT CONCAT(OBJECT_NAME(c.object_id), N'.', c.name, N' ', TYPE_NAME(c.user_type_id), N'(', c.scale, N')')
            FROM sys.columns AS c
            JOIN sys.tables AS t ON t.object_id = c.object_id
            WHERE TYPE_NAME(c.user_type_id) IN (N'date', N'time', N'datetime', N'smalldatetime', N'datetime2', N'datetimeoffset')
            ORDER BY 1;
            """);

        temporalColumns.ShouldBe(
        [
            "Contribution.TimeCommitted datetime2(7)",
            "Ehr.TimeCreated datetime2(7)",
            "IngestionCheckpoint.CheckpointTime datetime2(7)",
            "ObjectVersion.TimeCommitted datetime2(7)",
            "PurgeTombstone.DeletedAt datetime2(7)",
            "SchemaVersion.AppliedAtUtc datetime2(7)",
            "StoredQuery.Saved datetime2(7)",
            "Template.CreatedTimestamp datetime2(7)",
            "TemplateAuthorityLease.LeaseExpiresUtc datetime2(7)",
            "TemplateAuthorityLease.TakeoverNotBeforeUtc datetime2(7)",
            "VersionedObject.TimeCreated datetime2(7)",
        ]);
    }

    [SqlServerFact]
    public async Task GivenTenantIdZero_WhenInsertingATemplate_ThenTheTenantCheckRejectsIt()
    {
        string database = await DeployedDatabaseAsync();

        SqlException ex = await Should.ThrowAsync<SqlException>(() => InsertTemplateAsync(database, 0, "vitals"));

        ex.Number.ShouldBe(ConstraintViolation);
        ex.Message.ShouldContain("CK_Template_TenantId");
    }

    [SqlServerFact]
    public async Task GivenEhrInAnotherTenant_WhenInsertingAnObjectForIt_ThenTheForeignKeyRejectsIt()
    {
        string database = await DeployedDatabaseAsync();
        var ehrId = Guid.NewGuid();
        await StorageRows.InsertEhrAsync(database, 1, ehrId);

        SqlException ex = await Should.ThrowAsync<SqlException>(
            () => StorageRows.InsertVersionedObjectAsync(database, 2, ehrId, Guid.NewGuid()));

        ex.Number.ShouldBe(ConstraintViolation);
        ex.Message.ShouldContain("FK_VersionedObject_Ehr");
    }

    [SqlServerFact]
    public async Task GivenObjectUidUsedInOneEhr_WhenTheSameTenantUsesItInAnotherEhr_ThenItIsRejected()
    {
        string database = await DeployedDatabaseAsync();
        var firstEhr = Guid.NewGuid();
        var secondEhr = Guid.NewGuid();
        var objectUid = Guid.NewGuid();
        await StorageRows.InsertEhrAsync(database, 1, firstEhr);
        await StorageRows.InsertEhrAsync(database, 1, secondEhr);
        await StorageRows.InsertVersionedObjectAsync(database, 1, firstEhr, objectUid);

        SqlException ex = await Should.ThrowAsync<SqlException>(
            () => StorageRows.InsertVersionedObjectAsync(database, 1, secondEhr, objectUid));

        ex.Number.ShouldBe(UniqueConstraintViolation);
        ex.Message.ShouldContain("UQ_VersionedObject_ObjectUid");
    }

    [SqlServerFact]
    public async Task GivenObjectUidUsedInOneTenant_WhenAnotherTenantUsesIt_ThenItIsAccepted()
    {
        string database = await DeployedDatabaseAsync();
        var ehrId = Guid.NewGuid();
        var objectUid = Guid.NewGuid();
        await StorageRows.InsertEhrAsync(database, 1, ehrId);
        await StorageRows.InsertEhrAsync(database, 2, ehrId);
        await StorageRows.InsertVersionedObjectAsync(database, 1, ehrId, objectUid);

        await StorageRows.InsertVersionedObjectAsync(database, 2, ehrId, objectUid);

        (await TestSql.ScalarAsync<int>(
            database,
            "SELECT COUNT(*) FROM dbo.VersionedObject WHERE ObjectUid = @objectUid;",
            ("@objectUid", objectUid))).ShouldBe(2);
    }

    [SqlServerFact]
    public async Task GivenLatestVersionExists_WhenInsertingAnotherLatestVersionOfTheSameObject_ThenTheFilteredIndexRejectsIt()
    {
        string database = await DeployedDatabaseAsync();
        var ehrId = Guid.NewGuid();
        var objectUid = Guid.NewGuid();
        await StorageRows.InsertFirstVersionAsync(database, 1, ehrId, objectUid);
        var contributionUid = Guid.NewGuid();
        await StorageRows.InsertContributionAsync(database, 1, ehrId, contributionUid);

        SqlException ex = await Should.ThrowAsync<SqlException>(
            () => StorageRows.InsertObjectVersionAsync(database, 1, ehrId, objectUid, 2, contributionUid, 0, isLatest: true));

        ex.Number.ShouldBe(UniqueIndexViolation);
        ex.Message.ShouldContain("UX_ObjectVersion_Latest");
    }

    [SqlServerFact]
    public async Task GivenEarlierVersionIsNotLatest_WhenInsertingTheNextLatestVersion_ThenItIsAccepted()
    {
        string database = await DeployedDatabaseAsync();
        var ehrId = Guid.NewGuid();
        var objectUid = Guid.NewGuid();
        var contributionUid = Guid.NewGuid();
        await StorageRows.InsertEhrAsync(database, 1, ehrId);
        await StorageRows.InsertVersionedObjectAsync(database, 1, ehrId, objectUid);
        await StorageRows.InsertContributionAsync(database, 1, ehrId, contributionUid);
        await StorageRows.InsertObjectVersionAsync(database, 1, ehrId, objectUid, 1, contributionUid, 0, isLatest: false);

        await StorageRows.InsertObjectVersionAsync(database, 1, ehrId, objectUid, 2, contributionUid, 1, isLatest: true);

        (await TestSql.StringsAsync(
            database,
            "SELECT CONCAT(TrunkVersion, N':', IsLatest) FROM dbo.ObjectVersion WHERE ObjectUid = @objectUid ORDER BY TrunkVersion;",
            ("@objectUid", objectUid))).ShouldBe(["1:0", "2:1"]);
    }

    [SqlServerFact]
    public async Task GivenContributionOrdinalInUse_WhenAnotherVersionTakesTheSameOrdinal_ThenItIsRejected()
    {
        string database = await DeployedDatabaseAsync();
        var ehrId = Guid.NewGuid();
        var firstObject = Guid.NewGuid();
        var secondObject = Guid.NewGuid();
        var contributionUid = Guid.NewGuid();
        await StorageRows.InsertEhrAsync(database, 1, ehrId);
        await StorageRows.InsertVersionedObjectAsync(database, 1, ehrId, firstObject);
        await StorageRows.InsertVersionedObjectAsync(database, 1, ehrId, secondObject);
        await StorageRows.InsertContributionAsync(database, 1, ehrId, contributionUid);
        await StorageRows.InsertObjectVersionAsync(database, 1, ehrId, firstObject, 1, contributionUid, 0, isLatest: true);

        SqlException ex = await Should.ThrowAsync<SqlException>(
            () => StorageRows.InsertObjectVersionAsync(database, 1, ehrId, secondObject, 1, contributionUid, 0, isLatest: true));

        ex.Number.ShouldBe(UniqueConstraintViolation);
        ex.Message.ShouldContain("UQ_ObjectVersion_ContributionOrdinal");
    }

    [SqlServerFact]
    public async Task GivenTemplateIdsDifferingOnlyByTrailingSpaceOrCase_WhenLookingUpEachExactly_ThenOnlyItsOwnRowMatches()
    {
        string database = await DeployedDatabaseAsync();
        string[] templateIds = ["vitals", "vitals ", "Vitals"];
        foreach (string templateId in templateIds)
        {
            await InsertTemplateAsync(database, 1, templateId);
        }

        foreach (string templateId in templateIds)
        {
            IReadOnlyList<string> matches = await TestSql.StringsAsync(
                database,
                """
                SELECT CONCAT(N'[', TemplateId, N']')
                FROM dbo.Template
                WHERE TenantId = @tenantId
                    AND TemplateIdHash = HASHBYTES('SHA2_256', @templateId)
                    AND TemplateId = @templateId
                    AND DATALENGTH(TemplateId) = DATALENGTH(@templateId);
                """,
                ("@tenantId", 1),
                ("@templateId", templateId));

            matches.ShouldBe([$"[{templateId}]"]);
        }
    }

    [SqlServerFact]
    public async Task GivenPreOrderTreeWithNearestParents_WhenInsertingNodes_ThenEveryNodeIsStored()
    {
        string database = await DeployedDatabaseAsync();
        var ehrId = Guid.NewGuid();
        var objectUid = Guid.NewGuid();
        await StorageRows.InsertFirstVersionAsync(database, 1, ehrId, objectUid);

        await StorageRows.InsertNodeAsync(database, 1, ehrId, objectUid, 0, null, "/0/");
        await StorageRows.InsertNodeAsync(database, 1, ehrId, objectUid, 1, 0, "/0/1/");
        await StorageRows.InsertNodeAsync(database, 1, ehrId, objectUid, 2, 1, "/0/1/2/");
        await StorageRows.InsertNodeAsync(database, 1, ehrId, objectUid, 3, 0, "/0/3/");

        (await TestSql.StringsAsync(
            database,
            "SELECT CONCAT(Ordinal, N'<', ParentOrdinal) FROM dbo.Node WHERE ObjectUid = @objectUid ORDER BY Ordinal;",
            ("@objectUid", objectUid))).ShouldBe(["0<", "1<0", "2<1", "3<0"]);
    }

    [SqlServerFact]
    public async Task GivenRootOrdinal_WhenInsertingItWithAParent_ThenTheParentCheckRejectsIt()
    {
        string database = await DeployedDatabaseAsync();
        var ehrId = Guid.NewGuid();
        var objectUid = Guid.NewGuid();
        await StorageRows.InsertFirstVersionAsync(database, 1, ehrId, objectUid);

        SqlException ex = await Should.ThrowAsync<SqlException>(
            () => StorageRows.InsertNodeAsync(database, 1, ehrId, objectUid, 0, 0, "/0/"));

        ex.Number.ShouldBe(ConstraintViolation);
        ex.Message.ShouldContain("CK_Node_Parent");
    }

    [SqlServerTheory]
    [InlineData(2, null, "CK_Node_Parent")]
    [InlineData(2, 2, "CK_Node_Parent")]
    [InlineData(2, 3, "CK_Node_Parent")]
    [InlineData(3, 2, "FK_Node_Parent")]
    public async Task GivenRootAndChild_WhenInsertingANodeWithAnInvalidParent_ThenItIsRejected(int ordinal, int? parentOrdinal, string constraint)
    {
        string database = await DeployedDatabaseAsync();
        var ehrId = Guid.NewGuid();
        var objectUid = Guid.NewGuid();
        await StorageRows.InsertFirstVersionAsync(database, 1, ehrId, objectUid);
        await StorageRows.InsertNodeAsync(database, 1, ehrId, objectUid, 0, null, "/0/");
        await StorageRows.InsertNodeAsync(database, 1, ehrId, objectUid, 1, 0, "/0/1/");

        SqlException ex = await Should.ThrowAsync<SqlException>(
            () => StorageRows.InsertNodeAsync(database, 1, ehrId, objectUid, ordinal, parentOrdinal, "/0/x/"));

        ex.Number.ShouldBe(ConstraintViolation);
        ex.Message.ShouldContain(constraint);
    }

    [SqlServerFact]
    public async Task GivenNoStoredVersion_WhenInsertingANode_ThenTheVersionForeignKeyRejectsIt()
    {
        string database = await DeployedDatabaseAsync();

        SqlException ex = await Should.ThrowAsync<SqlException>(
            () => StorageRows.InsertNodeAsync(database, 1, Guid.NewGuid(), Guid.NewGuid(), 0, null, "/0/"));

        ex.Number.ShouldBe(ConstraintViolation);
        ex.Message.ShouldContain("FK_Node_ObjectVersion");
    }

    private static Task InsertTemplateAsync(string database, int tenantId, string templateId) =>
        TestSql.ExecuteAsync(
            database,
            """
            INSERT INTO dbo.Template (TenantId, TemplateId, OptXml, Concept, ArchetypeId, CreatedTimestamp, Revision)
            VALUES (@tenantId, @templateId, N'<template/>', NULL, NULL, SYSUTCDATETIME(), HASHBYTES('SHA2_256', '<template/>'));
            """,
            ("@tenantId", tenantId),
            ("@templateId", templateId));

    private async Task<string> DeployedDatabaseAsync()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, CancellationToken.None);
        return database;
    }
}
