// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Xml.Linq;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

[Trait("Category", "Integration")]
public sealed class SqlServerTemplateMigrationTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const int LegacySeedVersion = 4;
    private const int PreviousVersion = 5;
    private const string RevisionSql = "SELECT LOWER(CONVERT(char(64), Revision, 2)) FROM dbo.Template WHERE TenantId = 1 AND TemplateId = @id;";
    private static readonly TenantId Tenant = new(1);

    [SqlServerFact]
    public async Task GivenLegacyHistoryWithoutATemplateRow_WhenMigrated_ThenTheLiteralIdStillBlocksRemoval()
    {
        string database = await CreateLegacyDatabaseAsync(LegacySeedVersion);
        string id = new string('x', 4100) + "\"\\\t\U0001f600 ";
        await SeedHistoryAsync(database, id);
        await SchemaDeployer.DeployAsync(database, PreviousVersion, CancellationToken.None);

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, "SELECT TemplateId FROM dbo.CompositionTemplateReference ORDER BY TrunkVersion;"))
            .ShouldBe([id, "different"]);
        ITemplateStore templates = new SqlServerOpenEhrStore(_ => database);
        ITemplateLifecycle lifecycle = templates.ShouldBeAssignableTo<ITemplateLifecycle>();
        var historical = new TemplateRecord(id, "old", null, null, DateTimeOffset.UnixEpoch);
        (await templates.AddAsync(Tenant, historical, CancellationToken.None)).ShouldBeTrue();
        (await lifecycle.ReplaceAsync(Tenant, new(id, "old", "ignored", null, DateTimeOffset.UtcNow), CancellationToken.None))
            .ShouldBe(new TemplateChangeResult.Unchanged(historical));
        (await lifecycle.ReplaceAsync(Tenant, new(id, "new", null, null, DateTimeOffset.UnixEpoch), CancellationToken.None))
            .ShouldBeOfType<TemplateChangeResult.Referenced>();
        (await lifecycle.DeleteAsync(Tenant, id, CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Referenced>();

        string unpaddedId = id[..^1];
        (await templates.AddAsync(Tenant, new(unpaddedId, "old", null, null, DateTimeOffset.UnixEpoch), CancellationToken.None)).ShouldBeTrue();
        (await lifecycle.DeleteAsync(Tenant, unpaddedId, CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Deleted>();
    }

    [SqlServerFact]
    public async Task GivenLegacyOptVectors_WhenMigrated_ThenRevisionsMatchStrictUtf8WithoutChangingText()
    {
        string database = await CreateLegacyDatabaseAsync();
        string[] texts = ["", "\uFEFF<opt>\r\né e\u0301 \U0001f600</opt>\r\n", "<opt>\n�</opt> ", AllUnicodeScalars()];
        for (int i = 0; i < texts.Length; i++)
        {
            await SeedLegacyTemplateAsync(database, $"v{i}", texts[i]);
        }

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        for (int i = 0; i < texts.Length; i++)
        {
            string id = $"v{i}";
            (await TestSql.ScalarAsync<string>(database, RevisionSql, ("@id", id)))
                .ShouldBe(TemplateRevision.Of(texts[i]).Value);
            // Read the stored text directly: the deliberate empty legacy vector predates the port's input validation.
            (await TestSql.ScalarAsync<string>(
                database, "SELECT OptXml FROM dbo.Template WHERE TenantId = 1 AND TemplateId = @id;", ("@id", id)))
                .ShouldBe(texts[i]);
        }
    }

    [SqlServerTheory]
    [InlineData("FFFE0D000A0000D84100")] // Lone high surrogate before A.
    [InlineData("FFFE0D000A00410000DC")] // Lone low surrogate after A.
    public async Task GivenInvalidStoredUtf16_WhenMigrated_ThenNoSchemaOrLedgerChangeCommits(string invalidHex)
    {
        string database = await CreateLegacyDatabaseAsync();
        const string ledgerSql =
            "SELECT CONCAT(Version, N':', Name, N':', CONVERT(nvarchar(40), AppliedAtUtc, 126)) FROM dbo.SchemaVersion ORDER BY Version;";
        IReadOnlyList<string> before = await TestSql.StringsAsync(database, ledgerSql);
        await SeedLegacyTemplateAsync(database, "bad", "valid before corruption");
        await TestSql.ExecuteAsync(
            database, "UPDATE dbo.Template SET OptXml = CONVERT(nvarchar(max), @invalidUtf16);",
            ("@invalidUtf16", Convert.FromHexString(invalidHex)));

        SqlException error = await Should.ThrowAsync<SqlException>(() => SchemaDeployer.DeployAsync(database, CancellationToken.None));

        error.Number.ShouldBe(51005);
        (await TestSql.StringsAsync(database, ledgerSql)).ShouldBe(before);
        (await TestSql.ScalarAsync<int>(database, "SELECT IIF(COL_LENGTH('dbo.Template', 'Revision') IS NULL, 0, 1);")).ShouldBe(0);
        (await TestSql.ScalarAsync<string>(database, "SELECT CONVERT(varchar(max), CONVERT(varbinary(max), OptXml), 2) FROM dbo.Template;"))
            .ShouldBe(invalidHex);
    }

    [SqlServerFact]
    public async Task GivenBackfilledHistory_WhenCheckingUse_ThenActualPlanSeeksOnTenantAndIdHash()
    {
        string database = await CreateLegacyDatabaseAsync(LegacySeedVersion);
        await SeedHistoryAsync(database, "historical");
        await SchemaDeployer.DeployAsync(database, PreviousVersion, CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, CancellationToken.None);
        await using var connection = new SqlConnection(database);
        await connection.OpenAsync();
        await using var command = new SqlCommand("SET STATISTICS XML ON; " + SqlServerOpenEhrStore.IsTemplateInUseSql, connection);
        command.Parameters.Add(SqlParameters.Int("@tenantId", 1));
        command.Parameters.Add(SqlParameters.BigInt("@templateKey", 0));
        command.Parameters.Add(SqlParameters.NVarCharMax("@templateId", "historical"));

        await using SqlDataReader reader = await command.ExecuteReaderAsync();
        (await reader.ReadAsync()).ShouldBeTrue();
        reader.GetBoolean(0).ShouldBeTrue();
        (await reader.NextResultAsync()).ShouldBeTrue();
        (await reader.ReadAsync()).ShouldBeTrue();
        XDocument actualPlan = XDocument.Parse(reader.GetString(0));
        XNamespace ns = actualPlan.Root!.Name.Namespace;
        XElement seek = actualPlan.Descendants(ns + "RelOp").Single(op =>
            (string?)op.Attribute("PhysicalOp") == "Index Seek"
            && op.Element(ns + "IndexScan")?.Element(ns + "Object")?.Attribute("Index")?.Value
                == "[IX_CompositionTemplateReference_TemplateId]");

        seek.Descendants(ns + "RunTimeCountersPerThread").ShouldNotBeEmpty();
        seek.Descendants(ns + "RangeColumns").SelectMany(range => range.Elements(ns + "ColumnReference"))
            .Select(column => (string?)column.Attribute("Column")).ShouldBe(["TenantId", "TemplateIdHash"]);
        actualPlan.Descendants(ns + "Predicate").Any(predicate =>
            predicate.ToString().Contains("datalength", StringComparison.OrdinalIgnoreCase)
            && predicate.Descendants(ns + "ColumnReference").Any(column => (string?)column.Attribute("Column") == "TemplateId"))
            .ShouldBeTrue();
    }

    [SqlServerFact]
    public async Task GivenTemplateWrites_WhenAddedAndReplaced_ThenThePersistedRevisionFollowsTheStoredText()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, CancellationToken.None);
        ITemplateStore store = new SqlServerOpenEhrStore(_ => database);
        var template = new TemplateRecord("opt", "\uFEFF<opt>\r\n\U0001f600</opt>", null, null, DateTimeOffset.UnixEpoch);
        var replacement = new TemplateRecord("opt", "<opt>\né e\u0301</opt>", null, null, DateTimeOffset.UnixEpoch);

        (await store.AddAsync(Tenant, template, CancellationToken.None)).ShouldBeTrue();
        (await TestSql.ScalarAsync<string>(database, RevisionSql, ("@id", "opt")))
            .ShouldBe(TemplateRevision.Of(template.OptXml).Value);
        (await store.AddAsync(Tenant, replacement, CancellationToken.None)).ShouldBeFalse();
        (await TestSql.ScalarAsync<string>(database, RevisionSql, ("@id", "opt")))
            .ShouldBe(TemplateRevision.Of(template.OptXml).Value);
        ITemplateLifecycle lifecycle = store.ShouldBeAssignableTo<ITemplateLifecycle>();
        (await lifecycle.ReplaceAsync(Tenant, replacement, CancellationToken.None)).ShouldBe(new TemplateChangeResult.Replaced(template));
        (await TestSql.ScalarAsync<string>(database, RevisionSql, ("@id", "opt")))
            .ShouldBe(TemplateRevision.Of(replacement.OptXml).Value);
    }

    private static Task SeedLegacyTemplateAsync(string database, string id, string text) =>
        TestSql.ExecuteAsync(
            database,
            """
            INSERT dbo.Template (TenantId, TemplateId, OptXml, CreatedTimestamp)
            VALUES (1, @id, @text, SYSUTCDATETIME());
            """,
            ("@id", id),
            ("@text", text));

    private static Task SeedHistoryAsync(string database, string id)
    {
        var ehr = Guid.NewGuid();
        var composition = Guid.NewGuid();
        var status = Guid.NewGuid();
        VersionWrite first = OpenEhrTestWrites.CreateCompositionVersion(composition, OpenEhrTestRm.At(1), templateId: id);
        VersionWrite second = OpenEhrTestWrites.UpdateCompositionVersion(composition, 2, OpenEhrTestRm.At(2), templateId: "different");
        EhrStatus statusData = OpenEhrTestRm.EhrStatus();
        statusData.Uid = OpenEhrTestRm.VersionId(status, 1);
        statusData.ArchetypeDetails = new Archetyped
        {
            ArchetypeId = new ArchetypeId { Value = statusData.ArchetypeNodeId },
            TemplateId = new TemplateId { Value = "not-a-composition" },
            RmVersion = "1.1.0",
        };

        // Use the writer's canonical serialization but seed the version-4 rows directly. Future writers will
        // require DomainPorts at commit time, so this fixture must not call them against a pre-upgrade schema.
        return TestSql.ExecuteAsync(
            database,
            """
            DECLARE @contribution uniqueidentifier = NEWID(), @now datetime2 = SYSUTCDATETIME();
            INSERT dbo.Ehr VALUES (1, @ehr, @systemId, @now, @status);
            INSERT dbo.VersionedObject VALUES (1, @ehr, @composition, 1, @now), (1, @ehr, @status, 2, @now);
            INSERT dbo.Contribution VALUES (1, @ehr, @contribution, N'{}', @now);
            INSERT dbo.ObjectVersion
            SELECT 1, @ehr, v.ObjectUid, v.Trunk, CONCAT(v.ObjectUid, N'::', @systemId, N'::', v.Trunk),
                CASE WHEN v.Trunk > 1 THEN CONCAT(v.ObjectUid, N'::', @systemId, N'::', v.Trunk - 1) END,
                @contribution, v.Ordinal, N'{}', v.LifecycleState, @now, v.Payload, v.IsLatest
            FROM (VALUES
                (@composition, 1, 0, @firstPayload, 0, @complete),
                (@composition, 2, 1, @secondPayload, 0, @complete),
                (@composition, 3, 2, NULL, 1, @deleted),
                (@status, 1, 3, @statusPayload, 1, @complete)
            ) v(ObjectUid, Trunk, Ordinal, Payload, IsLatest, LifecycleState);
            """,
            ("@ehr", ehr),
            ("@composition", composition),
            ("@status", status),
            ("@systemId", OpenEhrTestRm.SystemId),
            ("@firstPayload", OpenEhrJson.Serialize(first.Data!)),
            ("@secondPayload", OpenEhrJson.Serialize(second.Data!)),
            ("@statusPayload", OpenEhrJson.Serialize(statusData)),
            ("@complete", OpenEhrTerms.Complete),
            ("@deleted", OpenEhrTerms.LifecycleDeleted));
    }

    private static string AllUnicodeScalars()
    {
        var result = new StringBuilder();
        Span<char> buffer = stackalloc char[2];
        for (int scalar = 0; scalar <= 0x10ffff; scalar++)
        {
            if (Rune.TryCreate(scalar, out Rune rune))
            {
                result.Append(buffer[..rune.EncodeToUtf16(buffer)]);
            }
        }

        return result.ToString();
    }

    private async Task<string> CreateLegacyDatabaseAsync(int version = PreviousVersion)
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, version, CancellationToken.None);
        return database;
    }
}
