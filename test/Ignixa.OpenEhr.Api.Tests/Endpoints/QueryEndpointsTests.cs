// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Ignixa.OpenEhr.Application.Queries;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.OpenEhrRequests;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// <c>GET</c> and <c>POST /query/aql</c> through the real handler; the executor is the in-memory store's (every query
/// is not supported) unless a test replaces it with a <see cref="FakeAqlExecutor"/>.
/// </summary>
public sealed class QueryEndpointsTests
{
    private const string Query = "SELECT e/ehr_id/value AS id FROM EHR e";
    private const string StoreExecutesNoAql = "This server's storage does not execute AQL queries.";
    private const string NotExecutable = "The AQL query uses a construct, value or result size this server cannot execute.";
    private const string Busy = "The server cannot run the query now; retry later.";
    private static readonly string EncodedQuery = Uri.EscapeDataString(Query);

    private readonly ManualClock _clock = new(DateTimeOffset.Parse("2026-12-11T01:02:03.0045+00:00", CultureInfo.InvariantCulture));
    private readonly ConcurrentQueue<object> _requests = new();

    [Theory]
    [InlineData("GET", "/openehr/v1/query/aql?q=SELECT%20e%20FROM%20EHR%20e")]
    [InlineData("POST", "/openehr/v1/query/aql")]
    [InlineData("GET", "/tenant/1/openehr/v1/query/aql?q=SELECT%20e%20FROM%20EHR%20e")]
    [InlineData("POST", "/tenant/1/openehr/v1/query/aql")]
    public async Task GivenAqlNotEnabled_WhenTheQueryRouteIsCalled_Then404AsAnUnmappedRoute(string method, string path)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(new HttpMethod(method), path, method == "POST" ? $$"""{"q":"{{Query}}"}""" : null);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData(false, new[] { "/definition", "/ehr" })]
    [InlineData(true, new[] { "/definition", "/ehr", "/query" })]
    public async Task GivenAqlEnabledOrNot_WhenOptions_ThenQueryIsListedOnlyWhenEnabled(bool enabled, string[] expected)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Api:Aql:Enabled", enabled ? "true" : "false");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendOptionsAsync("/openehr/v1");

        using JsonDocument document = await response.ReadJsonAsync();
        document.RootElement.GetProperty("endpoints").EnumerateArray().Select(endpoint => endpoint.GetString()).ShouldBe(expected);
    }

    [Theory]
    [InlineData("/openehr/v1")]
    [InlineData("/tenant/1/openehr/v1")]
    public async Task GivenTheInMemoryStore_WhenAQueryIsExecuted_Then501WithTheHandlersMessage(string basePath)
    {
        await using OpenEhrFactory factory = Enabled();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage get = await client.SendJsonAsync(HttpMethod.Get, $"{basePath}/query/aql?q={EncodedQuery}");

        (await get.ShouldBeOpenEhrErrorAsync(501)).ShouldBe(StoreExecutesNoAql);
        _requests.ShouldHaveSingleItem().ShouldBeOfType<ExecuteAqlQuery>();
    }

    [Fact]
    public async Task GivenRows_WhenGetWithPaging_Then200WithTheResultSetAndItsMeta()
    {
        FakeAqlExecutor executor = FakeAqlExecutor.Rows("a", "b");
        await using OpenEhrFactory factory = Enabled(executor);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"/openehr/v1/query/aql?q={EncodedQuery}&offset=1&fetch=2");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.ToString().ShouldBe("application/json; charset=utf-8");
        (await response.Content.ReadAsStringAsync()).ShouldBe(
            """{"meta":{"_type":"RESULT_SET","_created":"2026-12-11T01:02:03.004Z","_generator":"Ignixa openEHR","fetch":2,"offset":1,"resultsize":2,"_href":"/openehr/v1/query/aql?q=SELECT%20e%2Fehr_id%2Fvalue%20AS%20id%20FROM%20EHR%20e\u0026offset=1\u0026fetch=2","_schema_version":"1.1.0"},"q":"SELECT e/ehr_id/value AS id FROM EHR e","columns":[{"name":"id","path":"/ehr_id/value"}],"rows":[["a"],["b"]]}""");
        FakeAqlExecutor.Call call = executor.Calls.ShouldHaveSingleItem();
        call.TenantId.ShouldBe(new TenantId(1));
        call.Offset.ShouldBe(1);
        call.Fetch.ShouldBe(2);
        call.Parameters.ShouldBeEmpty();
        call.Query.From.EhrId.ShouldBeNull();
        ExecuteAqlQuery sent = _requests.OfType<ExecuteAqlQuery>().ShouldHaveSingleItem();
        sent.Q.ShouldBe(Query);
        sent.EhrId.ShouldBeNull();
    }

    [Theory]
    [InlineData("/openehr/v1")]
    [InlineData("/tenant/1/openehr/v1")]
    public async Task GivenEitherBase_WhenGet_ThenHrefIsTheRequestPathAndQueryUnderThatBase(string basePath)
    {
        await using OpenEhrFactory factory = Enabled(FakeAqlExecutor.Rows());
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{basePath}/query/aql?q={EncodedQuery}&x=%C3%A9");

        using JsonDocument body = await response.ReadJsonAsync();
        JsonElement meta = body.RootElement.GetProperty("meta");
        meta.GetProperty("_href").GetString().ShouldBe($"{basePath}/query/aql?q={EncodedQuery}&x=%C3%A9");
        meta.GetProperty("_schema_version").GetString().ShouldBe("1.1.0");
        meta.TryGetProperty("fetch", out _).ShouldBeFalse();
        meta.TryGetProperty("offset", out _).ShouldBeFalse();
        meta.GetProperty("resultsize").GetInt32().ShouldBe(0);
    }

    [Fact]
    public async Task GivenQueryParametersInTheQueryString_WhenGet_ThenEachOtherKeyIsAStringParameter()
    {
        FakeAqlExecutor executor = FakeAqlExecutor.Rows();
        await using OpenEhrFactory factory = Enabled(executor);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Get, $"/openehr/v1/query/aql?systolic=140&q={EncodedQuery}&code=at0.64&empty=");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        executor.Calls.ShouldHaveSingleItem().Parameters.ShouldBe(
            new Dictionary<string, object?> { ["systolic"] = "140", ["code"] = "at0.64", ["empty"] = string.Empty },
            ignoreOrder: true);
    }

    public static TheoryData<string, string> MalformedGets => new()
    {
        { string.Empty, "q is required." },
        { "?q=", "q is required." },
        { $"?q={EncodedQuery}&q={EncodedQuery}", "q is given more than once." },
        { $"?q={EncodedQuery}&offset=-1", "offset must be a non-negative integer." },
        { $"?q={EncodedQuery}&offset=1.5", "offset must be a non-negative integer." },
        { $"?q={EncodedQuery}&offset=%201", "offset must be a non-negative integer." },
        { $"?q={EncodedQuery}&offset=", "offset must be a non-negative integer." },
        { $"?q={EncodedQuery}&offset=1&offset=2", "offset is given more than once." },
        { $"?q={EncodedQuery}&fetch=2147483648", "fetch must be a non-negative integer." },
        { $"?q={EncodedQuery}&fetch=%2B1", "fetch must be a non-negative integer." },
        { $"?q={EncodedQuery}&ehr_id=Zq7Secret", "ehr_id is not a UUID." },
        { $"?q={EncodedQuery}&ehr_id=%7B7d44b88c-4199-4bad-97dc-d78268e01398%7D", "ehr_id is not a UUID." },
        { $"?q={EncodedQuery}&ehr_id=7d44b88c-4199-4bad-97dc-d78268e01398&ehr_id=7d44b88c-4199-4bad-97dc-d78268e01398", "ehr_id is given more than once." },
        { $"?q={EncodedQuery}&Zq7Secret=1&Zq7Secret=2", "A query parameter is given more than once." },
        { $"?q={EncodedQuery}&=Zq7Secret", "A query parameter has no name." },
    };

    [Theory]
    [MemberData(nameof(MalformedGets))]
    public async Task GivenAMalformedQueryString_WhenGet_Then400WithAFixedMessageAndNothingIsSent(string query, string error)
    {
        await using OpenEhrFactory factory = Enabled();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"/openehr/v1/query/aql{query}");

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe([error]);
        (await response.Content.ReadAsStringAsync()).ShouldNotContain("Zq7Secret");
        _requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenEhrIdAsBothAQueryParameterAndAHeader_WhenGet_Then400AndNothingIsSent()
    {
        await using OpenEhrFactory factory = Enabled();
        using HttpClient client = factory.CreateClient();
        string ehrId = Guid.NewGuid().ToString("D");

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Get, $"/openehr/v1/query/aql?q={EncodedQuery}&ehr_id={ehrId}", null, Header("openehr-ehr-id", ehrId));

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(["ehr_id is given more than once."]);
        _requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Zq7Secret", "ehr_id is not a UUID.")]
    [InlineData(" 7d44b88c-4199-4bad-97dc-d78268e01398", "ehr_id is not a UUID.")]
    public async Task GivenAMalformedEhrIdHeader_WhenGet_Then400NamingEhrId(string header, string error)
    {
        await using OpenEhrFactory factory = Enabled();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Get, $"/openehr/v1/query/aql?q={EncodedQuery}", null, Header("openehr-ehr-id", header));

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe([error]);
        (await response.Content.ReadAsStringAsync()).ShouldNotContain("Zq7Secret");
        _requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAQueryLongerThanTheBound_WhenGet_Then400NamingTheBoundAndNothingIsSent()
    {
        await using OpenEhrFactory factory = Enabled().WithSetting("OpenEhr:Api:Aql:MaxQueryLength", "38");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage atBound = await client.SendJsonAsync(HttpMethod.Get, $"/openehr/v1/query/aql?q={EncodedQuery}");
        using HttpResponseMessage over = await client.SendJsonAsync(HttpMethod.Get, $"/openehr/v1/query/aql?q={EncodedQuery}%20");

        Query.Length.ShouldBe(38);
        (await atBound.ShouldBeOpenEhrErrorAsync(501)).ShouldBe(StoreExecutesNoAql);
        (await over.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(["q is longer than 38 characters."]);
        _requests.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData("&a=1&b=2", true)]
    [InlineData("&a=1&b=2&c=3", false)]
    [InlineData("&offset=1&fetch=1&ehr_id=7d44b88c-4199-4bad-97dc-d78268e01398&a=1&b=2&c=3", false)]
    [InlineData("&a=1&b=2&c=3&d=4&e=5&f=6&g=7", false)]
    public async Task GivenMoreQueryParametersThanTheBound_WhenGet_Then400NamingTheBound(string extra, bool accepted)
    {
        await using OpenEhrFactory factory = Enabled(FakeAqlExecutor.Rows()).WithSetting("OpenEhr:Api:Aql:MaxQueryParameters", "2");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"/openehr/v1/query/aql?q={EncodedQuery}{extra}");

        if (accepted)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }
        else
        {
            (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(["query_parameters has more than 2 items."]);
            _requests.ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task GivenAQueryParameterValueLongerThanTheBound_WhenGet_Then400NamingTheBoundButNotTheValue()
    {
        await using OpenEhrFactory factory = Enabled(FakeAqlExecutor.Rows()).WithSetting("OpenEhr:Api:Aql:MaxQueryParameterValueLength", "9");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage atBound = await client.SendJsonAsync(HttpMethod.Get, $"/openehr/v1/query/aql?q={EncodedQuery}&a=Zq7Secret");
        using HttpResponseMessage over = await client.SendJsonAsync(HttpMethod.Get, $"/openehr/v1/query/aql?q={EncodedQuery}&a=Zq7Secret1");

        atBound.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await over.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(["A query_parameters value is longer than 9 characters."]);
        (await over.Content.ReadAsStringAsync()).ShouldNotContain("Zq7Secret");
    }

    [Fact]
    public async Task GivenAnEhrIdOfNoEhr_WhenGet_Then404AndTheExecutorIsNotCalled()
    {
        FakeAqlExecutor executor = FakeAqlExecutor.Rows();
        await using OpenEhrFactory factory = Enabled(executor);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Get, $"/openehr/v1/query/aql?q={EncodedQuery}&ehr_id=7d44b88c-4199-4bad-97dc-d78268e01398");

        (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR was not found.");
        executor.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAnEhrIdInTheQueryStringOrTheHeader_WhenGet_ThenTheQueryIsScopedToThatEhr()
    {
        FakeAqlExecutor executor = FakeAqlExecutor.Rows();
        await using OpenEhrFactory factory = Enabled(executor);
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();

        using HttpResponseMessage byQuery = await client.SendJsonAsync(HttpMethod.Get, $"/openehr/v1/query/aql?q={EncodedQuery}&ehr_id={ehrId}");
        using HttpResponseMessage byHeader = await client.SendJsonAsync(
            HttpMethod.Get, $"/openehr/v1/query/aql?q={EncodedQuery}", null, Header("openehr-ehr-id", ehrId.ToUpperInvariant()));

        byQuery.StatusCode.ShouldBe(HttpStatusCode.OK);
        byHeader.StatusCode.ShouldBe(HttpStatusCode.OK);
        _requests.OfType<ExecuteAqlQuery>().Select(request => request.EhrId).ShouldBe([Guid.Parse(ehrId), Guid.Parse(ehrId)]);
        executor.Calls.Count.ShouldBe(2);
        executor.Calls.ShouldAllBe(call => call.Query.From.EhrId != null);
    }

    [Fact]
    public async Task GivenAnEhrIdForAQueryNotStartingWithAnEhr_WhenGet_Then400WithTheHandlersMessage()
    {
        await using OpenEhrFactory factory = Enabled(FakeAqlExecutor.Rows());
        using HttpClient client = factory.CreateClient();
        string query = Uri.EscapeDataString("SELECT c/uid/value FROM COMPOSITION c");

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Get, $"/openehr/v1/query/aql?q={query}&ehr_id=7d44b88c-4199-4bad-97dc-d78268e01398");

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(
            ["ehr_id applies only to a query whose FROM starts with an EHR that names no EHR id."]);
    }

    [Fact]
    public async Task GivenAQueryThatDoesNotParse_WhenGet_Then400NamingOnlyTheLineAndColumn()
    {
        await using OpenEhrFactory factory = Enabled(FakeAqlExecutor.Rows());
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Get, $"/openehr/v1/query/aql?q={Uri.EscapeDataString("SELECT e/ehr_id/value\nFROM Zq7Secret(")}");

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(["The AQL query is not valid (line 2, column 15)."]);
        (await response.Content.ReadAsStringAsync()).ShouldNotContain("Zq7Secret");
    }

    [Fact]
    public async Task GivenTheStoreRefusesTheQuery_WhenGet_Then400WithAFixedMessageNotTheReason()
    {
        await using OpenEhrFactory factory = Enabled(new FakeAqlExecutor(new AqlExecutionResult.NotSupported("Zq7Secret is not supported.")));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"/openehr/v1/query/aql?q={EncodedQuery}");

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe([NotExecutable]);
        (await response.Content.ReadAsStringAsync()).ShouldNotContain("Zq7Secret");
    }

    [Fact]
    public async Task GivenTheStoreIsBusy_WhenGet_Then503WithRetryAfter()
    {
        await using OpenEhrFactory factory = Enabled(new FakeAqlExecutor(new AqlExecutionResult.Busy()));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"/openehr/v1/query/aql?q={EncodedQuery}");

        (await response.ShouldBeOpenEhrErrorAsync(503)).ShouldBe(Busy);
        response.Headers.RetryAfter!.ToString().ShouldBe("1");
    }

    [Fact]
    public async Task GivenAStoreThatExecutesNoAql_WhenGet_Then501()
    {
        await using OpenEhrFactory factory = Enabled(
            new FakeAqlExecutor(new AqlExecutionResult.NotSupported("Zq7Secret") { Scope = AqlNotSupportedScope.Store }));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"/openehr/v1/query/aql?q={EncodedQuery}");

        (await response.ShouldBeOpenEhrErrorAsync(501)).ShouldBe(StoreExecutesNoAql);
    }

    [Theory]
    [InlineData("GET")]
    public async Task GivenAnAcceptWithoutJson_WhenTheQueryRouteIsCalled_Then406AndNothingIsSent(string method)
    {
        await using OpenEhrFactory factory = Enabled(FakeAqlExecutor.Rows());
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(
            new HttpMethod(method),
            $"/openehr/v1/query/aql?q={EncodedQuery}",
            method == "POST" ? $$"""{"q":"{{Query}}"}""" : null,
            Header("Accept", "application/xml"));

        await response.ShouldBeOpenEhrErrorAsync(406);
        _requests.ShouldBeEmpty();
    }

    private OpenEhrFactory Enabled(FakeAqlExecutor? executor = null)
    {
        OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithSetting("OpenEhr:Api:Aql:Enabled", "true")
            .WithContainer(_clock.Register)
            .WithContainer(builder => RecordingMediator.Register(builder, _requests));

        return executor is null ? factory : factory.WithContainer(executor.Register);
    }
}
