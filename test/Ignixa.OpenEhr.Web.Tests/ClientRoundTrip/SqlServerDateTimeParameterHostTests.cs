// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>
/// Date-time query parameters on the shipped Web host over SQL Server, in a database the test creates and drops: ad hoc
/// and stored queries, by GET and by POST, compare the string a client sends as the instant it names.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerDateTimeParameterHostTests : IAsyncLifetime
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(30);

    private readonly string _database = $"aql_instant_host_{Guid.NewGuid():N}";

    [SqlServerFact]
    public async Task GivenAStoredInstant_WhenAStringParameterNamesItAtAnotherOffset_ThenEveryEndpointComparesByInstant()
    {
        await using WebFactory factory = ClientHosts.LocalDemo()
            .WithSetting("OpenEhr:Api:Aql:Enabled", "true")
            .WithSetting("OpenEhr:Storage:Provider", "SqlServer")
            .WithSetting("OpenEhr:Storage:SqlServer:ConnectionString", DatabaseConnection)
            .WithSetting("OpenEhr:Storage:SqlServer:ApplySchemaOnStartup", "true");
        using HttpClient http = await ReadyClientAsync(factory);
        string ehrId = (await ClientHosts.Client(http, factory).CreateEhrAsync()).ETag!;
        string created = (await RowsAsync(await http.GetAsync(Relative("/query/aql?q=" + Uri.EscapeDataString("SELECT e/time_created/value FROM EHR e")))))
            .ShouldHaveSingleItem()[0].GetString()!;

        // The same instant three hours east, with a comma fraction: as text it equals nothing stored and sorts later.
        string shifted = DateTimeOffset.Parse(created, CultureInfo.InvariantCulture).ToOffset(TimeSpan.FromHours(3))
            .ToString("yyyy-MM-dd'T'HH:mm:ss','fffzzz", CultureInfo.InvariantCulture);
        (string Operator, string[] Expected)[] cases = [("=", [ehrId]), (">=", [ehrId]), ("<", []), ("!=", [])];
        for (int i = 0; i < cases.Length; i++)
        {
            (string op, string[] expected) = cases[i];
            string aql = $"SELECT e/ehr_id/value FROM EHR e WHERE e/time_created/value {op} $at ORDER BY e/time_created/value";
            string stored = $"org.example::created_at/1.0.{i}";
            using var definition = new StringContent(aql, Encoding.UTF8, "text/plain");
            (await http.PutAsync(Relative("/definition/query/" + stored), definition)).IsSuccessStatusCode.ShouldBeTrue();
            string at = "at=" + Uri.EscapeDataString(shifted);
            var parameters = new Dictionary<string, string> { ["at"] = shifted };

            HttpResponseMessage[] responses =
            [
                await http.GetAsync(Relative($"/query/aql?q={Uri.EscapeDataString(aql)}&{at}")),
                await http.PostAsJsonAsync(Relative("/query/aql"), new { q = aql, query_parameters = parameters }),
                await http.GetAsync(Relative($"/query/{stored}?{at}")),
                await http.PostAsJsonAsync(Relative("/query/" + stored), new { offset = 0, fetch = 10, query_parameters = parameters }),
            ];

            foreach (HttpResponseMessage response in responses)
            {
                (await RowsAsync(response)).Select(row => row[0].GetString()).ShouldBe(expected, $"{response.RequestMessage!.Method} {op}");
            }
        }

        using HttpResponseMessage refused = await http.GetAsync(Relative(
            "/query/aql?at=2026-02-30T10:00:00Z&q=" + Uri.EscapeDataString("SELECT e/ehr_id/value FROM EHR e WHERE e/time_created/value = $at")));
        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await refused.Content.ReadAsStringAsync()).ShouldNotContain("2026-02-30");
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

    private static Uri Relative(string path) => new("/openehr/v1" + path, UriKind.Relative);

    private static async Task<JsonElement[][]> RowsAsync(HttpResponseMessage response)
    {
        using (response)
        {
            string body = await response.Content.ReadAsStringAsync();
            response.StatusCode.ShouldBe(HttpStatusCode.OK, body);
            return JsonElement.Parse(body).GetProperty("rows").Deserialize<JsonElement[][]>()!;
        }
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
