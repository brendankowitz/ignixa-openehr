// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;
using Microsoft.Data.SqlClient;
using static Ignixa.OpenEhr.Web.Tests.ClientRoundTrip.ContributionParts;
using static Ignixa.OpenEhr.Web.Tests.ClientRoundTrip.SimplifiedFields;

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>
/// The simplified-format round trip of <see cref="SimplifiedFormatRoundTripTests"/> on the shipped Web host over SQL Server,
/// the store selected by configuration alone, in a database the test creates and drops.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerSimplifiedFormatHostTests : IAsyncLifetime
{
    private const string TemplateId = ClientFixtures.EvaluationTemplateId;
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(30);

    private readonly string _database = $"sdt_host_{Guid.NewGuid():N}";

    [SqlServerFact]
    public async Task GivenASqlServerStore_WhenAFlatCompositionIsCreatedReadUpdatedAndDeletedByContribution_ThenEveryStepRoundTrips()
    {
        await using WebFactory factory = ClientHosts.SimplifiedFormats()
            .WithSetting("OpenEhr:Storage:Provider", "SqlServer")
            .WithSetting("OpenEhr:Storage:SqlServer:ConnectionString", DatabaseConnection)
            .WithSetting("OpenEhr:Storage:SqlServer:ApplySchemaOnStartup", "true");
        using HttpClient http = await ReadyClientAsync(factory);
        OpenEhrClient client = ClientHosts.Client(http, factory);
        await client.UploadTemplateAsync(ClientFixtures.EvaluationTemplate);
        string ehrId = (await client.CreateEhrAsync()).ETag!;
        OpenEhrSimplifiedComposition example = (await client.GetTemplateExampleAsync(TemplateId, OpenEhrSimplifiedFormat.Flat)).Value;

        OpenEhrWriteResponse<OpenEhrSimplifiedComposition> created = await client.CreateSimplifiedCompositionAsync(
            ehrId, TemplateId, example, returnPreference: OpenEhrReturn.Representation);
        string first = created.ETag!;
        string objectUid = ClientFixtures.ObjectIdOf(first);
        OpenEhrResponse<OpenEhrSimplifiedComposition?> read = await client.GetSimplifiedCompositionAsync(ehrId, objectUid, OpenEhrSimplifiedFormat.Structured);
        OpenEhrWriteResponse<OpenEhrSimplifiedComposition> updated = await client.UpdateSimplifiedCompositionAsync(
            ehrId, objectUid, first, TemplateId, WithComposerName(example, "Dr. Revised"));
        OpenEhrWriteResponse<Contribution> deleted = await client.CreateSimplifiedContributionAsync(
            ehrId,
            TemplateId,
            new OpenEhrNewSimplifiedContribution(
                OpenEhrSimplifiedFormat.Flat,
                [OpenEhrSimplifiedVersion.Delete(updated.ETag!, Code("deleted", "523"), Audit("deleted", "523"))],
                Audit("creation", "249")));
        OpenEhrResponse<OpenEhrSimplifiedComposition?> afterDelete = await client.GetSimplifiedCompositionAsync(ehrId, objectUid, OpenEhrSimplifiedFormat.Flat);
        OpenEhrResponse<OpenEhrSimplifiedComposition?> secondVersion = await client.GetSimplifiedCompositionAsync(ehrId, updated.ETag!, OpenEhrSimplifiedFormat.Flat);

        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        Uid(created.Representation.ShouldNotBeNull()).ShouldBe(first);
        read.MediaType.ShouldBe("application/openehr.wt.structured+json");
        read.ETag.ShouldBe(first);
        ComposerName(read.Value.ShouldNotBeNull()).ShouldBe("Example composer");
        updated.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        updated.ETag.ShouldBe(first[..^1] + "2");
        deleted.StatusCode.ShouldBe(HttpStatusCode.Created);
        afterDelete.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        afterDelete.Value.ShouldBeNull();
        ComposerName(secondVersion.Value.ShouldNotBeNull()).ShouldBe("Dr. Revised");
        // Tenant 1 is the shipped single tenant. Its rows are the EHR_STATUS's first version and the composition's created,
        // updated and deleted versions; the deletion is the one version without data.
        (int versions, int deletions) = await ObjectVersionsAsync();
        versions.ShouldBe(4);
        deletions.ShouldBe(1);
    }

    public async Task InitializeAsync()
    {
        if (SqlServerFactAttribute.ServerConnection is { } server)
        {
            await ExecuteAsync(
                """
                DECLARE @sql nvarchar(max) = N'CREATE DATABASE ' + QUOTENAME(@name);
                EXEC sys.sp_executesql @sql;
                """, server);
        }
    }

    public async Task DisposeAsync()
    {
        if (SqlServerFactAttribute.ServerConnection is { } server)
        {
            await ExecuteAsync(
                """
                IF DB_ID(@name) IS NOT NULL
                BEGIN
                    DECLARE @sql nvarchar(max) = N'ALTER DATABASE ' + QUOTENAME(@name)
                        + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + QUOTENAME(@name);
                    EXEC sys.sp_executesql @sql;
                END
                """, server);
        }
    }

    private string DatabaseConnection =>
        new SqlConnectionStringBuilder(SqlServerFactAttribute.ServerConnection) { InitialCatalog = _database }.ConnectionString;

    private async Task<(int Versions, int Deletions)> ObjectVersionsAsync()
    {
        await using var connection = new SqlConnection(DatabaseConnection);
        await connection.OpenAsync();
        await using var command = new SqlCommand(
            "SELECT COUNT(*), COUNT(CASE WHEN DataJson IS NULL THEN 1 END) FROM dbo.ObjectVersion WHERE TenantId = 1;",
            connection);
        await using SqlDataReader reader = await command.ExecuteReaderAsync();
        (await reader.ReadAsync()).ShouldBeTrue();
        return (reader.GetInt32(0), reader.GetInt32(1));
    }

    // The SQL host refuses requests until it has applied the schema and holds the template authority.
    private static async Task<HttpClient> ReadyClientAsync(WebFactory factory)
    {
        HttpClient client = factory.CreateClient();
        using var deadline = new CancellationTokenSource(Deadline);
        while (true)
        {
            using HttpResponseMessage ready = await client.GetAsync("/health/ready", deadline.Token);
            if (ready.IsSuccessStatusCode)
            {
                return client;
            }

            await Task.Delay(100, deadline.Token);
        }
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Callers pass only constant SQL and bind all data.")]
    private async Task ExecuteAsync(string sql, string connectionString)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add(new SqlParameter("@name", SqlDbType.NVarChar, 128) { Value = _database });
        await command.ExecuteNonQueryAsync();
    }
}
