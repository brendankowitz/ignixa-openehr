// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Autofac;
using Ignixa.OpenEhr.Application.Tags;
using Ignixa.OpenEhr.Domain.Storage;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.OpenEhrRequests;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

public sealed class ItemTagEndpointsTests
{
    [Theory]
    [InlineData("composition", "COMPOSITION", SingleTenantBase)]
    [InlineData("ehr_status", "EHR_STATUS", "/tenant/1/openehr/v1")]
    public async Task GivenBothTargetScopes_WhenWritingTags_ThenReferencesUseTheActualTargetAndOwner(string segment, string kind, string basePath)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithServices(services =>
            services.PostConfigure<JsonOptions>(options => options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseUpper));
        using HttpClient client = factory.CreateClient();
        (string ehr, string version) = await TargetAsync(client, segment, basePath);
        string container = ObjectIdOf(version);
        string targetPath = TagsPath(ehr, segment, container, basePath);
        string versionPath = TagsPath(ehr, segment, version, basePath);
        using HttpResponseMessage put = await client.SendJsonAsync(HttpMethod.Put, targetPath,
            """[{"key":"flag","value":"follow-up","target_path":"/name/value"}]""", Header("Prefer", "return=representation"));
        put.StatusCode.ShouldBe(HttpStatusCode.OK);
        put.Headers.GetValues("Preference-Applied").ShouldBe(["return=representation"]);
        using JsonDocument representation = await put.ReadJsonAsync();
        JsonElement row = representation.RootElement.EnumerateArray().ShouldHaveSingleItem();
        row.EnumerateObject().Select(property => property.Name).ShouldBe(["key", "value", "target_path", "target", "owner_id"], ignoreOrder: true);
        row.GetProperty("value").GetString().ShouldBe("follow-up");
        row.GetProperty("target_path").GetString().ShouldBe("/name/value");
        AssertReference(row.GetProperty("target"), "HIER_OBJECT_ID", container, kind);
        AssertReference(row.GetProperty("owner_id"), "HIER_OBJECT_ID", ehr, "EHR");
        (await ReadTagsAsync(client, versionPath)).GetArrayLength().ShouldBe(0);

        using HttpResponseMessage versionPut = await client.SendJsonAsync(HttpMethod.Put, versionPath, """[{"key":"version"}]""");
        versionPut.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        JsonElement versionRow = (await ReadTagsAsync(client, versionPath)).EnumerateArray().ShouldHaveSingleItem();
        versionRow.EnumerateObject().Select(property => property.Name).ShouldBe(["key", "target", "owner_id"], ignoreOrder: true);
        AssertReference(versionRow.GetProperty("target"), "OBJECT_VERSION_ID", version, kind);
        (await ReadTagsAsync(client, targetPath))[0].GetProperty("key").GetString().ShouldBe("flag");
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("return=minimal", "return=minimal")]
    [InlineData("return=identifier", null)]
    [InlineData("return=unknown", null)]
    public async Task GivenNoSupportedRepresentationRequested_WhenPutWithXmlAccept_ThenWritesAndReturns204(string? prefer, string? applied)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        (string ehr, string version) = await TargetAsync(client);
        string path = TagsPath(ehr, "ehr_status", version);
        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Put, path, """[{"key":"stored"}]""",
            prefer is null ? [Header("Accept", "application/xml")] : [Header("Accept", "application/xml"), Header("Prefer", prefer)]);
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await response.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();
        (response.Headers.TryGetValues("Preference-Applied", out IEnumerable<string>? values) ? values.Single() : null).ShouldBe(applied);
        (await ReadTagsAsync(client, path))[0].GetProperty("key").GetString().ShouldBe("stored");
    }

    [Fact]
    public async Task GivenUnacceptableRepresentation_WhenPuttingTags_Then406BeforeReplacement()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        (string ehr, string version) = await TargetAsync(client);
        string path = TagsPath(ehr, "ehr_status", version);
        using HttpResponseMessage initial = await client.SendJsonAsync(HttpMethod.Put, path, """[{"key":"original"}]""");
        initial.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using HttpResponseMessage result = await client.SendJsonAsync(HttpMethod.Put, path, "[]",
            Header("Prefer", "return=representation"), Header("Accept", "application/xml"));
        result.StatusCode.ShouldBe(HttpStatusCode.NotAcceptable);
        result.Headers.Contains("Preference-Applied").ShouldBeFalse();
        (await ReadTagsAsync(client, path))[0].GetProperty("key").GetString().ShouldBe("original");
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("[null]")]
    [InlineData("[{}]")]
    [InlineData("""[{"key":"ok","target":{},"owner_id":{}}]""")]
    [InlineData("""[{"Key":"private"}]""")]
    [InlineData("""[{"key":"ok","key":"private"}]""")]
    [InlineData("""[{"key":"ok","value":null}]""")]
    [InlineData("""[{"key":"ok","value":42}]""")]
    [InlineData("""[{"key":"ok","target_path":[]}]""")]
    [InlineData("""[{"key":"\uD800"}]""")]
    [InlineData("""[{"key":"ok"}] {}""")]
    public async Task GivenAnInvalidUpdateShape_WhenPuttingTags_Then400WithFixedSafeError(string body)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        (string ehr, string version) = await TargetAsync(client);
        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Put, TagsPath(ehr, "ehr_status", version), body);
        (_, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        errors.ShouldBe(["The request body must be an array of UPDATE_ITEM_TAG objects."]);
    }

    [Fact]
    public async Task GivenMoreThan100Rows_WhenPuttingTags_ThenRejectsBeforeMappingRows()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        (string ehr, string version) = await TargetAsync(client);
        string path = TagsPath(ehr, "ehr_status", version);
        string hundred = string.Join(',', Enumerable.Range(1, 100).Select(number => $$"""{"key":"{{number.ToString(CultureInfo.InvariantCulture)}}"}"""));
        using HttpResponseMessage limit = await client.SendJsonAsync(HttpMethod.Put, path, $"[{hundred}]");
        limit.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using HttpResponseMessage above = await client.SendJsonAsync(HttpMethod.Put, path, $"[null,{hundred}]");
        (_, IReadOnlyList<string> errors) = await above.ShouldBeOpenEhrErrorWithItemsAsync(400);
        errors.ShouldBe(["tags: A target has at most 100 tags."]);
        (await ReadTagsAsync(client, path)).GetArrayLength().ShouldBe(100);
    }

    [Fact]
    public async Task GivenOversizeJsonWithNoContentLength_WhenPuttingTags_ThenFixed413WithoutReplacingTags()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Api:MaxJsonBodyBytes", "64");
        using HttpClient client = factory.CreateClient();
        (string ehr, string version) = await TargetAsync(client);
        string path = TagsPath(ehr, "ehr_status", version);
        using HttpResponseMessage initial = await client.SendJsonAsync(HttpMethod.Put, path, """[{"key":"original"}]""");
        initial.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using var request = new HttpRequestMessage(HttpMethod.Put, path)
        {
            Content = new StreamContent(new UnknownLengthStream(Encoding.UTF8.GetBytes("[]" + new string(' ', 63)))),
        };
        request.Content.Headers.ContentType = new("application/json");
        request.Content.Headers.ContentLength.ShouldBeNull();
        request.Headers.TransferEncodingChunked = true;
        using HttpResponseMessage response = await client.SendAsync(request);
        (await response.ShouldBeOpenEhrErrorAsync(413)).ShouldBe("Payload Too Large");
        (await ReadTagsAsync(client, path))[0].GetProperty("key").GetString().ShouldBe("original");
    }

    [Theory]
    [InlineData("literal%2Fkey", "literal%252Fkey")]
    [InlineData("literal%2fkey", "literal%252fkey")]
    public async Task GivenAnAmbiguousBoundDeleteKey_WhenDeleting_ThenFixed400WithoutDispatch(string key, string segment)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();
        (string ehr, string version) = await TargetAsync(client);
        string path = TagsPath(ehr, "ehr_status", version);
        using HttpResponseMessage put = await client.SendJsonAsync(HttpMethod.Put, path, $$"""[{"key":"{{key}}"},{"key":"plain"}]""");
        put.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Delete, $"{path}/{segment}");
        (_, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        errors.ShouldBe(["The tag key cannot be addressed as a single URL path segment."]);
        requests.OfType<DeleteItemTagCommand>().ShouldBeEmpty();

        using HttpResponseMessage control = await client.SendJsonAsync(HttpMethod.Delete, $"{path}/plain");
        control.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        requests.OfType<DeleteItemTagCommand>().ShouldHaveSingleItem().Key.ShouldBe("plain");
        (await ReadTagsAsync(client, path)).EnumerateArray().ShouldHaveSingleItem().GetProperty("key").GetString().ShouldBe(key);
    }

    [Fact]
    public async Task GivenOrdinalKeys_WhenFilteringAndDeleting_ThenValuesAreNotDecodedTwice()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        (string ehr, string version) = await TargetAsync(client);
        string path = TagsPath(ehr, "ehr_status", version);
        using HttpResponseMessage put = await client.SendJsonAsync(HttpMethod.Put, path,
            """[{"key":"%41","value":"%42","target_path":"/name/value"},{"key":"%41"},{"key":"A"},{"key":"a"}]""");
        put.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        string list = $"{SingleTenantBase}/ehr/{ehr}/tags";
        JsonElement match = (await ReadTagsAsync(client, $"{list}?tag_key=%2541&tag_value=%2542&tag_target_path=%2Fname%2Fvalue"))
            .EnumerateArray().ShouldHaveSingleItem();
        match.GetProperty("key").GetString().ShouldBe("%41");
        using HttpResponseMessage deleted = await client.SendJsonAsync(HttpMethod.Delete, $"{path}/%2541", null, Header("Accept", "application/xml"));
        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await deleted.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();
        (await ReadTagsAsync(client, list)).EnumerateArray().Select(row => row.GetProperty("key").GetString()).ShouldBe(["A", "a"]);
        using HttpResponseMessage clear = await client.SendJsonAsync(HttpMethod.Put, path, "[]", Header("Prefer", "return=representation"));
        clear.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await clear.Content.ReadAsStringAsync()).ShouldBe("[]");
        (await ReadTagsAsync(client, path)).GetArrayLength().ShouldBe(0);
    }

    [Theory]
    [InlineData("tag_key")]
    [InlineData("tag_value")]
    [InlineData("tag_target_path")]
    public async Task GivenARepeatedFilter_WhenListingTags_Then400(string name)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        string ehr = await client.CreateEhrAsync();
        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{SingleTenantBase}/ehr/{ehr}/tags?{name}=private&{name}=");
        (_, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        errors.ShouldBe([$"{name} must not be repeated."]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenXmlAccept_WhenGettingTags_Then406(bool list)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        (string ehr, string version) = await TargetAsync(client);
        string path = list ? $"{SingleTenantBase}/ehr/{ehr}/tags" : TagsPath(ehr, "ehr_status", version);
        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, path, null, Header("Accept", "application/xml"));
        response.StatusCode.ShouldBe(HttpStatusCode.NotAcceptable);
    }

    [Fact]
    public async Task GivenXmlContent_WhenPuttingTags_Then415EvenWithMinimalPreference()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        (string ehr, string version) = await TargetAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Put, TagsPath(ehr, "ehr_status", version))
        {
            Content = new StringContent("<tags/>", Encoding.UTF8, "application/xml"),
        };
        using HttpResponseMessage response = await client.SendAsync(request);
        response.StatusCode.ShouldBe(HttpStatusCode.UnsupportedMediaType);
    }

    [Fact]
    public async Task GivenAStoreWithoutTheTagCapability_WhenPuttingTags_Then501()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithContainer(builder =>
            builder.RegisterInstance(Substitute.For<IVersionedObjectStore>()).As<IVersionedObjectStore>());
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Put, TagsPath($"{Guid.NewGuid():D}", "ehr_status", $"{Guid.NewGuid():D}"), "[]");
        (await response.ShouldBeOpenEhrErrorAsync(501)).ShouldBe("This server's storage does not support item tags.");
    }

    [Fact]
    public async Task GivenDuplicateTagKeysAndPaths_WhenReplacingTags_ThenApplicationValidationLeavesExistingTagsIntact()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        (string ehr, string version) = await TargetAsync(client);
        string path = TagsPath(ehr, "ehr_status", version);
        using HttpResponseMessage initial = await client.SendJsonAsync(HttpMethod.Put, path, """[{"key":"original"}]""");
        initial.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using HttpResponseMessage invalid = await client.SendJsonAsync(HttpMethod.Put, path, """[{"key":"private"},{"key":"private"}]""");
        (_, IReadOnlyList<string> errors) = await invalid.ShouldBeOpenEhrErrorWithItemsAsync(400);
        errors.ShouldNotBeEmpty();
        errors.ShouldAllBe(message => !message.Contains("private", StringComparison.Ordinal));
        (await ReadTagsAsync(client, path))[0].GetProperty("key").GetString().ShouldBe("original");
    }

    [Fact]
    public async Task GivenAnEhrInAnotherTenant_WhenReadingItsTags_ThenAccessAndStorageAreTenantScoped()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.MultiTenantJwt();
        using HttpClient client = factory.CreateClient();
        string token = TestTokens.Valid(TestTokens.Claim("tenant_id", "1"));
        string ehr = await client.CreateEhrAsync("/tenant/1/openehr/v1", Bearer(token));
        string path = $"/tenant/2/openehr/v1/ehr/{ehr}/tags";
        using HttpResponseMessage forbidden = await client.SendGetAsync(path, token);
        forbidden.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        using HttpResponseMessage missing = await client.SendGetAsync(path, TestTokens.Valid(TestTokens.Claim("tenant_id", "1 2")));
        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private static async Task<(string Ehr, string Version)> TargetAsync(HttpClient client, string segment = "ehr_status", string basePath = SingleTenantBase)
    {
        string ehr = await client.CreateEhrAsync(basePath);
        if (segment == "composition")
        {
            await client.UploadEvaluationTemplateAsync(basePath);
            return (ehr, await client.CreateCompositionAsync(ehr, Compositions.Evaluation, basePath));
        }

        using HttpResponseMessage status = await client.SendGetAsync($"{basePath}/ehr/{ehr}/ehr_status");
        status.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (ehr, status.ETagUid());
    }

    private static string TagsPath(string ehr, string segment, string uid, string basePath = SingleTenantBase) =>
        $"{basePath}/ehr/{ehr}/{segment}/{uid}/tags";

    private static async Task<JsonElement> ReadTagsAsync(HttpClient client, string path)
    {
        using HttpResponseMessage response = await client.SendGetAsync(path);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/json");
        using JsonDocument document = await response.ReadJsonAsync();
        return document.RootElement.Clone();
    }

    private static void AssertReference(JsonElement reference, string idType, string uid, string type)
    {
        reference.EnumerateObject().Select(property => property.Name).ShouldBe(["id", "namespace", "type"], ignoreOrder: true);
        reference.GetProperty("namespace").GetString().ShouldBe("local");
        reference.GetProperty("type").GetString().ShouldBe(type);
        JsonElement id = reference.GetProperty("id");
        id.EnumerateObject().Select(property => property.Name).ShouldBe(["_type", "value"], ignoreOrder: true);
        id.GetProperty("_type").GetString().ShouldBe(idType);
        id.GetProperty("value").GetString().ShouldBe(uid);
    }
}
