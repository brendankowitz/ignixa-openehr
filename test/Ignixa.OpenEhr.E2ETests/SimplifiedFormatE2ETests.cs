// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>The simplified formats against the stack: a FLAT round trip of a committed composition, and the template's example.</summary>
[Trait("Category", "E2E")]
public sealed class SimplifiedFormatE2ETests
{
    private const string Flat = "application/openehr.wt.flat+json";
    private const string OpenEhrBase = "tenant/1/openehr/v1/";

    [E2EFact]
    public async Task GivenCommittedComposition_WhenReadAsFlatAndCommittedBackAsFlat_ThenTheCopyPreservesFlatFieldsAndCanonicalComposerName()
    {
        const string composerName = "E2E FLAT round-trip composer";
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();
        string ehrId = await E2EStack.CreateEhrAsync();
        Composition composition = E2EData.NewComposition();
        composition.Composer.ShouldBeOfType<PartyIdentified>().Name = composerName;
        string originalUid = await E2EStack.CreateCompositionAsync(ehrId, composition);

        JsonObject original = await GetFlatAsync(ehrId, originalUid, timeout.Token);
        // The copy gets a new composition UID; nested UIDs are still part of the round trip.
        string rootUidKey = E2EData.TemplateId + "/_uid";
        original.Remove(rootUidKey).ShouldBeTrue();
        string copyUid = await PostFlatAsync(ehrId, original, timeout.Token);
        JsonObject copy = await GetFlatAsync(ehrId, copyUid, timeout.Token);
        OpenEhrResponse<Composition?> canonical = await E2EStack.Client(E2EStack.TenantOne)
            .GetCompositionAsync(ehrId, copyUid, cancellationToken: timeout.Token);

        copyUid.ShouldNotBe(originalUid);
        copy.Remove(rootUidKey).ShouldBeTrue();
        Entries(copy).ShouldBe(Entries(original));
        canonical.StatusCode.ShouldBe(HttpStatusCode.OK);
        canonical.Value.ShouldNotBeNull().Composer.ShouldBeOfType<PartyIdentified>().Name.ShouldBe(composerName);
    }

    [E2EFact]
    public async Task GivenUploadedTemplate_WhenGetFlatExample_ThenIsAFlatDocumentThatCommits()
    {
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();
        await E2EStack.EnsureTemplateAsync();
        string ehrId = await E2EStack.CreateEhrAsync();

        using HttpRequestMessage request = new(HttpMethod.Get, ExampleUri());
        request.Headers.Accept.ParseAdd(Flat);
        using HttpResponseMessage example = await E2EStack.Http.SendAsync(request, timeout.Token);
        string body = await example.Content.ReadAsStringAsync(timeout.Token);

        example.StatusCode.ShouldBe(HttpStatusCode.OK, body);
        example.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe(Flat);
        example.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        JsonObject flat = JsonNode.Parse(body).ShouldBeOfType<JsonObject>();
        flat.Count.ShouldBeGreaterThan(0);
        (await PostFlatAsync(ehrId, flat, timeout.Token)).ShouldNotBeNullOrWhiteSpace();
    }

    [E2EFact]
    public async Task GivenUploadedTemplate_WhenGetCanonicalExample_ThenIsACompositionOfTheTemplatesArchetype()
    {
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();
        await E2EStack.EnsureTemplateAsync();

        using HttpResponseMessage example = await E2EStack.Http.GetAsync(ExampleUri(), timeout.Token);
        string body = await example.Content.ReadAsStringAsync(timeout.Token);

        example.StatusCode.ShouldBe(HttpStatusCode.OK, body);
        example.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/json");
        JsonNode composition = JsonNode.Parse(body).ShouldNotBeNull();
        composition["_type"].ShouldNotBeNull().GetValue<string>().ShouldBe("COMPOSITION");
        composition["archetype_node_id"].ShouldNotBeNull().GetValue<string>().ShouldBe(E2EData.CompositionArchetypeId);
    }

    private static Uri ExampleUri()
        => E2EStack.RawUri(OpenEhrBase + "definition/template/adl1.4/" + Uri.EscapeDataString(E2EData.TemplateId) + "/example");

    private static async Task<JsonObject> GetFlatAsync(string ehrId, string versionUid, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, E2EStack.RawUri(OpenEhrBase + "ehr/" + ehrId + "/composition/" + Uri.EscapeDataString(versionUid)));
        request.Headers.Accept.ParseAdd(Flat);
        using HttpResponseMessage response = await E2EStack.Http.SendAsync(request, cancellationToken);
        string body = await response.Content.ReadAsStringAsync(cancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, body);
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe(Flat);
        return JsonNode.Parse(body).ShouldBeOfType<JsonObject>();
    }

    // Commits a FLAT composition with this run's template and returns the new version uid (the 201's ETag).
    private static async Task<string> PostFlatAsync(string ehrId, JsonObject flat, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, E2EStack.RawUri(OpenEhrBase + "ehr/" + ehrId + "/composition"))
        {
            Content = new StringContent(flat.ToJsonString(), Encoding.UTF8, Flat),
        };
        request.Headers.Add("openehr-template-id", E2EData.TemplateId);
        using HttpResponseMessage response = await E2EStack.Http.SendAsync(request, cancellationToken);
        string body = await response.Content.ReadAsStringAsync(cancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, body);
        EntityTagHeaderValue etag = response.Headers.ETag.ShouldNotBeNull();
        return etag.Tag.Trim('"');
    }

    // The FLAT entries as path=value text in path order.
    private static List<string> Entries(JsonObject flat)
        => [.. flat.OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .Select(entry => entry.Key + "=" + entry.Value?.ToJsonString())];
}
