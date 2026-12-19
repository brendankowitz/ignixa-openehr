// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Client.Tests.TestSupport;

namespace Ignixa.OpenEhr.Client.Tests;

public sealed class StoredQueryDefinitionTests
{
    private const string Name = "org.openehr::ehrs";
    private const string Aql = "SELECT e/ehr_id/value FROM EHR e";
    private const string Definitions = "https://ehr.example.org/openehr/v1/definition/query";
    private const string DefinitionJson =
        """{"name":"org.openehr::ehrs","type":"AQL","version":"1.2.0","saved":"2026-12-11T01:02:03.004Z","q":"SELECT e/ehr_id/value FROM EHR e"}""";

    [Fact]
    public async Task GivenNameAndVersion_WhenStoreQuery_ThenPutsPlainTextUtf8WithQueryTypeAql()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK);

        await TestClient.Create(handler).StoreQueryAsync(Name, "SELECT 'é' FROM EHR e", "1.0.0");

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("PUT");
        request.Uri.ShouldBe($"{Definitions}/org.openehr%3A%3Aehrs/1.0.0?query_type=AQL");
        request.Header("Content-Type").ShouldBe("text/plain; charset=utf-8");
        request.Header("Accept").ShouldBe("application/json");
        request.Header("Prefer").ShouldBeNull();
        request.Body.ShouldBe("SELECT 'é' FROM EHR e");
    }

    [Fact]
    public async Task GivenNoVersion_WhenStoreQuery_ThenOmitsVersionSegment()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK);

        await TestClient.Create(handler).StoreQueryAsync(Name, Aql);

        handler.SingleRequest.Uri.ShouldBe($"{Definitions}/org.openehr%3A%3Aehrs?query_type=AQL");
    }

    [Fact]
    public async Task GivenNameAndVersionNeedingEscapes_WhenStoreQuery_ThenEachIsOneEscapedSegment()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK);

        await TestClient.Create(handler).StoreQueryAsync("a/b c?#", Aql, "1.0/0 x");

        handler.SingleRequest.Uri.ShouldBe($"{Definitions}/a%2Fb%20c%3F%23/1.0%2F0%20x?query_type=AQL");
    }

    [Theory]
    [InlineData("/openehr/v1/definition/query/org.openehr%3A%3Aehrs/1.0.0")]
    [InlineData("/openehr/v1/definition/query/org.openehr::ehrs/1.0.0")]
    [InlineData("org.openehr%3A%3Aehrs/1.0.0")]
    [InlineData("https://ehr.example.org/openehr/v1/definition/query/org.openehr%3A%3Aehrs/1.0.0")]
    [InlineData("HTTPS://EHR.EXAMPLE.ORG:443/openehr/v1/definition/query/org.openehr%3A%3Aehrs/1.0.0")]
    public async Task GivenLocationUnderOwnDefinitionPrefix_WhenStoreQuery_ThenNameAndVersionAreParsed(string location)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, configure: r => r.Headers.TryAddWithoutValidation("Location", location));

        OpenEhrResponse<OpenEhrStoredQueryVersion> response = await TestClient.Create(handler).StoreQueryAsync(Name, Aql);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Value.Name.ShouldBe(Name);
        response.Value.Version.ShouldBe("1.0.0");
        response.Location.ShouldNotBeNull().AbsoluteUri.ShouldStartWith("https://ehr.example.org/openehr/v1/definition/query/org.openehr");
    }

    [Fact]
    public async Task GivenLocationWithEscapedVersion_WhenStoreQuery_ThenVersionIsUnescaped()
    {
        var handler = new FakeHttpMessageHandler().Respond(
            HttpStatusCode.OK, configure: r => r.Headers.TryAddWithoutValidation("Location", "/openehr/v1/definition/query/a%2Fb/1.0%2F0%20x"));

        OpenEhrResponse<OpenEhrStoredQueryVersion> response = await TestClient.Create(handler).StoreQueryAsync("a/b", Aql);

        response.Value.Name.ShouldBe("a/b");
        response.Value.Version.ShouldBe("1.0/0 x");
    }

    [Theory]
    [InlineData("https://other.example.org/openehr/v1/definition/query/org.openehr%3A%3Aehrs/1.0.0")]
    [InlineData("http://ehr.example.org/openehr/v1/definition/query/org.openehr%3A%3Aehrs/1.0.0")]
    [InlineData("https://ehr.example.org:8443/openehr/v1/definition/query/org.openehr%3A%3Aehrs/1.0.0")]
    [InlineData("/openehr/v1/query/org.openehr%3A%3Aehrs/1.0.0")]
    [InlineData("/tenant/7/openehr/v1/definition/query/org.openehr%3A%3Aehrs/1.0.0")]
    [InlineData("/definition/query/org.openehr%3A%3Aehrs/1.0.0")]
    [InlineData("/openehr/v1/definition/query/org.openehr%3A%3Aother/1.0.0")]
    [InlineData("/openehr/v1/definition/query/org.openehr%3A%3Aehrs/1.0.0/extra")]
    [InlineData("/openehr/v1/definition/query/org.openehr%3A%3Aehrs")]
    [InlineData("/openehr/v1/definition/query/org.openehr%3A%3Aehrs/")]
    [InlineData("/openehr/v1/definition/query/org.openehr%3A%3Aehrs/1.0.0?x=1")]
    [InlineData("/openehr/v1/definition/query/org.openehr%3A%3Aehrs/1.0.0#frag")]
    [InlineData("/openehr/v1/definition/query//1.0.0")]
    [InlineData("https://user@ehr.example.org/openehr/v1/definition/query/org.openehr%3A%3Aehrs/1.0.0")]
    [InlineData("https://user:secret@ehr.example.org/openehr/v1/definition/query/org.openehr%3A%3Aehrs/1.0.0")]
    public async Task GivenLocationOutsideOwnDefinitionPrefix_WhenStoreQuery_ThenNameAndVersionAreNull(string location)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, configure: r => r.Headers.TryAddWithoutValidation("Location", location));

        OpenEhrResponse<OpenEhrStoredQueryVersion> response = await TestClient.Create(handler).StoreQueryAsync(Name, Aql);

        response.Value.Name.ShouldBeNull();
        response.Value.Version.ShouldBeNull();
        response.Location.ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenTenantAddress_WhenStoreQuery_ThenOnlyThatTenantsPrefixIsOwn()
    {
        var handler = new FakeHttpMessageHandler()
            .Respond(HttpStatusCode.OK, configure: r => r.Headers.TryAddWithoutValidation("Location", "/tenant/7/openehr/v1/definition/query/q/2"))
            .Respond(HttpStatusCode.OK, configure: r => r.Headers.TryAddWithoutValidation("Location", "/openehr/v1/definition/query/q/2"));
        var client = new OpenEhrClient(new HttpClient(handler), OpenEhrServiceAddress.ForTenant(new Uri("https://ehr.example.org"), 7));

        OpenEhrResponse<OpenEhrStoredQueryVersion> own = await client.StoreQueryAsync("q", Aql);
        OpenEhrResponse<OpenEhrStoredQueryVersion> other = await client.StoreQueryAsync("q", Aql);

        own.Value.Name.ShouldBe("q");
        own.Value.Version.ShouldBe("2");
        other.Value.Name.ShouldBeNull();
        other.Value.Version.ShouldBeNull();
    }

    [Fact]
    public async Task GivenNoLocation_WhenStoreQuery_ThenValueHasNullsAndLocationIsNull()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK);

        OpenEhrResponse<OpenEhrStoredQueryVersion> response = await TestClient.Create(handler).StoreQueryAsync(Name, Aql);

        response.Value.Name.ShouldBeNull();
        response.Value.Version.ShouldBeNull();
        response.Location.ShouldBeNull();
    }

    [Theory]
    [InlineData(HttpStatusCode.Created)]
    [InlineData(HttpStatusCode.NoContent)]
    public async Task GivenUnexpectedSuccessStatus_WhenStoreQuery_ThenThrowsUnexpectedStatus(HttpStatusCode status)
    {
        var handler = new FakeHttpMessageHandler().Respond(status);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).StoreQueryAsync(Name, Aql));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnexpectedStatus);
    }

    [Fact]
    public async Task GivenExistingVersion_WhenStoreQuery_ThenThrowsRejectedConflict()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Conflict, """{"message":"The version exists.","code":409}""");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).StoreQueryAsync(Name, Aql, "1.0.0"));

        exception.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        exception.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
        exception.Message.ShouldBe("The openEHR server rejected the PUT request with status 409 (Conflict).");
    }

    [Theory]
    [InlineData(null, Aql, null, "qualifiedName")]
    [InlineData("", Aql, null, "qualifiedName")]
    [InlineData(" ", Aql, null, "qualifiedName")]
    [InlineData(".", Aql, null, "qualifiedName")]
    [InlineData("..", Aql, null, "qualifiedName")]
    [InlineData(Name, null, null, "aql")]
    [InlineData(Name, "", null, "aql")]
    [InlineData(Name, " \r\n", null, "aql")]
    [InlineData(Name, Aql, "", "version")]
    [InlineData(Name, Aql, " ", "version")]
    [InlineData(Name, Aql, ".", "version")]
    [InlineData(Name, Aql, "..", "version")]
    public async Task GivenUnsafeArguments_WhenStoreQuery_ThenThrowsWithoutSending(string? name, string? aql, string? version, string paramName)
    {
        var handler = new FakeHttpMessageHandler();

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => TestClient.Create(handler).StoreQueryAsync(name!, aql!, version));

        exception.ParamName.ShouldBe(paramName);
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenInvalidUnicodeQuery_WhenStoreQuery_ThenThrowsWithoutSendingAndDoesNotQuoteTheQuery()
    {
        var handler = new FakeHttpMessageHandler();

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(
            () => TestClient.Create(handler).StoreQueryAsync(Name, "SELECT secret-\uD800 FROM EHR e"));

        exception.ParamName.ShouldBe("aql");
        exception.Message.ShouldNotContain("secret");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenNoPattern_WhenListStoredQueries_ThenGetsEveryDefinition()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, $"[{DefinitionJson},{DefinitionJson.Replace("1.2.0", "1.3.0", StringComparison.Ordinal)}]");

        OpenEhrResponse<IReadOnlyList<OpenEhrStoredQuery>> response = await TestClient.Create(handler).ListStoredQueriesAsync();

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("GET");
        request.Uri.ShouldBe(Definitions);
        request.Header("Accept").ShouldBe("application/json");
        request.Body.ShouldBeNull();
        response.Value.Select(d => d.Version).ShouldBe(["1.2.0", "1.3.0"]);
        OpenEhrStoredQuery first = response.Value[0];
        first.Name.ShouldBe(Name);
        first.Type.ShouldBe("AQL");
        first.Saved.ShouldBe(new DateTimeOffset(2026, 12, 11, 1, 2, 3, 4, TimeSpan.Zero));
        first.Query.ShouldBe(Aql);
    }

    [Fact]
    public async Task GivenEmptyList_WhenListStoredQueries_ThenValueIsEmpty()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, "[]");

        OpenEhrResponse<IReadOnlyList<OpenEhrStoredQuery>> response = await TestClient.Create(handler).ListStoredQueriesAsync();

        response.Value.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("org.openehr", "org.openehr")]
    [InlineData(Name, "org.openehr%3A%3Aehrs")]
    [InlineData("a/b c", "a%2Fb%20c")]
    public async Task GivenPattern_WhenListStoredQueries_ThenItIsOneEscapedSegment(string pattern, string escaped)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, "[]");

        await TestClient.Create(handler).ListStoredQueriesAsync(pattern);

        handler.SingleRequest.Uri.ShouldBe($"{Definitions}/{escaped}");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(".")]
    [InlineData("..")]
    public async Task GivenUnsafePattern_WhenListStoredQueries_ThenThrowsWithoutSending(string pattern)
    {
        var handler = new FakeHttpMessageHandler();

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => TestClient.Create(handler).ListStoredQueriesAsync(pattern));

        exception.ParamName.ShouldBe("namePattern");
        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("""{"name":"n","type":"AQL","version":"1","saved":"2026-12-11T01:02:03Z"}""")]
    [InlineData("""{"name":"n","type":"AQL","version":"1","q":"x"}""")]
    [InlineData("""{"name":"n","type":"AQL","saved":"2026-12-11T01:02:03Z","q":"x"}""")]
    [InlineData("""{"name":"n","version":"1","saved":"2026-12-11T01:02:03Z","q":"x"}""")]
    [InlineData("""{"type":"AQL","version":"1","saved":"2026-12-11T01:02:03Z","q":"x"}""")]
    [InlineData("""{"name":null,"type":"AQL","version":"1","saved":"2026-12-11T01:02:03Z","q":"x"}""")]
    [InlineData("""{"name":"n","type":"AQL","version":"1","saved":"yesterday","q":"x"}""")]
    [InlineData("""{"name":"n","type":"AQL","version":"1","saved":"2026-12-11T01:02:03","q":"x"}""")]
    [InlineData("""{"name":"n","type":"AQL","version":"1","saved":"2026-12-11T01:02:03.004","q":"x"}""")]
    [InlineData("""{"name":"n","type":"AQL","version":"1","saved":"2026-12-11","q":"x"}""")]
    [InlineData("""{"name":"n","type":"AQL","version":"1","saved":20261211,"q":"x"}""")]
    [InlineData("""{"name":"n","type":"AQL","version":1,"saved":"2026-12-11T01:02:03Z","q":"x"}""")]
    [InlineData("""{"name":"n","type":"AQL","version":"1","saved":"2026-12-11T01:02:03Z","q":"\uD800"}""")]
    [InlineData("""[]""")]
    [InlineData("""42""")]
    public async Task GivenDefinitionThatBreaksTheShape_WhenGetStoredQuery_ThenThrowsUnreadableBodyWithoutParseText(string body)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, body);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).GetStoredQueryAsync(Name, "1"));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
        exception.InnerException.ShouldBeNull();
        exception.Message.ShouldBe("The openEHR server sent an invalid response to the GET request with status 200 (OK): the body could not be read as the expected representation.");
    }

    [Fact]
    public async Task GivenOffsetsOtherThanZ_WhenGetStoredQuery_ThenSavedKeepsTheOffset()
    {
        var handler = new FakeHttpMessageHandler()
            .Respond(HttpStatusCode.OK, DefinitionJson.Replace("2026-12-11T01:02:03.004Z", "2026-12-11T13:02:03+12:00", StringComparison.Ordinal))
            .Respond(HttpStatusCode.OK, DefinitionJson.Replace("2026-12-11T01:02:03.004Z", "2026-12-11T01:02:03-05:30", StringComparison.Ordinal));
        OpenEhrClient client = TestClient.Create(handler);

        (await client.GetStoredQueryAsync(Name, "1")).Value.Saved.ShouldBe(new DateTimeOffset(2026, 12, 11, 13, 2, 3, TimeSpan.FromHours(12)));
        (await client.GetStoredQueryAsync(Name, "1")).Value.Saved.Offset.ShouldBe(-new TimeSpan(5, 30, 0));
    }

    [Fact]
    public async Task GivenXmlClient_WhenCallingDefinitionEndpoints_ThenEveryRequestAcceptsJson()
    {
        var handler = new FakeHttpMessageHandler()
            .Respond(HttpStatusCode.OK)
            .Respond(HttpStatusCode.OK, $"[{DefinitionJson}]")
            .Respond(HttpStatusCode.OK, DefinitionJson);
        OpenEhrClient client = TestClient.CreateXml(handler);

        await client.StoreQueryAsync(Name, Aql, "1.0.0");
        await client.ListStoredQueriesAsync();
        await client.GetStoredQueryAsync(Name, "1");

        handler.Requests.Count.ShouldBe(3);
        handler.Requests.ShouldAllBe(r => r.Header("Accept") == "application/json");
    }

    [Fact]
    public async Task GivenOneBadEntry_WhenListStoredQueries_ThenWholeListIsUnreadable()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, $"[{DefinitionJson},{{\"name\":\"n\"}}]");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).ListStoredQueriesAsync());

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    [Theory]
    [InlineData("text/plain")]
    [InlineData("application/xml")]
    [InlineData(null)]
    public async Task GivenNonJsonMediaType_WhenReadingDefinitions_ThenThrowsUnreadableBody(string? mediaType)
    {
        var handler = new FakeHttpMessageHandler()
            .Respond(HttpStatusCode.OK, $"[{DefinitionJson}]", mediaType)
            .Respond(HttpStatusCode.OK, DefinitionJson, mediaType);
        OpenEhrClient client = TestClient.Create(handler);

        (await Should.ThrowAsync<OpenEhrApiException>(() => client.ListStoredQueriesAsync())).Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
        (await Should.ThrowAsync<OpenEhrApiException>(() => client.GetStoredQueryAsync(Name, "1"))).Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    [Fact]
    public async Task GivenPartialVersion_WhenGetStoredQuery_ThenGetsVersionedRouteAndDecodesTheResolvedDefinition()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, DefinitionJson);

        OpenEhrResponse<OpenEhrStoredQuery> response = await TestClient.Create(handler).GetStoredQueryAsync(Name, "1");

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("GET");
        request.Uri.ShouldBe($"{Definitions}/org.openehr%3A%3Aehrs/1");
        request.Header("Accept").ShouldBe("application/json");
        response.Value.Version.ShouldBe("1.2.0");
        response.Value.Query.ShouldBe(Aql);
    }

    [Fact]
    public async Task GivenUnknownDefinition_WhenGetStoredQuery_ThenThrowsRejectedNotFound()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NotFound, """{"message":"No such query.","code":404}""");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).GetStoredQueryAsync(Name, "9"));

        exception.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        exception.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
    }

    [Theory]
    [InlineData(null, "1", "qualifiedName")]
    [InlineData("", "1", "qualifiedName")]
    [InlineData(" ", "1", "qualifiedName")]
    [InlineData("..", "1", "qualifiedName")]
    [InlineData(Name, null, "version")]
    [InlineData(Name, "", "version")]
    [InlineData(Name, "  ", "version")]
    [InlineData(Name, ".", "version")]
    public async Task GivenUnsafeArguments_WhenGetStoredQuery_ThenThrowsWithoutSending(string? name, string? version, string paramName)
    {
        var handler = new FakeHttpMessageHandler();

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => TestClient.Create(handler).GetStoredQueryAsync(name!, version!));

        exception.ParamName.ShouldBe(paramName);
        handler.Requests.ShouldBeEmpty();
    }
}
