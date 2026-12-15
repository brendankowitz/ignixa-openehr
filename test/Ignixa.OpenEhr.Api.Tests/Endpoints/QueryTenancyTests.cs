// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Net;
using Ignixa.OpenEhr.Application.Queries;
using Ignixa.OpenEhr.Domain;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.OpenEhrRequests;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>The AQL endpoints are tenant-scoped: authenticated, tenant-authorized and isolated by tenant.</summary>
public sealed class QueryTenancyTests
{
    private const string TenantOne = "/tenant/1/openehr/v1";
    private const string TenantTwo = "/tenant/2/openehr/v1";
    private const string Query = "SELECT e/ehr_id/value FROM EHR e";
    private static readonly string BothTenants = TestTokens.Valid(TestTokens.Claim("tenant_id", "1 2"));
    private static readonly string Get = $"query/aql?q={Uri.EscapeDataString(Query)}";

    public static TheoryData<string, string?> Requests => new()
    {
        { "GET", null },
        { "POST", $$"""{"q":"{{Query}}"}""" },
    };

    [Fact]
    public async Task GivenATokenForTenantsOneAndTwo_WhenEachQueryEndpointIsCalledOnTenantTwo_ThenMedinoAndTheExecutorReceiveTenantTwo()
    {
        // F58: the tenant every request carries is the authorised route tenant, never the first or another claimed one.
        ConcurrentQueue<object> requests = new();
        FakeAqlExecutor executor = FakeAqlExecutor.Rows();
        await using OpenEhrFactory factory = Enabled()
            .WithContainer(builder => RecordingMediator.Register(builder, requests))
            .WithContainer(executor.Register);
        using HttpClient client = factory.CreateClient();

        foreach ((string method, string? body) in Requests.Select(row => ((string)row[0], (string?)row[1])))
        {
            using HttpResponseMessage response = await client.SendJsonAsync(new HttpMethod(method), $"{TenantTwo}/{Get}", body, Bearer(BothTenants));
            response.StatusCode.ShouldBe(HttpStatusCode.OK, method);
        }

        requests.ShouldAllBe(request => request is ExecuteAqlQuery && ((ExecuteAqlQuery)request).TenantId == new TenantId(2));
        requests.Count.ShouldBe(Requests.Count);
        executor.Calls.Select(call => call.TenantId).ShouldAllBe(tenant => tenant == new TenantId(2));
    }

    [Fact]
    public async Task GivenAnEhrInTenantOne_WhenQueriedWithItsIdInTenantTwo_ThenNotFoundThereAndExecutedInTenantOne()
    {
        FakeAqlExecutor executor = FakeAqlExecutor.Rows();
        await using OpenEhrFactory factory = Enabled().WithContainer(executor.Register);
        using HttpClient client = factory.CreateClient();
        (string, string) token = Bearer(BothTenants);
        string ehrId = await client.CreateEhrAsync(TenantOne, token);

        using HttpResponseMessage inTwo = await client.SendJsonAsync(HttpMethod.Get, $"{TenantTwo}/{Get}&ehr_id={ehrId}", null, token);
        using HttpResponseMessage inOne = await client.SendJsonAsync(HttpMethod.Get, $"{TenantOne}/{Get}&ehr_id={ehrId}", null, token);
        using HttpResponseMessage postInTwo = await client.SendJsonAsync(
            HttpMethod.Post, $"{TenantTwo}/query/aql", $$"""{"q":"{{Query}}"}""", token, Header("openehr-ehr-id", ehrId));

        (await inTwo.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR was not found.");
        (await postInTwo.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR was not found.");
        inOne.StatusCode.ShouldBe(HttpStatusCode.OK);
        executor.Calls.ShouldHaveSingleItem().TenantId.ShouldBe(new TenantId(1));
    }

    [Theory]
    [MemberData(nameof(Requests))]
    public async Task GivenNoTokenOrATokenForAnotherTenant_WhenAQueryEndpointIsCalled_Then401Or403AndNothingIsSent(string method, string? body)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Enabled().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage anonymous = await client.SendJsonAsync(new HttpMethod(method), $"{TenantTwo}/{Get}", body);
        using HttpResponseMessage otherTenant = await client.SendJsonAsync(
            new HttpMethod(method), $"{TenantTwo}/{Get}", body, Bearer(TestTokens.Valid(TestTokens.Claim("tenant_id", "1"))));

        await anonymous.ShouldBeOpenEhrErrorAsync(401);
        await otherTenant.ShouldBeOpenEhrErrorAsync(403);
        anonymous.Headers.GetValues("Cache-Control").ShouldBe(["no-store"]);
        otherTenant.Headers.GetValues("Cache-Control").ShouldBe(["no-store"]);
        requests.ShouldBeEmpty();
    }

    private static OpenEhrFactory Enabled() => OpenEhrFactory.MultiTenantJwt().WithSetting("OpenEhr:Api:Aql:Enabled", "true");
}
