// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Ignixa.OpenEhr.Domain;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Pins the <c>dbo.NumericFact</c> rows and <c>dbo.NumericPath</c> dictionary entries derived, with the node rows,
/// from one canonical document: one fact per OBSERVATION anchor, leaf node and JSON number reached through
/// single-valued attributes, its exact decimal (or the unsupported marker), and the exact path text.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlNumericPathIndexTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const int TenantNumber = 7;
    private const int OtherTenantNumber = 8;
    private const string CompositionArchetype = "openEHR-EHR-COMPOSITION.test.v1";
    private const string ObservationArchetype = "openEHR-EHR-OBSERVATION.test.v1";
    private const string QuantityPath =
        """["OBSERVATION","openEHR-EHR-OBSERVATION.test.v1",["/data[at0001]","/events[at0002]","/data[at0003]","/items[at0004]"],["value","magnitude"]]""";

    private const string EmptyPayload = """{"facts":[],"paths":[]}""";

    private static readonly TenantId Tenant = new(TenantNumber);

    [Fact]
    public void GivenComponentsNeedingEscapes_WhenEncodingAPath_ThenOnlyQuotesBackslashesAndControlsAreEscaped()
    {
        const string ArchetypeId = "a\"b\\c\u0001\u001f\u00e9/<>&'";

        string encoded = SqlNumericPathIndex.EncodePath(ArchetypeId, ["/x[at1]", "/items"], ["value", "magnitude"]);

        encoded.ShouldBe("[\"OBSERVATION\",\"a\\\"b\\\\c\\u0001\\u001f\u00e9/<>&'\",[\"/x[at1]\",\"/items\"],[\"value\",\"magnitude\"]]");
        JsonElement parsed = JsonSerializer.Deserialize<JsonElement>(encoded);
        parsed[1].GetString().ShouldBe(ArchetypeId);
    }

    [Fact]
    public void GivenAnchorItselfOwnsTheNumber_WhenEncodingAPath_ThenTheStepsAreAnEmptyArray()
    {
        SqlNumericPathIndex.EncodePath(ObservationArchetype, [], ["x"])
            .ShouldBe("""["OBSERVATION","openEHR-EHR-OBSERVATION.test.v1",[],["x"]]""");
    }

    [SqlServerFact]
    public async Task GivenObservationQuantity_WhenInserting_ThenOneFactNamesItsAnchorLeafAndEncodedPath()
    {
        StoredVersion version = await StoredVersionAsync();

        await InsertCommittedAsync(version, Composition(Observation(Event(Element(Quantity("72.5"))))));

        (await FactsAsync(version)).ShouldBe([new FactRow(1, 5, QuantityPath, "72.500000000000000000")]);
    }

    [SqlServerTheory]
    [InlineData("0", "0.000000000000000000")]
    [InlineData("-72.5", "-72.500000000000000000")]
    [InlineData("0.000000000000000001", "0.000000000000000001")]
    [InlineData("1.0000000000000000000", "1.000000000000000000")]
    [InlineData("99999999999999999999.999999999999999999", "99999999999999999999.999999999999999999")]
    [InlineData("0.0000000000000000001", null)]
    [InlineData("-0.0000000000000000001", null)]
    [InlineData("1e0", null)]
    [InlineData("1E2", null)]
    [InlineData("100000000000000000000", null)]
    public async Task GivenNumberLexeme_WhenInserting_ThenTheFactClassifiesItExactlyAsTheQueryFallback(string lexeme, string? expected)
    {
        StoredVersion version = await StoredVersionAsync();

        await InsertCommittedAsync(version, Composition(Observation(Event(Element(Quantity(lexeme))))));

        (await FactsAsync(version)).ShouldBe([new FactRow(1, 5, QuantityPath, expected)]);
        int fallbackAccepts = await TestSql.ScalarAsync<int>(
            version.Database,
            $"SELECT CASE WHEN {AqlSqlCompiler.ExactNumberLexeme("j.[value]")} THEN 1 ELSE 0 END FROM OPENJSON(@document) AS j;",
            ("@document", "[" + lexeme + "]"));
        (fallbackAccepts == 1).ShouldBe(expected is not null);
    }

    [SqlServerFact]
    public async Task GivenNumbersThatAreMissingTextArraysNullsUnderAContainerOrOutsideAnObservation_WhenInserting_ThenNoFactOrPathIsStored()
    {
        StoredVersion version = await StoredVersionAsync();
        string rangeInContainer =
            """{"_type":"DV_QUANTITY","units":"1","other_reference_ranges":[{"_type":"REFERENCE_RANGE","range":{"_type":"DV_INTERVAL","lower":{"_type":"DV_QUANTITY","magnitude":1,"units":"1"}}}]}""";
        string observation = Observation(Event(
            Element("""{"_type":"DV_QUANTITY","units":"1"}"""),
            Element(Quantity("\"5\"")),
            Element(Quantity("[5]")),
            Element(Quantity("null")),
            Element(rangeInContainer)));
        string document =
            """{"_type":"COMPOSITION","archetype_node_id":""" + "\"" + CompositionArchetype + "\""
            + ""","context":{"_type":"EVENT_CONTEXT","other_context":{"_type":"ITEM_TREE","archetype_node_id":"at0100","items":["""
            + Element(Quantity("1")) + """]}},"content":[""" + observation + "]}";

        await InsertCommittedAsync(version, document);

        (await NodeCountAsync(version)).ShouldBe(12);
        (await FactsAsync(version)).ShouldBeEmpty();
        (await PathCountAsync(version.Database, TenantNumber)).ShouldBe(0);
    }

    [SqlServerFact]
    public async Task GivenNormalRangeBound_WhenInserting_ThenItsTailFollowsTheSingleValuedAttributes()
    {
        StoredVersion version = await StoredVersionAsync();
        string quantity =
            """{"_type":"DV_QUANTITY","magnitude":72.5,"units":"1","normal_range":{"_type":"DV_INTERVAL","lower":{"_type":"DV_QUANTITY","magnitude":3,"units":"1"}}}""";

        await InsertCommittedAsync(version, Composition(Observation(Event(Element(quantity)))));

        (await FactsAsync(version)).ShouldBe(
        [
            new FactRow(1, 5, QuantityPath, "72.500000000000000000"),
            new FactRow(
                1,
                5,
                """["OBSERVATION","openEHR-EHR-OBSERVATION.test.v1",["/data[at0001]","/events[at0002]","/data[at0003]","/items[at0004]"],["value","normal_range","lower","magnitude"]]""",
                "3.000000000000000000"),
        ]);
    }

    [SqlServerFact]
    public async Task GivenRepeatedIdenticalValues_WhenInserting_ThenEachLeafHasItsOwnFactUnderOnePath()
    {
        StoredVersion version = await StoredVersionAsync();

        await InsertCommittedAsync(
            version,
            Composition(Observation(Event(Element(Quantity("5")), Element(Quantity("5"))), Event(Element(Quantity("5"))))));

        (await FactsAsync(version)).ShouldBe(
        [
            new FactRow(1, 5, QuantityPath, "5.000000000000000000"),
            new FactRow(1, 6, QuantityPath, "5.000000000000000000"),
            new FactRow(1, 9, QuantityPath, "5.000000000000000000"),
        ]);
        (await PathCountAsync(version.Database, TenantNumber)).ShouldBe(1);
    }

    [SqlServerFact]
    public async Task GivenUnnamedIntermediateNode_WhenInserting_ThenItsStepIsTheStoredPathSuffix()
    {
        StoredVersion version = await StoredVersionAsync();

        await InsertCommittedAsync(version, Composition(Observation(Event(Element(Quantity("1"), nodeId: string.Empty)))));

        (await FactsAsync(version)).ShouldBe(
        [
            new FactRow(
                1,
                5,
                """["OBSERVATION","openEHR-EHR-OBSERVATION.test.v1",["/data[at0001]","/events[at0002]","/data[at0003]","/items"],["value","magnitude"]]""",
                "1.000000000000000000"),
        ]);
    }

    [SqlServerFact]
    public async Task GivenFacts_WhenJoiningTheAnchorNodeAndTheSteps_ThenTheyRebuildTheLeafNodesStoredArchetypePath()
    {
        StoredVersion version = await StoredVersionAsync();
        string document = Composition(
            Observation(Event(Element(Quantity("1")), Element(Quantity("2"), nodeId: string.Empty)), Event(Element(Quantity("3")))),
            Observation(Event(Element(Quantity("4"), nodeId: "at0009"))));

        await InsertCommittedAsync(version, document);

        IReadOnlyList<(string Rebuilt, string Stored)> paths = await TestSql.QueryAsync(
            version.Database,
            """
            SELECT CONCAT(
                       CASE WHEN a.Ordinal = 0 THEN N'' ELSE a.ArchetypePath END,
                       (SELECT STRING_AGG(CONVERT(nvarchar(max), s.[value]), N'') WITHIN GROUP (ORDER BY CONVERT(int, s.[key]))
                        FROM OPENJSON(p.Path, N'$[2]') AS s)),
                   l.ArchetypePath
            FROM dbo.NumericFact AS f
            JOIN dbo.NumericPath AS p ON p.TenantId = f.TenantId AND p.PathId = f.PathId
            JOIN dbo.Node AS a
                ON a.TenantId = f.TenantId AND a.EhrId = f.EhrId AND a.ObjectUid = f.ObjectUid
                AND a.TrunkVersion = f.TrunkVersion AND a.Ordinal = f.AnchorOrdinal
            JOIN dbo.Node AS l
                ON l.TenantId = f.TenantId AND l.EhrId = f.EhrId AND l.ObjectUid = f.ObjectUid
                AND l.TrunkVersion = f.TrunkVersion AND l.Ordinal = f.LeafOrdinal
            WHERE f.TenantId = @tenantId AND a.RmType = N'OBSERVATION' AND JSON_VALUE(p.Path, N'$[1]') = a.ArchetypeNodeId
            ORDER BY f.LeafOrdinal;
            """,
            reader => (reader.GetString(0), reader.GetString(1)),
            ("@tenantId", TenantNumber));

        paths.Count.ShouldBe(4);
        paths.ShouldAllBe(path => path.Rebuilt == path.Stored);
    }

    [SqlServerFact]
    public async Task GivenForgedDictionaryRowsSharingThePathHash_WhenInserting_ThenTheFactReferencesANewExactlyEqualPath()
    {
        StoredVersion version = await StoredVersionAsync();
        await TestSql.ExecuteAsync(
            version.Database,
            """
            INSERT INTO dbo.NumericPath (TenantId, Path, PathHash)
            VALUES (@tenantId, @path + N' ', HASHBYTES('SHA2_256', @path)),
                   (@tenantId, N'["forged"]', HASHBYTES('SHA2_256', @path));
            """,
            ("@tenantId", TenantNumber),
            ("@path", QuantityPath));

        await InsertCommittedAsync(version, Composition(Observation(Event(Element(Quantity("1"))))));

        (await FactsAsync(version)).ShouldBe([new FactRow(1, 5, QuantityPath, "1.000000000000000000")]);
        (await PathCountAsync(version.Database, TenantNumber)).ShouldBe(3);
        (await TestSql.ScalarAsync<int>(
            version.Database,
            """
            SELECT COUNT(*) FROM dbo.NumericFact AS f
            JOIN dbo.NumericPath AS p ON p.TenantId = f.TenantId AND p.PathId = f.PathId
            WHERE f.TenantId = @tenantId AND DATALENGTH(p.Path) = DATALENGTH(@path) AND p.Path = @path
                AND p.PathHash = HASHBYTES('SHA2_256', @path);
            """,
            ("@tenantId", TenantNumber),
            ("@path", QuantityPath))).ShouldBe(1);
    }

    [SqlServerFact]
    public async Task GivenExactPathAlreadyInTheDictionary_WhenInserting_ThenItIsReused()
    {
        StoredVersion version = await StoredVersionAsync();
        int existing = await TestSql.ScalarAsync<int>(
            version.Database,
            """
            INSERT INTO dbo.NumericPath (TenantId, Path, PathHash) VALUES (@tenantId, @path, HASHBYTES('SHA2_256', @path));
            SELECT CONVERT(int, SCOPE_IDENTITY());
            """,
            ("@tenantId", TenantNumber),
            ("@path", QuantityPath));

        await InsertCommittedAsync(version, Composition(Observation(Event(Element(Quantity("1"))))));

        (await PathCountAsync(version.Database, TenantNumber)).ShouldBe(1);
        (await TestSql.ScalarAsync<int>(
            version.Database,
            "SELECT MIN(PathId) FROM dbo.NumericFact WHERE TenantId = @tenantId;",
            ("@tenantId", TenantNumber))).ShouldBe(existing);
    }

    [SqlServerFact]
    public async Task GivenSamePathInTwoTenants_WhenInserting_ThenEachTenantHasItsOwnDictionaryRow()
    {
        StoredVersion version = await StoredVersionAsync();
        var other = new StoredVersion(version.Database, Guid.NewGuid(), Guid.NewGuid());
        await StorageRows.InsertFirstVersionAsync(version.Database, OtherTenantNumber, other.EhrId, other.ObjectUid);
        string document = Composition(Observation(Event(Element(Quantity("1")))));

        await InsertCommittedAsync(version, document);
        await InsertCommittedAsync(other, document, new TenantId(OtherTenantNumber));

        (await TestSql.QueryAsync(
            version.Database,
            "SELECT TenantId, Path FROM dbo.NumericPath ORDER BY TenantId;",
            reader => (reader.GetInt32(0), reader.GetString(1)))).ShouldBe([(TenantNumber, QuantityPath), (OtherTenantNumber, QuantityPath)]);
    }

    [SqlServerFact]
    public async Task GivenDuplicatePropertyName_WhenInserting_ThenItIsRejectedBeforeAnySqlAndNothingIsStored()
    {
        StoredVersion version = await StoredVersionAsync();
        string document = Composition(Observation(Event(Element("""{"_type":"DV_QUANTITY","magnitude":1,"magnitude":2,"units":"1"}"""))));

        await Should.ThrowAsync<JsonException>(() => InsertCommittedAsync(version, document));

        (await NodeCountAsync(version)).ShouldBe(0);
        (await PathCountAsync(version.Database, TenantNumber)).ShouldBe(0);
    }

    [SqlServerTheory]
    [InlineData(null)]
    [InlineData("Shared")]
    public async Task GivenNoExclusiveTenantWriteLock_WhenInserting_ThenItIsRefusedAndNothingIsKept(string? heldMode)
    {
        StoredVersion version = await StoredVersionAsync();
        string document = Composition(Observation(Event(Element(Quantity("1")))));

        await using (var connection = new SqlConnection(version.Database))
        {
            await connection.OpenAsync();
            await using SqlTransaction transaction = (SqlTransaction)await connection.BeginTransactionAsync();
            if (heldMode is not null)
            {
                await HoldApplockAsync(transaction, Tenant, heldMode);
            }

            SqlException refused = await Should.ThrowAsync<SqlException>(() => SqlCompositionNodeIndex.InsertAsync(
                connection, transaction, Tenant, version.EhrId, version.ObjectUid, 1, document, CancellationToken.None));

            refused.Number.ShouldBe(SqlTenantWriteLock.NotHeldError);
            await transaction.RollbackAsync();
        }

        (await NodeCountAsync(version)).ShouldBe(0);
        (await PathCountAsync(version.Database, TenantNumber)).ShouldBe(0);
        (await IsCompleteAsync(version)).ShouldBeFalse();
    }

    [SqlServerFact]
    public async Task GivenOnlyAnotherTenantsWriteLock_WhenInserting_ThenItIsRefused()
    {
        StoredVersion version = await StoredVersionAsync();
        string document = Composition(Observation(Event(Element(Quantity("1")))));

        await using var connection = new SqlConnection(version.Database);
        await connection.OpenAsync();
        await using SqlTransaction transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        await SqlTenantWriteLock.AcquireAsync(transaction, new TenantId(OtherTenantNumber), CancellationToken.None);

        SqlException refused = await Should.ThrowAsync<SqlException>(() => SqlCompositionNodeIndex.InsertAsync(
            connection, transaction, Tenant, version.EhrId, version.ObjectUid, 1, document, CancellationToken.None));

        refused.Number.ShouldBe(SqlTenantWriteLock.NotHeldError);
    }

    // Only the dictionary writer runs: a whole uncommitted contribution also holds its version rows, which other
    // tenants' foreign key checks may scan regardless of the dictionary.
    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenAnotherTenantsUncommittedNewPath_WhenThisTenantAddsTheSamePath_ThenItDoesNotWait(bool rowVersioning)
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        if (rowVersioning)
        {
            await TestSql.ExecuteAsync(database, "ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;");
        }

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);
        var held = new StoredVersion(database, Guid.NewGuid(), Guid.NewGuid());
        var other = new StoredVersion(database, Guid.NewGuid(), Guid.NewGuid());
        await StorageRows.InsertFirstVersionAsync(database, TenantNumber, held.EhrId, held.ObjectUid);
        await StorageRows.InsertNodeAsync(database, TenantNumber, held.EhrId, held.ObjectUid, 0, null, "/0/");
        await StorageRows.InsertFirstVersionAsync(database, OtherTenantNumber, other.EhrId, other.ObjectUid);
        await StorageRows.InsertNodeAsync(database, OtherTenantNumber, other.EhrId, other.ObjectUid, 0, null, "/0/");
        string pathOnly = JsonSerializer.Serialize(new { facts = Array.Empty<object>(), paths = new[] { QuantityPath } });

        await using var holder = new SqlConnection(database);
        await holder.OpenAsync();
        await using SqlTransaction holding = (SqlTransaction)await holder.BeginTransactionAsync();
        await SqlTenantWriteLock.AcquireAsync(holding, Tenant, CancellationToken.None);
        await RunBatchAsync(holding, Tenant, held, pathOnly, pathCount: 1, factCount: 0);

        await using var writer = new SqlConnection(database);
        await writer.OpenAsync();
        await using (var timeout = new SqlCommand("SET LOCK_TIMEOUT 500;", writer))
        {
            await timeout.ExecuteNonQueryAsync();
        }

        var otherTenant = new TenantId(OtherTenantNumber);
        await using (SqlTransaction writing = (SqlTransaction)await writer.BeginTransactionAsync())
        {
            await SqlTenantWriteLock.AcquireAsync(writing, otherTenant, CancellationToken.None);
            await RunBatchAsync(writing, otherTenant, other, pathOnly, pathCount: 1, factCount: 0);
            await writing.CommitAsync();
        }

        await holding.RollbackAsync();
        (await PathCountAsync(database, OtherTenantNumber)).ShouldBe(1);
        (await PathCountAsync(database, TenantNumber)).ShouldBe(0);
    }

    [SqlServerFact]
    public async Task GivenVersionStoredWithoutTheNodeIndex_WhenReadingItsCoverage_ThenItIsIncomplete()
    {
        StoredVersion version = await StoredVersionAsync();

        (await IsCompleteAsync(version)).ShouldBeFalse();
    }

    [SqlServerFact]
    public async Task GivenCompositionWithoutNumbers_WhenInserted_ThenItIsCompleteWithNoFacts()
    {
        StoredVersion version = await StoredVersionAsync();

        await InsertCommittedAsync(version, Composition());

        (await FactsAsync(version)).ShouldBeEmpty();
        (await IsCompleteAsync(version)).ShouldBeTrue();
    }

    [SqlServerFact]
    public async Task GivenObservationWithANumber_WhenInserted_ThenItIsComplete()
    {
        StoredVersion version = await StoredVersionAsync();

        await InsertCommittedAsync(version, Composition(Observation(Event(Element(Quantity("1"))))));

        (await FactsAsync(version)).Count.ShouldBe(1);
        (await IsCompleteAsync(version)).ShouldBeTrue();
    }

    [SqlServerFact]
    public async Task GivenInsertRolledBack_WhenReadingItsCoverage_ThenItStaysIncomplete()
    {
        StoredVersion version = await StoredVersionAsync();

        await using (var connection = new SqlConnection(version.Database))
        {
            await connection.OpenAsync();
            await using SqlTransaction transaction = (SqlTransaction)await connection.BeginTransactionAsync();
            await SqlTenantWriteLock.AcquireAsync(transaction, Tenant, CancellationToken.None);
            await SqlCompositionNodeIndex.InsertAsync(
                connection, transaction, Tenant, version.EhrId, version.ObjectUid, 1, Composition(), CancellationToken.None);
            await transaction.RollbackAsync();
        }

        (await IsCompleteAsync(version)).ShouldBeFalse();
    }

    // The batch is run directly with payloads FactSet never produces. The transaction is committed after the refusal,
    // so the version is not marked complete even by a caller that ignores the error.
    [SqlServerTheory]
    [InlineData("""{"facts":[]}""", 0, 0)]
    [InlineData("""{"paths":[]}""", 0, 0)]
    [InlineData("""{"facts":[],"paths":"p"}""", 0, 0)]
    [InlineData("""{"facts":1,"paths":[]}""", 0, 0)]
    [InlineData("""{"facts":[],"paths":[],"extra":[]}""", 0, 0)]
    [InlineData("""{"facts":[],"facts":[]}""", 0, 0)]
    [InlineData("""[]""", 0, 0)]
    [InlineData("""not json""", 0, 0)]
    [InlineData("""{"facts":[],"paths":["p"]}""", 0, 0)]
    [InlineData("""{"facts":[[0,0,0,"1"]],"paths":["p"]}""", 1, 0)]
    [InlineData("""{"facts":[],"paths":[1]}""", 1, 0)]
    [InlineData("""{"facts":[],"paths":["p","p"]}""", 2, 0)]
    [InlineData("""{"facts":[[1,0,0,"1"]],"paths":["p"]}""", 1, 1)]
    public async Task GivenPayloadBreakingTheSerialisedContract_WhenTheBatchRuns_ThenItIsRefusedAndTheVersionStaysIncomplete(
        string payload, int pathCount, int factCount)
    {
        StoredVersion version = await StoredVersionWithRootAsync();

        await using (var connection = new SqlConnection(version.Database))
        {
            await connection.OpenAsync();
            await using SqlTransaction transaction = (SqlTransaction)await connection.BeginTransactionAsync();
            await SqlTenantWriteLock.AcquireAsync(transaction, Tenant, CancellationToken.None);

            SqlException refused = await Should.ThrowAsync<SqlException>(() => RunBatchAsync(transaction, Tenant, version, payload, pathCount, factCount));

            refused.Number.ShouldBe(SqlNumericPathIndex.PayloadContractError);
            await transaction.CommitAsync();
        }

        (await FactsAsync(version)).ShouldBeEmpty();
        (await IsCompleteAsync(version)).ShouldBeFalse();
    }

    [SqlServerFact]
    public async Task GivenFactTheDatabaseRejects_WhenTheBatchRuns_ThenTheErrorEndsItBeforeTheVersionIsMarkedComplete()
    {
        StoredVersion version = await StoredVersionWithRootAsync();

        await using (var connection = new SqlConnection(version.Database))
        {
            await connection.OpenAsync();
            await using SqlTransaction transaction = (SqlTransaction)await connection.BeginTransactionAsync();
            await SqlTenantWriteLock.AcquireAsync(transaction, Tenant, CancellationToken.None);

            SqlException refused = await Should.ThrowAsync<SqlException>(
                () => RunBatchAsync(transaction, Tenant, version, """{"facts":[[0,0,9,"1"]],"paths":["p"]}""", pathCount: 1, factCount: 1));

            refused.Number.ShouldBe(547);
            await transaction.CommitAsync();
        }

        (await IsCompleteAsync(version)).ShouldBeFalse();
    }

    [SqlServerTheory]
    [InlineData("Nonexistent")]
    [InlineData("RootMissing")]
    [InlineData("Deleted")]
    public async Task GivenVersionWithoutStoredLiveData_WhenAnEmptyPayloadRuns_ThenItIsRefusedAndNothingIsMarkedComplete(string state)
    {
        StoredVersion version = await StoredVersionAsync();
        switch (state)
        {
            case "Nonexistent":
                version = version with { ObjectUid = Guid.NewGuid() };
                break;
            case "Deleted":
                await StorageRows.InsertNodeAsync(version.Database, TenantNumber, version.EhrId, version.ObjectUid, 0, null, "/0/");
                await TestSql.ExecuteAsync(
                    version.Database,
                    "UPDATE dbo.ObjectVersion SET DataJson = NULL WHERE TenantId = @tenantId AND ObjectUid = @objectUid;",
                    ("@tenantId", TenantNumber),
                    ("@objectUid", version.ObjectUid));
                break;
        }

        await using (var connection = new SqlConnection(version.Database))
        {
            await connection.OpenAsync();
            await using SqlTransaction transaction = (SqlTransaction)await connection.BeginTransactionAsync();
            await SqlTenantWriteLock.AcquireAsync(transaction, Tenant, CancellationToken.None);

            SqlException refused = await Should.ThrowAsync<SqlException>(
                () => RunBatchAsync(transaction, Tenant, version, EmptyPayload, pathCount: 0, factCount: 0));

            refused.Number.ShouldBe(SqlNumericPathIndex.PayloadContractError);
            await transaction.CommitAsync();
        }

        (await TestSql.ScalarAsync<int>(
            version.Database,
            "SELECT COUNT(*) FROM dbo.ObjectVersion WHERE NumericFactsComplete = 1;")).ShouldBe(0);
    }

    [SqlServerFact]
    public async Task GivenStoredLiveVersionWithRoot_WhenAnEmptyPayloadRuns_ThenItIsComplete()
    {
        StoredVersion version = await StoredVersionWithRootAsync();

        await using (var connection = new SqlConnection(version.Database))
        {
            await connection.OpenAsync();
            await using SqlTransaction transaction = (SqlTransaction)await connection.BeginTransactionAsync();
            await SqlTenantWriteLock.AcquireAsync(transaction, Tenant, CancellationToken.None);
            await RunBatchAsync(transaction, Tenant, version, EmptyPayload, pathCount: 0, factCount: 0);
            await transaction.CommitAsync();
        }

        (await IsCompleteAsync(version)).ShouldBeTrue();
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Runs the writer's own constant batch; every value is a bound parameter.")]
    private static async Task RunBatchAsync(SqlTransaction transaction, TenantId tenant, StoredVersion version, string payload, int pathCount, int factCount)
    {
        await using var command = new SqlCommand(SqlNumericPathIndex.InsertSql, transaction.Connection, transaction);
        command.Parameters.Add(SqlTenantWriteLock.ResourceParameter(tenant));
        command.Parameters.Add(SqlParameters.Int("@tenantId", tenant.Value));
        command.Parameters.Add(SqlParameters.UniqueIdentifier("@ehrId", version.EhrId));
        command.Parameters.Add(SqlParameters.UniqueIdentifier("@objectUid", version.ObjectUid));
        command.Parameters.Add(SqlParameters.Int("@trunkVersion", 1));
        command.Parameters.Add(SqlParameters.NVarCharMax("@facts", payload));
        command.Parameters.Add(SqlParameters.Int("@pathCount", pathCount));
        command.Parameters.Add(SqlParameters.Int("@factCount", factCount));
        await command.ExecuteNonQueryAsync();
    }

    private static string Composition(params string[] observations) =>
        $$"""{"_type":"COMPOSITION","archetype_node_id":"{{CompositionArchetype}}","content":[{{string.Join(",", observations)}}]}""";

    private static string Observation(params string[] events) =>
        $$$"""{"_type":"OBSERVATION","archetype_node_id":"{{{ObservationArchetype}}}","data":{"_type":"HISTORY","archetype_node_id":"at0001","events":[{{{string.Join(",", events)}}}]}}""";

    private static string Event(params string[] items) =>
        $$$"""{"_type":"POINT_EVENT","archetype_node_id":"at0002","data":{"_type":"ITEM_TREE","archetype_node_id":"at0003","items":[{{{string.Join(",", items)}}}]}}""";

    private static string Element(string value, string nodeId = "at0004") =>
        nodeId.Length == 0
            ? $$"""{"_type":"ELEMENT","value":{{value}}}"""
            : $$"""{"_type":"ELEMENT","archetype_node_id":"{{nodeId}}","value":{{value}}}""";

    private static string Quantity(string magnitudeLexeme) =>
        $$"""{"_type":"DV_QUANTITY","magnitude":{{magnitudeLexeme}},"units":"mm[Hg]"}""";

    private static async Task InsertCommittedAsync(StoredVersion version, string canonicalJson, TenantId? tenant = null)
    {
        TenantId writer = tenant ?? Tenant;
        await using var connection = new SqlConnection(version.Database);
        await connection.OpenAsync();
        await using SqlTransaction transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        await SqlTenantWriteLock.AcquireAsync(transaction, writer, CancellationToken.None);
        await SqlCompositionNodeIndex.InsertAsync(
            connection, transaction, writer, version.EhrId, version.ObjectUid, 1, canonicalJson, CancellationToken.None);
        await transaction.CommitAsync();
    }

    private static async Task HoldApplockAsync(SqlTransaction transaction, TenantId tenant, string mode)
    {
        await using var command = new SqlCommand(
            "EXEC sys.sp_getapplock @Resource = @lockResource, @LockMode = @mode, @LockOwner = N'Transaction';",
            transaction.Connection,
            transaction);
        command.Parameters.Add(SqlTenantWriteLock.ResourceParameter(tenant));
        command.Parameters.Add(new SqlParameter("@mode", mode));
        await command.ExecuteNonQueryAsync();
    }

    private static Task<bool> IsCompleteAsync(StoredVersion version) =>
        TestSql.ScalarAsync<bool>(
            version.Database,
            "SELECT NumericFactsComplete FROM dbo.ObjectVersion WHERE TenantId = @tenantId AND EhrId = @ehrId AND ObjectUid = @objectUid AND TrunkVersion = 1;",
            ("@tenantId", TenantNumber),
            ("@ehrId", version.EhrId),
            ("@objectUid", version.ObjectUid));

    private static Task<IReadOnlyList<FactRow>> FactsAsync(StoredVersion version) =>
        TestSql.QueryAsync(
            version.Database,
            """
            SELECT f.AnchorOrdinal, f.LeafOrdinal, p.Path, CONVERT(varchar(48), f.ExactValue)
            FROM dbo.NumericFact AS f
            JOIN dbo.NumericPath AS p ON p.TenantId = f.TenantId AND p.PathId = f.PathId
            WHERE f.TenantId = @tenantId AND f.EhrId = @ehrId AND f.ObjectUid = @objectUid AND f.TrunkVersion = 1
            ORDER BY f.AnchorOrdinal, f.LeafOrdinal, p.Path;
            """,
            reader => new FactRow(reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3)),
            ("@tenantId", TenantNumber),
            ("@ehrId", version.EhrId),
            ("@objectUid", version.ObjectUid));

    private static Task<int> NodeCountAsync(StoredVersion version) =>
        TestSql.ScalarAsync<int>(
            version.Database,
            "SELECT COUNT(*) FROM dbo.Node WHERE TenantId = @tenantId AND EhrId = @ehrId AND ObjectUid = @objectUid;",
            ("@tenantId", TenantNumber),
            ("@ehrId", version.EhrId),
            ("@objectUid", version.ObjectUid));

    private static Task<int> PathCountAsync(string database, int tenantId) =>
        TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.NumericPath WHERE TenantId = @tenantId;", ("@tenantId", tenantId));

    private async Task<StoredVersion> StoredVersionAsync()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, CancellationToken.None);
        var version = new StoredVersion(database, Guid.NewGuid(), Guid.NewGuid());
        await StorageRows.InsertFirstVersionAsync(database, TenantNumber, version.EhrId, version.ObjectUid);
        return version;
    }

    private async Task<StoredVersion> StoredVersionWithRootAsync()
    {
        StoredVersion version = await StoredVersionAsync();
        await StorageRows.InsertNodeAsync(version.Database, TenantNumber, version.EhrId, version.ObjectUid, 0, null, "/0/");
        return version;
    }

    private sealed record StoredVersion(string Database, Guid EhrId, Guid ObjectUid);

    private sealed record FactRow(int AnchorOrdinal, int LeafOrdinal, string Path, string? ExactValue);
}
