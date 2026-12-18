// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Client;

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>Item tags on a composition and on an EHR_STATUS through the client against the real host.</summary>
public sealed class ItemTagRoundTripTests
{
    [Fact]
    public async Task GivenAComposition_WhenTagsAreSetReadAndDeleted_ThenEachStepIsVisibleThroughTheClient()
    {
        await using WebFactory factory = ClientHosts.LocalDemo();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        (string ehrId, string objectUid) = await CompositionAsync(client);

        OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>> before = await client.GetCompositionTagsAsync(ehrId, objectUid);
        OpenEhrWriteResponse<IReadOnlyList<OpenEhrItemTag>> set = await client.SetCompositionTagsAsync(
            ehrId,
            objectUid,
            [new OpenEhrItemTagUpdate("follow-up", "check weight", "/name/value"), new OpenEhrItemTagUpdate("reviewed")],
            OpenEhrReturn.Representation);
        OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>> after = await client.GetCompositionTagsAsync(ehrId, objectUid);
        OpenEhrResponse deleted = await client.DeleteCompositionTagsAsync(ehrId, objectUid, "follow-up");
        OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>> remaining = await client.GetCompositionTagsAsync(ehrId, objectUid);
        OpenEhrApiException missing = await Should.ThrowAsync<OpenEhrApiException>(() => client.DeleteCompositionTagsAsync(ehrId, objectUid, "follow-up"));

        before.Value.ShouldBeEmpty();
        set.StatusCode.ShouldBe(HttpStatusCode.OK);
        Rows(set.Representation.ShouldNotBeNull()).ShouldBe(["follow-up=check weight@/name/value", "reviewed=<none>@<none>"], ignoreOrder: true);
        Rows(after.Value).ShouldBe(["follow-up=check weight@/name/value", "reviewed=<none>@<none>"], ignoreOrder: true);
        OpenEhrItemTag tag = after.Value.Single(item => item.Key == "follow-up");
        (tag.Target.Id, tag.Target.IdType, tag.Target.Type).ShouldBe((objectUid, "HIER_OBJECT_ID", "COMPOSITION"));
        (tag.OwnerId.Id, tag.OwnerId.Type).ShouldBe((ehrId, "EHR"));
        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Rows(remaining.Value).ShouldBe(["reviewed=<none>@<none>"]);
        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GivenAnEhrStatus_WhenTagsAreSetReadReplacedAndDeleted_ThenEachStepIsVisibleThroughTheClient()
    {
        await using WebFactory factory = ClientHosts.LocalDemo();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        string ehrId = (await client.CreateEhrAsync()).ETag!;
        string statusUid = ClientFixtures.ObjectIdOf((await client.GetEhrStatusAsync(ehrId)).ETag!);

        OpenEhrWriteResponse<IReadOnlyList<OpenEhrItemTag>> set = await client.SetEhrStatusTagsAsync(
            ehrId, statusUid, [new OpenEhrItemTagUpdate("consent", "granted")]);
        OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>> read = await client.GetEhrStatusTagsAsync(ehrId, statusUid);
        await client.SetEhrStatusTagsAsync(ehrId, statusUid, [new OpenEhrItemTagUpdate("consent", "withdrawn"), new OpenEhrItemTagUpdate("audit")]);
        OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>> replaced = await client.GetEhrStatusTagsAsync(ehrId, statusUid);
        OpenEhrResponse deleted = await client.DeleteEhrStatusTagsAsync(ehrId, statusUid, "consent");
        OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>> remaining = await client.GetEhrStatusTagsAsync(ehrId, statusUid);
        await client.SetEhrStatusTagsAsync(ehrId, statusUid, []);
        OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>> cleared = await client.GetEhrStatusTagsAsync(ehrId, statusUid);

        set.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        set.Representation.ShouldBeNull();
        Rows(read.Value).ShouldBe(["consent=granted@<none>"]);
        (read.Value[0].Target.Id, read.Value[0].Target.Type, read.Value[0].OwnerId.Id).ShouldBe((statusUid, "EHR_STATUS", ehrId));
        Rows(replaced.Value).ShouldBe(["consent=withdrawn@<none>", "audit=<none>@<none>"], ignoreOrder: true);
        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Rows(remaining.Value).ShouldBe(["audit=<none>@<none>"]);
        cleared.Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenTagsOnACompositionAndOnTheEhrStatus_WhenTheEhrTagsAreListed_ThenTheFiltersNarrowTheResult()
    {
        await using WebFactory factory = ClientHosts.LocalDemo();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        (string ehrId, string objectUid) = await CompositionAsync(client);
        string statusUid = ClientFixtures.ObjectIdOf((await client.GetEhrStatusAsync(ehrId)).ETag!);
        await client.SetCompositionTagsAsync(
            ehrId, objectUid, [new OpenEhrItemTagUpdate("flag", "a", "/name/value"), new OpenEhrItemTagUpdate("other")]);
        await client.SetEhrStatusTagsAsync(ehrId, statusUid, [new OpenEhrItemTagUpdate("flag", "b")]);

        OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>> all = await client.ListEhrTagsAsync(ehrId);
        OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>> byKey = await client.ListEhrTagsAsync(ehrId, key: "flag");
        OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>> byKeyAndValue = await client.ListEhrTagsAsync(ehrId, key: "flag", value: "a");
        OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>> byTargetPath = await client.ListEhrTagsAsync(ehrId, targetPath: "/name/value");
        OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>> noMatch = await client.ListEhrTagsAsync(ehrId, key: "flag", value: "c");

        Rows(all.Value).ShouldBe(["flag=a@/name/value", "other=<none>@<none>", "flag=b@<none>"], ignoreOrder: true);
        Rows(byKey.Value).ShouldBe(["flag=a@/name/value", "flag=b@<none>"], ignoreOrder: true);
        Rows(byKeyAndValue.Value).ShouldBe(["flag=a@/name/value"]);
        Rows(byTargetPath.Value).ShouldBe(["flag=a@/name/value"]);
        noMatch.Value.ShouldBeEmpty();
    }

    private static async Task<(string EhrId, string ObjectUid)> CompositionAsync(OpenEhrClient client)
    {
        await client.UploadTemplateAsync(ClientFixtures.EvaluationTemplate);
        string ehrId = (await client.CreateEhrAsync()).ETag!;
        string versionUid = (await client.CreateCompositionAsync(ehrId, ClientFixtures.Evaluation)).ETag!;

        return (ehrId, ClientFixtures.ObjectIdOf(versionUid));
    }

    private static string[] Rows(IReadOnlyList<OpenEhrItemTag> tags) =>
        [.. tags.Select(tag => $"{tag.Key}={tag.Value ?? "<none>"}@{tag.TargetPath ?? "<none>"}")];
}
