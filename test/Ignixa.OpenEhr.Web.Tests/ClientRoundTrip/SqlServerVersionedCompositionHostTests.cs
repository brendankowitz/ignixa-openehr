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

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>
/// The VERSIONED_COMPOSITION invariants on the shipped Web host over SQL Server, the store selected by configuration alone,
/// in a database the test creates and drops: a composition update whose root archetype differs from the version it follows
/// is refused (422) and nothing reaches the store.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerVersionedCompositionHostTests : IAsyncLifetime
{
    private const string EvaluationArchetypeId = "openEHR-EHR-COMPOSITION.minimal.v1";
    private const string OtherArchetypeId = "openEHR-EHR-COMPOSITION.minimal_other.v1";
    private const string OtherTemplateId = "minimal_evaluation_other.en.v1";

    private const string ArchetypeChanged =
        "The composition's archetype is not its versioned object's: every version of a composition keeps the archetype of the first.";

    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(30);

    private readonly string _database = $"vcomp_host_{Guid.NewGuid():N}";

    [SqlServerFact]
    public async Task GivenASqlServerStore_WhenACompositionIsUpdatedWithAnotherArchetype_ThenItIsRefusedAndNoVersionIsStored()
    {
        await using WebFactory factory = ClientHosts.LocalDemo()
            .WithSetting("OpenEhr:Storage:Provider", "SqlServer")
            .WithSetting("OpenEhr:Storage:SqlServer:ConnectionString", DatabaseConnection)
            .WithSetting("OpenEhr:Storage:SqlServer:ApplySchemaOnStartup", "true");
        using HttpClient http = await ReadyClientAsync(factory);
        OpenEhrClient client = ClientHosts.Client(http, factory);
        await client.UploadTemplateAsync(ClientFixtures.EvaluationTemplate);
        await client.UploadTemplateAsync(OtherTemplate());
        string ehrId = (await client.CreateEhrAsync()).ETag!;
        string first = (await client.CreateCompositionAsync(ehrId, ClientFixtures.Evaluation)).ETag!;
        string objectUid = ClientFixtures.ObjectIdOf(first);

        OpenEhrApiException refused = await Should.ThrowAsync<OpenEhrApiException>(
            () => client.UpdateCompositionAsync(ehrId, objectUid, first, OtherArchetype()));
        OpenEhrResponse<Rm.Composition?> latest = await client.GetCompositionAsync(ehrId, objectUid);

        refused.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        refused.Errors.Select(error => error.Message).ShouldBe([ArchetypeChanged]);
        latest.ETag.ShouldBe(first);
        // Tenant 1 is the shipped single tenant. Its rows are the EHR_STATUS's first version and the composition's first
        // version alone: the refused update wrote none.
        (await ObjectVersionCountAsync(objectUid: null)).ShouldBe(2);
        (await ObjectVersionCountAsync(Guid.Parse(objectUid))).ShouldBe(1);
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

    // The evaluation template with another root archetype under another template id, so that the update below conforms to
    // its template and only the VERSIONED_COMPOSITION rule can refuse it.
    private static string OtherTemplate() =>
        ClientFixtures.EvaluationTemplate
            .Replace(ClientFixtures.EvaluationTemplateId, OtherTemplateId, StringComparison.Ordinal)
            .Replace(EvaluationArchetypeId, OtherArchetypeId, StringComparison.Ordinal);

    // The evaluation composition under the other template, with its root archetype changed in both places the RM holds it.
    private static Rm.Composition OtherArchetype()
    {
        Rm.Composition composition = ClientFixtures.Evaluation;
        composition.ArchetypeNodeId = OtherArchetypeId;
        composition.ArchetypeDetails!.ArchetypeId = new ArchetypeId { Value = OtherArchetypeId };
        composition.ArchetypeDetails.TemplateId = new TemplateId { Value = OtherTemplateId };
        return composition;
    }

    // The ObjectVersion rows of tenant 1: all of them, or those of the versioned object objectUid.
    private async Task<int> ObjectVersionCountAsync(Guid? objectUid)
    {
        await using var connection = new SqlConnection(DatabaseConnection);
        await connection.OpenAsync();
        await using var command = new SqlCommand(
            "SELECT COUNT(*) FROM dbo.ObjectVersion WHERE TenantId = 1 AND (@objectUid IS NULL OR ObjectUid = @objectUid);",
            connection);
        command.Parameters.Add(new SqlParameter("@objectUid", SqlDbType.UniqueIdentifier) { Value = (object?)objectUid ?? DBNull.Value });
        return (int)(await command.ExecuteScalarAsync())!;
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
