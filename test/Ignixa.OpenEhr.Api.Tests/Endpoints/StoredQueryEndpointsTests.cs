// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.Queries;
using Microsoft.Extensions.DependencyInjection;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

public sealed class StoredQueryEndpointsTests
{
    private const string Name = "org.openehr::ehrs";
    private const string Query = "SELECT e/ehr_id/value FROM EHR e";
    private const string Definition = "/openehr/v1/definition/query";
    private const string Execution = "/openehr/v1/query/" + Name;
    private const string PostBody = """{"offset":2,"fetch":3,"query_parameters":{"tag":1.50}}""";

    [Theory]
    [InlineData("/openehr/v1")]
    [InlineData("/tenant/1/openehr/v1")]
    public async Task GivenAStoreWithAnotherVersion_WhenPutByPrefix_ThenLocationNamesTheConcreteVersionWithoutUsingHost(string basePath)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        string path = $"{basePath}/definition/query/{Name}";
        using HttpResponseMessage seed = await PutAsync(client, $"{path}/2.4.9?query_type=aql");
        seed.StatusCode.ShouldBe(HttpStatusCode.OK);

        using HttpResponseMessage response = await PutAsync(client, $"{path}/2.4");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.Location!.OriginalString.ShouldBe($"{path}/2.4.10");
        (await response.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();

        using HttpResponseMessage duplicate = await PutAsync(client, $"{path}/2.4.10");
        duplicate.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task GivenStoredVersions_WhenListedOrReadByPrefix_ThenListsAreArraysAndOnlyTheVersionedRouteReturnsOne()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage first = await PutAsync(client, $"{Definition}/{Name}/1.0.0");
        using HttpResponseMessage second = await PutAsync(client, $"{Definition}/{Name}/1.2.0");
        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        second.StatusCode.ShouldBe(HttpStatusCode.OK);

        foreach (string pattern in new[] { string.Empty, "/org.openehr", $"/{Name}" })
        {
            using HttpResponseMessage list = await client.GetAsync(Definition + pattern);
            list.StatusCode.ShouldBe(HttpStatusCode.OK);
            using JsonDocument body = await list.ReadJsonAsync();
            body.RootElement.EnumerateArray().Select(item => item.GetProperty("version").GetString())
                .ShouldBe(["1.0.0", "1.2.0"]);
        }

        using HttpResponseMessage resolved = await client.GetAsync($"{Definition}/{Name}/1");
        resolved.StatusCode.ShouldBe(HttpStatusCode.OK);
        using JsonDocument document = await resolved.ReadJsonAsync();
        JsonElement resource = document.RootElement;
        resource.EnumerateObject().Select(field => field.Name).ShouldBe(["name", "type", "version", "saved", "q"]);
        resource.GetProperty("name").GetString().ShouldBe(Name);
        resource.GetProperty("type").GetString().ShouldBe("AQL");
        resource.GetProperty("version").GetString().ShouldBe("1.2.0");
        (resource.GetProperty("saved").GetDateTimeOffset().Ticks % TimeSpan.TicksPerMillisecond).ShouldBe(0);
        resource.GetProperty("q").GetString().ShouldBe(Query);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenAnAlternateJsonNamingPolicy_WhenReadingDefinitions_ThenWireNamesAreUnchanged(bool list)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithServices(services => services.ConfigureHttpJsonOptions(
                options => options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseUpper));
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage put = await PutAsync(client, $"{Definition}/{Name}/1.0.0");
        put.StatusCode.ShouldBe(HttpStatusCode.OK);

        using HttpResponseMessage response = await client.GetAsync(list ? Definition : $"{Definition}/{Name}/1.0.0");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using JsonDocument document = await response.ReadJsonAsync();
        JsonElement definition = list ? document.RootElement[0] : document.RootElement;
        definition.EnumerateObject().Select(field => field.Name).ShouldBe(["name", "type", "version", "saved", "q"]);
    }

    [Theory]
    [InlineData("?query_type=SQL", "text/plain", 400)]
    [InlineData("?query_type=AQL&query_type=AQL", "text/plain", 400)]
    [InlineData("", "application/json", 415)]
    public async Task GivenAnInvalidDefinitionTransport_WhenPut_ThenItIsRefused(string suffix, string mediaType, int status)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PutAsync(client, $"{Definition}/{Name}{suffix}", mediaType);

        ((int)response.StatusCode).ShouldBe(status);
    }

    [Fact]
    public async Task GivenAnOverLimitBody_WhenPuttingAQuery_Then413()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Api:MaxJsonBodyBytes", "10");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PutAsync(client, $"{Definition}/{Name}");

        response.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(false, "/1.2")]
    [InlineData(true, "")]
    [InlineData(true, "/1.2")]
    public async Task GivenStoredExecution_WhenRequested_ThenResultHasNameAndOnlyGetHasHref(bool post, string version)
    {
        const string ehrId = "347a5490-55ee-4da9-b91a-9bba710f730e";
        const string getQuery = "?offset=2&fetch=3&tag=hello%20world";
        ConcurrentQueue<object> requests = new();
        OpenEhrResult<AqlResultSet> result = new AqlResultSet(Query, [], [], 2, 3, DateTimeOffset.UnixEpoch) { Name = Name };
        await using OpenEhrFactory factory = Enabled().WithContainer(builder => CannedMediator.Register(builder, result, requests));
        using HttpClient client = factory.CreateClient();
        string path = Execution + version + (post ? string.Empty : getQuery);
        using var request = new HttpRequestMessage(post ? HttpMethod.Post : HttpMethod.Get, path);
        request.Headers.Add("openehr-ehr-id", ehrId);
        request.Headers.Host = "not-used.example";
        if (post)
        {
            request.Content = new StringContent(PostBody, Encoding.UTF8, "application/json");
        }

        using HttpResponseMessage response = await client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        using JsonDocument body = await response.ReadJsonAsync();
        body.RootElement.GetProperty("name").GetString().ShouldBe(Name);
        JsonElement meta = body.RootElement.GetProperty("meta");
        meta.TryGetProperty("_href", out JsonElement href).ShouldBe(!post);
        if (!post)
        {
            href.GetString().ShouldBe(path);
        }

        ExecuteStoredQuery execution = requests.ShouldHaveSingleItem().ShouldBeOfType<ExecuteStoredQuery>();
        execution.TenantId.Value.ShouldBe(1);
        execution.QualifiedQueryName.ShouldBe(Name);
        execution.Version.ShouldBe(version.Length == 0 ? null : "1.2");
        execution.Offset.ShouldBe(2);
        execution.Fetch.ShouldBe(3);
        execution.EhrId.ShouldBe(Guid.Parse(ehrId));
        object? tag = execution.QueryParameters.ShouldHaveSingleItem().Value;
        if (post)
        {
            tag.ShouldBeOfType<JsonElement>().GetRawText().ShouldBe("1.50");
        }
        else
        {
            tag.ShouldBe("hello world");
        }
    }

    [Theory]
    [InlineData("""{"fetch":3,"query_parameters":{}}""", "offset is required.")]
    [InlineData("""{"offset":2,"query_parameters":{}}""", "fetch is required.")]
    [InlineData("""{"offset":2,"fetch":3}""", "query_parameters is required.")]
    [InlineData("""{"offset":2,"fetch":3,"query_parameters":null}""", "query_parameters is required.")]
    [InlineData("""{"offset":2,"fetch":3,"query_parameters":{},"q":"private"}""",
        "The request body has an attribute other than offset, fetch and query_parameters.")]
    public async Task GivenAnInvalidStoredQueryBody_WhenPost_Then400NoStoreWithoutDispatch(string body, string error)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Enabled().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();
        using var content = new StringContent(body, Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await client.PostAsync(Execution, content);

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe([error]);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("?q=private", "q is not accepted for stored queries.")]
    [InlineData("?tag=x&tag=y", "A query parameter is given more than once.")]
    public async Task GivenAnInvalidStoredQueryString_WhenGet_Then400NoStore(string suffix, string error)
    {
        await using OpenEhrFactory factory = Enabled();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(Execution + suffix);

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe([error]);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenAqlDisabled_WhenUsingStoredRoutes_ThenOnlyDefinitionsAreAvailable()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage put = await PutAsync(client, $"{Definition}/{Name}");
        put.StatusCode.ShouldBe(HttpStatusCode.OK);

        using HttpResponseMessage get = await client.GetAsync(Execution);
        using var content = new StringContent(PostBody, Encoding.UTF8, "application/json");
        using HttpResponseMessage post = await client.PostAsync(Execution + "/1", content);

        get.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        post.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("?ehr_id=not-a-uuid", "ehr_id is not a UUID.")]
    [InlineData("?q=private", "q is not accepted for stored queries.")]
    public async Task GivenAnInvalidPostQueryParameter_WhenExecutingAStoredQuery_Then400NoStore(string suffix, string error)
    {
        await using OpenEhrFactory factory = Enabled();
        using HttpClient client = factory.CreateClient();
        using var content = new StringContent(PostBody, Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await client.PostAsync(Execution + suffix, content);

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe([error]);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenAQueryOverTheCharacterBound_WhenPuttingAQuery_Then400()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Api:Aql:MaxQueryLength", "10");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PutAsync(client, $"{Definition}/{Name}");

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(["q is longer than 10 characters."]);
    }

    [Fact]
    public async Task GivenInvalidUtf8_WhenPuttingAQuery_Then400WithoutEchoingTheBody()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        using var content = new ByteArrayContent([0xC3, 0x28]);
        content.Headers.ContentType = new MediaTypeHeaderValue("text/plain");

        using HttpResponseMessage response = await client.PutAsync($"{Definition}/{Name}", content);

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(["The query body is not valid UTF-8."]);
    }

    [Fact]
    public async Task GivenAQueryStoredInTenantOne_WhenExecuted_ThenTenantOneGets501AndTenantTwoCannotFindIt()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.MultiTenantJwt().WithSetting("OpenEhr:Api:Aql:Enabled", "true");
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", TestTokens.Valid(TestTokens.Claim("tenant_id", "1 2")));
        using HttpResponseMessage put = await PutAsync(client, "/tenant/1" + Definition + "/" + Name);
        put.StatusCode.ShouldBe(HttpStatusCode.OK);

        using HttpResponseMessage first = await client.GetAsync("/tenant/1" + Execution);
        using HttpResponseMessage second = await client.GetAsync("/tenant/2" + Execution);

        (await first.ShouldBeOpenEhrErrorAsync(501)).ShouldBe("This server's storage does not execute AQL queries.");
        second.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        first.Headers.CacheControl!.NoStore.ShouldBeTrue();
        second.Headers.CacheControl!.NoStore.ShouldBeTrue();
    }

    private static OpenEhrFactory Enabled() =>
        OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Api:Aql:Enabled", "true");

    private static async Task<HttpResponseMessage> PutAsync(HttpClient client, string path, string mediaType = "text/plain")
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, path);
        request.Headers.Host = "not-used.example";
        request.Content = new StringContent(Query, Encoding.UTF8, mediaType);

        return await client.SendAsync(request);
    }
}
