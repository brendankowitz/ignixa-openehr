// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Autofac;
using Ignixa.OpenEhr.Domain.Storage;
using NSubstitute;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.OpenEhrRequests;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

public sealed class DirectoryEndpointsTests
{
    private const string Root = """{"_type":"FOLDER","archetype_node_id":"at0000","name":{"_type":"DV_TEXT","value":"root"}}""";
    private const string Tree = """
        {"_type":"FOLDER","archetype_node_id":"at0000","name":{"_type":"DV_TEXT","value":"tree"},
         "folders":[{"_type":"FOLDER","archetype_node_id":"at0001","name":{"_type":"DV_TEXT","value":"Case + space"}}]}
        """;
    private const string XmlV1 = "http://schemas.openehr.org/v1";
    private const string XmlV2 = "http://schemas.openehr.org/v2";
    private const string TenantOne = "/tenant/1/openehr/v1";
    private const string TenantTwo = "/tenant/2/openehr/v1";

    [Fact]
    public async Task GivenDirectoryHistory_WhenReadByTimeExactVersionOrPath_ThenHeadersIdentifyTheSelectedDirectoryVersion()
    {
        var clock = new ManualClock(new DateTimeOffset(2025, 1, 2, 3, 4, 5, TimeSpan.Zero));
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithContainer(clock.Register);
        using HttpClient client = factory.CreateClient();
        string uri = await NewDirectoryUriAsync(client);
        using HttpResponseMessage created = await client.SendJsonAsync(HttpMethod.Post, uri, Tree);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        (await created.Content.ReadAsStringAsync()).ShouldBeEmpty();
        string first = created.ETagUid();
        created.Headers.Location.ShouldNotBeNull().OriginalString.ShouldEndWith($"{uri}/{first}");
        created.Content.Headers.LastModified.ShouldBe(clock.Now);

        clock.Now = clock.Now.AddHours(1);
        using HttpResponseMessage updated = await client.SendJsonAsync(HttpMethod.Put, uri, Root, Match(created), Header("Prefer", "return=identifier"));
        updated.StatusCode.ShouldBe(HttpStatusCode.OK);
        string second = updated.ETagUid();
        using JsonDocument identifier = await updated.ReadJsonAsync();
        identifier.RootElement.EnumerateObject().Select(property => property.Name).ShouldBe(["uid"]);
        identifier.RootElement.GetProperty("uid").GetString().ShouldBe(second);
        updated.Headers.Location.ShouldNotBeNull().OriginalString.ShouldEndWith($"{uri}/{second}");
        updated.Content.Headers.LastModified.ShouldBe(clock.Now);

        await CheckReadAsync(client, uri, "root", second, clock.Now);
        await CheckReadAsync(client, $"{uri}/{first}?version_at_time=ignored&path=%2FCase%20%2B%20space%2F", "Case + space", first, clock.Now.AddHours(-1));
        await CheckReadAsync(client, $"{uri}?version_at_time=2025-01-02T03:45:00Z&path=/", "tree", first, clock.Now.AddHours(-1));

        using HttpResponseMessage repeated = await client.GetAsync($"{uri}/{first}?path=private-first&path=private-second");
        (await repeated.ShouldBeOpenEhrErrorAsync(400)).ShouldBe("The path parameter must occur at most once.");
        using HttpResponseMessage repeatedCurrent = await client.GetAsync($"{uri}?path=a&path=b");
        (await repeatedCurrent.ShouldBeOpenEhrErrorAsync(400)).ShouldBe("The path parameter must occur at most once.");
        using HttpResponseMessage missingPath = await client.GetAsync($"{uri}/{first}?path=case%20%2B%20space");
        (await missingPath.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The directory has no folder at this path.");
        using HttpResponseMessage badTime = await client.GetAsync($"{uri}?version_at_time=private-time");
        (await badTime.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(["version_at_time is not an extended ISO 8601 date-time."]);
    }

    [Fact]
    public async Task GivenConditionalWrites_WhenDeleted_ThenOnlyTheTombstoneMatchCanRestoreTheDirectory()
    {
        var clock = new ManualClock(new DateTimeOffset(2025, 1, 2, 3, 4, 5, TimeSpan.Zero));
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithContainer(clock.Register);
        using HttpClient client = factory.CreateClient();
        string uri = await NewDirectoryUriAsync(client);
        using HttpResponseMessage created = await client.SendJsonAsync(HttpMethod.Post, uri, Root, Header("Prefer", "return=identifier"));
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        using JsonDocument identifier = await created.ReadJsonAsync();
        identifier.RootElement.GetProperty("uid").GetString().ShouldBe(created.ETagUid());
        await CheckDuplicateAsync(client, uri);

        using HttpResponseMessage missingMatch = await client.SendJsonAsync(HttpMethod.Put, uri, Tree);
        (await missingMatch.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(["The If-Match header is required."]);
        using HttpResponseMessage malformedMatch = await client.SendJsonAsync(HttpMethod.Delete, uri, null, Header("If-Match", "*"));
        (await malformedMatch.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(["The If-Match header is not a single version uid."]);

        clock.Now = clock.Now.AddHours(1);
        using HttpResponseMessage updated = await client.SendJsonAsync(HttpMethod.Put, uri, Tree, Match(created));
        updated.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        updated.Headers.Location.ShouldNotBeNull().OriginalString.ShouldEndWith($"{uri}/{updated.ETagUid()}");
        using HttpResponseMessage staleDelete = await client.SendJsonAsync(HttpMethod.Delete, uri, null, Match(created));
        await CheckConflictAsync(staleDelete, updated);
        using HttpResponseMessage deleted = await client.SendJsonAsync(HttpMethod.Delete, uri, null, Match(updated), Header("Accept", "text/plain"));
        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        deleted.Headers.Location.ShouldBeNull();
        (await deleted.Content.ReadAsStringAsync()).ShouldBeEmpty();
        string tombstone = deleted.ETagUid();
        tombstone.ShouldBe($"{ObjectIdOf(created.ETagUid())}::{created.ETagUid().Split("::")[1]}::3");

        using HttpResponseMessage latest = await client.GetAsync($"{uri}?path=missing");
        latest.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        latest.Headers.Location.ShouldBeNull();
        using HttpResponseMessage exact = await client.GetAsync($"{uri}/{tombstone}");
        (await exact.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The directory version with this uid is a deletion.");
        using HttpResponseMessage secondDelete = await client.SendJsonAsync(HttpMethod.Delete, uri, null, Match(deleted));
        secondDelete.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        await CheckDuplicateAsync(client, uri);

        using HttpResponseMessage staleRestore = await client.SendJsonAsync(HttpMethod.Put, uri, Root, Match(updated));
        await CheckConflictAsync(staleRestore, deleted);
        clock.Now = clock.Now.AddHours(1);
        using HttpResponseMessage restored = await client.SendJsonAsync(HttpMethod.Put, uri, Root, Match(deleted), Header("Prefer", "return=representation"));
        restored.StatusCode.ShouldBe(HttpStatusCode.OK);
        ObjectIdOf(restored.ETagUid()).ShouldBe(ObjectIdOf(tombstone));
        using JsonDocument content = await restored.ReadJsonAsync();
        content.RootElement.GetProperty("uid").GetProperty("value").GetString().ShouldBe(restored.ETagUid());
        using HttpResponseMessage atDeletion = await client.GetAsync($"{uri}?version_at_time=2025-01-02T04:45:00Z&path=missing");
        atDeletion.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Theory]
    [InlineData(XmlV1, "V2", XmlV2)]
    [InlineData(XmlV2, "V1", XmlV1)]
    public async Task GivenCanonicalXml_WhenCreatedReadAndUpdated_ThenFolderUsesConfiguredQName(string inputNamespace, string outputSetting, string outputNamespace)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Api:CanonicalXmlNamespace", outputSetting);
        using HttpClient client = factory.CreateClient();
        string uri = await NewDirectoryUriAsync(client, TenantOne);

        using HttpResponseMessage invalid = await SendXmlAsync(client, HttpMethod.Post, uri, FolderXml(inputNamespace, "root").Replace("folder", "private-root", StringComparison.Ordinal));
        (await invalid.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(["The request body is not canonical XML for a FOLDER."]);
        using HttpResponseMessage refused = await client.SendJsonAsync(HttpMethod.Post, uri, Root, Header("Accept", "text/plain"), Header("Prefer", "return=representation"));
        (await refused.ShouldBeOpenEhrErrorAsync(406)).ShouldBe("The requested media type is not supported; this resource produces application/json, application/xml.");
        using HttpResponseMessage unsupported = await SendXmlAsync(client, HttpMethod.Post, uri, Root, mediaType: "text/plain");
        (await unsupported.ShouldBeOpenEhrErrorAsync(415)).ShouldBe("The request content type is not supported; this resource consumes application/json, application/xml.");

        using HttpResponseMessage created = await SendXmlAsync(client, HttpMethod.Post, uri, FolderXml(inputNamespace, "root"));
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        created.Headers.Location.ShouldNotBeNull().OriginalString.ShouldEndWith($"{uri}/{created.ETagUid()}");
        await CheckXmlAsync(created, outputNamespace, "root");
        using HttpResponseMessage updated = await SendXmlAsync(client, HttpMethod.Put, uri, FolderXml(inputNamespace, "updated"), created);
        updated.StatusCode.ShouldBe(HttpStatusCode.OK);
        await CheckXmlAsync(updated, outputNamespace, "updated");
        using HttpResponseMessage read = await SendXmlAsync(client, HttpMethod.Get, $"{uri}/{updated.ETagUid()}", null);
        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        read.ETagUid().ShouldBe(updated.ETagUid());
        read.Headers.Location.ShouldBeNull();
        await CheckXmlAsync(read, outputNamespace, "updated");
        using HttpResponseMessage alias = await client.GetAsync(uri.Replace(TenantOne, SingleTenantBase, StringComparison.Ordinal));
        using JsonDocument json = await alias.ReadJsonAsync();
        json.RootElement.GetProperty("name").GetProperty("value").GetString().ShouldBe("updated");
        alias.ETagUid().ShouldBe(updated.ETagUid());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenOnlyXmlIsAcceptable_WhenADirectoryWriteRequestsAnIdentifier_Then406BeforeDispatch(bool update)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();
        string uri = await NewDirectoryUriAsync(client);
        using HttpResponseMessage? existing = update ? await client.SendJsonAsync(HttpMethod.Post, uri, Root) : null;
        if (existing is not null)
        {
            existing.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        requests.Clear();
        (string Name, string Value)[] headers = [Header("Accept", "application/xml"), Header("Prefer", "return=identifier")];
        using HttpResponseMessage refused = existing is null
            ? await client.SendJsonAsync(HttpMethod.Post, uri, Tree, headers)
            : await client.SendJsonAsync(HttpMethod.Put, uri, Tree, [.. headers, Match(existing)]);

        (await refused.ShouldBeOpenEhrErrorAsync(406)).ShouldBe(
            "The requested media type is not supported; with this Prefer, this resource produces application/json.");
        requests.ShouldBeEmpty();

        using HttpResponseMessage read = await client.GetAsync(uri);
        if (existing is null)
        {
            (await read.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR has no directory.");
        }
        else
        {
            read.StatusCode.ShouldBe(HttpStatusCode.OK);
            read.ETagUid().ShouldBe(existing.ETagUid());
            using JsonDocument folder = await read.ReadJsonAsync();
            folder.RootElement.GetProperty("name").GetProperty("value").GetString().ShouldBe("root");
        }
    }

    [Theory]
    [InlineData(false, HttpStatusCode.Created)]
    [InlineData(true, HttpStatusCode.NoContent)]
    public async Task GivenAFolderXmlCannotCarry_WhenWritingAndReadingIt_ThenFallbackReflectsTheCommittedVersion(
        bool update, HttpStatusCode minimal)
    {
        // JSON can encode U+0000 in the folder name; XML 1.0 cannot.
        const string folderJson = """{"_type":"FOLDER","archetype_node_id":"at0000","name":{"_type":"DV_TEXT","value":"directory\u0000name"}}""";
        var clock = new ManualClock(new DateTimeOffset(2025, 1, 2, 3, 4, 5, TimeSpan.Zero));
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithContainer(clock.Register);
        using HttpClient client = factory.CreateClient();
        string uri = await NewDirectoryUriAsync(client);
        using HttpResponseMessage? existing = update ? await client.SendJsonAsync(HttpMethod.Post, uri, Root) : null;
        if (existing is not null)
        {
            existing.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        clock.Now = clock.Now.AddHours(1);
        (string Name, string Value)[] headers = [Header("Accept", "application/xml"), Header("Prefer", "return=representation")];
        using HttpResponseMessage written = existing is null
            ? await client.SendJsonAsync(HttpMethod.Post, uri, folderJson, headers)
            : await client.SendJsonAsync(HttpMethod.Put, uri, folderJson, [.. headers, Match(existing)]);

        written.StatusCode.ShouldBe(minimal, await written.Content.ReadAsStringAsync());
        (await written.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();
        written.Headers.Contains("Preference-Applied").ShouldBeFalse();
        written.Headers.Vary.ShouldBe(["Accept"]);
        string uid = written.ETagUid();
        if (existing is not null)
        {
            uid.ShouldNotBe(existing.ETagUid());
        }

        string exactUri = written.Headers.Location.ShouldNotBeNull().OriginalString;
        exactUri.ShouldBe($"{uri}/{uid}");
        written.Content.Headers.LastModified.ShouldBe(clock.Now);

        using HttpResponseMessage xml = await client.SendJsonAsync(HttpMethod.Get, exactUri, null, Header("Accept", "application/xml"));
        (await xml.ShouldBeOpenEhrErrorAsync(406)).ShouldBe(
            "The requested media type is not supported; this resource has content canonical XML cannot carry, so it is produced as application/json only.");
        xml.Headers.Vary.ShouldBe(["Accept"]);
        xml.Headers.ETag.ShouldBeNull();
        xml.Content.Headers.LastModified.ShouldBeNull();
        xml.Headers.Location.ShouldBeNull();

        using HttpResponseMessage json = await client.SendJsonAsync(
            HttpMethod.Get, uri, null, Header("Accept", "application/xml, application/json;q=0.5"));
        json.StatusCode.ShouldBe(HttpStatusCode.OK);
        json.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/json");
        json.Headers.Vary.ShouldBe(["Accept"]);
        json.ETagUid().ShouldBe(uid);
        json.Content.Headers.LastModified.ShouldBe(clock.Now);
        json.Headers.Location.ShouldBeNull();
        using JsonDocument folder = await json.ReadJsonAsync();
        folder.RootElement.GetProperty("_type").GetString().ShouldBe("FOLDER");
        folder.RootElement.GetProperty("name").GetProperty("value").GetString().ShouldBe("directory\0name");
        folder.RootElement.GetProperty("uid").GetProperty("value").GetString().ShouldBe(uid);
    }

    [Fact]
    public async Task GivenDifferentEhrs_WhenAnExactVersionDoesNotBelongToTheDirectory_ThenNothingIsDisclosed()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        string uri = await NewDirectoryUriAsync(client);
        using HttpResponseMessage missing = await client.GetAsync(uri);
        (await missing.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR has no directory.");
        using HttpResponseMessage unknownEhr = await client.GetAsync($"{SingleTenantBase}/ehr/{Guid.NewGuid():D}/directory");
        (await unknownEhr.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR was not found.");
        using HttpResponseMessage created = await client.SendJsonAsync(HttpMethod.Post, uri, Root);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        string other = await NewDirectoryUriAsync(client);
        using HttpResponseMessage foreign = await client.SendJsonAsync(HttpMethod.Post, other, Tree);
        foreign.StatusCode.ShouldBe(HttpStatusCode.Created);
        using HttpResponseMessage read = await client.GetAsync($"{uri}/{foreign.ETagUid()}");
        read.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        read.Headers.ETag.ShouldBeNull();
        (await read.Content.ReadAsStringAsync()).ShouldNotContain(foreign.ETagUid());
        using HttpResponseMessage wrongObject = await client.SendJsonAsync(HttpMethod.Delete, uri, null, Match(foreign));
        await CheckConflictAsync(wrongObject, created);
    }

    [Fact]
    public async Task GivenAMalformedVersionUid_WhenADirectoryIsRead_Then400()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage read = await client.GetAsync($"{await NewDirectoryUriAsync(client)}/not-a-version");
        (await read.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items
            .ShouldBe(["version_uid is not a version uid (object_id::creating_system_id::version_tree_id)."]);
    }

    [Fact]
    public async Task GivenMultiTenantJwt_WhenAccessingDirectory_ThenOnlyAuthorizedTenantCanReadIt()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.MultiTenantJwt();
        using HttpClient client = factory.CreateClient();
        string one = TestTokens.Valid(TestTokens.Claim("tenant_id", "1"));
        string two = TestTokens.Valid(TestTokens.Claim("tenant_id", "2"));
        string ehr = await client.CreateEhrAsync(TenantOne, Bearer(one));
        string uri = $"{TenantOne}/ehr/{ehr}/directory";
        using HttpResponseMessage created = await client.SendJsonAsync(HttpMethod.Post, uri, Root, Bearer(one));
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        using HttpResponseMessage unauthorized = await client.GetAsync(uri);
        unauthorized.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        using HttpResponseMessage forbidden = await client.SendGetAsync(uri, two);
        forbidden.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        using HttpResponseMessage isolated = await client.SendGetAsync($"{TenantTwo}/ehr/{ehr}/directory", two);
        (await isolated.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR was not found.");
        using HttpResponseMessage alias = await client.SendGetAsync($"{SingleTenantBase}/ehr/{ehr}/directory", one);
        alias.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using HttpResponseMessage reserved = await client.SendGetAsync($"/tenant/0/openehr/v1/ehr/{ehr}/directory", one);
        reserved.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GivenReadOnlyEhr_WhenCreatingDirectory_Then409WithDirectoryWording()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage ehr = await client.SendJsonAsync(HttpMethod.Post, $"{SingleTenantBase}/ehr", EhrStatuses.Anonymous(isModifiable: false), Header("Prefer", "return=identifier"));
        ehr.StatusCode.ShouldBe(HttpStatusCode.Created);
        using JsonDocument identifier = await ehr.ReadJsonAsync();
        using HttpResponseMessage refused = await client.SendJsonAsync(HttpMethod.Post, $"{SingleTenantBase}/ehr/{identifier.RootElement.GetProperty("uid").GetString()}/directory", Root);
        (await refused.ShouldBeOpenEhrErrorAsync(409)).ShouldBe("The EHR is not modifiable, so its directory cannot be changed.");
    }

    [Fact]
    public async Task GivenProviderWithoutFolderSupport_WhenReadingDirectory_Then501WithFixedMessage()
    {
        // Override only the storage port so the real Application handler makes the capability decision.
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithContainer(builder =>
            builder.RegisterInstance(Substitute.For<IVersionedObjectStore>()).As<IVersionedObjectStore>());
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage read = await client.GetAsync($"{SingleTenantBase}/ehr/{Guid.NewGuid():D}/directory");
        (await read.ShouldBeOpenEhrErrorAsync(501)).ShouldBe("This server's storage does not support the EHR directory.");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task GivenDirectoryBodyPastByteLimit_WhenPosted_Then413WithoutCreatingDirectory(bool xml, bool streamed)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithSetting("OpenEhr:Api:MaxJsonBodyBytes", "512").WithoutServerBodyLimitFeature();
        using HttpClient client = factory.CreateClient();
        string uri = await NewDirectoryUriAsync(client);
        string name = new('x', 1024);
        string body = xml ? FolderXml(XmlV2, name) : Root.Replace("root", name, StringComparison.Ordinal);
        string mediaType = xml ? "application/xml" : "application/json";
        using var request = new HttpRequestMessage(HttpMethod.Post, uri);
        request.Content = streamed ? new StreamContent(new UnknownLengthStream(Encoding.UTF8.GetBytes(body))) : new StringContent(body, Encoding.UTF8, mediaType);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        request.Content.Headers.ContentLength.HasValue.ShouldBe(!streamed);
        using HttpResponseMessage refused = await client.SendAsync(request);
        (await refused.ShouldBeOpenEhrErrorAsync(413)).ShouldBe("Payload Too Large");
        using HttpResponseMessage missing = await client.GetAsync(uri);
        (await missing.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR has no directory.");
    }

    [Fact]
    public async Task GivenApplicationDepthLimit_WhenWritingTree_Then400WithoutChangingDirectory()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Application:DirectoryGuardrails:MaxDepth", "1");
        using HttpClient client = factory.CreateClient();
        string uri = await NewDirectoryUriAsync(client);
        using HttpResponseMessage refused = await client.SendJsonAsync(HttpMethod.Post, uri, Tree);
        (await refused.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(["/: The directory is nested deeper than 1 folders."]);
        using HttpResponseMessage created = await client.SendJsonAsync(HttpMethod.Post, uri, Root, Header("Prefer", "return=minimal"));
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await created.Content.ReadAsStringAsync()).ShouldBeEmpty();
        using HttpResponseMessage refusedUpdate = await client.SendJsonAsync(HttpMethod.Put, uri, Tree, Match(created));
        (await refusedUpdate.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(["/: The directory is nested deeper than 1 folders."]);
        using HttpResponseMessage read = await client.GetAsync(uri);
        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        read.ETagUid().ShouldBe(created.ETagUid());
    }

    private static async Task<string> NewDirectoryUriAsync(HttpClient client, string basePath = SingleTenantBase) =>
        $"{basePath}/ehr/{await client.CreateEhrAsync(basePath)}/directory";

    private static (string Name, string Value) Match(HttpResponseMessage response) =>
        Header("If-Match", response.Headers.ETag.ShouldNotBeNull().ToString());

    private static async Task CheckConflictAsync(HttpResponseMessage refusal, HttpResponseMessage latest)
    {
        await refusal.ShouldBeOpenEhrErrorAsync(412);
        refusal.ETagUid().ShouldBe(latest.ETagUid());
        refusal.Headers.Location.ShouldBeNull();
    }

    private static async Task CheckDuplicateAsync(HttpClient client, string uri)
    {
        using HttpResponseMessage duplicate = await client.SendJsonAsync(HttpMethod.Post, uri, Root);
        (await duplicate.ShouldBeOpenEhrErrorAsync(409)).ShouldBe("The EHR already has a directory.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenDirectoryPathLimits_WhenReading_ThenOnlyOverLimitPathsAreRejectedBeforeDispatch(bool exact)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithContainer(builder => RecordingMediator.Register(builder, requests))
            .WithSetting("OpenEhr:Application:DirectoryGuardrails:MaxDepth", "2");
        using HttpClient client = factory.CreateClient();
        string uri = await NewDirectoryUriAsync(client);
        using HttpResponseMessage created = await client.SendJsonAsync(HttpMethod.Post, uri, Root);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        string target = exact ? $"{uri}/{created.ETagUid()}" : uri;

        foreach (string path in new[] { "/a/b/", new string('\u00e9', 512) })
        {
            using HttpResponseMessage atLimit = await client.GetAsync($"{target}?path={Uri.EscapeDataString(path)}");
            (await atLimit.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The directory has no folder at this path.");
        }

        requests.Clear();
        foreach (string path in new[] { "/a//b/", new string('\u00e9', 513) })
        {
            using HttpResponseMessage overLimit = await client.GetAsync($"{target}?path={Uri.EscapeDataString(path)}");
            (await overLimit.ShouldBeOpenEhrErrorAsync(400)).ShouldBe("The path parameter exceeds the directory path limits.");
        }

        requests.ShouldBeEmpty();
    }

    private static async Task CheckReadAsync(HttpClient client, string uri, string name, string uid, DateTimeOffset committed)
    {
        using HttpResponseMessage read = await client.GetAsync(uri);
        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        read.ETagUid().ShouldBe(uid);
        read.Content.Headers.LastModified.ShouldBe(committed);
        read.Headers.Location.ShouldBeNull();
        read.Headers.Vary.ShouldContain("Accept");
        using JsonDocument json = await read.ReadJsonAsync();
        json.RootElement.GetProperty("_type").GetString().ShouldBe("FOLDER");
        json.RootElement.GetProperty("name").GetProperty("value").GetString().ShouldBe(name);
    }

    private static string FolderXml(string ns, string name) =>
        $"""<folder xmlns="{ns}" archetype_node_id="at0000"><name><value>{name}</value></name></folder>""";

    private static async Task<HttpResponseMessage> SendXmlAsync(HttpClient client, HttpMethod method, string uri, string? body, HttpResponseMessage? match = null, string mediaType = "application/xml")
    {
        using var request = new HttpRequestMessage(method, uri);
        request.Headers.Accept.ParseAdd("application/xml");
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, mediaType);
            request.Headers.TryAddWithoutValidation("Prefer", "return=representation");
        }

        if (match is not null)
        {
            request.Headers.IfMatch.Add(match.Headers.ETag.ShouldNotBeNull());
        }

        return await client.SendAsync(request);
    }

    private static async Task CheckXmlAsync(HttpResponseMessage response, XNamespace ns, string name)
    {
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/xml");
        response.Headers.Vary.ShouldContain("Accept");
        XElement root = XElement.Parse(await response.Content.ReadAsStringAsync());
        root.Name.ShouldBe(ns + "folder");
        root.Element(ns + "name").ShouldNotBeNull().Element(ns + "value").ShouldNotBeNull().Value.ShouldBe(name);
        root.Element(ns + "uid").ShouldNotBeNull().Element(ns + "value").ShouldNotBeNull().Value.ShouldBe(response.ETagUid());
    }
}
