// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.OpenEhrRequests;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>The EHR endpoints are tenant-scoped: authenticated, tenant-authorized and isolated by tenant.</summary>
public sealed class EhrTenancyTests
{
    private const string TenantOne = "/tenant/1/openehr/v1";
    private const string TenantTwo = "/tenant/2/openehr/v1";
    private static readonly string BothTenants = TestTokens.Valid(TestTokens.Claim("tenant_id", "1 2"));

    [Fact]
    public async Task GivenATokenForTenantsOneAndTwo_WhenEachEhrEndpointIsCalledOnTenantTwo_ThenMedinoReceivesTenantTwo()
    {
        // F58: the tenant every request carries is the authorised route tenant, never the first or another claimed one.
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = OpenEhrFactory.MultiTenantJwt().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();
        (string, string) token = Bearer(BothTenants);
        List<HttpStatusCode> statuses = [];

        await client.UploadEvaluationTemplateAsync(TenantTwo, BothTenants);
        string ehrId = await client.CreateEhrAsync(TenantTwo, token);
        statuses.Add(await StatusAsync(client, HttpMethod.Put, $"{TenantTwo}/ehr/{Guid.NewGuid():D}", null, token));
        statuses.Add(await StatusAsync(client, HttpMethod.Get, $"{TenantTwo}/ehr/{ehrId}", null, token));
        statuses.Add(await StatusAsync(client, HttpMethod.Get, $"{TenantTwo}/ehr?subject_id=ins01&subject_namespace=examples", null, token));
        using HttpResponseMessage status = await client.SendJsonAsync(HttpMethod.Get, $"{TenantTwo}/ehr/{ehrId}/ehr_status", null, token);
        string statusUid = status.ETagUid();
        statuses.Add(await StatusAsync(client, HttpMethod.Get, $"{TenantTwo}/ehr/{ehrId}/ehr_status/{statusUid}", null, token));
        statuses.Add(await StatusAsync(client, HttpMethod.Put, $"{TenantTwo}/ehr/{ehrId}/ehr_status", EhrStatuses.Anonymous(), token, Header("If-Match", $"\"{statusUid}\"")));
        statuses.Add(await StatusAsync(client, HttpMethod.Get, $"{TenantTwo}/ehr/{ehrId}/versioned_ehr_status", null, token));
        statuses.Add(await StatusAsync(client, HttpMethod.Get, $"{TenantTwo}/ehr/{ehrId}/versioned_ehr_status/revision_history", null, token));
        statuses.Add(await StatusAsync(client, HttpMethod.Get, $"{TenantTwo}/ehr/{ehrId}/versioned_ehr_status/version", null, token));
        statuses.Add(await StatusAsync(client, HttpMethod.Get, $"{TenantTwo}/ehr/{ehrId}/versioned_ehr_status/version/{statusUid}", null, token));
        string first = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation, TenantTwo, token);
        string objectUid = ObjectIdOf(first);
        statuses.Add(await StatusAsync(client, HttpMethod.Get, $"{TenantTwo}/ehr/{ehrId}/composition/{first}", null, token));
        using HttpResponseMessage update = await client.SendJsonAsync(
            HttpMethod.Put, $"{TenantTwo}/ehr/{ehrId}/composition/{objectUid}", Compositions.EvaluationRevised, token, Header("If-Match", $"\"{first}\""));
        statuses.Add(await StatusAsync(client, HttpMethod.Delete, $"{TenantTwo}/ehr/{ehrId}/composition/{update.ETagUid()}", null, token));
        statuses.Add(await StatusAsync(client, HttpMethod.Get, $"{TenantTwo}/ehr/{ehrId}/versioned_composition/{objectUid}", null, token));
        statuses.Add(await StatusAsync(client, HttpMethod.Get, $"{TenantTwo}/ehr/{ehrId}/versioned_composition/{objectUid}/revision_history", null, token));
        statuses.Add(await StatusAsync(client, HttpMethod.Get, $"{TenantTwo}/ehr/{ehrId}/versioned_composition/{objectUid}/version", null, token));
        statuses.Add(await StatusAsync(client, HttpMethod.Get, $"{TenantTwo}/ehr/{ehrId}/versioned_composition/{objectUid}/version/{first}", null, token));
        using HttpResponseMessage contribution = await client.SendJsonAsync(
            HttpMethod.Post, $"{TenantTwo}/ehr/{ehrId}/contribution", Contributions.Body([Contributions.Create(Compositions.Evaluation)]), token);
        statuses.Add(contribution.StatusCode);
        statuses.Add(await StatusAsync(client, HttpMethod.Get, $"{TenantTwo}/ehr/{ehrId}/contribution/{contribution.ETagUid()}", null, token));

        statuses.ShouldBe(
        [
            HttpStatusCode.Created, HttpStatusCode.OK, HttpStatusCode.NotFound, HttpStatusCode.OK, HttpStatusCode.NoContent,
            HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.NoContent,
            HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.Created, HttpStatusCode.OK,
        ]);
        update.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        object[] sent = [.. requests];
        sent.Select(request => request.GetType()).ShouldBe(
        [
            typeof(UploadTemplateCommand),
            typeof(CreateEhrCommand),
            typeof(CreateEhrWithIdCommand),
            typeof(GetEhrQuery),
            typeof(GetEhrBySubjectQuery),
            typeof(GetEhrStatusQuery),
            typeof(GetEhrStatusQuery),
            typeof(UpdateEhrStatusCommand),
            typeof(GetVersionedObjectQuery),
            typeof(GetRevisionHistoryQuery),
            typeof(GetVersionQuery),
            typeof(GetVersionQuery),
            typeof(CreateCompositionCommand),
            typeof(GetCompositionQuery),
            typeof(UpdateCompositionCommand),
            typeof(DeleteCompositionCommand),
            typeof(GetVersionedObjectQuery),
            typeof(GetRevisionHistoryQuery),
            typeof(GetVersionQuery),
            typeof(GetVersionQuery),
            typeof(CommitContributionCommand),
            typeof(GetContributionQuery),
        ]);
        sent.Select(TenantOf).ShouldAllBe(tenant => tenant == new TenantId(2));
    }

    [Fact]
    public async Task GivenAnEhrWithACompositionInTenantOne_WhenAddressedInTenantTwo_ThenNothingIsFound()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.MultiTenantJwt();
        using HttpClient client = factory.CreateClient();
        (string, string) token = Bearer(BothTenants);
        await client.UploadEvaluationTemplateAsync(TenantOne, BothTenants);
        await client.UploadEvaluationTemplateAsync(TenantTwo, BothTenants);
        using HttpResponseMessage created = await client.SendJsonAsync(HttpMethod.Post, $"{TenantOne}/ehr", EhrStatuses.WithSubject("ins01"), token);
        string ehrId = created.ETagUid();
        using HttpResponseMessage status = await client.SendJsonAsync(HttpMethod.Get, $"{TenantOne}/ehr/{ehrId}/ehr_status", null, token);
        string statusUid = status.ETagUid();
        string first = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation, TenantOne, token);
        string objectUid = ObjectIdOf(first);
        using HttpResponseMessage contribution = await client.SendJsonAsync(
            HttpMethod.Post, $"{TenantOne}/ehr/{ehrId}/contribution", Contributions.Body([Contributions.Create(Compositions.EvaluationRevised)]), token);
        string contributionUid = contribution.ETagUid();

        // Writes in tenant 2 first, so the reads in tenant 1 below also show that they changed nothing there.
        using HttpResponseMessage compose = await client.SendJsonAsync(HttpMethod.Post, $"{TenantTwo}/ehr/{ehrId}/composition", Compositions.Evaluation, token);
        using HttpResponseMessage updateStatus = await client.SendJsonAsync(
            HttpMethod.Put, $"{TenantTwo}/ehr/{ehrId}/ehr_status", EhrStatuses.Anonymous(), token, Header("If-Match", $"\"{statusUid}\""));
        using HttpResponseMessage updateComposition = await client.SendJsonAsync(
            HttpMethod.Put, $"{TenantTwo}/ehr/{ehrId}/composition/{objectUid}", Compositions.EvaluationRevised, token, Header("If-Match", $"\"{first}\""));
        using HttpResponseMessage delete = await client.SendJsonAsync(HttpMethod.Delete, $"{TenantTwo}/ehr/{ehrId}/composition/{first}", null, token);
        using HttpResponseMessage contribute = await client.SendJsonAsync(
            HttpMethod.Post, $"{TenantTwo}/ehr/{ehrId}/contribution", Contributions.Body([Contributions.Delete(first)]), token);
        foreach (HttpResponseMessage write in new[] { compose, updateStatus, updateComposition, delete, contribute })
        {
            (await write.ShouldBeOpenEhrErrorAsync(404)).ShouldBe(OpenEhrProblemResults.EhrNotFoundMessage);
            write.Headers.ETag.ShouldBeNull();
        }

        string[] reads =
        [
            $"ehr/{ehrId}",
            $"ehr/{ehrId}/ehr_status",
            $"ehr/{ehrId}/ehr_status/{statusUid}",
            $"ehr/{ehrId}/versioned_ehr_status",
            $"ehr/{ehrId}/versioned_ehr_status/revision_history",
            $"ehr/{ehrId}/versioned_ehr_status/version",
            $"ehr/{ehrId}/versioned_ehr_status/version/{statusUid}",
            $"ehr/{ehrId}/composition/{first}",
            $"ehr/{ehrId}/composition/{objectUid}",
            $"ehr/{ehrId}/versioned_composition/{objectUid}",
            $"ehr/{ehrId}/versioned_composition/{objectUid}/revision_history",
            $"ehr/{ehrId}/versioned_composition/{objectUid}/version",
            $"ehr/{ehrId}/versioned_composition/{objectUid}/version/{first}",
            $"ehr/{ehrId}/contribution/{contributionUid}",
        ];
        foreach (string read in reads)
        {
            using HttpResponseMessage inTwo = await client.SendJsonAsync(HttpMethod.Get, $"{TenantTwo}/{read}", null, token);
            using HttpResponseMessage inOne = await client.SendJsonAsync(HttpMethod.Get, $"{TenantOne}/{read}", null, token);

            (await inTwo.ShouldBeOpenEhrErrorAsync(404)).ShouldBe(OpenEhrProblemResults.EhrNotFoundMessage, read);
            inOne.StatusCode.ShouldBe(HttpStatusCode.OK, read);
        }

        using HttpResponseMessage latestStatus = await client.SendJsonAsync(HttpMethod.Get, $"{TenantOne}/ehr/{ehrId}/ehr_status", null, token);
        using HttpResponseMessage latestComposition = await client.SendJsonAsync(HttpMethod.Get, $"{TenantOne}/ehr/{ehrId}/composition/{objectUid}", null, token);
        latestStatus.ETagUid().ShouldBe(statusUid);
        latestComposition.ETagUid().ShouldBe(first);

        using HttpResponseMessage bySubjectInOne = await client.SendJsonAsync(HttpMethod.Get, $"{TenantOne}/ehr?subject_id=ins01&subject_namespace=examples", null, token);
        using HttpResponseMessage bySubjectInTwo = await client.SendJsonAsync(HttpMethod.Get, $"{TenantTwo}/ehr?subject_id=ins01&subject_namespace=examples", null, token);
        bySubjectInOne.StatusCode.ShouldBe(HttpStatusCode.OK);
        using JsonDocument found = await bySubjectInOne.ReadJsonAsync();
        found.RootElement.GetProperty("ehr_id").GetProperty("value").GetString().ShouldBe(ehrId);
        (await bySubjectInTwo.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("No EHR has the given subject.");
    }

    [Theory]
    [InlineData("")]
    [InlineData("/revision_history")]
    [InlineData("/version")]
    [InlineData("/version/8849182c-82ad-4088-a07f-48ead4180515::ignixa-openehr::1")]
    public async Task GivenAnEhrInTenantOne_WhenAMalformedVersionedObjectUidIsReadInTenantTwo_ThenTheEhrIsNotFound(string suffix)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.MultiTenantJwt();
        using HttpClient client = factory.CreateClient();
        (string, string) token = Bearer(BothTenants);
        string ehrId = await client.CreateEhrAsync(TenantOne, token);
        string read = $"ehr/{ehrId}/versioned_composition/Zq7Secret{suffix}";

        using HttpResponseMessage inTwo = await client.SendJsonAsync(HttpMethod.Get, $"{TenantTwo}/{read}", null, token);
        using HttpResponseMessage inOne = await client.SendJsonAsync(HttpMethod.Get, $"{TenantOne}/{read}", null, token);

        (await inTwo.ShouldBeOpenEhrErrorAsync(404)).ShouldBe(OpenEhrProblemResults.EhrNotFoundMessage);
        (await inOne.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR has no composition with this uid.");
    }

    [Theory]
    [InlineData("POST", "ehr")]
    [InlineData("GET", "ehr/7d44b88c-4199-4bad-97dc-d78268e01398/ehr_status")]
    [InlineData("DELETE", "ehr/7d44b88c-4199-4bad-97dc-d78268e01398/composition/8849182c-82ad-4088-a07f-48ead4180515::ignixa-openehr::1")]
    [InlineData("POST", "ehr/7d44b88c-4199-4bad-97dc-d78268e01398/contribution")]
    [InlineData("GET", "ehr/7d44b88c-4199-4bad-97dc-d78268e01398/contribution/0826851c-c4c2-4d61-92b9-410fb8275ff0")]
    public async Task GivenNoTokenOrATokenForAnotherTenant_WhenAnEhrEndpointIsCalled_Then401Or403AndNothingIsSent(string method, string path)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = OpenEhrFactory.MultiTenantJwt().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage anonymous = await client.SendJsonAsync(new HttpMethod(method), $"{TenantTwo}/{path}");
        using HttpResponseMessage otherTenant = await client.SendJsonAsync(
            new HttpMethod(method), $"{TenantTwo}/{path}", null, Bearer(TestTokens.Valid(TestTokens.Claim("tenant_id", "1"))));

        await anonymous.ShouldBeOpenEhrErrorAsync(401);
        await otherTenant.ShouldBeOpenEhrErrorAsync(403);
        requests.ShouldBeEmpty();
    }

    private static async Task<HttpStatusCode> StatusAsync(
        HttpClient client,
        HttpMethod method,
        string uri,
        string? json,
        params (string Name, string Value)[] headers)
    {
        using HttpResponseMessage response = await client.SendJsonAsync(method, uri, json, headers);

        return response.StatusCode;
    }

    // Every EHR API command and query carries the tenant as TenantId (C-API@1).
    private static TenantId TenantOf(object request) =>
        (TenantId)(request.GetType().GetProperty(nameof(TenantId))?.GetValue(request)
            ?? throw new InvalidOperationException($"{request.GetType().Name} has no TenantId."));
}
