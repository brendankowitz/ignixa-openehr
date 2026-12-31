// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>The configured AQL guardrails through the REST API, from the host's configuration to the answer.</summary>
public sealed class AqlGuardrailsHttpTests
{
    private const string Query = "SELECT e/ehr_id/value AS id FROM EHR e";
    private const string AdHoc = "/openehr/v1/query/aql";
    private const string Stored = "/openehr/v1/query/org.example::ehrs/1.0.0";

    // The in-memory store executes no AQL, so its 501 shows that a query passed the guardrails and reached the store.
    [Theory]
    [InlineData("GET", AdHoc)]
    [InlineData("POST", AdHoc)]
    [InlineData("GET", Stored)]
    [InlineData("POST", Stored)]
    public async Task GivenAMaximumFetch_WhenAQueryAsksForMore_ThenItIsRefusedAndTheMaximumItselfIsNot(string method, string path)
    {
        await using WebFactory factory = Host().WithSetting("OpenEhr:Application:AqlGuardrails:MaxFetch", "10");
        using HttpClient client = await ClientWithAStoredQueryAsync(factory);

        using HttpResponseMessage above = await SendAsync(client, method, path, fetch: 11);
        using HttpResponseMessage atMaximum = await SendAsync(client, method, path, fetch: 10);

        await ShouldBeRefusedAsync(above, "fetch exceeds this server's maximum of 10.");
        await ShouldHaveReachedTheStoreAsync(atMaximum);
    }

    [Fact]
    public async Task GivenAMaximumLimit_WhenAQueryStatesMore_ThenItIsRefusedAndTheMaximumItselfIsNot()
    {
        await using WebFactory factory = Host().WithSetting("OpenEhr:Application:AqlGuardrails:MaxLimit", "10");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage above = await client.GetAsync(AdHoc + "?q=" + Uri.EscapeDataString(Query + " LIMIT 11"));
        using HttpResponseMessage atMaximum = await client.GetAsync(AdHoc + "?q=" + Uri.EscapeDataString(Query + " LIMIT 10"));

        await ShouldBeRefusedAsync(above, "The query's LIMIT exceeds this server's maximum of 10.");
        await ShouldHaveReachedTheStoreAsync(atMaximum);
    }

    // Only a store that executes AQL answers with the fetch that was applied, so this one stands in for SQL Server.
    [Theory]
    [InlineData(AdHoc)]
    [InlineData(Stored)]
    public async Task GivenADefaultFetch_WhenAQueryGivesNone_ThenTheAnswerReportsTheDefault(string path)
    {
        var store = FixedAqlExecutor.Rows();
        await using WebFactory factory = ClientHosts.WithAql(store).WithSetting("OpenEhr:Application:AqlGuardrails:DefaultFetch", "5");
        using HttpClient client = await ClientWithAStoredQueryAsync(factory);

        using HttpResponseMessage response = await SendAsync(client, "GET", path, fetch: null);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("meta").GetProperty("fetch").GetInt32().ShouldBe(5);
        store.Calls.ShouldHaveSingleItem().Fetch.ShouldBe(5);
    }

    private static WebFactory Host() => ClientHosts.LocalDemo()
        .WithSetting("OpenEhr:Storage:Provider", "InMemory")
        .WithSetting("OpenEhr:Api:Aql:Enabled", "true");

    private static async Task<HttpClient> ClientWithAStoredQueryAsync(WebFactory factory)
    {
        HttpClient client = factory.CreateClient();
        using var definition = new StringContent(Query, Encoding.UTF8, "text/plain");
        using HttpResponseMessage stored = await client.PutAsync("/openehr/v1/definition/query/org.example::ehrs/1.0.0", definition);
        stored.StatusCode.ShouldBe(HttpStatusCode.OK);
        return client;
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, string method, string path, int? fetch)
    {
        if (method == "GET")
        {
            string query = path == AdHoc ? $"q={Uri.EscapeDataString(Query)}&" : string.Empty;
            return client.GetAsync($"{path}?{query}{(fetch is null ? string.Empty : $"fetch={fetch}")}");
        }

        var body = new Dictionary<string, object?> { ["offset"] = 0, ["fetch"] = fetch, ["query_parameters"] = new Dictionary<string, object?>() };
        if (path == AdHoc)
        {
            body["q"] = Query;
        }

        return client.PostAsJsonAsync(path, body);
    }

    private static async Task ShouldBeRefusedAsync(HttpResponseMessage response, string reason)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("message").GetString().ShouldBe("The request is not valid.");
        body.GetProperty("errors").EnumerateArray().ShouldHaveSingleItem().GetProperty("value").GetString().ShouldBe(reason);
    }

    private static async Task ShouldHaveReachedTheStoreAsync(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.NotImplemented);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("message").GetString().ShouldBe("This server's storage does not execute AQL queries.");
    }
}
