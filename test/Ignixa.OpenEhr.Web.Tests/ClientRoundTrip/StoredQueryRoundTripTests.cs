// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Text.Json;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Client;

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>
/// Stored queries through the client against the real host. The in-memory store executes no AQL, so executions run on a
/// <see cref="FixedAqlExecutor"/> behind the real handlers.
/// </summary>
public sealed class StoredQueryRoundTripTests
{
    private const string Name = "org.example::vitals";
    private const string Aql = "SELECT e/ehr_id/value FROM EHR e";

    [Fact]
    public async Task GivenNoStoredQueries_WhenStoredWithoutAndWithPartialVersions_ThenEachAssignedVersionIsParsedFromLocation()
    {
        await using WebFactory factory = ClientHosts.WithAql(FixedAqlExecutor.Rows());
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);

        OpenEhrResponse<OpenEhrStoredQueryVersion> first = await client.StoreQueryAsync(Name, Aql);
        OpenEhrResponse<OpenEhrStoredQueryVersion> patch = await client.StoreQueryAsync(Name, Aql, "1.0");
        OpenEhrResponse<OpenEhrStoredQueryVersion> minor = await client.StoreQueryAsync(Name, Aql, "1");
        OpenEhrResponse<OpenEhrStoredQueryVersion> major = await client.StoreQueryAsync(Name, Aql, "2");
        OpenEhrResponse<OpenEhrStoredQueryVersion> exact = await client.StoreQueryAsync(Name, Aql, "3.1.4");

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        first.Location.ShouldNotBeNull();
        (first.Value.Name, first.Value.Version).ShouldBe((Name, "1.0.0"));
        (patch.Value.Name, patch.Value.Version).ShouldBe((Name, "1.0.1"));
        (minor.Value.Name, minor.Value.Version).ShouldBe((Name, "1.0.2"));
        (major.Value.Name, major.Value.Version).ShouldBe((Name, "2.0.0"));
        (exact.Value.Name, exact.Value.Version).ShouldBe((Name, "3.1.4"));
    }

    [Fact]
    public async Task GivenAStoredVersion_WhenTheSameExactVersionIsStoredAgain_Then409SurfacesAsAnApiException()
    {
        await using WebFactory factory = ClientHosts.WithAql(FixedAqlExecutor.Rows());
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        await client.StoreQueryAsync(Name, Aql, "1.0.0");

        OpenEhrApiException duplicate = await Should.ThrowAsync<OpenEhrApiException>(() => client.StoreQueryAsync(Name, Aql, "1.0.0"));

        duplicate.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        duplicate.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
    }

    [Fact]
    public async Task GivenStoredQueriesInTwoNamespaces_WhenListedWithAndWithoutAPattern_ThenOnlyTheMatchingVersionsAreReturned()
    {
        await using WebFactory factory = ClientHosts.WithAql(FixedAqlExecutor.Rows());
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        await client.StoreQueryAsync(Name, Aql, "1.0.0");
        await client.StoreQueryAsync(Name, Aql, "1.2.0");
        await client.StoreQueryAsync("org.example::labs", Aql, "1.0.0");
        await client.StoreQueryAsync("org.other::vitals", Aql, "1.0.0");

        OpenEhrResponse<IReadOnlyList<OpenEhrStoredQuery>> all = await client.ListStoredQueriesAsync();
        OpenEhrResponse<IReadOnlyList<OpenEhrStoredQuery>> byNamespace = await client.ListStoredQueriesAsync("org.example");
        OpenEhrResponse<IReadOnlyList<OpenEhrStoredQuery>> byName = await client.ListStoredQueriesAsync(Name);

        Listed(all.Value).ShouldBe(["org.example::labs@1.0.0", "org.example::vitals@1.0.0", "org.example::vitals@1.2.0", "org.other::vitals@1.0.0"], ignoreOrder: true);
        Listed(byNamespace.Value).ShouldBe(["org.example::labs@1.0.0", "org.example::vitals@1.0.0", "org.example::vitals@1.2.0"], ignoreOrder: true);
        Listed(byName.Value).ShouldBe(["org.example::vitals@1.0.0", "org.example::vitals@1.2.0"], ignoreOrder: true);
        byName.Value.ShouldAllBe(query => query.Type == "AQL" && query.Query == Aql);
    }

    [Fact]
    public async Task GivenStoredVersions_WhenReadWithPartialVersions_ThenTheHighestMatchIsReturnedAndAMissingOneIs404()
    {
        await using WebFactory factory = ClientHosts.WithAql(FixedAqlExecutor.Rows());
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        await client.StoreQueryAsync(Name, Aql, "1.0.0");
        await client.StoreQueryAsync(Name, Aql, "1.2.0");
        await client.StoreQueryAsync(Name, "SELECT e/ehr_id/value FROM EHR e LIMIT 1", "2.0.0");

        OpenEhrResponse<OpenEhrStoredQuery> major = await client.GetStoredQueryAsync(Name, "1");
        OpenEhrResponse<OpenEhrStoredQuery> minor = await client.GetStoredQueryAsync(Name, "1.0");
        OpenEhrResponse<OpenEhrStoredQuery> exact = await client.GetStoredQueryAsync(Name, "2.0.0");
        OpenEhrApiException missing = await Should.ThrowAsync<OpenEhrApiException>(() => client.GetStoredQueryAsync(Name, "3"));

        (major.Value.Version, major.Value.Query).ShouldBe(("1.2.0", Aql));
        minor.Value.Version.ShouldBe("1.0.0");
        (exact.Value.Name, exact.Value.Type, exact.Value.Query).ShouldBe((Name, "AQL", "SELECT e/ehr_id/value FROM EHR e LIMIT 1"));
        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        missing.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenAStoredQueryAndAnEhr_WhenExecutedWithParameters_ThenRowsComeBackAndTheExecutorSeesThePagingParametersAndEhrScope(bool post)
    {
        FixedAqlExecutor executor = FixedAqlExecutor.Rows("row-a", "row-b");
        await using WebFactory factory = ClientHosts.WithAql(executor);
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        string ehrId = (await client.CreateEhrAsync()).ETag!;
        await client.StoreQueryAsync(Name, "SELECT e/ehr_id/value FROM EHR e WHERE e/ehr_id/value != $skip AND e/ehr_id/value != $other", "1.0.0");
        var request = new OpenEhrStoredQueryRequest(Name)
        {
            Version = "1",
            EhrId = ehrId,
            Offset = 2,
            Fetch = 3,
            Parameters = new Dictionary<string, object> { ["skip"] = "p1", ["other"] = 5 },
        };

        OpenEhrResponse<OpenEhrResultSet> result = post
            ? await client.ExecuteStoredQueryAsync(request)
            : await client.ExecuteStoredQueryWithGetAsync(request);

        result.StatusCode.ShouldBe(HttpStatusCode.OK);
        result.Value.Name.ShouldBe(Name);
        result.Value.Columns.Select(column => (column.Name, column.Path)).ShouldBe([("id", "/ehr_id/value")]);
        result.Value.Rows.Select(row => row.Single().GetString()).ShouldBe(["row-a", "row-b"]);
        FixedAqlExecutor.Call call = executor.Calls.ShouldHaveSingleItem();
        (call.Offset, call.Fetch).ShouldBe((2, 3));
        call.Parameters.Keys.ShouldBe(["skip", "other"], ignoreOrder: true);
        call.Parameters["skip"].ShouldBe("p1");
        if (post)
        {
            // A JSON number reaches the executor as the number it was, not as text.
            JsonElement other = call.Parameters["other"].ShouldBeOfType<JsonElement>();
            other.ValueKind.ShouldBe(JsonValueKind.Number);
            other.GetInt32().ShouldBe(5);
        }
        else
        {
            // A query-string value has no type, so GET delivers it as text.
            call.Parameters["other"].ShouldBe("5");
        }

        call.Query.From.EhrId.ShouldNotBeNull().Value.ShouldBeOfType<AqlStringLiteral>().Value.ShouldBe(ehrId);
    }

    private static string[] Listed(IReadOnlyList<OpenEhrStoredQuery> queries) => [.. queries.Select(query => $"{query.Name}@{query.Version}")];
}
