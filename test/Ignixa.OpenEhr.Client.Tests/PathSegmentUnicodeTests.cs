// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Client.Tests.TestSupport;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Client.Tests;

/// <summary>
/// Every identifier that becomes a path segment must be valid Unicode: escaping an unpaired surrogate yields <c>%EF%BF%BD</c>
/// (U+FFFD), so the request would address a different identifier, and for a DELETE a different resource, than the caller named.
/// The bad strings are built at run time because an attribute argument cannot carry an unpaired surrogate.
/// </summary>
public sealed class PathSegmentUnicodeTests
{
    private const string TemplateXml = """<?xml version="1.0" encoding="UTF-8"?><template xmlns="http://schemas.openehr.org/v1"><template_id><value>t1</value></template_id></template>""";

    private static readonly string[] BadIds =
    [
        "secret" + '\uD800',
        "secret" + '\uDC00' + "tail",
        "\uDE00\uD83D",
    ];

    private static readonly Dictionary<string, (string ParamName, Func<OpenEhrClient, string, Task> Call)> Calls = new()
    {
        ["GetTemplate"] = ("templateId", (c, bad) => c.GetTemplateAsync(bad)),
        ["ReplaceTemplate"] = ("templateId", (c, bad) => c.ReplaceTemplateAsync(bad, TemplateXml)),
        ["DeleteTemplate"] = ("templateId", (c, bad) => c.DeleteTemplateAsync(bad)),
        ["CreateEhrWithId"] = ("ehrId", (c, bad) => c.CreateEhrWithIdAsync(bad)),
        ["GetEhr"] = ("ehrId", (c, bad) => c.GetEhrAsync(bad)),
        ["GetEhrStatus"] = ("ehrId", (c, bad) => c.GetEhrStatusAsync(bad)),
        ["GetEhrStatusByVersion.ehrId"] = ("ehrId", (c, bad) => c.GetEhrStatusByVersionAsync(bad, Fixtures.EhrStatusVersionUid)),
        ["GetEhrStatusByVersion.versionUid"] = ("versionUid", (c, bad) => c.GetEhrStatusByVersionAsync(Fixtures.EhrId, bad)),
        ["UpdateEhrStatus"] = ("ehrId", (c, bad) => c.UpdateEhrStatusAsync(bad, Fixtures.EhrStatusVersionUid, Fixtures.EhrStatus())),
        ["GetVersionedEhrStatus"] = ("ehrId", (c, bad) => c.GetVersionedEhrStatusAsync(bad)),
        ["GetEhrStatusRevisionHistory"] = ("ehrId", (c, bad) => c.GetEhrStatusRevisionHistoryAsync(bad)),
        ["GetEhrStatusVersion"] = ("ehrId", (c, bad) => c.GetEhrStatusVersionAsync(bad)),
        ["GetEhrStatusVersionById.ehrId"] = ("ehrId", (c, bad) => c.GetEhrStatusVersionByIdAsync(bad, Fixtures.EhrStatusVersionUid)),
        ["GetEhrStatusVersionById.versionUid"] = ("versionUid", (c, bad) => c.GetEhrStatusVersionByIdAsync(Fixtures.EhrId, bad)),
        ["CreateComposition"] = ("ehrId", (c, bad) => c.CreateCompositionAsync(bad, Fixtures.Composition())),
        ["GetComposition.ehrId"] = ("ehrId", (c, bad) => c.GetCompositionAsync(bad, Fixtures.CompositionVersionUid)),
        ["GetComposition.uidBasedId"] = ("uidBasedId", (c, bad) => c.GetCompositionAsync(Fixtures.EhrId, bad)),
        ["UpdateComposition.ehrId"] = ("ehrId", (c, bad) => c.UpdateCompositionAsync(bad, Fixtures.VersionedObjectUid, Fixtures.CompositionVersionUid, Fixtures.Composition())),
        ["UpdateComposition.versionedObjectUid"] = ("versionedObjectUid", (c, bad) => c.UpdateCompositionAsync(Fixtures.EhrId, bad, Fixtures.CompositionVersionUid, Fixtures.Composition())),
        ["DeleteComposition.ehrId"] = ("ehrId", (c, bad) => c.DeleteCompositionAsync(bad, Fixtures.CompositionVersionUid)),
        ["DeleteComposition.precedingVersionUid"] = ("precedingVersionUid", (c, bad) => c.DeleteCompositionAsync(Fixtures.EhrId, bad)),
        ["GetVersionedComposition.ehrId"] = ("ehrId", (c, bad) => c.GetVersionedCompositionAsync(bad, Fixtures.VersionedObjectUid)),
        ["GetVersionedComposition.versionedObjectUid"] = ("versionedObjectUid", (c, bad) => c.GetVersionedCompositionAsync(Fixtures.EhrId, bad)),
        ["GetCompositionRevisionHistory.versionedObjectUid"] = ("versionedObjectUid", (c, bad) => c.GetCompositionRevisionHistoryAsync(Fixtures.EhrId, bad)),
        ["GetCompositionVersion.versionedObjectUid"] = ("versionedObjectUid", (c, bad) => c.GetCompositionVersionAsync(Fixtures.EhrId, bad)),
        ["GetCompositionVersionById.versionedObjectUid"] = ("versionedObjectUid", (c, bad) => c.GetCompositionVersionByIdAsync(Fixtures.EhrId, bad, Fixtures.CompositionVersionUid)),
        ["GetCompositionVersionById.versionUid"] = ("versionUid", (c, bad) => c.GetCompositionVersionByIdAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, bad)),
        ["CreateContribution"] = ("ehrId", (c, bad) => c.CreateContributionAsync(bad, NewContribution())),
        ["GetContribution.ehrId"] = ("ehrId", (c, bad) => c.GetContributionAsync(bad, "0f9b1c6e-1d3a-4c55-9b2f-3a1f0c2d4e5f")),
        ["GetContribution.contributionUid"] = ("contributionUid", (c, bad) => c.GetContributionAsync(Fixtures.EhrId, bad)),
        ["StoreQuery.qualifiedName"] = ("qualifiedName", (c, bad) => c.StoreQueryAsync(bad, "SELECT e FROM EHR e")),
        ["StoreQuery.version"] = ("version", (c, bad) => c.StoreQueryAsync("org.example::q", "SELECT e FROM EHR e", bad)),
        ["ListStoredQueries"] = ("namePattern", (c, bad) => c.ListStoredQueriesAsync(bad)),
        ["GetStoredQuery.qualifiedName"] = ("qualifiedName", (c, bad) => c.GetStoredQueryAsync(bad, "1")),
        ["GetStoredQuery.version"] = ("version", (c, bad) => c.GetStoredQueryAsync("org.example::q", bad)),
        ["ExecuteStoredQuery.qualifiedName"] = ("qualifiedName", (c, bad) => c.ExecuteStoredQueryAsync(new OpenEhrStoredQueryRequest(bad) { Fetch = 1 })),
        ["ExecuteStoredQuery.version"] = ("value", (c, bad) => c.ExecuteStoredQueryAsync(new OpenEhrStoredQueryRequest("org.example::q") { Version = bad, Fetch = 1 })),
        ["ExecuteStoredQueryWithGet.qualifiedName"] = ("qualifiedName", (c, bad) => c.ExecuteStoredQueryWithGetAsync(new OpenEhrStoredQueryRequest(bad))),
        ["ExecuteStoredQueryWithGet.version"] = ("value", (c, bad) => c.ExecuteStoredQueryWithGetAsync(new OpenEhrStoredQueryRequest("org.example::q") { Version = bad })),
        ["ListEhrTags"] = ("ehrId", (c, bad) => c.ListEhrTagsAsync(bad)),
        ["GetCompositionTags.ehrId"] = ("ehrId", (c, bad) => c.GetCompositionTagsAsync(bad, Fixtures.VersionedObjectUid)),
        ["GetCompositionTags.uidBasedId"] = ("uidBasedId", (c, bad) => c.GetCompositionTagsAsync(Fixtures.EhrId, bad)),
        ["SetCompositionTags.ehrId"] = ("ehrId", (c, bad) => c.SetCompositionTagsAsync(bad, Fixtures.VersionedObjectUid, [])),
        ["SetCompositionTags.uidBasedId"] = ("uidBasedId", (c, bad) => c.SetCompositionTagsAsync(Fixtures.EhrId, bad, [])),
        ["DeleteCompositionTags.ehrId"] = ("ehrId", (c, bad) => c.DeleteCompositionTagsAsync(bad, Fixtures.VersionedObjectUid, "k")),
        ["DeleteCompositionTags.uidBasedId"] = ("uidBasedId", (c, bad) => c.DeleteCompositionTagsAsync(Fixtures.EhrId, bad, "k")),
        ["DeleteCompositionTags.key"] = ("key", (c, bad) => c.DeleteCompositionTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, bad)),
        ["GetEhrStatusTags.ehrId"] = ("ehrId", (c, bad) => c.GetEhrStatusTagsAsync(bad, Fixtures.EhrStatusVersionUid)),
        ["GetEhrStatusTags.uidBasedId"] = ("uidBasedId", (c, bad) => c.GetEhrStatusTagsAsync(Fixtures.EhrId, bad)),
        ["SetEhrStatusTags.ehrId"] = ("ehrId", (c, bad) => c.SetEhrStatusTagsAsync(bad, Fixtures.EhrStatusVersionUid, [])),
        ["SetEhrStatusTags.uidBasedId"] = ("uidBasedId", (c, bad) => c.SetEhrStatusTagsAsync(Fixtures.EhrId, bad, [])),
        ["DeleteEhrStatusTags.ehrId"] = ("ehrId", (c, bad) => c.DeleteEhrStatusTagsAsync(bad, Fixtures.EhrStatusVersionUid, "k")),
        ["DeleteEhrStatusTags.uidBasedId"] = ("uidBasedId", (c, bad) => c.DeleteEhrStatusTagsAsync(Fixtures.EhrId, bad, "k")),
        ["DeleteEhrStatusTags.key"] = ("key", (c, bad) => c.DeleteEhrStatusTagsAsync(Fixtures.EhrId, Fixtures.EhrStatusVersionUid, bad)),
    };

    public static TheoryData<string> PathTakingCalls() => [.. Calls.Keys];

    [Theory]
    [MemberData(nameof(PathTakingCalls))]
    public async Task GivenIdWithUnpairedSurrogate_WhenCallingAnyPathTakingMethod_ThenThrowsNamingTheParameterWithoutSending(string call)
    {
        (string paramName, Func<OpenEhrClient, string, Task> invoke) = Calls[call];

        foreach (string bad in BadIds)
        {
            var handler = new FakeHttpMessageHandler();

            ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => invoke(Tenant(handler), bad));

            exception.ParamName.ShouldBe(paramName);
            exception.Message.ShouldStartWith("The text is not valid Unicode: it holds an unpaired surrogate.");
            exception.Message.ShouldNotContain("secret");
            exception.InnerException.ShouldBeNull();
            handler.Requests.ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task GivenTemplateIdWithUnpairedSurrogate_WhenGetReplaceOrDelete_ThenThrowsWithoutSendingSoNothingAddressesAnotherTemplate()
    {
        var handler = new FakeHttpMessageHandler();
        OpenEhrClient client = Tenant(handler);
        string bad = "t" + '\uD800';

        (await Should.ThrowAsync<ArgumentException>(() => client.GetTemplateAsync(bad))).ParamName.ShouldBe("templateId");
        (await Should.ThrowAsync<ArgumentException>(() => client.ReplaceTemplateAsync(bad, TemplateXml))).ParamName.ShouldBe("templateId");
        (await Should.ThrowAsync<ArgumentException>(() => client.DeleteTemplateAsync(bad))).ParamName.ShouldBe("templateId");

        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenValidSurrogatePair_WhenGetEhr_ThenTheIdIsEscapedAsItsUtf8Bytes()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrJson);

        await Tenant(handler).GetEhrAsync("\U0001F600");

        handler.SingleRequest.Uri.ShouldBe("https://ehr.example.org/tenant/7/openehr/v1/ehr/%F0%9F%98%80");
    }

    [Fact]
    public async Task GivenValidSurrogatePair_WhenDeleteTemplate_ThenTheIdIsEscapedAsItsUtf8Bytes()
    {
        var handler = new FakeHttpMessageHandler().Respond(
            HttpStatusCode.OK,
            """{"template_id":"t","created_timestamp":"2024-01-15T10:30:00.000Z"}""");

        await Tenant(handler).DeleteTemplateAsync("\U0001F600");

        handler.SingleRequest.Uri.ShouldBe("https://ehr.example.org/tenant/7/admin/definition/template/adl1.4/%F0%9F%98%80");
    }

    private static OpenEhrClient Tenant(FakeHttpMessageHandler handler)
        => new(new HttpClient(handler), OpenEhrServiceAddress.ForTenant(new Uri("https://ehr.example.org"), 7));

    private static OpenEhrNewContribution NewContribution()
    {
        var audit = new OpenEhrUpdateAudit(new DvCodedText { Value = "creation", DefiningCode = Fixtures.Code("openehr", "249") }, new PartySelf());
        var complete = new DvCodedText { Value = "complete", DefiningCode = Fixtures.Code("openehr", "532") };
        return new OpenEhrNewContribution([new OpenEhrUpdateVersion(Fixtures.Composition(), complete, audit)], audit);
    }
}
