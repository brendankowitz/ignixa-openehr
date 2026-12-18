// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Text.Json;
using Ignixa.OpenEhr.Client.Tests.TestSupport;

namespace Ignixa.OpenEhr.Client.Tests;

/// <summary>
/// Query values and parameters, like path segments, must be valid Unicode: escaping and the JSON writer turn an unpaired surrogate
/// into U+FFFD, so the request would query something other than what the caller named. The bad strings are built at run time
/// because an attribute argument cannot carry an unpaired surrogate.
/// </summary>
public sealed class QueryValueUnicodeTests
{
    private const string ResultSetJson = """{"meta":{"_type":"RESULTSET"},"q":"x","columns":[],"rows":[]}""";
    private const string Pair = "\U0001F600";
    private const string EscapedPair = "%F0%9F%98%80";
    private const string FixedMessage = "The text is not valid Unicode: it holds an unpaired surrogate.";

    private static readonly string[] BadValues =
    [
        "secret" + '\uD800',
        "secret" + '\uDC00' + "tail",
    ];

    private static readonly Dictionary<string, (string ParamName, Func<OpenEhrClient, string, Task> Call)> Calls = new()
    {
        ["ExecuteAql.q"] = ("query", (c, bad) => c.ExecuteAqlAsync(new OpenEhrAqlQuery(bad))),
        ["ExecuteAql.parameterName"] = ("query", (c, bad) => c.ExecuteAqlAsync(Adhoc(bad, "v"))),
        ["ExecuteAql.parameterValue"] = ("query", (c, bad) => c.ExecuteAqlAsync(Adhoc("p", bad))),
        ["ExecuteAqlWithGet.q"] = ("query", (c, bad) => c.ExecuteAqlWithGetAsync(new OpenEhrAqlQuery(bad))),
        ["ExecuteAqlWithGet.parameterName"] = ("query", (c, bad) => c.ExecuteAqlWithGetAsync(Adhoc(bad, "v"))),
        ["ExecuteAqlWithGet.parameterValue"] = ("query", (c, bad) => c.ExecuteAqlWithGetAsync(Adhoc("p", bad))),
        ["ExecuteStoredQuery.parameterName"] = ("request", (c, bad) => c.ExecuteStoredQueryAsync(Stored(bad, "v"))),
        ["ExecuteStoredQuery.parameterValue"] = ("request", (c, bad) => c.ExecuteStoredQueryAsync(Stored("p", bad))),
        ["ExecuteStoredQueryWithGet.parameterName"] = ("request", (c, bad) => c.ExecuteStoredQueryWithGetAsync(Stored(bad, "v"))),
        ["ExecuteStoredQueryWithGet.parameterValue"] = ("request", (c, bad) => c.ExecuteStoredQueryWithGetAsync(Stored("p", bad))),
        ["GetEhrBySubject.subjectId"] = ("subjectId", (c, bad) => c.GetEhrBySubjectAsync(bad, "ns")),
        ["GetEhrBySubject.subjectNamespace"] = ("subjectNamespace", (c, bad) => c.GetEhrBySubjectAsync("id", bad)),
    };

    private static readonly Dictionary<string, Func<OpenEhrClient, string, Task>> EhrIdCalls = new()
    {
        ["ExecuteAql"] = (c, bad) => c.ExecuteAqlAsync(new OpenEhrAqlQuery("SELECT e FROM EHR e") { EhrId = bad }),
        ["ExecuteAqlWithGet"] = (c, bad) => c.ExecuteAqlWithGetAsync(new OpenEhrAqlQuery("SELECT e FROM EHR e") { EhrId = bad }),
        ["ExecuteStoredQuery"] = (c, bad) => c.ExecuteStoredQueryAsync(new OpenEhrStoredQueryRequest("q1") { EhrId = bad, Fetch = 1 }),
        ["ExecuteStoredQueryWithGet"] = (c, bad) => c.ExecuteStoredQueryWithGetAsync(new OpenEhrStoredQueryRequest("q1") { EhrId = bad }),
    };

    public static TheoryData<string> QueryTakingCalls() => [.. Calls.Keys];

    public static TheoryData<string> EhrIdTakingCalls() => [.. EhrIdCalls.Keys];

    [Theory]
    [MemberData(nameof(QueryTakingCalls))]
    public async Task GivenUnpairedSurrogate_WhenSendingAQueryValueOrParameter_ThenThrowsNamingTheParameterWithoutSending(string call)
    {
        (string paramName, Func<OpenEhrClient, string, Task> invoke) = Calls[call];

        foreach (string bad in BadValues)
        {
            var handler = new FakeHttpMessageHandler();

            ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => invoke(TestClient.Create(handler), bad));

            exception.ParamName.ShouldBe(paramName);
            exception.Message.ShouldStartWith(FixedMessage);
            exception.Message.ShouldNotContain("secret");
            exception.InnerException.ShouldBeNull();
            handler.Requests.ShouldBeEmpty();
        }
    }

    [Theory]
    [MemberData(nameof(EhrIdTakingCalls))]
    public async Task GivenEhrIdWithUnpairedSurrogate_WhenSettingItOnAQuery_ThenThrowsWithoutSending(string call)
    {
        foreach (string bad in BadValues)
        {
            var handler = new FakeHttpMessageHandler();

            ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => EhrIdCalls[call](TestClient.Create(handler), bad));

            exception.ParamName.ShouldBe("value");
            exception.Message.ShouldNotContain("secret");
            handler.Requests.ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task GivenValidSurrogatePair_WhenExecuteAql_ThenTheBodyCarriesTheQueryAndParameterIntact()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, ResultSetJson);

        await TestClient.Create(handler).ExecuteAqlAsync(new OpenEhrAqlQuery(Pair + " FROM") { Parameters = new Dictionary<string, object> { [Pair] = Pair } });

        using JsonDocument body = JsonDocument.Parse(handler.SingleRequest.Body.ShouldNotBeNull());
        body.RootElement.GetProperty("q").GetString().ShouldBe(Pair + " FROM");
        body.RootElement.GetProperty("query_parameters").GetProperty(Pair).GetString().ShouldBe(Pair);
    }

    [Fact]
    public async Task GivenValidSurrogatePair_WhenExecuteAqlWithGet_ThenTheQueryStringCarriesItsUtf8Bytes()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, ResultSetJson);

        await TestClient.Create(handler).ExecuteAqlWithGetAsync(new OpenEhrAqlQuery(Pair) { Parameters = new Dictionary<string, object> { [Pair] = Pair } });

        handler.SingleRequest.Uri.ShouldBe($"https://ehr.example.org/openehr/v1/query/aql?q={EscapedPair}&{EscapedPair}={EscapedPair}");
    }

    [Fact]
    public async Task GivenValidSurrogatePair_WhenExecuteStoredQuery_ThenTheBodyCarriesTheParameterIntact()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, ResultSetJson);

        await TestClient.Create(handler).ExecuteStoredQueryAsync(new OpenEhrStoredQueryRequest("q1") { Fetch = 1, Parameters = new Dictionary<string, object> { [Pair] = Pair } });

        using JsonDocument body = JsonDocument.Parse(handler.SingleRequest.Body.ShouldNotBeNull());
        body.RootElement.GetProperty("query_parameters").GetProperty(Pair).GetString().ShouldBe(Pair);
    }

    [Fact]
    public async Task GivenValidSurrogatePair_WhenExecuteStoredQueryWithGet_ThenTheQueryStringCarriesItsUtf8Bytes()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, ResultSetJson);

        await TestClient.Create(handler).ExecuteStoredQueryWithGetAsync(new OpenEhrStoredQueryRequest("q1") { Parameters = new Dictionary<string, object> { [Pair] = Pair } });

        handler.SingleRequest.Uri.ShouldBe($"https://ehr.example.org/openehr/v1/query/q1?{EscapedPair}={EscapedPair}");
    }

    [Fact]
    public async Task GivenValidSurrogatePair_WhenGetEhrBySubject_ThenTheQueryStringCarriesItsUtf8Bytes()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrJson);

        await TestClient.Create(handler).GetEhrBySubjectAsync(Pair, Pair);

        handler.SingleRequest.Uri.ShouldBe($"https://ehr.example.org/openehr/v1/ehr?subject_id={EscapedPair}&subject_namespace={EscapedPair}");
    }

    private static OpenEhrAqlQuery Adhoc(string name, string value)
        => new("SELECT e FROM EHR e") { Parameters = new Dictionary<string, object> { [name] = value } };

    private static OpenEhrStoredQueryRequest Stored(string name, string value)
        => new("q1") { Fetch = 1, Parameters = new Dictionary<string, object> { [name] = value } };
}
