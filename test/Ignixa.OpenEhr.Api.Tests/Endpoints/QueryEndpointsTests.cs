// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.Queries;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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
    private const string RefusalJson =
        """{"message":"The request is not valid.","code":400,"errors":[{"_type":"DV_CODED_TEXT","value":"The AQL query uses a construct, value or result size this server cannot execute.","defining_code":{"terminology_id":{"value":"local"},"code_string":"400"}}]}""";
    private const string ResultLimitJson =
        """{"message":"The request is not valid.","code":400,"errors":[{"_type":"DV_CODED_TEXT","value":"The result of the AQL query is above this server\u0027s row or size limit; select fewer or smaller values, or page with a smaller LIMIT or fetch.","defining_code":{"terminology_id":{"value":"local"},"code_string":"400"}}]}""";
    private const string Busy = "The server cannot run the query now; retry later.";
    private const string NotJsonObject = "The request body is not a JSON object.";
    private const string UnknownAttribute = "The request body has an attribute other than q, offset, fetch and query_parameters.";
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
    [InlineData("/openehr/v1")]
    [InlineData("/tenant/1/openehr/v1")]
    public async Task GivenTheInMemoryStore_WhenAQueryIsExecuted_Then501WithTheHandlersMessage(string basePath)
    {
        await using OpenEhrFactory factory = Enabled();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage get = await client.SendJsonAsync(HttpMethod.Get, $"{basePath}/query/aql?q={EncodedQuery}");
        using HttpResponseMessage post = await client.SendJsonAsync(HttpMethod.Post, $"{basePath}/query/aql", $$"""{"q":"{{Query}}"}""");

        (await get.ShouldBeOpenEhrErrorAsync(501)).ShouldBe(StoreExecutesNoAql);
        (await post.ShouldBeOpenEhrErrorAsync(501)).ShouldBe(StoreExecutesNoAql);
        _requests.Count.ShouldBe(2);
        _requests.ShouldAllBe(request => request is ExecuteAqlQuery);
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
        { $"?q={EncodedQuery}&offset=1%00", "offset must be a non-negative integer." },
        { $"?q={EncodedQuery}&fetch=5%00%00", "fetch must be a non-negative integer." },
        { $"?q={EncodedQuery}&offset=%001", "offset must be a non-negative integer." },
        { $"?q={EncodedQuery}&fetch=00000000005", "fetch must be a non-negative integer." },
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
    public async Task GivenTooManyGetQueryKeysAndAnInvalidOffset_WhenGet_ThenTheKeyCountIsCheckedFirst()
    {
        await using OpenEhrFactory factory = Enabled().WithSetting("OpenEhr:Api:Aql:MaxQueryParameters", "2");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Get,
            $"/openehr/v1/query/aql?q={EncodedQuery}&offset=bad&a=1&b=2&c=3&d=4");

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(
            ["query_parameters has more than 2 items."]);
        _requests.ShouldBeEmpty();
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
        (await response.Content.ReadAsByteArrayAsync()).ShouldBe(Encoding.UTF8.GetBytes(RefusalJson));
    }

    [Fact]
    public async Task GivenAResultAboveTheStoresLimit_WhenGet_Then400WithItsOwnFixedMessageNotTheReason()
    {
        await using OpenEhrFactory factory = Enabled(
            new FakeAqlExecutor(new AqlExecutionResult.NotSupported("Zq7Secret is larger than 8388608 bytes.") { IsResultLimit = true }));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"/openehr/v1/query/aql?q={EncodedQuery}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).ShouldBe(ResultLimitJson);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenTheStoreRefusesAFeature_WhenGet_ThenItIsNamedOnlyWhenPublic(bool isPublic)
    {
        await using OpenEhrFactory factory = Enabled(new FakeAqlExecutor(
            new AqlExecutionResult.NotSupported("Zq7Secret") { Feature = AqlFeature.OrderBy, IsFeaturePublic = isPublic }));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"/openehr/v1/query/aql?q={EncodedQuery}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).ShouldBe(
            isPublic ? RefusalJson[..^1] + ""","unsupportedFeature":"OrderBy"}""" : RefusalJson);
    }

    // One literal sentence per reason code; the code list must stay complete, so a new one fails here until it has a sentence.
    public static TheoryData<AqlUnsupportedReason, string> ReasonSentences => new()
    {
        { AqlUnsupportedReason.Unspecified, "The AQL query uses a construct, value or result size this server cannot execute." },
        { AqlUnsupportedReason.Feature, "The AQL query uses a language feature this server does not support." },
        { AqlUnsupportedReason.Containment, "The AQL query uses a class expression, containment or version selector in FROM that this server does not support." },
        { AqlUnsupportedReason.Predicate, "The AQL query uses a predicate that this server does not support where it stands." },
        { AqlUnsupportedReason.Path, "The AQL query uses a path or variable that this server does not support." },
        { AqlUnsupportedReason.RepeatedPath, "The AQL query uses a repeated attribute, or a path that can reach several values, where this server supports only a single value." },
        { AqlUnsupportedReason.StructuredValue, "The AQL query uses a whole object or structured value in a place where this server supports only scalar values; use a scalar path inside it." },
        { AqlUnsupportedReason.Comparison, "The AQL query uses a comparison that this server does not support for these operands." },
        { AqlUnsupportedReason.Value, "The AQL query uses a literal or parameter value that is missing, null or not one this server can compare exactly." },
        { AqlUnsupportedReason.LikePattern, "The AQL query uses LIKE with a pattern or operand that this server does not support." },
        { AqlUnsupportedReason.Function, "The AQL query uses a function with an argument that this server does not support." },
        { AqlUnsupportedReason.Aggregate, "The AQL query uses an aggregate function with values or other columns that this server does not support." },
        { AqlUnsupportedReason.Ordering, "The AQL query uses ORDER BY or TOP in a way that this server does not support." },
        { AqlUnsupportedReason.Negation, "The AQL query combines NOT with another condition on the same repeated element, which is ambiguous; negate the whole conjunction instead." },
        { AqlUnsupportedReason.Complexity, "The AQL query is too complex for this server; use fewer values, paths, containments or nested function calls." },
        { AqlUnsupportedReason.StoredValue, "The AQL query reaches a stored value that this server cannot compare, order or return exactly." },
        { AqlUnsupportedReason.Calculation, "The AQL query calculates a result that is undefined or that this server cannot return exactly." },
        { (AqlUnsupportedReason)999, "The AQL query uses a construct, value or result size this server cannot execute." },
    };

    [Theory]
    [MemberData(nameof(ReasonSentences))]
    public async Task GivenTheStoreRefusesAQueryForAReason_WhenGet_ThenTheFixedSentenceOfItsCodeIsAnswered(AqlUnsupportedReason reason, string sentence)
    {
        await using OpenEhrFactory factory = Enabled(new FakeAqlExecutor(new AqlExecutionResult.NotSupported("Zq7Secret") { ReasonCode = reason }));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"/openehr/v1/query/aql?q={EncodedQuery}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).ShouldBe(
            RefusalJson.Replace("The AQL query uses a construct, value or result size this server cannot execute.", sentence, StringComparison.Ordinal));
    }

    [Fact]
    public void GivenTheReasonCodes_WhenComparedWithTheSentences_ThenEachCodeHasItsOwn()
    {
        AqlUnsupportedReason[] listed = [.. ReasonSentences.Select(row => (AqlUnsupportedReason)((object[])row)[0]).Where(Enum.IsDefined)];

        listed.ShouldBe(Enum.GetValues<AqlUnsupportedReason>());
    }

    [Theory]
    [InlineData(AqlFeature.SelectDistinct, "SelectDistinct")]
    [InlineData(AqlFeature.EhrIdPath, "EhrIdPath")]
    [InlineData((AqlFeature)999, null)]
    public async Task GivenATypedAqlRefusal_WhenGet_ThenOnlyDefinedFeatureNamesAreAdded(AqlFeature feature, string? spelling)
    {
        OpenEhrResult<AqlResultSet> refusal = new OpenEhrProblem.AqlUnsupported(feature);
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithSetting("OpenEhr:Api:Aql:Enabled", "true")
            .WithContainer(builder => CannedMediator.Register(builder, refusal, _requests));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync($"/openehr/v1/query/aql?q={EncodedQuery}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        string expected = spelling is null ? RefusalJson : RefusalJson[..^1] + $$""","unsupportedFeature":"{{spelling}}"}""";
        (await response.Content.ReadAsByteArrayAsync()).ShouldBe(Encoding.UTF8.GetBytes(expected));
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

    [Theory]
    [InlineData("GET", false)]
    [InlineData("POST", false)]
    [InlineData("GET", true)]
    [InlineData("POST", true)]
    public async Task GivenTheStoreStoppedTheQueryAtItsTimeLimit_WhenExecuted_ThenOneFixedWarningWithoutAnythingOfTheRequestIsLogged(string method, bool stored)
    {
        const string SecretQuery = "SELECT e/ehr_id/value AS zqcolumn FROM EHR e WHERE e/ehr_id/value != $zqname";
        using var logs = new RecordingLoggerProvider();
        await using OpenEhrFactory factory = Enabled(new FakeAqlExecutor(new AqlExecutionResult.TimedOut()))
            .WithServices(services => services.AddSingleton<ILoggerProvider>(logs));
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();
        if (stored)
        {
            using var query = new StringContent(SecretQuery, Encoding.UTF8, "text/plain");
            using HttpResponseMessage put = await client.PutAsync("/openehr/v1/definition/query/org.example::zqslow/1.0.0", query);
            put.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        string path = $"/openehr/v1/query/{(stored ? "org.example::zqslow" : "aql")}?ehr_id={ehrId}";
        string text = stored ? string.Empty : $"&q={Uri.EscapeDataString(SecretQuery)}";
        logs.Entries.Clear(); // the host's startup warnings
        string attribute = stored ? string.Empty : $"\"q\":\"{SecretQuery}\",";
        using HttpResponseMessage response = method == "GET"
            ? await client.SendJsonAsync(HttpMethod.Get, $"{path}{text}&zqname=zqvalue")
            : await client.SendJsonAsync(HttpMethod.Post, path, $$$"""{{{{attribute}}}"offset":0,"fetch":5,"query_parameters":{"zqname":"zqvalue"}}""");

        response.StatusCode.ShouldBe(HttpStatusCode.RequestTimeout);
        (string _, LogLevel level, string message, Exception? exception) =
            logs.Entries.Where(entry => entry.Category.StartsWith("Ignixa.", StringComparison.Ordinal) && entry.Level >= LogLevel.Warning).ShouldHaveSingleItem();
        level.ShouldBe(LogLevel.Warning);
        message.ShouldMatch("^The store stopped an AQL query at its time limit; trace id [^ ]+\\.$");
        message.ShouldNotContain("zq");
        message.ShouldNotContain(ehrId);
        exception.ShouldBeNull();
    }

    [Fact]
    public async Task GivenTheStoreIsBusy_WhenExecuted_ThenNoTimeLimitWarningIsLogged()
    {
        using var logs = new RecordingLoggerProvider();
        await using OpenEhrFactory factory = Enabled(new FakeAqlExecutor(new AqlExecutionResult.Busy()))
            .WithServices(services => services.AddSingleton<ILoggerProvider>(logs));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"/openehr/v1/query/aql?q={EncodedQuery}");

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        logs.Entries.ShouldAllBe(entry => !entry.Message.Contains("time limit"));
    }

    [Theory]
    [InlineData("GET", false)]
    [InlineData("POST", false)]
    [InlineData("GET", true)]
    [InlineData("POST", true)]
    public async Task GivenTheStoreStoppedTheQueryAtItsTimeLimit_WhenExecutedByAnyRoute_Then408WithoutRetryAfter(string method, bool stored)
    {
        await using OpenEhrFactory factory = Enabled(new FakeAqlExecutor(new AqlExecutionResult.TimedOut()));
        using HttpClient client = factory.CreateClient();
        if (stored)
        {
            using var query = new StringContent(Query, Encoding.UTF8, "text/plain");
            using HttpResponseMessage put = await client.PutAsync("/openehr/v1/definition/query/org.example::slow/1.0.0", query);
            put.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        string path = "/openehr/v1/query/" + (stored ? "org.example::slow" : "aql");
        using HttpResponseMessage response = method == "GET"
            ? await client.SendJsonAsync(HttpMethod.Get, stored ? path : $"{path}?q={EncodedQuery}")
            : await client.SendJsonAsync(HttpMethod.Post, path, stored ? """{"offset":0,"fetch":5,"query_parameters":{}}""" : $$"""{"q":"{{Query}}"}""");

        (await response.ShouldBeOpenEhrErrorAsync(408)).ShouldBe("The server stopped the AQL query at its time limit; narrow the query, or retry later.");
        response.Headers.RetryAfter.ShouldBeNull();
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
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
    [InlineData("POST")]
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

    [Fact]
    public async Task GivenRows_WhenPostWithPagingAndParameters_Then200WithTheResultSetWithoutHref()
    {
        FakeAqlExecutor executor = FakeAqlExecutor.Rows("a");
        await using OpenEhrFactory factory = Enabled(executor);
        using HttpClient client = factory.CreateClient();
        string body = $$$"""
            {"q":"{{{Query}}}","offset":0,"fetch":5,
             "query_parameters":{"text":"at0.64","integer":140,"real":38.50,"big":1e400,"yes":true,"no":false,"none":null}}
            """;

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Post, "/tenant/1/openehr/v1/query/aql", body);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.ToString().ShouldBe("application/json; charset=utf-8");
        (await response.Content.ReadAsStringAsync()).ShouldBe(
            """{"meta":{"_type":"RESULT_SET","_created":"2026-12-11T01:02:03.004Z","_generator":"Ignixa openEHR","fetch":5,"offset":0,"resultsize":1,"_schema_version":"1.1.0"},"q":"SELECT e/ehr_id/value AS id FROM EHR e","columns":[{"name":"id","path":"/ehr_id/value"}],"rows":[["a"]]}""");
        FakeAqlExecutor.Call call = executor.Calls.ShouldHaveSingleItem();
        (call.Offset, call.Fetch).ShouldBe((0, 5));
        IReadOnlyDictionary<string, object?> parameters = call.Parameters;
        parameters.Keys.ShouldBe(["text", "integer", "real", "big", "yes", "no", "none"], ignoreOrder: true);
        parameters["text"].ShouldBe("at0.64");
        ((JsonElement)parameters["integer"]!).GetRawText().ShouldBe("140");
        ((JsonElement)parameters["real"]!).GetRawText().ShouldBe("38.50");
        ((JsonElement)parameters["big"]!).GetRawText().ShouldBe("1e400");
        parameters["yes"].ShouldBe(true);
        parameters["no"].ShouldBe(false);
        parameters["none"].ShouldBeNull();
    }

    [Fact]
    public async Task GivenNullOptionalAttributes_WhenPost_ThenTheyAreAbsent()
    {
        FakeAqlExecutor executor = FakeAqlExecutor.Rows();
        await using OpenEhrFactory factory = Enabled(executor);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Post, "/openehr/v1/query/aql", $$"""{"q":"{{Query}}","offset":null,"fetch":null,"query_parameters":null}""");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        FakeAqlExecutor.Call call = executor.Calls.ShouldHaveSingleItem();
        (call.Offset, call.Fetch).ShouldBe((null, null));
        call.Parameters.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAnEhrIdInThePostUrlOrHeader_WhenPost_ThenTheQueryIsScopedToThatEhr()
    {
        FakeAqlExecutor executor = FakeAqlExecutor.Rows();
        await using OpenEhrFactory factory = Enabled(executor);
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();
        string body = $$"""{"q":"{{Query}}"}""";

        using HttpResponseMessage byQuery = await client.SendJsonAsync(HttpMethod.Post, $"/openehr/v1/query/aql?ehr_id={ehrId}", body);
        using HttpResponseMessage byHeader = await client.SendJsonAsync(HttpMethod.Post, "/openehr/v1/query/aql", body, Header("openehr-ehr-id", ehrId));
        using HttpResponseMessage both = await client.SendJsonAsync(
            HttpMethod.Post, $"/openehr/v1/query/aql?ehr_id={ehrId}", body, Header("openehr-ehr-id", ehrId));

        byQuery.StatusCode.ShouldBe(HttpStatusCode.OK);
        byHeader.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await both.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(["ehr_id is given more than once."]);
        _requests.OfType<ExecuteAqlQuery>().Select(request => request.EhrId).ShouldBe([Guid.Parse(ehrId), Guid.Parse(ehrId)]);
        executor.Calls.ShouldAllBe(call => call.Query.From.EhrId != null);
    }

    public static TheoryData<string, string> MalformedBodies => new()
    {
        { string.Empty, NotJsonObject },
        { " ", NotJsonObject },
        { "[]", NotJsonObject },
        { "\"Zq7Secret\"", NotJsonObject },
        { "{\"q\":\"x\"", NotJsonObject },
        { "{\"q\":\"x\"} {}", NotJsonObject },
        { "{\"q\":\"x\",}", NotJsonObject },
        { "{\"q\":\"x\"/*Zq7Secret*/}", NotJsonObject },
        { "{\"q\":\"\\uD800\"}", NotJsonObject },
        { "{\"\\uDC00\":1}", NotJsonObject },
        { "{\"q\":\"x\",\"query_parameters\":{\"\\uD800\":1}}", NotJsonObject },
        { "{\"q\":\"x\",\"query_parameters\":{\"a\":\"\\uDFFF\"}}", NotJsonObject },
        { "{\"q\":\"x\",\"Zq7Secret\":1}", UnknownAttribute },
        { "{\"q\":\"x\",\"ehr_id\":\"7d44b88c-4199-4bad-97dc-d78268e01398\"}", UnknownAttribute },
        { "{\"Q\":\"x\"}", UnknownAttribute },
        { "{\"q\":\"x\",\"q\":\"y\"}", "The request body has an attribute more than once." },
        { "{\"q\":\"x\",\"q\":null}", "The request body has an attribute more than once." },
        { "{}", "q is required." },
        { "{\"q\":null}", "q is required." },
        { "{\"q\":\"\"}", "q is required." },
        { "{\"q\":1}", "q must be a string." },
        { "{\"q\":[\"Zq7Secret\"]}", "q must be a string." },
        { "{\"q\":\"x\",\"offset\":-1}", "offset must be a non-negative integer." },
        { "{\"q\":\"x\",\"offset\":1.5}", "offset must be a non-negative integer." },
        { "{\"q\":\"x\",\"offset\":1e2}", "offset must be a non-negative integer." },
        { "{\"q\":\"x\",\"offset\":\"1\"}", "offset must be a non-negative integer." },
        { "{\"q\":\"x\",\"fetch\":2147483648}", "fetch must be a non-negative integer." },
        { "{\"q\":\"x\",\"fetch\":true}", "fetch must be a non-negative integer." },
        { "{\"q\":\"x\",\"query_parameters\":[]}", "query_parameters must be a JSON object." },
        { "{\"q\":\"x\",\"query_parameters\":\"Zq7Secret\"}", "query_parameters must be a JSON object." },
        { "{\"q\":\"x\",\"query_parameters\":{\"a\":[1]}}", "A query_parameters value must be a string, number, boolean or null." },
        { "{\"q\":\"x\",\"query_parameters\":{\"a\":{\"b\":1}}}", "A query_parameters value must be a string, number, boolean or null." },
        { "{\"q\":\"x\",\"query_parameters\":{\"Zq7Secret\":1,\"Zq7Secret\":2}}", "query_parameters has a name more than once." },
        { "{\"q\":\"x\",\"query_parameters\":{\"\":\"Zq7Secret\"}}", "A query parameter has no name." },
    };

    [Theory]
    [MemberData(nameof(MalformedBodies))]
    public async Task GivenAMalformedBody_WhenPost_Then400WithAFixedMessageAndNothingIsSent(string body, string error)
    {
        await using OpenEhrFactory factory = Enabled();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Post, "/openehr/v1/query/aql", body);

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe([error]);
        (await response.Content.ReadAsStringAsync()).ShouldNotContain("Zq7Secret");
        _requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(new byte[] { 0xFF })]
    [InlineData(new byte[] { 0xC3, 0x28 })]
    [InlineData(new byte[] { 0xED, 0xA0, 0x80 })]
    public async Task GivenAStringThatIsNotUtf8_WhenPost_Then400AndNothingIsSent(byte[] invalid)
    {
        await using OpenEhrFactory factory = Enabled();
        using HttpClient client = factory.CreateClient();
        byte[] body = [.. "{\"q\":\"x\",\"query_parameters\":{\"a\":\""u8.ToArray(), .. invalid, .. "\"}}"u8.ToArray()];
        using var content = new ByteArrayContent(body);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");

        using HttpResponseMessage response = await client.PostAsync("/openehr/v1/query/aql", content);

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe([NotJsonObject]);
        _requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenBodyValuesOverTheBounds_WhenPost_Then400NamingEachBoundAndNothingIsSent()
    {
        await using OpenEhrFactory factory = Enabled()
            .WithSetting("OpenEhr:Api:Aql:MaxQueryLength", "38")
            .WithSetting("OpenEhr:Api:Aql:MaxQueryParameters", "2")
            .WithSetting("OpenEhr:Api:Aql:MaxQueryParameterValueLength", "9");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage longQuery = await client.SendJsonAsync(HttpMethod.Post, "/openehr/v1/query/aql", $$"""{"q":"{{Query}} "}""");
        using HttpResponseMessage manyParameters = await client.SendJsonAsync(
            HttpMethod.Post, "/openehr/v1/query/aql", $$$"""{"q":"{{{Query}}}","query_parameters":{"a":1,"b":2,"c":3}}""");
        using HttpResponseMessage longValue = await client.SendJsonAsync(
            HttpMethod.Post, "/openehr/v1/query/aql", $$$"""{"q":"{{{Query}}}","query_parameters":{"a":"Zq7Secret1"}}""");

        (await longQuery.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(["q is longer than 38 characters."]);
        (await manyParameters.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(["query_parameters has more than 2 items."]);
        (await longValue.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(["A query_parameters value is longer than 9 characters."]);
        (await longValue.Content.ReadAsStringAsync()).ShouldNotContain("Zq7Secret");
        _requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenANumberParameterLexemeLongerThanTheBound_WhenPost_Then400NamingTheBoundAndNothingIsSent()
    {
        await using OpenEhrFactory factory = Enabled()
            .WithSetting("OpenEhr:Api:Aql:MaxQueryParameterValueLength", "9");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Post,
            "/openehr/v1/query/aql",
            $$$"""{"q":"{{{Query}}}","query_parameters":{"a":1234567890}}""");

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(
            ["A query_parameters value is longer than 9 characters."]);
        (await response.Content.ReadAsStringAsync()).ShouldNotContain("1234567890");
        _requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenABodyOverTheJsonBodyLimit_WhenPost_Then413AndNothingIsSent()
    {
        await using OpenEhrFactory factory = Enabled().WithSetting("OpenEhr:Api:MaxJsonBodyBytes", "16");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Post, "/openehr/v1/query/aql", $$"""{"q":"{{Query}}"}""");

        await response.ShouldBeOpenEhrErrorAsync(413);
        _requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenABodyThatIsNotJson_WhenPost_Then415AndNothingIsSent()
    {
        await using OpenEhrFactory factory = Enabled();
        using HttpClient client = factory.CreateClient();
        using var content = new StringContent($$"""{"q":"{{Query}}"}""", System.Text.Encoding.UTF8, "text/plain");

        using HttpResponseMessage response = await client.PostAsync("/openehr/v1/query/aql", content);

        await response.ShouldBeOpenEhrErrorAsync(415);
        _requests.ShouldBeEmpty();
    }

    // A RESULT_SET carries patient data and an error answers a query: neither may be kept by a cache, whichever
    // component answers (the handler, the content negotiation filter, or the exception middleware after a body over the
    // limit).
    [Fact]
    public async Task GivenRows_WhenGetOrPost_ThenTheResponseIsNoStore()
    {
        await using OpenEhrFactory factory = Enabled(FakeAqlExecutor.Rows("a"));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage get = await client.SendJsonAsync(HttpMethod.Get, $"/openehr/v1/query/aql?q={EncodedQuery}");
        using HttpResponseMessage post = await client.SendJsonAsync(HttpMethod.Post, "/tenant/1/openehr/v1/query/aql", $$"""{"q":"{{Query}}"}""");

        get.StatusCode.ShouldBe(HttpStatusCode.OK);
        post.StatusCode.ShouldBe(HttpStatusCode.OK);
        get.Headers.GetValues("Cache-Control").ShouldBe(["no-store"]);
        post.Headers.GetValues("Cache-Control").ShouldBe(["no-store"]);
    }

    [Theory]
    [InlineData("GET", "/openehr/v1/query/aql", null, null, 400)]
    [InlineData("POST", "/openehr/v1/query/aql", "[]", null, 400)]
    [InlineData("GET", "/openehr/v1/query/aql?q=SELECT", null, "application/xml", 406)]
    [InlineData("POST", "/openehr/v1/query/aql", "{\"q\":\"SELECT e/ehr_id/value AS id FROM EHR e\"}", null, 413)]
    public async Task GivenAnError_WhenTheQueryRouteAnswers_ThenTheResponseIsNoStore(string method, string path, string? body, string? accept, int status)
    {
        await using OpenEhrFactory factory = Enabled(FakeAqlExecutor.Rows()).WithSetting("OpenEhr:Api:MaxJsonBodyBytes", "32");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(
            new HttpMethod(method), path, body, accept is null ? [] : [Header("Accept", accept)]);

        ((int)response.StatusCode).ShouldBe(status);
        response.Headers.GetValues("Cache-Control").ShouldBe(["no-store"]);
    }

    [Fact]
    public async Task GivenAqlEnabled_WhenAnotherRouteAnswers_ThenItIsNotMarkedNoStore()
    {
        await using OpenEhrFactory factory = Enabled();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendOptionsAsync("/openehr/v1");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.Contains("Cache-Control").ShouldBeFalse();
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
