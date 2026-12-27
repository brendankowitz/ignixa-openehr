// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Ignixa.OpenEhr.Client;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>
/// Whole-object AQL cells on the shipped Web host over SQL Server, the store selected by configuration alone, in a database
/// the test creates and drops: what the query returns is, as JSON, what the canonical GET serves.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerWholeObjectAqlHostTests : IAsyncLifetime
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(30);

    private readonly string _database = $"aql_object_host_{Guid.NewGuid():N}";

    [SqlServerFact]
    public async Task GivenASqlServerStore_WhenWholeObjectsAreQueried_ThenEachEqualsItsCanonicalRead()
    {
        await using WebFactory factory = ClientHosts.LocalDemo()
            .WithSetting("OpenEhr:Api:Aql:Enabled", "true")
            .WithSetting("OpenEhr:Storage:Provider", "SqlServer")
            .WithSetting("OpenEhr:Storage:SqlServer:ConnectionString", DatabaseConnection)
            .WithSetting("OpenEhr:Storage:SqlServer:ApplySchemaOnStartup", "true");
        using HttpClient http = await ReadyClientAsync(factory);
        OpenEhrClient client = ClientHosts.Client(http, factory);
        await client.UploadTemplateAsync(ClientFixtures.EvaluationTemplate);
        string ehrId = (await client.CreateEhrAsync()).ETag!;
        string firstVersion = (await client.CreateCompositionAsync(ehrId, ClientFixtures.Evaluation)).ETag!;
        string versionUid = (await client.UpdateCompositionAsync(
            ehrId, ClientFixtures.ObjectIdOf(firstVersion), firstVersion, ClientFixtures.EvaluationRevised)).ETag!;

        JsonElement composition = await SelectOneAsync(client, "SELECT c FROM EHR e CONTAINS COMPOSITION c");
        JsonElement entry = await SelectOneAsync(client, "SELECT x FROM EHR e CONTAINS COMPOSITION c CONTAINS ENTRY x");
        JsonElement status = await SelectOneAsync(client, "SELECT s FROM EHR e CONTAINS EHR_STATUS s");

        JsonElement readComposition = await GetAsync(http, $"/openehr/v1/ehr/{ehrId}/composition/{versionUid}");
        ShouldBeTheSameJson(composition, readComposition);
        // An ENTRY has no address of its own: it is read inside its composition.
        ShouldBeTheSameJson(entry, readComposition.GetProperty("content")[0]);
        ShouldBeTheSameJson(status, await GetAsync(http, $"/openehr/v1/ehr/{ehrId}/ehr_status"));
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

    private static async Task<JsonElement> SelectOneAsync(OpenEhrClient client, string aql) =>
        (await client.ExecuteAqlAsync(new OpenEhrAqlQuery(aql))).Value.Rows.ShouldHaveSingleItem().ShouldHaveSingleItem();

    // The response body as served, so that nothing the client's RM model would drop or add takes part in the comparison.
    private static async Task<JsonElement> GetAsync(HttpClient http, string path)
    {
        using JsonDocument document = JsonDocument.Parse(await http.GetStringAsync(new Uri(path, UriKind.Relative)));
        return document.RootElement.Clone();
    }

    private static void ShouldBeTheSameJson(JsonElement queried, JsonElement read) =>
        JsonElement.DeepEquals(queried, read).ShouldBeTrue($"The query returned {queried.GetRawText()} and the read {read.GetRawText()}");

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
