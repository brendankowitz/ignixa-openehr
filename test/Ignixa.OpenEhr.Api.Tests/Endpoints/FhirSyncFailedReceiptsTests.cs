// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Autofac;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// <c>GET /tenant/{tenantId}/admin/fhir-sync/failed-receipts?limit=&amp;after=</c> lists the tenant's FHIR source versions the
/// sync job gave up on, one keyset page at a time, behind the <c>OpenEhrAdmin</c> policy.
/// </summary>
public sealed class FhirSyncFailedReceiptsTests : IDisposable
{
    private const string Route = "/tenant/1/admin/fhir-sync/failed-receipts";
    private const string LastError = "The FHIR resource version could not be committed.";
    private const string BadLimit = "The limit must be from 1 to 1000.";
    private const string BadAfter = "The after parameter is not a FHIR resource version.";

    private readonly FhirConnect _fhirConnect = new();

    [Fact]
    public async Task GivenFailedReceipts_WhenAnAdminListsAPage_Then200WithThePageAndTheNextKeyAndNoStore()
    {
        await using OpenEhrFactory factory = MultiTenant();
        using HttpClient client = factory.CreateClient();
        await FailAsync(factory, ("Observation", "b", "1"), ("Observation", "a", "2"), ("Condition", "c", "1"));

        using HttpResponseMessage response = await GetAsync(client, $"{Route}?limit=2", Admin(1));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        response.Content.Headers.ContentType!.ToString().ShouldBe("application/json; charset=utf-8");
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        (await response.Content.ReadAsStringAsync()).ShouldBe(
            "{\"receipts\":["
            + "{\"resourceType\":\"Condition\",\"id\":\"c\",\"versionId\":\"1\",\"attempts\":1,\"lastError\":\"The FHIR resource version could not be committed.\"},"
            + "{\"resourceType\":\"Observation\",\"id\":\"a\",\"versionId\":\"2\",\"attempts\":1,\"lastError\":\"The FHIR resource version could not be committed.\"}"
            + "],\"next\":\"Observation/a/_history/2\"}");
    }

    [Fact]
    public async Task GivenTheNextKeyOfAPage_WhenListedAfterIt_ThenTheRestIsTheLastPage()
    {
        await using OpenEhrFactory factory = MultiTenant();
        using HttpClient client = factory.CreateClient();
        await FailAsync(factory, ("Observation", "b", "1"), ("Observation", "a", "2"), ("Condition", "c", "1"));

        using HttpResponseMessage response = await GetAsync(
            client, $"{Route}?limit=2&after={Uri.EscapeDataString("Observation/a/_history/2")}", Admin(1));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await response.Content.ReadAsStringAsync()).ShouldBe(
            "{\"receipts\":[{\"resourceType\":\"Observation\",\"id\":\"b\",\"versionId\":\"1\",\"attempts\":1,\"lastError\":\"The FHIR resource version could not be committed.\"}],\"next\":null}");
    }

    // Without limit a page holds up to 100 receipts; pending receipts and other tenants' receipts are not listed.
    [Fact]
    public async Task GivenNoLimit_WhenListed_ThenUpTo100FailedReceiptsOfTheTenantAreListed()
    {
        await using OpenEhrFactory factory = MultiTenant();
        using HttpClient client = factory.CreateClient();
        await FailAsync(factory, [.. Enumerable.Range(0, 101).Select(i => ("Observation", $"o{i:D3}", "1"))]);
        IIngestionStore store = factory.Services.GetRequiredService<IIngestionStore>();
        await store.RecordFailureAsync(new TenantId(1), Key("Observation", "pending", "1"), LastError, maxAttempts: 2, CancellationToken.None);

        using HttpResponseMessage response = await GetAsync(client, Route, Admin(1));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using System.Text.Json.JsonDocument page = await response.ReadJsonAsync();
        page.RootElement.GetProperty("receipts").GetArrayLength().ShouldBe(100);
        page.RootElement.GetProperty("next").GetString().ShouldBe("Observation/o099/_history/1");
    }

    [Theory]
    [InlineData("1")]
    [InlineData("1000")]
    [InlineData("0050")]
    public async Task GivenALimitFrom1To1000_WhenListed_Then200(string limit)
    {
        await using OpenEhrFactory factory = MultiTenant();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await GetAsync(client, $"{Route}?limit={limit}", Admin(1));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).ShouldBe("{\"receipts\":[],\"next\":null}");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1001")]
    [InlineData("99999999999")]
    [InlineData("-1")]
    [InlineData("%2B5")]
    [InlineData("%205")]
    [InlineData("5%00")]
    [InlineData("1.0")]
    [InlineData("1e2")]
    [InlineData("abc")]
    [InlineData("")]
    public async Task GivenALimitThatIsNotFrom1To1000_WhenListed_Then400WithTheApplicationsText(string limit)
    {
        await using OpenEhrFactory factory = MultiTenant();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await GetAsync(client, $"{Route}?limit={limit}", Admin(1));

        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe("The request is not valid.");
        errors.ShouldBe([BadLimit]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Zq7Secret")]
    [InlineData("Observation/bp")]
    [InlineData("Observation/bp/_history")]
    [InlineData("Observation/bp/_history/")]
    [InlineData("Observation/bp/_history/1/x")]
    [InlineData("Observation/bp/history/1")]
    [InlineData("/Observation/bp/_history/1")]
    [InlineData("observation/bp/_history/1")]
    [InlineData("Obs3rvation/bp/_history/1")]
    [InlineData("Observation/b%20p/_history/1")]
    [InlineData("Observation/b_p/_history/1")]
    [InlineData("Observation/bp/_history/1%0A")]
    [InlineData("Observation//_history/1")]
    [InlineData("Observation/Zq7Secret-0123456789012345678901234567890123456789012345678901234/_history/1")]
    [InlineData("https%3A%2F%2Ffhir.example.org%2Fr4%2FObservation%2Fbp%2F_history%2F1")]
    public async Task GivenAnAfterThatIsNotAResourceVersion_WhenListed_Then400WithoutEchoingIt(string after)
    {
        await using OpenEhrFactory factory = MultiTenant();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await GetAsync(client, $"{Route}?after={after}", Admin(1));

        string body = await response.Content.ReadAsStringAsync();
        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe("The request is not valid.");
        errors.ShouldBe([BadAfter]);
        body.ShouldNotContain("Zq7Secret");
    }

    [Theory]
    [InlineData("limit=1&limit=2", "The limit parameter must be given at most once.")]
    [InlineData("limit=1&LIMIT=1", "The limit parameter must be given at most once.")]
    [InlineData("after=Observation%2Fa%2F_history%2F1&after=Observation%2Fb%2F_history%2F1", "The after parameter must be given at most once.")]
    public async Task GivenARepeatedParameter_WhenListed_Then400(string query, string expected)
    {
        await using OpenEhrFactory factory = MultiTenant();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await GetAsync(client, $"{Route}?{query}", Admin(1));

        (_, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        errors.ShouldBe([expected]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("reader")]
    public async Task GivenACallerOfTheRouteTenantWithoutTheAdminRole_WhenListed_Then403AndNoStore(string? roles)
    {
        await using OpenEhrFactory factory = MultiTenant();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await GetAsync(client, Route, Bearer("1", roles));

        (await response.ShouldBeOpenEhrErrorAsync(403)).ShouldBe("You are not authorized to access this resource.");
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenAnAdminOfAnotherTenant_WhenListed_Then403()
    {
        await using OpenEhrFactory factory = MultiTenant();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await GetAsync(client, Route, Admin(2));

        await response.ShouldBeOpenEhrErrorAsync(403);
    }

    [Fact]
    public async Task GivenNoToken_WhenListed_Then401()
    {
        await using OpenEhrFactory factory = MultiTenant();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await GetAsync(client, Route);

        await response.ShouldBeOpenEhrErrorAsync(401);
    }

    [Fact]
    public async Task GivenLocalDemoInDevelopment_WhenListed_Then200()
    {
        await using OpenEhrFactory factory = _fhirConnect.Configure(OpenEhrFactory.LocalDemo(), 1);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await GetAsync(client, Route);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task GivenATenantWithoutFhirIntegration_WhenListed_Then501()
    {
        await using OpenEhrFactory factory = MultiTenant();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await GetAsync(
            client, "/tenant/2/admin/fhir-sync/failed-receipts?after=Observation%2Fa%2F_history%2F1", Admin(2));

        (await response.ShouldBeOpenEhrErrorAsync(501)).ShouldBe("FHIR Connect is not configured for this tenant.");
    }

    // An ingestion store without the receipt query port (IIngestionReceiptQuery), answered before the limit is checked.
    [Fact]
    public async Task GivenAStoreWithoutTheReceiptQuery_WhenListed_Then501()
    {
        await using OpenEhrFactory factory = MultiTenant()
            .WithContainer(builder => builder.RegisterInstance(Substitute.For<IIngestionStore>()).As<IIngestionStore>());
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await GetAsync(client, $"{Route}?limit=abc", Admin(1));

        (await response.ShouldBeOpenEhrErrorAsync(501)).ShouldBe("This server's storage cannot list FHIR ingestion receipts.");
    }

    [Theory]
    [InlineData("/tenant/0/admin/fhir-sync/failed-receipts")]
    [InlineData("/admin/fhir-sync/failed-receipts")]
    [InlineData("/openehr/v1/admin/fhir-sync/failed-receipts")]
    public async Task GivenARouteThatIsNotTenantQualified_WhenListed_Then404(string uri)
    {
        await using OpenEhrFactory factory = _fhirConnect.Configure(OpenEhrFactory.LocalDemo(), 1);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await GetAsync(client, uri);

        await response.ShouldBeOpenEhrErrorAsync(404);
    }

    public void Dispose() => _fhirConnect.Dispose();

    private static SourceVersionKey Key(string type, string id, string version) =>
        new(new SourceResourceKey(FhirConnect.SourceBaseUrl, type, id), version);

    // MaxAttempts 1: the first failure makes the receipt Failed.
    private static async Task FailAsync(OpenEhrFactory factory, params (string Type, string Id, string Version)[] versions)
    {
        IIngestionStore store = factory.Services.GetRequiredService<IIngestionStore>();
        foreach ((string type, string id, string version) in versions)
        {
            await store.RecordFailureAsync(new TenantId(1), Key(type, id, version), LastError, maxAttempts: 1, CancellationToken.None);
        }
    }

    private static (string Name, string Value) Admin(int tenant) => Bearer(tenant.ToString(System.Globalization.CultureInfo.InvariantCulture), "openehr.admin");

    private static (string Name, string Value) Bearer(string tenants, string? roles)
    {
        System.Security.Claims.Claim[] claims = roles is null
            ? [TestTokens.Claim("tenant_id", tenants)]
            : [TestTokens.Claim("tenant_id", tenants), TestTokens.Claim("roles", roles)];

        return ("Authorization", $"Bearer {TestTokens.Valid(claims)}");
    }

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string uri, params (string Name, string Value)[] headers)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        foreach ((string name, string value) in headers)
        {
            request.Headers.TryAddWithoutValidation(name, value).ShouldBeTrue();
        }

        return await client.SendAsync(request);
    }

    private OpenEhrFactory MultiTenant() => _fhirConnect.Configure(OpenEhrFactory.MultiTenantJwt(), 1);
}
