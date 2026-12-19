// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Client.Tests.TestSupport;

namespace Ignixa.OpenEhr.Client.Tests;

public sealed class StoredQueryExecutionTests
{
    private const string Name = "org.openehr::ehrs";
    private const string Executions = "https://ehr.example.org/openehr/v1/query/org.openehr%3A%3Aehrs";

    private const string ResultSetJson =
        """{"meta":{"_type":"RESULT_SET"},"name":"org.openehr::ehrs","q":"SELECT e/ehr_id/value FROM EHR e","columns":[{"name":"#0","path":"/ehr_id/value"}],"rows":[["7d44b88c-4199-4bad-97dc-d78268e01398"]]}""";

    [Fact]
    public async Task GivenEveryField_WhenExecuteStoredQuery_ThenPostsExactlyOffsetFetchAndParametersWithEhrIdHeader()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, ResultSetJson);
        var request = new OpenEhrStoredQueryRequest(Name)
        {
            Version = "1.2",
            EhrId = Fixtures.EhrId,
            Offset = 2,
            Fetch = 3,
            Parameters = new Dictionary<string, object>
            {
                ["name"] = "Vitals \"daily\"",
                ["flag"] = true,
                ["count"] = 42,
                ["big"] = 9007199254740993L,
                ["ratio"] = 0.25,
                ["amount"] = 12.50m,
                ["id"] = new Guid("0f9b1c6e-1d3a-4c55-9b2f-3a1f0c2d4e5f"),
            },
        };

        OpenEhrResponse<OpenEhrResultSet> response = await TestClient.Create(handler).ExecuteStoredQueryAsync(request);

        RecordedRequest sent = handler.SingleRequest;
        sent.Method.ShouldBe("POST");
        sent.Uri.ShouldBe($"{Executions}/1.2");
        sent.Header("Content-Type").ShouldBe("application/json");
        sent.Header("Accept").ShouldBe("application/json");
        sent.Header("openehr-ehr-id").ShouldBe(Fixtures.EhrId);
        sent.Header("Prefer").ShouldBeNull();
        sent.Body.ShouldBe(
            """{"offset":2,"fetch":3,"query_parameters":{"name":"Vitals \"daily\"","flag":true,"count":42,"big":9007199254740993,"ratio":0.25,"amount":12.50,"id":"0f9b1c6e-1d3a-4c55-9b2f-3a1f0c2d4e5f"}}""");
        response.Value.Name.ShouldBe(Name);
        response.Value.Rows[0][0].GetString().ShouldBe(Fixtures.EhrId);
    }

    [Fact]
    public async Task GivenOnlyFetch_WhenExecuteStoredQuery_ThenServerRequiredMembersAreSentWithNeutralDefaults()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, ResultSetJson);

        await TestClient.Create(handler).ExecuteStoredQueryAsync(new OpenEhrStoredQueryRequest(Name) { Fetch = 20 });

        RecordedRequest sent = handler.SingleRequest;
        sent.Uri.ShouldBe(Executions);
        sent.Body.ShouldBe("""{"offset":0,"fetch":20,"query_parameters":{}}""");
        sent.Header("openehr-ehr-id").ShouldBeNull();
    }

    [Fact]
    public async Task GivenNoFetch_WhenExecuteStoredQuery_ThenThrowsWithoutSendingBecauseTheServerRequiresIt()
    {
        var handler = new FakeHttpMessageHandler();

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(
            () => TestClient.Create(handler).ExecuteStoredQueryAsync(new OpenEhrStoredQueryRequest(Name) { Offset = 1 }));

        exception.ParamName.ShouldBe("request");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenNullRequest_WhenExecutingStoredQuery_ThenThrows()
    {
        var handler = new FakeHttpMessageHandler();
        OpenEhrClient client = TestClient.Create(handler);

        await Should.ThrowAsync<ArgumentNullException>(() => client.ExecuteStoredQueryAsync(null!));
        await Should.ThrowAsync<ArgumentNullException>(() => client.ExecuteStoredQueryWithGetAsync(null!));
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenEveryField_WhenExecuteStoredQueryWithGet_ThenSendsEscapedQueryStringWithoutQ()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, ResultSetJson);
        var request = new OpenEhrStoredQueryRequest(Name)
        {
            Version = "1.2",
            EhrId = Fixtures.EhrId,
            Offset = 0,
            Fetch = 20,
            Parameters = new Dictionary<string, object> { ["name"] = "a&b=c d", ["flag"] = false, ["ratio"] = 0.25 },
        };

        OpenEhrResponse<OpenEhrResultSet> response = await TestClient.Create(handler).ExecuteStoredQueryWithGetAsync(request);

        RecordedRequest sent = handler.SingleRequest;
        sent.Method.ShouldBe("GET");
        sent.Uri.ShouldBe($"{Executions}/1.2?ehr_id=7d44b88c-4199-4bad-97dc-d78268e01398&offset=0&fetch=20&name=a%26b%3Dc%20d&flag=false&ratio=0.25");
        sent.Header("Accept").ShouldBe("application/json");
        sent.Header("openehr-ehr-id").ShouldBeNull();
        sent.Body.ShouldBeNull();
        response.Value.Name.ShouldBe(Name);
    }

    [Fact]
    public async Task GivenNameOnly_WhenExecuteStoredQueryWithGet_ThenThereIsNoQueryString()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, ResultSetJson);

        await TestClient.Create(handler).ExecuteStoredQueryWithGetAsync(new OpenEhrStoredQueryRequest("a/b c"));

        handler.SingleRequest.Uri.ShouldBe("https://ehr.example.org/openehr/v1/query/a%2Fb%20c");
    }

    [Theory]
    [InlineData("q")]
    [InlineData("ehr_id")]
    [InlineData("offset")]
    [InlineData("fetch")]
    [InlineData("Q")]
    [InlineData("EHR_ID")]
    [InlineData("Offset")]
    [InlineData("FETCH")]
    public async Task GivenParameterNamedLikeReservedField_WhenExecuteStoredQueryWithGet_ThenThrowsWithoutSending(string name)
    {
        var handler = new FakeHttpMessageHandler();
        var request = new OpenEhrStoredQueryRequest(Name) { Parameters = new Dictionary<string, object> { [name] = "x" } };

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => TestClient.Create(handler).ExecuteStoredQueryWithGetAsync(request));

        exception.ParamName.ShouldBe("request");
        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("a", "A")]
    [InlineData("Name", "name")]
    [InlineData("é", "É")]
    public async Task GivenParametersDifferingOnlyByCase_WhenExecuteStoredQueryWithGet_ThenThrowsWithoutSendingBecauseTheServerCombinesThem(string first, string second)
    {
        var handler = new FakeHttpMessageHandler();
        var request = new OpenEhrStoredQueryRequest(Name) { Parameters = new Dictionary<string, object> { [first] = "x", [second] = "y" } };

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => TestClient.Create(handler).ExecuteStoredQueryWithGetAsync(request));

        exception.ParamName.ShouldBe("request");
        exception.Message.ShouldStartWith("Two parameters have names that differ only by case, which GET cannot carry apart; send this request with POST.");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenParameterWithEmptyName_WhenExecuteStoredQueryWithGet_ThenThrowsWithoutSendingBecauseTheServerRefusesIt()
    {
        var handler = new FakeHttpMessageHandler();
        var request = new OpenEhrStoredQueryRequest(Name) { Parameters = new Dictionary<string, object> { [string.Empty] = "x" } };

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => TestClient.Create(handler).ExecuteStoredQueryWithGetAsync(request));

        exception.ParamName.ShouldBe("request");
        exception.Message.ShouldStartWith("A parameter has an empty name, which the server refuses.");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenParameterWithEmptyName_WhenExecuteStoredQuery_ThenThrowsWithoutSendingBecauseTheServerRefusesItOnPostToo()
    {
        var handler = new FakeHttpMessageHandler();
        var request = new OpenEhrStoredQueryRequest(Name) { Fetch = 1, Parameters = new Dictionary<string, object> { [string.Empty] = "x" } };

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => TestClient.Create(handler).ExecuteStoredQueryAsync(request));

        exception.ParamName.ShouldBe("request");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenParametersDifferingOnlyByCase_WhenExecuteStoredQuery_ThenPostSendsBothAsDistinctMembers()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, ResultSetJson);
        var request = new OpenEhrStoredQueryRequest(Name) { Fetch = 1, Parameters = new Dictionary<string, object> { ["a"] = "x", ["A"] = "y" } };

        await TestClient.Create(handler).ExecuteStoredQueryAsync(request);

        handler.SingleRequest.Body.ShouldBe("""{"offset":0,"fetch":1,"query_parameters":{"a":"x","A":"y"}}""");
    }

    [Fact]
    public async Task GivenParameterNamedQ_WhenExecuteStoredQuery_ThenPostSendsItInsideQueryParameters()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, ResultSetJson);

        await TestClient.Create(handler).ExecuteStoredQueryAsync(
            new OpenEhrStoredQueryRequest(Name) { Fetch = 1, Parameters = new Dictionary<string, object> { ["q"] = "x" } });

        handler.SingleRequest.Body.ShouldBe("""{"offset":0,"fetch":1,"query_parameters":{"q":"x"}}""");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(".")]
    [InlineData("..")]
    public void GivenUnsafeName_WhenCreatingRequest_ThenThrows(string? name)
    {
        ArgumentException exception = Should.Throw<ArgumentException>(() => new OpenEhrStoredQueryRequest(name!));

        exception.ParamName.ShouldBe("qualifiedName");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(".")]
    [InlineData("..")]
    public void GivenUnsafeVersion_WhenCreatingRequest_ThenThrows(string version)
    {
        ArgumentException exception = Should.Throw<ArgumentException>(() => new OpenEhrStoredQueryRequest(Name) { Version = version });

        exception.ParamName.ShouldBe("value");
    }

    [Fact]
    public void GivenNegativePaging_WhenCreatingRequest_ThenThrows()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new OpenEhrStoredQueryRequest(Name) { Offset = -1 }).ParamName.ShouldBe("value");
        Should.Throw<ArgumentOutOfRangeException>(() => new OpenEhrStoredQueryRequest(Name) { Fetch = -1 }).ParamName.ShouldBe("value");
    }

    [Theory]
    [InlineData("")]
    [InlineData("7d44b88c\r\nX-Injected: 1")]
    [InlineData("7d44b88c 4199")]
    public void GivenEhrIdThatCannotBeAHeaderValue_WhenCreatingRequest_ThenThrows(string ehrId)
    {
        ArgumentException exception = Should.Throw<ArgumentException>(() => new OpenEhrStoredQueryRequest(Name) { EhrId = ehrId });

        exception.ParamName.ShouldBe("value");
    }

    [Fact]
    public void GivenUnsupportedParameterValues_WhenCreatingRequest_ThenThrows()
    {
        Should.Throw<ArgumentException>(() => new OpenEhrStoredQueryRequest(Name) { Parameters = new Dictionary<string, object> { ["when"] = DateTime.UtcNow } })
            .ParamName.ShouldBe("value");
        Should.Throw<ArgumentException>(() => new OpenEhrStoredQueryRequest(Name) { Parameters = new Dictionary<string, object> { ["x"] = double.NaN } })
            .ParamName.ShouldBe("value");
    }

    [Fact]
    public void GivenCallerMutatesParametersAfterwards_WhenReadingRequest_ThenRequestKeepsItsCopy()
    {
        var parameters = new Dictionary<string, object> { ["name"] = "a" };
        var request = new OpenEhrStoredQueryRequest(Name) { Parameters = parameters };

        parameters["name"] = "b";

        request.Parameters["name"].ShouldBe("a");
    }

    [Fact]
    public async Task GivenUnknownStoredQuery_WhenExecuting_ThenThrowsRejectedNotFound()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NotFound, """{"message":"No such query.","code":404}""");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).ExecuteStoredQueryWithGetAsync(new OpenEhrStoredQueryRequest(Name)));

        exception.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        exception.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
    }

    [Fact]
    public async Task GivenNonJsonResultSet_WhenExecuting_ThenThrowsUnreadableBody()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, ResultSetJson, "text/plain");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).ExecuteStoredQueryWithGetAsync(new OpenEhrStoredQueryRequest(Name)));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    [Fact]
    public async Task GivenXmlClient_WhenExecuteStoredQuery_ThenStillSendsAndAcceptsJson()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, ResultSetJson);

        await TestClient.CreateXml(handler).ExecuteStoredQueryAsync(new OpenEhrStoredQueryRequest(Name) { Fetch = 1 });

        handler.SingleRequest.Header("Accept").ShouldBe("application/json");
        handler.SingleRequest.Header("Content-Type").ShouldBe("application/json");
    }

    [Fact]
    public async Task GivenXmlClient_WhenExecuteStoredQueryWithGet_ThenStillAcceptsJson()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, ResultSetJson);

        await TestClient.CreateXml(handler).ExecuteStoredQueryWithGetAsync(new OpenEhrStoredQueryRequest(Name));

        handler.SingleRequest.Header("Accept").ShouldBe("application/json");
    }

    [Theory]
    [InlineData("aql")]
    [InlineData("AQL")]
    [InlineData("Aql")]
    public async Task GivenNameAqlWithoutVersion_WhenExecutingStoredQuery_ThenThrowsWithoutSendingBecauseTheRouteIsAdHocAql(string name)
    {
        var handler = new FakeHttpMessageHandler();
        OpenEhrClient client = TestClient.Create(handler);
        var request = new OpenEhrStoredQueryRequest(name) { Fetch = 1 };

        (await Should.ThrowAsync<ArgumentException>(() => client.ExecuteStoredQueryAsync(request))).ParamName.ShouldBe("request");
        (await Should.ThrowAsync<ArgumentException>(() => client.ExecuteStoredQueryWithGetAsync(request))).ParamName.ShouldBe("request");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenNameAqlWithVersionOrNamespace_WhenExecutingStoredQuery_ThenSendsTheStoredRoute()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, ResultSetJson).Respond(HttpStatusCode.OK, ResultSetJson);
        OpenEhrClient client = TestClient.Create(handler);

        await client.ExecuteStoredQueryWithGetAsync(new OpenEhrStoredQueryRequest("aql") { Version = "1" });
        await client.ExecuteStoredQueryWithGetAsync(new OpenEhrStoredQueryRequest("org.example::aql"));

        handler.Requests.Select(r => r.Uri).ShouldBe(
            ["https://ehr.example.org/openehr/v1/query/aql/1", "https://ehr.example.org/openehr/v1/query/org.example%3A%3Aaql"]);
    }
}
