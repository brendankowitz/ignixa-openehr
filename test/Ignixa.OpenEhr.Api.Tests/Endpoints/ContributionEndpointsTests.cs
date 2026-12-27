// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Api.Headers;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.EhrDirectory;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using Medino;
using Microsoft.Extensions.DependencyInjection;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.OpenEhrRequests;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// <c>POST /ehr/{ehr_id}/contribution</c> and <c>GET /ehr/{ehr_id}/contribution/{contribution_uid}</c> through the real
/// Web composition on the InMemory store (ITS-REST 1.1.0 EHR API, specifications-ITS-REST commit
/// 9d25ea783f790512e05f908ef743626b4f7e8d2c).
/// </summary>
public sealed class ContributionEndpointsTests
{
    private const string Base = SingleTenantBase;
    private const string Commit = "2026-04-01T09:00:00.250+00:00";
    private const string LaterCommit = "2026-04-02T10:30:00.500+00:00";
    private const string ContributionUid = "0826851c-c4c2-4d61-92b9-410fb8275ff0";
    private const string Secret = "Zq7Secret";
    private const string DirectoryFolder = """
        {"_type":"FOLDER","archetype_node_id":"at0000","name":{"_type":"DV_TEXT","value":"root"}}
        """;

    private readonly ManualClock _clock = new(At(Commit));

    [Theory]
    [InlineData("application/json", false)]
    [InlineData("application/json", true)]
    [InlineData("application/xml", false)]
    [InlineData("application/xml", true)]
    public async Task GivenADirectoryContribution_WhenRead_ThenItReferencesTheCommittedFolderVersion(string mediaType, bool deleted)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        VersionView version = await CommitDirectoryVersionAsync(factory, Guid.Parse(ehrId), deleted);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/contribution/{version.ContributionUid:D}", null, Header("Accept", mediaType));

        string body = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.OK, body);
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe(mediaType);
        if (mediaType == "application/json")
        {
            using JsonDocument document = JsonDocument.Parse(body);
            JsonElement reference = document.RootElement.GetProperty("versions").EnumerateArray().ShouldHaveSingleItem();
            reference.GetProperty("_type").GetString().ShouldBe("OBJECT_REF");
            reference.GetProperty("type").GetString().ShouldBe("FOLDER");
            reference.GetProperty("namespace").GetString().ShouldBe("local");
            JsonElement id = reference.GetProperty("id");
            id.GetProperty("_type").GetString().ShouldBe("OBJECT_VERSION_ID");
            id.GetProperty("value").GetString().ShouldBe(version.Uid.Value);
        }
        else
        {
            XNamespace rm = OpenEhrXml.V2NamespaceUri;
            XNamespace xsi = "http://www.w3.org/2001/XMLSchema-instance";
            XElement root = XDocument.Parse(body).Root.ShouldNotBeNull();
            root.Name.ShouldBe(rm + "contribution");
            XElement reference = root.Elements(rm + "versions").ShouldHaveSingleItem();
            reference.Element(rm + "type").ShouldNotBeNull().Value.ShouldBe("FOLDER");
            reference.Element(rm + "namespace").ShouldNotBeNull().Value.ShouldBe("local");
            XElement id = reference.Element(rm + "id").ShouldNotBeNull();
            id.Attribute(xsi + "type").ShouldNotBeNull().Value.ShouldBe("OBJECT_VERSION_ID");
            id.Element(rm + "value").ShouldNotBeNull().Value.ShouldBe(version.Uid.Value);
        }
    }

    [Theory]
    [InlineData("application/json")]
    [InlineData("application/xml")]
    public async Task GivenAFolderVersion_WhenPosted_ThenTheDirectoryIsCreated(string mediaType)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string body = Contributions.Body([Contributions.Create(DirectoryFolder)], uid: ContributionUid);
        using HttpRequestMessage request = new(HttpMethod.Post, $"{Base}/ehr/{ehrId}/contribution")
        {
            Content = new StringContent(mediaType == "application/xml" ? Contributions.Xml(body) : body, Encoding.UTF8, mediaType),
        };

        using HttpResponseMessage response = await client.SendAsync(request);
        using HttpResponseMessage read = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/contribution/{ContributionUid}");
        using HttpResponseMessage directory = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/directory");

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        using JsonDocument contribution = JsonDocument.Parse(await read.Content.ReadAsStringAsync());
        JsonElement reference = contribution.RootElement.GetProperty("versions").EnumerateArray().ShouldHaveSingleItem();
        reference.GetProperty("type").GetString().ShouldBe("FOLDER");
        string versionUid = reference.GetProperty("id").GetProperty("value").GetString().ShouldNotBeNull();
        directory.StatusCode.ShouldBe(HttpStatusCode.OK, await directory.Content.ReadAsStringAsync());
        directory.ETagUid().ShouldBe(versionUid);
        using JsonDocument folder = JsonDocument.Parse(await directory.Content.ReadAsStringAsync());
        folder.RootElement.GetProperty("_type").GetString().ShouldBe("FOLDER");
        folder.RootElement.GetProperty("name").GetProperty("value").GetString().ShouldBe("root");
    }

    [Fact]
    public async Task GivenTwoFolderVersions_WhenPosted_Then400AndNothingIsCommitted()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string body = Contributions.Body([Contributions.Create(DirectoryFolder), Contributions.Create(DirectoryFolder)], uid: ContributionUid);

        using HttpResponseMessage response = await PostAsync(client, ehrId, body);
        using HttpResponseMessage read = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/contribution/{ContributionUid}");
        using HttpResponseMessage directory = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/directory");

        await ShouldBeInvalidAsync(response, "versions: a contribution can change the EHR's directory only once.");
        (await read.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR has no contribution with this uid.");
        await directory.ShouldBeOpenEhrErrorAsync(404);
    }

    [Theory]
    [InlineData("/openehr/v1")]
    [InlineData("/tenant/1/openehr/v1")]
    public async Task GivenAContributionCreatingAComposition_WhenPostedWithoutPrefer_Then201WithLocationAndETagAndNoBody(string basePath)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client, basePath);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Post, $"{basePath}/ehr/{ehrId}/contribution", Contributions.Body([Contributions.Create(Compositions.Evaluation)]));

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        string uid = response.ETagUid();
        Guid.TryParseExact(uid, "D", out _).ShouldBeTrue();
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe($"{basePath}/ehr/{ehrId}/contribution/{uid}");
        response.Content.Headers.Contains("Last-Modified").ShouldBeFalse();
        (await response.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();
        response.Headers.Contains(OpenEhrPrefer.AppliedHeaderName).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenAClientContributionUid_WhenPosted_ThenTheContributionHasThatUid()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await PostAsync(client, ehrId, Contributions.Body([Contributions.Create(Compositions.Evaluation)], uid: ContributionUid));

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        response.ETagUid().ShouldBe(ContributionUid);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe($"{Base}/ehr/{ehrId}/contribution/{ContributionUid}");
    }

    [Fact]
    public async Task GivenPreferIdentifier_WhenPosted_ThenTheBodyIsTheContributionUid()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await PostAsync(
            client, ehrId, Contributions.Body([Contributions.Create(Compositions.Evaluation)], uid: ContributionUid), Header("Prefer", "return=identifier"));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await response.Content.ReadAsStringAsync()).ShouldBe($$"""{"uid":"{{ContributionUid}}"}""");
        response.Headers.GetValues(OpenEhrPrefer.AppliedHeaderName).ShouldBe(["return=identifier"]);
    }

    [Fact]
    public async Task GivenPreferRepresentation_WhenPosted_ThenTheBodyIsTheContributionAndAGetAnswersTheSame()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string body = Contributions.Body(
            [Contributions.Create(Compositions.Evaluation)],
            Contributions.Audit(description: "Contribution description"),
            ContributionUid);

        using HttpResponseMessage response = await PostAsync(client, ehrId, body, Header("Prefer", "return=representation"));
        using HttpResponseMessage read = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/contribution/{ContributionUid}");

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        response.Headers.GetValues(OpenEhrPrefer.AppliedHeaderName).ShouldBe(["return=representation"]);
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/json");
        string created = await response.Content.ReadAsStringAsync();
        using JsonDocument document = JsonDocument.Parse(created);
        JsonElement root = document.RootElement;
        root.EnumerateObject().Select(property => property.Name).ShouldBe(["_type", "uid", "versions", "audit"]);
        root.GetProperty("_type").GetString().ShouldBe("CONTRIBUTION");
        root.GetProperty("uid").GetProperty("_type").GetString().ShouldBe("HIER_OBJECT_ID");
        root.GetProperty("uid").GetProperty("value").GetString().ShouldBe(ContributionUid);
        JsonElement version = root.GetProperty("versions").EnumerateArray().ShouldHaveSingleItem();
        version.GetProperty("_type").GetString().ShouldBe("OBJECT_REF");
        version.GetProperty("id").GetProperty("_type").GetString().ShouldBe("OBJECT_VERSION_ID");
        version.GetProperty("id").GetProperty("value").GetString().ShouldEndWith("::ignixa-openehr::1");
        version.GetProperty("namespace").GetString().ShouldBe("local");
        version.GetProperty("type").GetString().ShouldBe("COMPOSITION");
        JsonElement audit = root.GetProperty("audit");
        audit.GetProperty("_type").GetString().ShouldBe("AUDIT_DETAILS");
        audit.GetProperty("system_id").GetString().ShouldBe("ignixa-openehr");
        audit.GetProperty("time_committed").GetProperty("value").GetString().ShouldBe(Commit);
        audit.GetProperty("change_type").GetProperty("defining_code").GetProperty("code_string").GetString().ShouldBe("249");
        audit.GetProperty("description").GetProperty("value").GetString().ShouldBe("Contribution description");
        audit.GetProperty("committer").GetProperty("name").GetString().ShouldBe(Contributions.Committer);
        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        read.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/json");
        read.Headers.ETag.ShouldBeNull();
        read.Headers.Location.ShouldBeNull();
        (await read.Content.ReadAsStringAsync()).ShouldBe(created);
    }

    [Fact]
    public async Task GivenAContributionCreatingACompositionAndUpdatingTheEhrStatus_WhenPosted_ThenEachVersionHasItsAuditAndTheContribution()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string statusUid = await StatusVersionAsync(client, ehrId);
        string body = Contributions.Body(
            [
                Contributions.Create(Compositions.Evaluation, Contributions.Audit("249", "Dr. Composer", "New evaluation")),
                Contributions.Update(EhrStatuses.Anonymous(isModifiable: true), statusUid, Contributions.Audit("251", "Dr. Status", "Status change")),
            ],
            Contributions.Audit(committer: "Dr. Contributor", description: "Both together"),
            ContributionUid);

        using HttpResponseMessage response = await PostAsync(client, ehrId, body, Header("Prefer", "return=representation"));

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        using JsonDocument created = await response.ReadJsonAsync();
        JsonElement[] versions = [.. created.RootElement.GetProperty("versions").EnumerateArray()];
        versions.Select(v => v.GetProperty("type").GetString()).ShouldBe(["COMPOSITION", "EHR_STATUS"]);
        string compositionUid = versions[0].GetProperty("id").GetProperty("value").GetString()!;
        string newStatusUid = versions[1].GetProperty("id").GetProperty("value").GetString()!;
        newStatusUid.ShouldBe($"{ObjectIdOf(statusUid)}::ignixa-openehr::2");

        using HttpResponseMessage compositionVersion = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/{ObjectIdOf(compositionUid)}/version/{compositionUid}");
        using HttpResponseMessage statusVersion = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_ehr_status/version/{newStatusUid}");
        await ShouldBeVersionAsync(compositionVersion, ContributionUid, "249", "Dr. Composer", "New evaluation", "532");
        await ShouldBeVersionAsync(statusVersion, ContributionUid, "251", "Dr. Status", "Status change", "532");
    }

    [Fact]
    public async Task GivenADeleteVersion_WhenPosted_ThenTheCompositionIsDeletedWithTheVersionAudit()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string first = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);
        _clock.Now = At(LaterCommit);

        using HttpResponseMessage response = await PostAsync(
            client,
            ehrId,
            Contributions.Body([Contributions.Delete(first, Contributions.Audit("523", "Dr. Delete", "Entered in error"))], uid: ContributionUid),
            Header("Prefer", "return=representation"));

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        using JsonDocument created = await response.ReadJsonAsync();
        string deleted = created.RootElement.GetProperty("versions")[0].GetProperty("id").GetProperty("value").GetString()!;
        deleted.ShouldBe($"{ObjectIdOf(first)}::ignixa-openehr::2");
        using HttpResponseMessage composition = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/composition/{ObjectIdOf(first)}");
        composition.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using HttpResponseMessage version = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/{ObjectIdOf(first)}/version");
        await ShouldBeVersionAsync(version, ContributionUid, "523", "Dr. Delete", "Entered in error", "523", LaterCommit);
    }

    [Fact]
    public async Task GivenAVersionWithLifecycleStateIncomplete_WhenPosted_ThenTheCommittedVersionIsIncomplete()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        JsonObject version = Contributions.Version(
            Compositions.Evaluation, precedingVersionUid: null, Contributions.Audit("249", "Dr. Draft"), lifecycleState: ("553", "incomplete"));

        using HttpResponseMessage response = await PostAsync(client, ehrId, Contributions.Body([version], uid: ContributionUid), Header("Prefer", "return=representation"));

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        using JsonDocument created = await response.ReadJsonAsync();
        string versionUid = created.RootElement.GetProperty("versions")[0].GetProperty("id").GetProperty("value").GetString()!;
        using HttpResponseMessage byUid = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/{ObjectIdOf(versionUid)}/version/{versionUid}");
        using HttpResponseMessage latest = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/{ObjectIdOf(versionUid)}/version");
        await ShouldBeVersionAsync(byUid, ContributionUid, "249", "Dr. Draft", description: null, "553");
        await ShouldBeVersionAsync(latest, ContributionUid, "249", "Dr. Draft", description: null, "553");
    }

    [Fact]
    public async Task GivenAContributionUidAlreadyUsed_WhenPostedAgain_Then409WithoutETag()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string body = Contributions.Body([Contributions.Create(Compositions.Evaluation)], uid: ContributionUid);
        using HttpResponseMessage first = await PostAsync(client, ehrId, body);

        using HttpResponseMessage replay = await PostAsync(client, ehrId, body);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await replay.ShouldBeOpenEhrErrorAsync(409)).ShouldBe("The contribution uid is already used in the tenant.");
        replay.Headers.ETag.ShouldBeNull();
        replay.Headers.Location.ShouldBeNull();
    }

    [Fact]
    public async Task GivenAVersionWithoutACommitAudit_WhenPosted_Then400ForItsMissingChangeType()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        JsonObject version = Contributions.Create(Compositions.Evaluation);
        version.Remove("commit_audit");

        using HttpResponseMessage response = await PostAsync(client, ehrId, Contributions.Body([version]));

        await ShouldBeInvalidAsync(response, "versions[0]: commit_audit.change_type is required for a contribution version.");
    }

    [Fact]
    public async Task GivenAuditsWithoutCommitterOrLifecycleState_WhenPosted_ThenTheDefaultsAreCommitted()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        JsonObject commitAudit = Contributions.Audit();
        commitAudit.Remove("committer");
        JsonObject version = Contributions.Create(Compositions.Evaluation, commitAudit);
        version.Remove("lifecycle_state");
        JsonObject audit = Contributions.Audit();
        audit.Remove("committer");
        audit.Remove("change_type");

        using HttpResponseMessage response = await PostAsync(client, ehrId, Contributions.Body([version], audit), Header("Prefer", "return=representation"));

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        using JsonDocument created = await response.ReadJsonAsync();
        JsonElement contributionAudit = created.RootElement.GetProperty("audit");
        contributionAudit.GetProperty("committer").GetProperty("name").GetString().ShouldBe("Ignixa openEHR");
        contributionAudit.GetProperty("change_type").GetProperty("defining_code").GetProperty("code_string").GetString().ShouldBe("249");
        string versionUid = created.RootElement.GetProperty("versions")[0].GetProperty("id").GetProperty("value").GetString()!;
        using HttpResponseMessage committed = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/{ObjectIdOf(versionUid)}/version/{versionUid}");
        await ShouldBeVersionAsync(committed, response.ETagUid(), "249", "Ignixa openEHR", description: null, "532");
    }

    [Fact]
    public async Task GivenAContributionWithoutVersions_WhenPosted_Then400()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await PostAsync(client, ehrId, Contributions.Body([]));

        await ShouldBeInvalidAsync(response, "A contribution needs at least one version.");
    }

    [Fact]
    public async Task GivenAsManyVersionsAsTheConfiguredBound_WhenPosted_Then201()
    {
        await using OpenEhrFactory factory = Factory().WithSetting("OpenEhr:Api:MaxContributionVersions", "3");
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        JsonObject[] versions = [.. Enumerable.Range(0, 3).Select(_ => Contributions.Create(Compositions.Evaluation))];

        using HttpResponseMessage response = await PostAsync(client, ehrId, Contributions.Body(versions), Header("Prefer", "return=representation"));

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        using JsonDocument created = await response.ReadJsonAsync();
        created.RootElement.GetProperty("versions").GetArrayLength().ShouldBe(3);
    }

    [Fact]
    public async Task GivenOneVersionMoreThanTheConfiguredBound_WhenPosted_Then400NamingTheBoundAndNothingIsSent()
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Factory()
            .WithSetting("OpenEhr:Api:MaxContributionVersions", "3")
            .WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        JsonObject[] versions = [.. Enumerable.Range(0, 4).Select(_ => Contributions.Create(Compositions.Evaluation))];

        using HttpResponseMessage response = await PostAsync(client, ehrId, Contributions.Body(versions, uid: ContributionUid));
        using HttpResponseMessage read = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/contribution/{ContributionUid}");

        await ShouldBeInvalidAsync(response, "versions has more than 3 items.");
        requests.OfType<CommitContributionCommand>().ShouldBeEmpty();
        read.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // The bound is checked by counting the array as it is read, before the envelope is parsed: the count stops at the
    // first version past the bound, so what follows it (here, not even JSON) is never read.
    [Fact]
    public async Task GivenMoreVersionsThanTheBoundFollowedByAnythingElse_WhenPosted_ThenTheBoundIsTheAnswer()
    {
        await using OpenEhrFactory factory = Factory().WithSetting("OpenEhr:Api:MaxContributionVersions", "3");
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await PostAsync(client, ehrId, """{"versions":[{},{},{},{},{"Zq7Secret""");

        await ShouldBeInvalidAsync(response, "versions has more than 3 items.");
    }

    [Fact]
    public async Task GivenMoreVersionsThanTheDefaultBound_WhenPosted_Then400NamingTheDefault()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        static string EmptyVersions(int count) => $$"""{"versions":[{{string.Join(',', Enumerable.Repeat("{}", count))}}],"audit":null}""";

        using HttpResponseMessage atBound = await PostAsync(client, ehrId, EmptyVersions(500));
        using HttpResponseMessage overBound = await PostAsync(client, ehrId, EmptyVersions(501));

        // 500 versions pass the bound and the envelope is read on, to its missing audit.
        await ShouldBeInvalidAsync(atBound, "audit is required.");
        await ShouldBeInvalidAsync(overBound, "versions has more than 500 items.");
    }

    // The body limit comes before the versions bound: an over-limit body is refused before it is buffered, so its versions
    // are never counted.
    [Fact]
    public async Task GivenABodyOverTheJsonBodyLimitWithMoreVersionsThanTheBound_WhenPosted_Then413AndNothingIsSent()
    {
        ConcurrentQueue<object> requests = new();
        string body = $$"""{"versions":[{{string.Join(',', Enumerable.Repeat("{}", 4))}}],"audit":null}""";
        await using OpenEhrFactory factory = Factory()
            .WithSetting("OpenEhr:Api:MaxContributionVersions", "3")
            .WithSetting("OpenEhr:Api:MaxJsonBodyBytes", (body.Length - 1).ToString(CultureInfo.InvariantCulture))
            .WithServerBodyLimit(100L * 1024 * 1024)
            .WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await PostAsync(client, ehrId, body);

        (await response.ShouldBeOpenEhrErrorAsync(413)).ShouldBe("Payload Too Large");
        requests.OfType<CommitContributionCommand>().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenABodyOfExactlyTheJsonBodyLimit_WhenPosted_Then201()
    {
        string body = Contributions.Body([Contributions.Create(Compositions.Evaluation)]);
        await using OpenEhrFactory factory = Factory()
            .WithSetting("OpenEhr:Api:MaxJsonBodyBytes", Encoding.UTF8.GetByteCount(body).ToString(CultureInfo.InvariantCulture))
            .WithServerBodyLimit(100L * 1024 * 1024);
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await PostAsync(client, ehrId, body);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
    }

    // A second versions attribute, or one whose name is escaped, is counted too: the bound cannot be passed by spelling.
    [Theory]
    [InlineData("""{"versions":[],"versions":[{},{},{},{}],"audit":{}}""")]
    [InlineData("""{"versio\u006es":[{},{},{},{}],"audit":{}}""")]
    public async Task GivenOverBoundVersionsUnderAnotherSpelling_WhenPosted_ThenTheBoundIsTheAnswer(string body)
    {
        await using OpenEhrFactory factory = Factory().WithSetting("OpenEhr:Api:MaxContributionVersions", "3");
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await PostAsync(client, ehrId, body);

        await ShouldBeInvalidAsync(response, "versions has more than 3 items.");
    }

    [Fact]
    public async Task GivenAMalformedEhrId_WhenPosted_Then400AndNothingIsSent()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Post, $"{Base}/ehr/not-a-uuid/contribution", Contributions.Body([Contributions.Create(Compositions.Evaluation)]));

        await ShouldBeInvalidAsync(response, "ehr_id is not a UUID.");
    }

    [Fact]
    public async Task GivenAnUnknownEhr_WhenPosted_Then404()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        await client.UploadEvaluationTemplateAsync();

        using HttpResponseMessage response = await PostAsync(client, Guid.NewGuid().ToString("D"), Contributions.Body([Contributions.Create(Compositions.Evaluation)]));

        (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldBe(OpenEhrProblemResults.EhrNotFoundMessage);
    }

    [Fact]
    public async Task GivenAnUpdateOfACompositionTheEhrDoesNotHave_WhenPosted_Then404()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await PostAsync(
            client, ehrId, Contributions.Body([Contributions.Update(Compositions.Evaluation, $"{Guid.NewGuid():D}::ignixa-openehr::1")]));

        (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR has no composition with this uid.");
    }

    [Fact]
    public async Task GivenAnEhrThatIsNotModifiable_WhenAContributionCreatesAComposition_Then409()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        await client.UploadEvaluationTemplateAsync();
        using HttpResponseMessage ehr = await client.SendJsonAsync(HttpMethod.Post, $"{Base}/ehr", EhrStatuses.Anonymous(isModifiable: false));

        using HttpResponseMessage response = await PostAsync(client, ehr.ETagUid(), Contributions.Body([Contributions.Create(Compositions.Evaluation)]));

        (await response.ShouldBeOpenEhrErrorAsync(409)).ShouldBe(OpenEhrProblemResults.NotModifiableMessage);
    }

    [Fact]
    public async Task GivenAStalePrecedingVersion_WhenAContributionUpdatesOrDeletes_Then409WithoutETag()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string first = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);
        using HttpResponseMessage second = await client.SendJsonAsync(
            HttpMethod.Put, $"{Base}/ehr/{ehrId}/composition/{ObjectIdOf(first)}", Compositions.EvaluationRevised, Header("If-Match", $"\"{first}\""));
        second.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using HttpResponseMessage update = await PostAsync(client, ehrId, Contributions.Body([Contributions.Update(Compositions.EvaluationRevised, first)]));
        using HttpResponseMessage delete = await PostAsync(client, ehrId, Contributions.Body([Contributions.Delete(first)]));

        foreach (HttpResponseMessage response in new[] { update, delete })
        {
            (await response.ShouldBeOpenEhrErrorAsync(409)).ShouldBe("The preceding version is not the latest version of the versioned object.");
            response.Headers.ETag.ShouldBeNull();
        }
    }

    // contribution_create lists 201, 400, 404 and 409 but no 422, so content that is not acceptable is 400, still with
    // the content message and each error prefixed with its version.
    [Fact]
    public async Task GivenACompositionWhoseTemplateTheTenantHasNot_WhenPosted_Then400WithTheContentMessageAndTheVersionLabel()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();

        using HttpResponseMessage response = await PostAsync(client, ehrId, Contributions.Body([Contributions.Create(Compositions.Evaluation)]));

        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe(OpenEhrProblemResults.UnprocessableMessage);
        errors.ShouldBe(["versions[0]: /archetype_details/template_id: The composition's template is not known."]);
        response.Headers.ETag.ShouldBeNull();
        response.Headers.Location.ShouldBeNull();
    }

    [Fact]
    public async Task GivenACompositionThatBreaksAnRmRule_WhenPosted_Then400WithTheContentMessageAndNothingIsCommitted()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string composition = """{"_type":"COMPOSITION","archetype_node_id":"openEHR-EHR-COMPOSITION.minimal.v1"}""";

        using HttpResponseMessage response = await PostAsync(client, ehrId, Contributions.Body([Contributions.Create(composition)], uid: ContributionUid));
        using HttpResponseMessage read = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/contribution/{ContributionUid}");

        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe(OpenEhrProblemResults.UnprocessableMessage);
        errors.ShouldNotBeEmpty();
        errors.ShouldAllBe(error => error.StartsWith("versions[0]: /", StringComparison.Ordinal));
        read.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // Planning (no store state read) lists every error it detects: the nil contribution uid unlabelled, the contribution
    // audit's after "audit: ", then each version's request errors and then each version's content errors after its
    // "versions[i]: ". Any request error makes it the request message. The content error is on the earlier version, so
    // taking the versions in order, each with its request and then its content errors, would list them the other way.
    [Fact]
    public async Task GivenANilUidAnAuditErrorAVersionContentErrorAndALaterVersionRequestError_WhenPosted_Then400ListingTheRequestErrorFirst()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string statusUid = await StatusVersionAsync(client, ehrId);
        string unnamedStatus = """{"_type":"EHR_STATUS","archetype_node_id":"openEHR-EHR-EHR_STATUS.generic.v1","subject":{"_type":"PARTY_SELF"},"is_queryable":true,"is_modifiable":true}""";
        string body = Contributions.Body(
            [
                Contributions.Update(unnamedStatus, statusUid),
                Contributions.Version(Compositions.Evaluation, $"{Guid.NewGuid():D}::ignixa-openehr::1", Contributions.Audit("249")),
            ],
            Contributions.Audit("999"),
            uid: "00000000-0000-0000-0000-000000000000");

        using HttpResponseMessage response = await PostAsync(client, ehrId, body);

        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe(OpenEhrProblemResults.InvalidMessage);
        errors.ShouldBe(
        [
            "The nil UUID is not a valid contribution uid.",
            "audit: change_type is not an openEHR audit change type.",
            "versions[1]: A creation (change_type 249) has no preceding_version_uid.",
            "versions[0]: /name: Mandatory attribute 'name' of EHR_STATUS is missing.",
        ]);
    }

    // The template check runs only on a plan without errors: a COMPOSITION whose template the tenant has not is not
    // reported while another version has a request error.
    [Fact]
    public async Task GivenAnUnknownTemplateAndAnotherVersionsRequestError_WhenPosted_Then400ListingOnlyTheRequestError()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();
        string body = Contributions.Body(
        [
            Contributions.Create(Compositions.Evaluation),
            Contributions.Version(Compositions.Evaluation, $"{Guid.NewGuid():D}::ignixa-openehr::1", Contributions.Audit("249")),
        ]);

        using HttpResponseMessage response = await PostAsync(client, ehrId, body);

        await ShouldBeInvalidAsync(response, "versions[1]: A creation (change_type 249) has no preceding_version_uid.");
    }

    // A client uid already used in the tenant is answered in place of every check that reads the EHR, even its absence.
    [Fact]
    public async Task GivenAContributionUidUsedInTheTenant_WhenPostedToAnEhrThatDoesNotExist_Then409ForTheUidRatherThan404()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string body = Contributions.Body([Contributions.Create(Compositions.Evaluation)], uid: ContributionUid);
        using HttpResponseMessage first = await PostAsync(client, ehrId, body);

        using HttpResponseMessage response = await PostAsync(client, Guid.NewGuid().ToString("D"), body);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await response.ShouldBeOpenEhrErrorAsync(409)).ShouldBe("The contribution uid is already used in the tenant.");
    }

    // The templates are checked before the contribution uid: a version whose template the tenant has not is answered with
    // its content finding even when the uid is already used in the tenant.
    [Fact]
    public async Task GivenAContributionUidUsedInTheTenantAndAnUnknownTemplate_WhenPosted_Then400ForTheTemplateRatherThan409()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();
        string statusUid = await StatusVersionAsync(client, ehrId);
        using HttpResponseMessage first = await PostAsync(
            client, ehrId, Contributions.Body([Contributions.Update(EhrStatuses.Anonymous(), statusUid)], uid: ContributionUid));

        using HttpResponseMessage response = await PostAsync(
            client, ehrId, Contributions.Body([Contributions.Create(Compositions.Evaluation)], uid: ContributionUid));

        first.StatusCode.ShouldBe(HttpStatusCode.Created, await first.Content.ReadAsStringAsync());
        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe(OpenEhrProblemResults.UnprocessableMessage);
        errors.ShouldBe(["versions[0]: /archetype_details/template_id: The composition's template is not known."]);
    }

    // The checks against the store take the versions in order and answer the first that fails alone, without a label.
    [Fact]
    public async Task GivenAVersionOfAnotherKindThanItsPredecessorThenAnUpdateTheEhrDoesNotHave_WhenPosted_Then400ForTheFirstAloneAndUnlabelled()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string composition = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);
        string body = Contributions.Body(
        [
            Contributions.Update(EhrStatuses.Anonymous(), composition),
            Contributions.Update(Compositions.Evaluation, $"{Guid.NewGuid():D}::ignixa-openehr::1"),
        ]);

        using HttpResponseMessage response = await PostAsync(client, ehrId, body);

        await ShouldBeInvalidAsync(response, "The version's content and its preceding version are of different kinds (EHR_STATUS, composition).");
    }

    [Fact]
    public async Task GivenACompositionAlreadyDeleted_WhenAContributionDeletesItsLatestVersion_Then400AlreadyDeleted()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string first = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);
        using HttpResponseMessage deleted = await PostAsync(client, ehrId, Contributions.Body([Contributions.Delete(first)]));

        using HttpResponseMessage response = await PostAsync(
            client, ehrId, Contributions.Body([Contributions.Delete($"{ObjectIdOf(first)}::ignixa-openehr::2")]));

        deleted.StatusCode.ShouldBe(HttpStatusCode.Created);
        await ShouldBeInvalidAsync(response, "The composition is already deleted.");
    }

    // An EHR that is not modifiable refuses a contribution that writes a COMPOSITION, not one that changes only its status.
    [Fact]
    public async Task GivenAnEhrThatIsNotModifiable_WhenAContributionUpdatesOnlyItsStatus_Then201()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage ehr = await client.SendJsonAsync(HttpMethod.Post, $"{Base}/ehr", EhrStatuses.Anonymous(isModifiable: false));
        string ehrId = ehr.ETagUid();
        string statusUid = await StatusVersionAsync(client, ehrId);

        using HttpResponseMessage response = await PostAsync(client, ehrId, Contributions.Body([Contributions.Update(EhrStatuses.Anonymous(), statusUid)]));

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task GivenAnAcceptWithNeitherJsonNorXml_WhenPosted_Then406AndNothingIsCommitted()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await PostAsync(
            client, ehrId, Contributions.Body([Contributions.Create(Compositions.Evaluation)], uid: ContributionUid), Header("Accept", "text/plain"));
        using HttpResponseMessage read = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/contribution/{ContributionUid}");

        (await response.ShouldBeOpenEhrErrorAsync(406)).ShouldBe(
            "The requested media type is not supported; this resource produces application/json, application/xml, application/openehr.wt.flat+json, application/openehr.wt.structured+json.");
        read.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("application/openehr.wt.flat+json, application/json;q=0")]
    [InlineData("application/openehr.wt.structured+json, application/json;q=0, application/xml;q=0")]
    [InlineData("application/openehr.wt.flat+json, application/*;q=0")]
    [InlineData("application/openehr.wt.structured+json, */*;q=0")]
    public async Task GivenAnAcceptThatExcludesJsonAndAllowsNoXml_WhenARepresentationIsAsked_Then406AndNothingIsCommitted(string accept)
    {
        const string NoRepresentation = "The requested media type is not supported; this resource produces application/json, application/xml.";
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string body = Contributions.Body([Contributions.Create(Compositions.Evaluation)], uid: ContributionUid);
        string contribution = $"{Base}/ehr/{ehrId}/contribution/{ContributionUid}";

        using HttpResponseMessage refused = await PostAsync(client, ehrId, body, Header("Prefer", "return=representation"), Header("Accept", accept));
        using HttpResponseMessage nothing = await client.SendJsonAsync(HttpMethod.Get, contribution);
        using HttpResponseMessage retried = await PostAsync(client, ehrId, body, Header("Prefer", "return=representation"));
        using HttpResponseMessage read = await client.SendJsonAsync(HttpMethod.Get, contribution, null, Header("Accept", accept));

        (await refused.ShouldBeOpenEhrErrorAsync(406)).ShouldBe(NoRepresentation);
        nothing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        retried.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await read.ShouldBeOpenEhrErrorAsync(406)).ShouldBe(NoRepresentation);
    }

    [Fact]
    public async Task GivenASimplifiedAcceptThatExcludesJsonButNotXml_WhenAContributionIsPostedAndRead_ThenItIsCanonicalXml()
    {
        const string Accept = "application/openehr.wt.flat+json, application/json;q=0, application/xml;q=0.5";
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage posted = await PostAsync(
            client, ehrId, Contributions.Body([Contributions.Create(Compositions.Evaluation)], uid: ContributionUid),
            Header("Prefer", "return=representation"), Header("Accept", Accept));
        using HttpResponseMessage read = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/contribution/{ContributionUid}", null, Header("Accept", Accept));

        posted.StatusCode.ShouldBe(HttpStatusCode.Created);
        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        foreach (HttpResponseMessage response in new[] { posted, read })
        {
            response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/xml");
            XDocument.Parse(await response.Content.ReadAsStringAsync()).Root.ShouldNotBeNull().Name.LocalName.ShouldBe("contribution");
        }
    }

    [Fact]
    public async Task GivenAnAcceptThatExcludesJsonAndAllowsNoXml_WhenPostedWithoutARepresentation_Then201()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await PostAsync(
            client, ehrId, Contributions.Body([Contributions.Create(Compositions.Evaluation)]),
            Header("Accept", "application/openehr.wt.flat+json, application/json;q=0"));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await response.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("application/openehr.wt.flat+json")]
    [InlineData("application/openehr.wt.structured+json")]
    [InlineData("application/xml;q=0.2, application/openehr.wt.flat+json;q=0.8")]
    public async Task GivenSimplifiedAccept_WhenAContributionIsPostedAndRead_ThenItContainsCanonicalReferences(string accept)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage posted = await PostAsync(
            client, ehrId, Contributions.Body([Contributions.Create(Compositions.Evaluation)], uid: ContributionUid),
            Header("Prefer", "return=representation"), Header("Accept", accept));
        using HttpResponseMessage read = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/contribution/{ContributionUid}", null, Header("Accept", accept));

        posted.StatusCode.ShouldBe(HttpStatusCode.Created);
        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        foreach (HttpResponseMessage response in new[] { posted, read })
        {
            response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/json");
            response.Headers.Vary.ShouldContain("Accept");
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            JsonElement reference = document.RootElement.GetProperty("versions").EnumerateArray().ShouldHaveSingleItem();
            reference.GetProperty("_type").GetString().ShouldBe("OBJECT_REF");
            reference.TryGetProperty("data", out _).ShouldBeFalse();
        }
    }

    [Theory]
    [InlineData("application/openehr.wt.flat+json")]
    [InlineData("application/openehr.wt.structured+json")]
    public async Task GivenAContributionWithSimplifiedData_WhenPosted_ThenTheCanonicalReferenceResolves(string mediaType)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string original = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation, basePath: Base);
        string compositions = $"{Base}/ehr/{ehrId}/composition";
        using HttpResponseMessage simplified = await client.SendJsonAsync(
            HttpMethod.Get, $"{compositions}/{original}", null, Header("Accept", mediaType));
        simplified.EnsureSuccessStatusCode();
        string data = await simplified.Content.ReadAsStringAsync();

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Base}/ehr/{ehrId}/contribution")
        {
            Content = new StringContent(Contributions.Body([Contributions.Create(data)], uid: ContributionUid), Encoding.UTF8, mediaType),
        };
        request.Headers.Add("openehr-template-id", Templates.MinimalEvaluationId);
        request.Headers.Add("Accept", mediaType);
        request.Headers.Add("Prefer", "return=representation");

        using HttpResponseMessage response = await client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/json");
        using JsonDocument document = await response.ReadJsonAsync();
        JsonElement reference = document.RootElement.GetProperty("versions").EnumerateArray().ShouldHaveSingleItem();
        reference.GetProperty("_type").GetString().ShouldBe("OBJECT_REF");
        string committed = reference.GetProperty("id").GetProperty("value").GetString().ShouldNotBeNull();
        committed.ShouldNotBe(original);
        using HttpResponseMessage read = await client.GetAsync($"{compositions}/{committed}");
        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        read.ETagUid().ShouldBe(committed);
    }

    [Theory]
    [InlineData("{\"versions\":[],\"versions\":[],\"audit\":{}}", "(at /versions).")]
    [InlineData("{\"versions\":[{\"signature\":\"Zq7Secret\"}],\"audit\":{}}", "versions[0].signature")]
    public async Task GivenSimplifiedInputWithAnInvalidEnvelope_WhenPosted_ThenEnvelopeValidationStillApplies(string body, string field)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Base}/ehr/{ehrId}/contribution")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/openehr.wt.flat+json"),
        };
        request.Headers.Add("openehr-template-id", "minimal_evaluation.en.v1");

        using HttpResponseMessage response = await client.SendAsync(request);
        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);

        message.ShouldBe(OpenEhrProblemResults.InvalidMessage);
        string error = errors.ShouldHaveSingleItem();
        error.ShouldContain(field);
        error.ShouldNotContain(Secret);
    }

    [Fact]
    public async Task GivenABodyThatIsNotJson_WhenPosted_Then415()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        using var content = new StringContent(Contributions.Body([Contributions.Create(Compositions.Evaluation)]), System.Text.Encoding.UTF8, "text/plain");

        using HttpResponseMessage response = await client.PostAsync($"{Base}/ehr/{ehrId}/contribution", content);

        await response.ShouldBeOpenEhrErrorAsync(415);
    }

    public static TheoryData<string, string> MalformedBodies => new()
    {
        { string.Empty, "The request body is not canonical JSON for a CONTRIBUTION (at /)." },
        { "{", "The request body is not canonical JSON for a CONTRIBUTION (at /)." },
        { "[]", "The request body is not canonical JSON for a CONTRIBUTION (at /)." },
        { """{"_type":"COMPOSITION","versions":[],"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /_type)." },
        { """{"versions":[],"audit":{},"extra":1}""", "The request body is not canonical JSON for a CONTRIBUTION (at /extra)." },
        { """{"versions":[],"audit":{},"versions":[]}""", "The request body is not canonical JSON for a CONTRIBUTION (at /versions)." },
        { """null""", "The request body is not canonical JSON for a CONTRIBUTION (at /)." },
        { """{"_type":5,"versions":[],"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /_type)." },
        { """{"versions":{},"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /versions)." },
        { """{"versions":[null],"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0])." },
        { """{"versions":[[]],"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0])." },
        { """{"versions":[{"_type":"VERSION"}],"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0]/_type)." },
        { """{"versions":[{"extra":1}],"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0]/extra)." },
        { """{"versions":[{"_type":"ORIGINAL_VERSION","other_input_version_uids":[{"value":"x"}]}],"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0]/other_input_version_uids)." },
        { """{"versions":[{"other_input_version_uids":[]}],"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0]/other_input_version_uids)." },
        { $$$"""{"versions":[{"data":{"_type":"COMPOSITION","name":"{{{Secret}}}"}}],"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0]/data/name)." },
        { """{"versions":[{"data":{"name":{"value":"x"}}}],"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0]/data)." },
        { """{"versions":[{"preceding_version_uid":{"value":7}}],"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0]/preceding_version_uid/value)." },
        { """{"versions":[{"lifecycle_state":"532"}],"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0]/lifecycle_state)." },
        { """{"versions":[{"commit_audit":{"_type":"PARTY_IDENTIFIED"}}],"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0]/commit_audit/_type)." },
        { """{"versions":[{"commit_audit":{"committer":{"name":"x"}}}],"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0]/commit_audit/committer)." },
        { """{"versions":[],"audit":[]}""", "The request body is not canonical JSON for a CONTRIBUTION (at /audit)." },
        { """{"versions":[],"audit":{"extra":"x"}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /audit/extra)." },
        { """{"versions":[],"audit":{"change_type":{"value":5}}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /audit/change_type/value)." },
        { """{"versions":[],"audit":{"description":7}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /audit/description)." },
        { """{"versions":[],"audit":{"time_committed":{"value":1}}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /audit/time_committed/value)." },
        { """{"uid":"0826851c-c4c2-4d61-92b9-410fb8275ff0","versions":[],"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /uid)." },
        { """{"audit":{}}""", "versions is required." },
        { """{"versions":[]}""", "audit is required." },
        { """{"versions":null,"audit":{}}""", "versions is required." },

        // Names and strings that do not decode (an escaped lone surrogate): the object for a name, the attribute for a value.
        { """{"\uD800":1,"versions":[],"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /)." },
        { """{"versio\uD800":[],"versions":[],"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /)." },
        { """{"\uDC00versions":[],"versions":[],"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /)." },
        { """{"_type":"\uDC00","versions":[],"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /_type)." },
        { """{"versions":[],"audit":{"system_id":"\uD800"}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /audit/system_id)." },
        { """{"versions":[{"\uD800":1}],"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0])." },
        { """{"versions":[{"_type":"\uD800"}],"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0]/_type)." },
        { """{"versions":[{"_type":"ORIGINAL_VERSIO\uD800","uid":{}}],"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0]/_type)." },
        { """{"versions":[{"commit_audit":{"system_id":"\uDC00"}}],"audit":{}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0]/commit_audit/system_id)." },
        { """{"versions":[],"audit":{"\uDBFF\u0041":1}}""", "The request body is not canonical JSON for a CONTRIBUTION (at /audit)." },
    };

    // Raw bytes that are not UTF-8 (0xFF never occurs in UTF-8), sent as bytes so no .NET string repairs them.
    [Theory]
    [InlineData("{\"\xFF\":1,\"versions\":[],\"audit\":{}}", "/")]
    [InlineData("{\"_type\":\"\xFF\",\"versions\":[],\"audit\":{}}", "/_type")]
    [InlineData("{\"versions\":[],\"audit\":{\"system_id\":\"\xFF\"}}", "/audit/system_id")]
    [InlineData("{\"versions\":[{\"\xFF\":1}],\"audit\":{}}", "/versions[0]")]
    public async Task GivenInvalidUtf8BytesInANameOrString_WhenPosted_Then400AtItsLocation(string latin1Body, string path)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        using var content = new ByteArrayContent(System.Text.Encoding.Latin1.GetBytes(latin1Body));
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");

        using HttpResponseMessage response = await client.PostAsync($"{Base}/ehr/{ehrId}/contribution", content);

        await ShouldBeInvalidAsync(response, $"The request body is not canonical JSON for a CONTRIBUTION (at {path}).");
    }

    [Fact]
    public async Task GivenContributionWithVeryLongUnknownPropertyName_WhenPosted_Then400WithABoundedPath()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string propertyName = new('a', 1_000_000);
        string body = string.Concat("{\"", propertyName, "\":1,\"versions\":[],\"audit\":{}}");

        using HttpResponseMessage response = await PostAsync(client, ehrId, body);

        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe(OpenEhrProblemResults.InvalidMessage);
        string error = errors.ShouldHaveSingleItem();
        error.ShouldBe("The request body is not canonical JSON for a CONTRIBUTION (at /).");

        byte[] bodyBytes = System.Text.Encoding.UTF8.GetBytes(body);
        MethodInfo parse = typeof(OpenEhrProblemResults).Assembly
            .GetType("Ignixa.OpenEhr.Api.Endpoints.ContributionRequest", throwOnError: true)!
            .GetMethod("Parse", BindingFlags.Static | BindingFlags.Public)!;
        object?[] arguments = [new ReadOnlyMemory<byte>(bodyBytes), 500];
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        _ = parse.Invoke(null, arguments);
        long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

        allocatedBytes.ShouldBeLessThan(4 * 1024 * 1024);
    }

    [Theory]
    [MemberData(nameof(MalformedBodies))]
    public async Task GivenABodyThatIsNotACanonicalContribution_WhenPosted_Then400WithAFixedMessageAndNothingIsCommitted(string body, string error)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await PostAsync(client, ehrId, body);

        string text = await response.Content.ReadAsStringAsync();
        await ShouldBeInvalidAsync(response, error);
        text.ShouldNotContain(Secret);
    }

    // The envelope reads 260 levels: a version's signature (refused once read) nested to the 260th level is read, one
    // level more is not JSON the envelope accepts. The root, versions and the version are the first three levels.
    [Theory]
    [InlineData(260, "versions[0].signature is not supported.")]
    [InlineData(261, "The request body is not canonical JSON for a CONTRIBUTION (at /).")]
    public async Task GivenABodyNestedToTheEnvelopeDepth_WhenPosted_ThenItIsReadAndOneLevelMoreIsNot(int depth, string error)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        int arrays = depth - 3;
        string nested = new string('[', arrays) + new string(']', arrays);
        string body = """{"versions":[{"signature":""" + nested + """}],"audit":{}}""";

        using HttpResponseMessage response = await PostAsync(client, ehrId, body);

        await ShouldBeInvalidAsync(response, error);
    }

    // The versions count reads as deep as the envelope does, so an attribute nested to the envelope's depth before
    // versions does not stop the count short of the bound.
    [Fact]
    public async Task GivenOverBoundVersionsAfterAnAttributeNestedToTheEnvelopeDepth_WhenPosted_ThenTheBoundIsTheAnswer()
    {
        await using OpenEhrFactory factory = Factory().WithSetting("OpenEhr:Api:MaxContributionVersions", "3");
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string nested = new string('[', 259) + new string(']', 259);

        using HttpResponseMessage response = await PostAsync(client, ehrId, """{"uid":""" + nested + ""","versions":[{},{},{},{}],"audit":{}}""");

        await ShouldBeInvalidAsync(response, "versions has more than 3 items.");
    }

    [Theory]
    [InlineData("1.2.840.10003")]
    [InlineData("0826851c-c4c2-4d61-92b9-410fb8275ff0::Zq7Secret")]
    [InlineData("{0826851c-c4c2-4d61-92b9-410fb8275ff0}")]
    [InlineData("0x26851c-c4c2-4d61-92b9-410fb8275ff0")]
    [InlineData("0X26851c-c4c2-4d61-92b9-410fb8275ff0")]
    [InlineData("0826851c-c4c2-+d61-92b9-410fb8275ff0")]
    [InlineData("0826851c-0xc2-4d61-92b9-410fb8275ff0")]
    [InlineData(" 0826851c-c4c2-4d61-92b9-410fb8275ff0")]
    [InlineData("0826851c-c4c2-4d61-92b9-410fb8275ff0\t")]
    [InlineData("Zq7Secret")]
    [InlineData("")]
    public async Task GivenAContributionUidThatIsNotABareUuid_WhenPosted_Then400WithoutTheValue(string uid)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await PostAsync(client, ehrId, Contributions.Body([Contributions.Create(Compositions.Evaluation)], uid: uid));

        string text = await response.Content.ReadAsStringAsync();
        await ShouldBeInvalidAsync(response, "uid is not a contribution uid (a HIER_OBJECT_ID whose value is a UUID).");
        text.ShouldNotContain(Secret);
        text.ShouldNotContain("10003");
    }

    [Theory]
    [InlineData("signature", "\"Zq7Secret\"", "versions[0].signature is not supported.")]
    [InlineData("attestations", "[{\"_type\":\"ATTESTATION\"}]", "versions[0].attestations is not supported.")]
    public async Task GivenAVersionWithAnAttributeTheServerDoesNotKeep_WhenPosted_Then400RatherThanDroppingIt(string name, string value, string error)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        JsonObject version = Contributions.Create(Compositions.Evaluation);
        version[name] = JsonNode.Parse(value);

        using HttpResponseMessage response = await PostAsync(client, ehrId, Contributions.Body([version]));

        await ShouldBeInvalidAsync(response, error);
    }

    [Theory]
    [InlineData("signature", "null")]
    [InlineData("attestations", "null")]
    [InlineData("attestations", "[]")]
    public async Task GivenAVersionWithAnEmptySignatureOrAttestations_WhenPosted_Then201(string name, string value)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        JsonObject version = Contributions.Create(Compositions.Evaluation);
        version[name] = JsonNode.Parse(value);

        using HttpResponseMessage response = await PostAsync(client, ehrId, Contributions.Body([version]));

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
    }

    // The CNF fixture's ORIGINAL_VERSION carries a client contribution OBJECT_REF and uid; the server assigns both.
    [Theory]
    [InlineData(null)]
    [InlineData("return=minimal")]
    [InlineData("return=identifier")]
    [InlineData("return=representation")]
    public async Task GivenTheCnfContributionWithAClientContributionAndUidOnItsVersion_WhenPosted_Then201WithTheServerAssignedOnes(string? prefer)
    {
        const string ClientContribution = "720ed9fa-4bba-4817-9173-4c05b00acf6a";
        const string ClientVersionObject = "d11739a8-545d-4137-9bcd-9e5617252a0b";
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string body = Contributions.Cnf("minimal_evaluation");
        body.ShouldContain(ClientContribution);
        body.ShouldContain($"{ClientVersionObject}::EMR_APP::1");

        using HttpResponseMessage response = prefer is null
            ? await PostAsync(client, ehrId, body)
            : await PostAsync(client, ehrId, body, Header("Prefer", prefer));

        string created = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.Created, created);
        string contributionUid = response.ETagUid();
        Guid.TryParseExact(contributionUid, "D", out _).ShouldBeTrue();
        contributionUid.ShouldNotBe(ClientContribution);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe($"{Base}/ehr/{ehrId}/contribution/{contributionUid}");
        created.ShouldNotContain(ClientContribution);
        created.ShouldNotContain(ClientVersionObject);

        using HttpResponseMessage read = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/contribution/{contributionUid}");
        string stored = await read.Content.ReadAsStringAsync();
        read.StatusCode.ShouldBe(HttpStatusCode.OK, stored);
        created.ShouldBe(prefer switch
        {
            "return=identifier" => $$"""{"uid":"{{contributionUid}}"}""",
            "return=representation" => stored,
            _ => string.Empty,
        });
        using JsonDocument contribution = JsonDocument.Parse(stored);
        string versionUid = contribution.RootElement.GetProperty("versions").EnumerateArray().ShouldHaveSingleItem()
            .GetProperty("id").GetProperty("value").GetString()!;
        versionUid.ShouldEndWith("::ignixa-openehr::1");
        versionUid.ShouldNotStartWith(ClientVersionObject);

        using HttpResponseMessage version = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/{ObjectIdOf(versionUid)}/version/{versionUid}");
        await ShouldBeVersionAsync(version, contributionUid, "249", "Dr. Yamamoto", description: null, "532");
        using JsonDocument originalVersion = await version.ReadJsonAsync();
        originalVersion.RootElement.GetProperty("uid").GetProperty("value").GetString().ShouldBe(versionUid);
        (await version.Content.ReadAsStringAsync()).ShouldNotContain(ClientContribution);
    }

    // The two are read for their form only, then ignored: a well-formed value is accepted and none of it is kept.
    [Theory]
    [InlineData("uid", "{\"_type\":\"OBJECT_VERSION_ID\",\"value\":\"Zq7Secret::EMR_APP::1\"}")]
    [InlineData("uid", "{\"value\":\"Zq7Secret::EMR_APP::2\"}")]
    [InlineData("contribution", "{\"id\":{\"_type\":\"HIER_OBJECT_ID\",\"value\":\"Zq7Secret\"},\"namespace\":\"local\",\"type\":\"CONTRIBUTION\"}")]
    [InlineData("contribution", "{\"_type\":\"OBJECT_REF\",\"id\":{\"_type\":\"GENERIC_ID\",\"value\":\"Zq7Secret\",\"scheme\":\"local\"},\"namespace\":\"EHR::COMMON\",\"type\":\"CONTRIBUTION\"}")]
    public async Task GivenAWellFormedClientUidOrContributionOnAnOriginalVersion_WhenPosted_Then201AndTheValueIsNotKept(string name, string value)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        JsonObject version = Contributions.Create(Compositions.Evaluation);
        version["_type"] = "ORIGINAL_VERSION";
        version[name] = JsonNode.Parse(value);

        using HttpResponseMessage response = await PostAsync(
            client, ehrId, Contributions.Body([version], uid: ContributionUid), Header("Prefer", "return=representation"));

        string created = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.Created, created);
        created.ShouldNotContain(Secret);
        using JsonDocument document = JsonDocument.Parse(created);
        string versionUid = document.RootElement.GetProperty("versions").EnumerateArray().ShouldHaveSingleItem()
            .GetProperty("id").GetProperty("value").GetString()!;
        using HttpResponseMessage stored = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/{ObjectIdOf(versionUid)}/version/{versionUid}");
        await ShouldBeVersionAsync(stored, ContributionUid, "249", Contributions.Committer, description: null, "532");
        (await stored.Content.ReadAsStringAsync()).ShouldNotContain(Secret);
    }

    // Ignored is not unread: a value that is not a well-formed OBJECT_VERSION_ID or OBJECT_REF is refused, without the value.
    // The value is spliced in as JSON text, so escapes such as a lone surrogate reach the server as written.
    [Theory]
    [InlineData("uid", "\"Zq7Secret\"", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0]/uid).")]
    [InlineData("uid", "{\"_type\":\"OBJECT_VERSION_ID\",\"value\":7}", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0]/uid/value).")]
    [InlineData("uid", "{\"_type\":\"HIER_OBJECT_ID\",\"value\":\"Zq7Secret\"}", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0]/uid/_type).")]
    [InlineData("uid", "{\"_type\":\"OBJECT_VERSION_ID\",\"value\":\"Zq7Secret\"}", "versions[0].uid is not a well-formed OBJECT_VERSION_ID.")]
    [InlineData("uid", "{}", "versions[0].uid is not a well-formed OBJECT_VERSION_ID.")]
    [InlineData("uid", "\"\\uD800\"", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0]/uid).")]
    [InlineData("uid", "{\"value\":\"Zq7Secret\\uD800::EMR_APP::1\"}", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0]/uid/value).")]
    [InlineData("contribution", "5", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0]/contribution).")]
    [InlineData("contribution", "{\"id\":{\"value\":\"Zq7Secret\"},\"namespace\":\"local\",\"type\":\"CONTRIBUTION\"}", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0]/contribution/id).")]
    [InlineData("contribution", "{\"id\":{\"_type\":\"HIER_OBJECT_ID\",\"value\":\"Zq7Secret\"},\"type\":\"CONTRIBUTION\"}", "versions[0].contribution is not a well-formed OBJECT_REF.")]
    [InlineData("contribution", "{\"id\":{\"_type\":\"HIER_OBJECT_ID\",\"value\":\"Zq7Secret!\"},\"namespace\":\"local\",\"type\":\"CONTRIBUTION\"}", "versions[0].contribution is not a well-formed OBJECT_REF.")]
    [InlineData("contribution", "{\"\\uD800\":[1,{\"x\":null}]}", "The request body is not canonical JSON for a CONTRIBUTION (at /versions[0]/contribution).")]
    public async Task GivenAMalformedClientUidOrContributionOnAnOriginalVersion_WhenPosted_Then400NamingTheFieldButNotTheValue(
        string name, string value, string error)
    {
        const string Placeholder = "VALUE_PLACEHOLDER";
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        JsonObject version = Contributions.Create(Compositions.Evaluation);
        version["_type"] = "ORIGINAL_VERSION";
        version[name] = Placeholder;
        string body = Contributions.Body([version]).Replace($"\"{Placeholder}\"", value, StringComparison.Ordinal);
        body.ShouldContain(value);

        using HttpResponseMessage response = await PostAsync(client, ehrId, body);

        string text = await response.Content.ReadAsStringAsync();
        await ShouldBeInvalidAsync(response, error);
        text.ShouldNotContain(Secret);
    }

    // uid and contribution are ORIGINAL_VERSION attributes: under UPDATE_VERSION, or with no _type (the slot's
    // UPDATE_VERSION), they are unknown, null included.
    [Theory]
    [InlineData("UPDATE_VERSION", "uid", "{\"_type\":\"OBJECT_VERSION_ID\",\"value\":\"Zq7Secret::EMR_APP::1\"}")]
    [InlineData("UPDATE_VERSION", "uid", "null")]
    [InlineData("UPDATE_VERSION", "contribution", "{\"id\":{\"_type\":\"HIER_OBJECT_ID\",\"value\":\"Zq7Secret\"},\"namespace\":\"local\",\"type\":\"CONTRIBUTION\"}")]
    [InlineData(null, "uid", "{\"_type\":\"OBJECT_VERSION_ID\",\"value\":\"Zq7Secret::EMR_APP::1\"}")]
    [InlineData(null, "contribution", "{\"id\":{\"_type\":\"HIER_OBJECT_ID\",\"value\":\"Zq7Secret\"},\"namespace\":\"local\",\"type\":\"CONTRIBUTION\"}")]
    public async Task GivenAClientUidOrContributionOnAVersionThatIsNotAnOriginalVersion_WhenPosted_Then400AsAnUnknownAttribute(
        string? type, string name, string value)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        JsonObject version = Contributions.Create(Compositions.Evaluation);
        if (type is not null)
        {
            version["_type"] = type;
        }

        version[name] = JsonNode.Parse(value);

        using HttpResponseMessage response = await PostAsync(client, ehrId, Contributions.Body([version]));

        string text = await response.Content.ReadAsStringAsync();
        await ShouldBeInvalidAsync(response, $"The request body is not canonical JSON for a CONTRIBUTION (at /versions[0]/{name}).");
        text.ShouldNotContain(Secret);
    }

    // The version's _type decides its attributes wherever it stands, so a uid before it is read as an ORIGINAL_VERSION's.
    [Fact]
    public async Task GivenAClientUidBeforeTheOriginalVersionType_WhenPosted_Then201()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        JsonObject version = new()
        {
            ["uid"] = new JsonObject { ["_type"] = "OBJECT_VERSION_ID", ["value"] = "Zq7Secret::EMR_APP::1" },
            ["_type"] = "ORIGINAL_VERSION",
        };
        foreach ((string attribute, JsonNode? node) in Contributions.Create(Compositions.Evaluation).ToArray())
        {
            version[attribute] = node?.DeepClone();
        }

        using HttpResponseMessage response = await PostAsync(client, ehrId, Contributions.Body([version]), Header("Prefer", "return=representation"));

        string created = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.Created, created);
        created.ShouldNotContain(Secret);
    }

    [Theory]
    [InlineData("UPDATE_AUDIT", "UPDATE_VERSION", "CONTRIBUTION")]
    [InlineData("AUDIT_DETAILS", "ORIGINAL_VERSION", null)]
    [InlineData(null, null, null)]
    public async Task GivenEachAcceptedTypeName_WhenPosted_Then201(string? auditType, string? versionType, string? contributionType)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        JsonObject commitAudit = Contributions.Audit();
        JsonObject audit = Contributions.Audit();
        commitAudit["_type"] = auditType;
        audit["_type"] = auditType;
        JsonObject version = Contributions.Create(Compositions.Evaluation, commitAudit);
        version["_type"] = versionType;
        JsonObject body = Contributions.BodyNode([version], audit);
        body["_type"] = contributionType;

        using HttpResponseMessage response = await PostAsync(client, ehrId, body.ToJsonString());

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task GivenAnAuditTimeCommitted_WhenPosted_ThenTheServerTimeIsCommitted()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        JsonObject commitAudit = Contributions.Audit();
        JsonObject audit = Contributions.Audit();
        commitAudit["time_committed"] = new JsonObject { ["_type"] = "DV_DATE_TIME", ["value"] = "2001-01-01T00:00:00Z" };
        audit["time_committed"] = new JsonObject { ["_type"] = "DV_DATE_TIME", ["value"] = "2001-01-01T00:00:00Z" };

        using HttpResponseMessage response = await PostAsync(
            client, ehrId, Contributions.Body([Contributions.Create(Compositions.Evaluation, commitAudit)], audit), Header("Prefer", "return=representation"));

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        using JsonDocument created = await response.ReadJsonAsync();
        created.RootElement.GetProperty("audit").GetProperty("time_committed").GetProperty("value").GetString().ShouldBe(Commit);
        string versionUid = created.RootElement.GetProperty("versions")[0].GetProperty("id").GetProperty("value").GetString()!;
        using HttpResponseMessage version = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/{ObjectIdOf(versionUid)}/version/{versionUid}");
        using JsonDocument committed = await version.ReadJsonAsync();
        committed.RootElement.GetProperty("commit_audit").GetProperty("time_committed").GetProperty("value").GetString().ShouldBe(Commit);
    }

    // Read for its form only (the server stamps the commit time), but its form is checked: a value that is not an openEHR
    // ISO 8601 date-time is refused naming the field, never the value.
    [Theory]
    [InlineData("Zq7Secret")]
    [InlineData("2001-13-01T00:00:00Z")]
    [InlineData("2001-01-01T25:00:00Z")]
    [InlineData("2001-01-01 00:00:00Z")]
    [InlineData(" 2001-01-01T00:00:00Z")]
    [InlineData("")]
    public async Task GivenATimeCommittedThatIsNotAnIso8601DateTime_WhenPosted_Then400NamingTheFieldButNotTheValue(string value)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        JsonObject audit = Contributions.Audit();
        audit["time_committed"] = new JsonObject { ["_type"] = "DV_DATE_TIME", ["value"] = value };
        JsonObject commitAudit = Contributions.Audit();
        commitAudit["time_committed"] = new JsonObject { ["_type"] = "DV_DATE_TIME", ["value"] = value };

        using HttpResponseMessage contributionAudit = await PostAsync(client, ehrId, Contributions.Body([Contributions.Create(Compositions.Evaluation)], audit));
        using HttpResponseMessage versionAudit = await PostAsync(
            client, ehrId, Contributions.Body([Contributions.Create(Compositions.Evaluation), Contributions.Create(Compositions.EvaluationRevised, commitAudit)]));

        string contributionText = await contributionAudit.Content.ReadAsStringAsync();
        string versionText = await versionAudit.Content.ReadAsStringAsync();
        await ShouldBeInvalidAsync(contributionAudit, "audit.time_committed is not an ISO 8601 date-time.");
        await ShouldBeInvalidAsync(versionAudit, "versions[1].commit_audit.time_committed is not an ISO 8601 date-time.");
        contributionText.ShouldNotContain(Secret);
        versionText.ShouldNotContain(Secret);
        contributionText.ShouldNotContain("2001-");
        versionText.ShouldNotContain("2001-");
    }

    [Fact]
    public async Task GivenAuditHeaders_WhenAContributionIsPosted_ThenTheBodyAuditIsCommittedAndTheHeadersAreIgnored()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await PostAsync(
            client,
            ehrId,
            Contributions.Body([Contributions.Create(Compositions.Evaluation)]),
            Header("Prefer", "return=representation"),
            Header(OpenEhrAuditHeaders.AuditDetailsHeader, "committer.name=\"Header Person\", change_type.code_string=\"251\""),
            Header(OpenEhrAuditHeaders.VersionHeader, "lifecycle_state.code_string=\"553\""));

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        using JsonDocument created = await response.ReadJsonAsync();
        created.RootElement.GetProperty("audit").GetProperty("committer").GetProperty("name").GetString().ShouldBe(Contributions.Committer);
        string versionUid = created.RootElement.GetProperty("versions")[0].GetProperty("id").GetProperty("value").GetString()!;
        using HttpResponseMessage version = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/{ObjectIdOf(versionUid)}/version/{versionUid}");
        await ShouldBeVersionAsync(version, response.ETagUid(), "249", Contributions.Committer, description: null, "532");
    }

    // F44: a client system_id is checked at the boundary by the rule configured system ids follow, then the tenant's own
    // system id is stamped whatever the client sent.
    [Theory]
    [InlineData("\"Zq7 Secret\"")]
    [InlineData("\"ignixa-openehr::Zq7Secret\"")]
    [InlineData("\"Zq7Secret.\"")]
    [InlineData("\"\"")]
    [InlineData("7")]
    [InlineData("{\"value\":\"Zq7Secret\"}")]
    public async Task GivenAMalformedSystemId_WhenPosted_Then400NamingTheFieldButNotTheValue(string systemId)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        JsonObject audit = Contributions.Audit();
        audit["system_id"] = JsonNode.Parse(systemId);
        JsonObject commitAudit = Contributions.Audit();
        commitAudit["system_id"] = JsonNode.Parse(systemId);

        using HttpResponseMessage contributionAudit = await PostAsync(client, ehrId, Contributions.Body([Contributions.Create(Compositions.Evaluation)], audit));
        using HttpResponseMessage versionAudit = await PostAsync(
            client, ehrId, Contributions.Body([Contributions.Create(Compositions.Evaluation), Contributions.Create(Compositions.EvaluationRevised, commitAudit)]));

        string contributionText = await contributionAudit.Content.ReadAsStringAsync();
        string versionText = await versionAudit.Content.ReadAsStringAsync();
        await ShouldBeInvalidAsync(contributionAudit, "audit.system_id is not a system id (a UID with no '::' extension).");
        await ShouldBeInvalidAsync(versionAudit, "versions[1].commit_audit.system_id is not a system id (a UID with no '::' extension).");
        contributionText.ShouldNotContain(Secret);
        versionText.ShouldNotContain(Secret);
    }

    [Fact]
    public async Task GivenAWellFormedSystemIdOfAnotherSystem_WhenPosted_ThenItIsAcceptedAndTheTenantSystemIdIsStamped()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string body = Contributions.Body(
            [Contributions.Create(Compositions.Evaluation, Contributions.Audit(systemId: "other-system.example"))],
            Contributions.Audit(systemId: "1.2.840.10003"));

        using HttpResponseMessage response = await PostAsync(client, ehrId, body, Header("Prefer", "return=representation"));

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        using JsonDocument created = await response.ReadJsonAsync();
        created.RootElement.GetProperty("audit").GetProperty("system_id").GetString().ShouldBe("ignixa-openehr");
        string versionUid = created.RootElement.GetProperty("versions")[0].GetProperty("id").GetProperty("value").GetString()!;
        using HttpResponseMessage version = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/{ObjectIdOf(versionUid)}/version/{versionUid}");
        using JsonDocument committed = await version.ReadJsonAsync();
        committed.RootElement.GetProperty("commit_audit").GetProperty("system_id").GetString().ShouldBe("ignixa-openehr");
    }

    [Fact]
    public async Task GivenAContributionOfAnotherEhrOrNone_WhenRead_Then404()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string otherEhrId = await client.CreateEhrAsync();
        using HttpResponseMessage created = await PostAsync(client, ehrId, Contributions.Body([Contributions.Create(Compositions.Evaluation)], uid: ContributionUid));
        created.StatusCode.ShouldBe(HttpStatusCode.Created);

        using HttpResponseMessage otherEhr = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{otherEhrId}/contribution/{ContributionUid}");
        using HttpResponseMessage unknownUid = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/contribution/{Guid.NewGuid():D}");
        using HttpResponseMessage unknownEhr = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{Guid.NewGuid():D}/contribution/{ContributionUid}");

        (await otherEhr.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR has no contribution with this uid.");
        (await unknownUid.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR has no contribution with this uid.");
        (await unknownEhr.ShouldBeOpenEhrErrorAsync(404)).ShouldBe(OpenEhrProblemResults.EhrNotFoundMessage);
    }

    [Theory]
    [InlineData("not-an-ehr/contribution/0826851c-c4c2-4d61-92b9-410fb8275ff0", "ehr_id is not a UUID.")]
    [InlineData("7d44b88c-4199-4bad-97dc-d78268e01398/contribution/Zq7Secret", "contribution_uid is not a UUID.")]
    [InlineData("7d44b88c-4199-4bad-97dc-d78268e01398/contribution/0826851c-c4c2-4d61-92b9-410fb8275ff0::ext", "contribution_uid is not a UUID.")]
    [InlineData("7d44b88c-4199-4bad-97dc-d78268e01398/contribution/%200826851c-c4c2-4d61-92b9-410fb8275ff0", "contribution_uid is not a UUID.")]
    [InlineData("7d44b88c-4199-4bad-97dc-d78268e01398/contribution/0826851c-c4c2-4d61-92b9-410fb8275ff0%20", "contribution_uid is not a UUID.")]
    [InlineData("%207d44b88c-4199-4bad-97dc-d78268e01398/contribution/0826851c-c4c2-4d61-92b9-410fb8275ff0", "ehr_id is not a UUID.")]
    [InlineData("0x44b88c-4199-4bad-97dc-d78268e01398/contribution/0826851c-c4c2-4d61-92b9-410fb8275ff0", "ehr_id is not a UUID.")]
    [InlineData("7d44b88c-4199-4bad-97dc-d78268e01398/contribution/0X26851c-c4c2-4d61-92b9-410fb8275ff0", "contribution_uid is not a UUID.")]
    [InlineData("7d44b88c-4199-4bad-97dc-d78268e01398/contribution/0826851c-+4c2-4d61-92b9-410fb8275ff0", "contribution_uid is not a UUID.")]
    [InlineData("7d44b88c-4199-4bad-97dc-d78268e01398/contribution/0826851c-0xc2-4d61-92b9-410fb8275ff0", "contribution_uid is not a UUID.")]
    public async Task GivenAMalformedRouteIdentifier_WhenAContributionIsRead_Then400(string path, string error)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{path}");

        string text = await response.Content.ReadAsStringAsync();
        await ShouldBeInvalidAsync(response, error);
        text.ShouldNotContain(Secret);
    }

    [Fact]
    public async Task GivenAnAcceptWithNeitherJsonNorXml_WhenAContributionIsRead_Then406()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{Guid.NewGuid():D}/contribution/{ContributionUid}", null, Header("Accept", "text/plain"));

        (await response.ShouldBeOpenEhrErrorAsync(406)).ShouldBe(
            "The requested media type is not supported; this resource produces application/json, application/xml, application/openehr.wt.flat+json, application/openehr.wt.structured+json.");
    }

    private static DateTimeOffset At(string time) => DateTimeOffset.Parse(time, CultureInfo.InvariantCulture);

    private static async Task<VersionView> CommitDirectoryVersionAsync(OpenEhrFactory factory, Guid ehrId, bool deleted)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        TenantId tenant = new(1);
        OpenEhrResult<VersionView> creation = await mediator.SendAsync(
            new CreateDirectoryCommand(tenant, ehrId, OpenEhrJson.Deserialize<Folder>(DirectoryFolder), AuditInput.Empty), CancellationToken.None);
        creation.IsSuccess.ShouldBeTrue();
        VersionView created = creation.Value;
        if (!deleted)
        {
            return created;
        }

        OpenEhrResult<VersionView> deletion = await mediator.SendAsync(
            new DeleteDirectoryCommand(tenant, ehrId, created.Uid.Value!, AuditInput.Empty), CancellationToken.None);
        deletion.IsSuccess.ShouldBeTrue();
        deletion.Value.IsDeleted.ShouldBeTrue();
        return deletion.Value;
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string ehrId, string body, params (string Name, string Value)[] headers) =>
        client.SendJsonAsync(HttpMethod.Post, $"{Base}/ehr/{ehrId}/contribution", body, headers);

    private static async Task ShouldBeInvalidAsync(HttpResponseMessage response, string error)
    {
        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe(OpenEhrProblemResults.InvalidMessage);
        errors.ShouldBe([error]);
    }

    private static async Task<string> StatusVersionAsync(HttpClient client, string ehrId)
    {
        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/ehr_status");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        return response.ETagUid();
    }

    // An ORIGINAL_VERSION: its commit audit (with the tenant's system id), lifecycle state and contribution reference.
    private static async Task ShouldBeVersionAsync(
        HttpResponseMessage response,
        string contributionUid,
        string changeType,
        string committer,
        string? description,
        string lifecycleState,
        string timeCommitted = Commit)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        using JsonDocument document = await response.ReadJsonAsync();
        JsonElement root = document.RootElement;
        JsonElement audit = root.GetProperty("commit_audit");
        audit.GetProperty("system_id").GetString().ShouldBe("ignixa-openehr");
        audit.GetProperty("time_committed").GetProperty("value").GetString().ShouldBe(timeCommitted);
        audit.GetProperty("change_type").GetProperty("defining_code").GetProperty("code_string").GetString().ShouldBe(changeType);
        audit.GetProperty("committer").GetProperty("name").GetString().ShouldBe(committer);
        if (description is null)
        {
            audit.TryGetProperty("description", out _).ShouldBeFalse();
        }
        else
        {
            audit.GetProperty("description").GetProperty("value").GetString().ShouldBe(description);
        }

        root.GetProperty("lifecycle_state").GetProperty("defining_code").GetProperty("code_string").GetString().ShouldBe(lifecycleState);
        root.GetProperty("contribution").GetProperty("type").GetString().ShouldBe("CONTRIBUTION");
        root.GetProperty("contribution").GetProperty("id").GetProperty("value").GetString().ShouldBe(contributionUid);
    }

    // An EHR created an hour before Commit, with the evaluation template uploaded, and the clock then set to Commit.
    private async Task<string> ArrangeEhrAsync(HttpClient client, string basePath = Base)
    {
        await client.UploadEvaluationTemplateAsync(basePath);
        _clock.Now = At(Commit).AddHours(-1);
        string ehrId = await client.CreateEhrAsync(basePath);
        _clock.Now = At(Commit);

        return ehrId;
    }

    private OpenEhrFactory Factory() => OpenEhrFactory.LocalDemo().WithContainer(_clock.Register);
}
