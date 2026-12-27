// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Text.Json;
using Ignixa.OpenEhr.Client.Tests.TestSupport;

namespace Ignixa.OpenEhr.Client.Tests;

public sealed class AqlEndpointTests
{
    private const string Aql = "SELECT e/ehr_id/value, c/uid/value FROM EHR e CONTAINS COMPOSITION c WHERE c/name/value = $name";

    private const int WideCount = 100_000;

    // Array levels of a deep cell. With the result object, rows and row around it the body is 63 levels deep, within
    // JsonDocument's default MaxDepth of 64, so the cell parses and reaches the Unicode check's frames at full depth; at 100
    // levels the parser alone refused it, and the check was never exercised.
    private const int DeepCellLevels = 60;

    private const string ResultSetJson =
        """{"meta":{"_href":"https://ehr.example.org/openehr/v1/query/aql","_type":"RESULTSET","_schema_version":"1.0.4"},"q":"SELECT e/ehr_id/value FROM EHR e","columns":[{"name":"#0","path":"/ehr_id/value"},{"name":"total"}],"rows":[["7d44b88c-4199-4bad-97dc-d78268e01398",3],[null,0]]}""";

    [Fact]
    public async Task GivenQueryWithEveryParameterType_WhenExecuteAql_ThenPostsAdhocQueryBodyAndEhrIdHeader()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, ResultSetJson);
        var query = new OpenEhrAqlQuery(Aql)
        {
            EhrId = Fixtures.EhrId,
            Offset = 10,
            Fetch = 5,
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

        await TestClient.Create(handler).ExecuteAqlAsync(query);

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("POST");
        request.Uri.ShouldBe("https://ehr.example.org/openehr/v1/query/aql");
        request.Header("Content-Type").ShouldBe("application/json");
        request.Header("Accept").ShouldBe("application/json");
        request.Header("openehr-ehr-id").ShouldBe(Fixtures.EhrId);
        request.Header("Prefer").ShouldBeNull();
        request.Body.ShouldBe(
            """{"q":"SELECT e/ehr_id/value, c/uid/value FROM EHR e CONTAINS COMPOSITION c WHERE c/name/value = $name","offset":10,"fetch":5,"query_parameters":{"name":"Vitals \"daily\"","flag":true,"count":42,"big":9007199254740993,"ratio":0.25,"amount":12.50,"id":"0f9b1c6e-1d3a-4c55-9b2f-3a1f0c2d4e5f"}}""");
    }

    [Fact]
    public async Task GivenQueryOnly_WhenExecuteAql_ThenBodyHasOnlyQ()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, ResultSetJson);

        await TestClient.Create(handler).ExecuteAqlAsync(new OpenEhrAqlQuery("SELECT e FROM EHR e"));

        handler.SingleRequest.Body.ShouldBe("""{"q":"SELECT e FROM EHR e"}""");
        handler.SingleRequest.Header("openehr-ehr-id").ShouldBeNull();
    }

    [Fact]
    public async Task GivenResultSet_WhenExecuteAql_ThenParsesColumnsAndRows()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, ResultSetJson);

        OpenEhrResponse<OpenEhrResultSet> response = await TestClient.Create(handler).ExecuteAqlAsync(new OpenEhrAqlQuery("SELECT e FROM EHR e"));

        OpenEhrResultSet result = response.Value;
        result.Query.ShouldBe("SELECT e/ehr_id/value FROM EHR e");
        result.Name.ShouldBeNull();
        result.Meta.ShouldNotBeNull().GetProperty("_schema_version").GetString().ShouldBe("1.0.4");
        result.Columns.Count.ShouldBe(2);
        result.Columns[0].Name.ShouldBe("#0");
        result.Columns[0].Path.ShouldBe("/ehr_id/value");
        result.Columns[1].Name.ShouldBe("total");
        result.Columns[1].Path.ShouldBeNull();
        result.Rows.Count.ShouldBe(2);
        result.Rows[0][0].GetString().ShouldBe(Fixtures.EhrId);
        result.Rows[0][1].GetInt32().ShouldBe(3);
        result.Rows[1][0].ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task GivenResultSetWithoutRows_WhenExecuteAql_ThenThrowsInvalidResponse()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, """{"q":"SELECT e FROM EHR e","columns":[]}""");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).ExecuteAqlAsync(new OpenEhrAqlQuery("SELECT e FROM EHR e")));

        exception.Message.ShouldBe("The openEHR server sent an invalid response to the POST request with status 200 (OK): the body could not be read as the expected representation.");
        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
        exception.InnerException.ShouldBeNull();
    }

    [Fact]
    public async Task GivenColumnNameWithInvalidUnicodeEscape_WhenExecuteAql_ThenThrowsUnreadableBody()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, """{"q":"SELECT e FROM EHR e","columns":[{"name":"\uD800"}],"rows":[]}""");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).ExecuteAqlAsync(new OpenEhrAqlQuery("SELECT e FROM EHR e")));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
        exception.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("""{"rows":[[{"a":{"b":["ok","\uD800"]}}]]}""")]
    [InlineData("""{"rows":[[1,[[["\uDC00"]]]]]}""")]
    [InlineData("""{"rows":[[{"outer":{"\uD800":1}}]]}""")]
    [InlineData("""{"meta":{"_executed_aql":"SELECT 1","nested":{"deeper":["\uD800"]}},"rows":[]}""")]
    [InlineData("""{"meta":{"nested":{"\uDBFF":true}},"rows":[]}""")]
    [InlineData("""{"columns":[{"name":"c","\uD800":"x"}],"rows":[]}""")]
    [InlineData("""{"columns":[{"name":"c","extra":{"k":"\uDC00"}}],"rows":[]}""")]
    [InlineData("""{"\uD800":"top","rows":[]}""")]
    public async Task GivenInvalidUnicodeAnywhereInResultSet_WhenExecuteAql_ThenThrowsUnreadableBodyWithoutParseText(string body)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, body);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).ExecuteAqlAsync(new OpenEhrAqlQuery("SELECT e FROM EHR e")));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
        exception.StatusCode.ShouldBe(HttpStatusCode.OK);
        exception.InnerException.ShouldBeNull();
        exception.ToString().ShouldNotContain("Unicode", Case.Insensitive);
        exception.ToString().ShouldNotContain("UTF", Case.Insensitive);
    }

    [Fact]
    public async Task GivenDeeplyNestedValidStrings_WhenExecuteAql_ThenCellsAreExposed()
    {
        var handler = new FakeHttpMessageHandler().Respond(
            HttpStatusCode.OK,
            """{"meta":{"nested":{"é":["ü"]}},"columns":[{"name":"c","extra":{"k":"v"}}],"rows":[[{"a":{"b":["x","\uD83D\uDE00"]}}]]}""");

        OpenEhrResponse<OpenEhrResultSet> response = await TestClient.Create(handler).ExecuteAqlAsync(new OpenEhrAqlQuery("SELECT e FROM EHR e"));

        response.Value.Rows[0][0].GetProperty("a").GetProperty("b")[1].GetString().ShouldBe("\U0001F600");
        response.Value.Meta!.Value.GetProperty("nested").GetProperty("é")[0].GetString().ShouldBe("ü");
    }

    // A wide result set is the hot path: the Unicode check must hold only the containers it is inside, not every sibling.
    [Fact]
    public async Task GivenAWideRowOfScalarsAndStrings_WhenExecuteAql_ThenEveryCellIsExposed()
    {
        string cells = string.Join(',', Enumerable.Range(0, WideCount).Select(i => (i % 3) switch { 0 => "\"s" + i + "\"", 1 => i.ToString(System.Globalization.CultureInfo.InvariantCulture), _ => "null" }));
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, "{\"rows\":[[" + cells + "]]}");

        OpenEhrResponse<OpenEhrResultSet> response = await TestClient.Create(handler).ExecuteAqlAsync(new OpenEhrAqlQuery("SELECT e FROM EHR e"));

        IReadOnlyList<JsonElement> row = response.Value.Rows.ShouldHaveSingleItem();
        row.Count.ShouldBe(WideCount);
        row[0].GetString().ShouldBe("s0");
        row[1].GetInt32().ShouldBe(1);
        row[2].ValueKind.ShouldBe(JsonValueKind.Null);
        row[WideCount - 1].GetString().ShouldBe("s" + (WideCount - 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("\"\\ud800\"")]
    [InlineData("{\"k\":[\"fine\",\"\\udc00\"]}")]
    public async Task GivenAnUnpairedSurrogateAtTheEndOfAWideRow_WhenExecuteAql_ThenUnreadableBody(string last)
    {
        string cells = string.Join(',', Enumerable.Range(0, WideCount).Select(i => i % 2 == 0 ? "\"ok" + i + "\"" : "1"));
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, "{\"rows\":[[" + cells + "," + last + "]]}");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).ExecuteAqlAsync(new OpenEhrAqlQuery("SELECT e FROM EHR e")));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    [Fact]
    public async Task GivenAnUnpairedSurrogatePropertyNameAtTheEndOfAWideObject_WhenExecuteAql_ThenUnreadableBody()
    {
        string members = string.Join(',', Enumerable.Range(0, WideCount).Select(i => "\"k" + i + "\":\"v\""));
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, "{\"meta\":{" + members + ",\"\\ud800\":1},\"rows\":[]}");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).ExecuteAqlAsync(new OpenEhrAqlQuery("SELECT e FROM EHR e")));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    [Fact]
    public async Task GivenAnUnpairedSurrogateAtTheDeepestLevelOfADeepCell_WhenExecuteAql_ThenUnreadableBody()
    {
        string cell = new string('[', DeepCellLevels) + "\"\\ud800\"" + new string(']', DeepCellLevels);
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, "{\"rows\":[[" + cell + "]]}");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).ExecuteAqlAsync(new OpenEhrAqlQuery("SELECT e FROM EHR e")));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    // The valid twin of the test above: the same depth parses, so only the Unicode check can refuse the surrogate there.
    [Fact]
    public async Task GivenAValidStringAtTheDeepestLevelOfADeepCell_WhenExecuteAql_ThenTheStringIsExposed()
    {
        string cell = new string('[', DeepCellLevels) + "\"\\ud83d\\ude00\"" + new string(']', DeepCellLevels);
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, "{\"rows\":[[" + cell + "]]}");

        OpenEhrResponse<OpenEhrResultSet> response = await TestClient.Create(handler).ExecuteAqlAsync(new OpenEhrAqlQuery("SELECT e FROM EHR e"));

        JsonElement element = response.Value.Rows.ShouldHaveSingleItem().ShouldHaveSingleItem();
        for (int level = 0; level < DeepCellLevels; level++)
        {
            element = element.EnumerateArray().ShouldHaveSingleItem();
        }

        element.GetString().ShouldBe("\U0001F600");
    }

    [Fact]
    public async Task GivenQuery_WhenExecuteAqlWithGet_ThenSendsEscapedQueryStringWithExplodedParameters()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, ResultSetJson);
        var query = new OpenEhrAqlQuery("SELECT c FROM EHR e CONTAINS COMPOSITION c WHERE c/name/value = $name AND x > $ratio")
        {
            EhrId = Fixtures.EhrId,
            Offset = 0,
            Fetch = 20,
            Parameters = new Dictionary<string, object> { ["name"] = "a&b=c d", ["flag"] = false, ["ratio"] = 0.25 },
        };

        await TestClient.Create(handler).ExecuteAqlWithGetAsync(query);

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("GET");
        request.Uri.ShouldBe(
            "https://ehr.example.org/openehr/v1/query/aql?q=SELECT%20c%20FROM%20EHR%20e%20CONTAINS%20COMPOSITION%20c%20WHERE%20c%2Fname%2Fvalue%20%3D%20%24name%20AND%20x%20%3E%20%24ratio"
            + "&ehr_id=7d44b88c-4199-4bad-97dc-d78268e01398&offset=0&fetch=20&name=a%26b%3Dc%20d&flag=false&ratio=0.25");
        request.Body.ShouldBeNull();
        request.Header("openehr-ehr-id").ShouldBeNull();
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
    public async Task GivenParameterNamedLikeReservedQueryField_WhenExecuteAqlWithGet_ThenThrowsWithoutSending(string name)
    {
        var handler = new FakeHttpMessageHandler();
        var query = new OpenEhrAqlQuery("SELECT e FROM EHR e") { Parameters = new Dictionary<string, object> { [name] = "x" } };

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => TestClient.Create(handler).ExecuteAqlWithGetAsync(query));

        exception.ParamName.ShouldBe("query");
        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("a", "A")]
    [InlineData("Name", "name")]
    [InlineData("é", "É")]
    public async Task GivenParametersDifferingOnlyByCase_WhenExecuteAqlWithGet_ThenThrowsWithoutSendingBecauseTheServerCombinesThem(string first, string second)
    {
        var handler = new FakeHttpMessageHandler();
        var query = new OpenEhrAqlQuery("SELECT e FROM EHR e") { Parameters = new Dictionary<string, object> { [first] = "x", [second] = "y" } };

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => TestClient.Create(handler).ExecuteAqlWithGetAsync(query));

        exception.ParamName.ShouldBe("query");
        exception.Message.ShouldStartWith("Two parameters have names that differ only by case, which GET cannot carry apart; send this request with POST.");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenReservedNameAndItsOtherCaseForm_WhenExecuteAqlWithGet_ThenTheReservedNameRefusalWinsOverTheDuplicateOne()
    {
        var handler = new FakeHttpMessageHandler();
        var query = new OpenEhrAqlQuery("SELECT e FROM EHR e") { Parameters = new Dictionary<string, object> { ["Q"] = "x", ["q"] = "y" } };

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => TestClient.Create(handler).ExecuteAqlWithGetAsync(query));

        exception.ParamName.ShouldBe("query");
        exception.Message.ShouldStartWith("A parameter is named like a reserved query field (q, ehr_id, offset or fetch, in any case); send this request with POST.");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public void GivenUnsupportedParameterValue_WhenCreatingQuery_ThenTheMessageDoesNotQuoteTheName()
    {
        ArgumentException exception = Should.Throw<ArgumentException>(
            () => new OpenEhrAqlQuery("SELECT e FROM EHR e") { Parameters = new Dictionary<string, object> { ["secret" + '\uD800'] = new object() } });

        exception.ParamName.ShouldBe("value");
        exception.Message.ShouldStartWith("A parameter has an unsupported value; use a string, bool, int, long, finite double, decimal or Guid.");
        exception.Message.ShouldNotContain("secret");
    }

    [Fact]
    public async Task GivenParameterWithEmptyName_WhenExecuteAqlWithGet_ThenThrowsWithoutSendingBecauseTheServerRefusesIt()
    {
        var handler = new FakeHttpMessageHandler();
        var query = new OpenEhrAqlQuery("SELECT e FROM EHR e") { Parameters = new Dictionary<string, object> { [string.Empty] = "x" } };

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => TestClient.Create(handler).ExecuteAqlWithGetAsync(query));

        exception.ParamName.ShouldBe("query");
        exception.Message.ShouldStartWith("A parameter has an empty name, which the server refuses.");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenParameterWithEmptyName_WhenExecuteAql_ThenThrowsWithoutSendingBecauseTheServerRefusesItOnPostToo()
    {
        var handler = new FakeHttpMessageHandler();
        var query = new OpenEhrAqlQuery("SELECT e FROM EHR e") { Parameters = new Dictionary<string, object> { [string.Empty] = "x" } };

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => TestClient.Create(handler).ExecuteAqlAsync(query));

        exception.ParamName.ShouldBe("query");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenParametersDifferingOnlyByCase_WhenExecuteAql_ThenPostSendsBothAsDistinctMembers()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, ResultSetJson);
        var query = new OpenEhrAqlQuery("SELECT e FROM EHR e") { Parameters = new Dictionary<string, object> { ["a"] = "x", ["A"] = "y" } };

        await TestClient.Create(handler).ExecuteAqlAsync(query);

        handler.SingleRequest.Body.ShouldBe("""{"q":"SELECT e FROM EHR e","query_parameters":{"a":"x","A":"y"}}""");
    }

    [Fact]
    public void GivenNegativeOffset_WhenCreatingQuery_ThenThrows()
    {
        ArgumentOutOfRangeException exception = Should.Throw<ArgumentOutOfRangeException>(() => new OpenEhrAqlQuery("SELECT e FROM EHR e") { Offset = -1 });

        exception.ParamName.ShouldBe("value");
    }

    [Fact]
    public void GivenNegativeFetch_WhenCreatingQuery_ThenThrows()
    {
        ArgumentOutOfRangeException exception = Should.Throw<ArgumentOutOfRangeException>(() => new OpenEhrAqlQuery("SELECT e FROM EHR e") { Fetch = -1 });

        exception.ParamName.ShouldBe("value");
    }

    [Theory]
    [InlineData("")]
    [InlineData("7d44b88c\r\nX-Injected: 1")]
    [InlineData("7d44b88c 4199")]
    public void GivenEhrIdThatCannotBeAHeaderValue_WhenCreatingQuery_ThenThrows(string ehrId)
    {
        ArgumentException exception = Should.Throw<ArgumentException>(() => new OpenEhrAqlQuery("SELECT e FROM EHR e") { EhrId = ehrId });

        exception.ParamName.ShouldBe("value");
    }

    [Fact]
    public void GivenBlankQuery_WhenCreatingQuery_ThenThrows()
    {
        ArgumentException exception = Should.Throw<ArgumentException>(() => new OpenEhrAqlQuery(" "));

        exception.ParamName.ShouldBe("query");
    }

    [Fact]
    public void GivenUnsupportedParameterValue_WhenCreatingQuery_ThenThrows()
    {
        ArgumentException exception = Should.Throw<ArgumentException>(
            () => new OpenEhrAqlQuery("SELECT e FROM EHR e") { Parameters = new Dictionary<string, object> { ["when"] = DateTime.UtcNow } });

        exception.ParamName.ShouldBe("value");
    }

    [Fact]
    public void GivenNonFiniteDouble_WhenCreatingQuery_ThenThrows()
    {
        ArgumentException exception = Should.Throw<ArgumentException>(
            () => new OpenEhrAqlQuery("SELECT e FROM EHR e") { Parameters = new Dictionary<string, object> { ["x"] = double.NaN } });

        exception.ParamName.ShouldBe("value");
    }

    [Fact]
    public void GivenCallerMutatesParametersAfterwards_WhenReadingQuery_ThenQueryKeepsItsCopy()
    {
        var parameters = new Dictionary<string, object> { ["name"] = "a" };
        var query = new OpenEhrAqlQuery("SELECT e FROM EHR e") { Parameters = parameters };

        parameters["name"] = "b";

        query.Parameters["name"].ShouldBe("a");
    }
}
