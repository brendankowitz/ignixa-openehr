// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Domain;
using Microsoft.Extensions.DependencyInjection;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.FhirConnect;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// <c>POST /tenant/{tenantId}/admin/fhir-connect/$reload</c> sends <see cref="BootstrapFhirConnectCommand"/> for the route's
/// tenant behind the <c>OpenEhrAdmin</c> policy: the tenant claim of the route's tenant and the admin role (JwtBearer), or
/// LocalDemo in Development.
/// </summary>
public sealed class FhirConnectReloadTests : IDisposable
{
    private const string Counts =
        "{\"engineRegistered\":true,\"templatesProvisioned\":0,\"templatesUnchanged\":1,\"mappingDocumentsLoaded\":3,\"mappableTemplates\":1,\"warnings\":0}";

    private readonly FhirConnect _fhirConnect = new();

    [Fact]
    public async Task GivenAnAdminOfTheRouteTenant_WhenReloaded_Then200WithTheCountsAndNoStore()
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = MultiTenant().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await ReloadAsync(client, 1, Bearer(tenants: "1", roles: "openehr.admin"));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        response.Content.Headers.ContentType!.ToString().ShouldBe("application/json; charset=utf-8");
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        (await response.Content.ReadAsStringAsync()).ShouldBe(Counts);
        Sent(requests).ShouldBeEmpty();
        requests.Count(request => request is BootstrapFhirConnectCommand { TenantId.Value: 1 }).ShouldBe(2);
    }

    [Theory]
    [InlineData("reader openehr.admin")]
    [InlineData("openehr.admin writer")]
    public async Task GivenTheAdminRoleAmongSpaceSeparatedRoles_WhenReloaded_Then200(string roles)
    {
        await using OpenEhrFactory factory = MultiTenant();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await ReloadAsync(client, 1, Bearer(tenants: "1", roles: roles));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("reader")]
    [InlineData("OPENEHR.ADMIN")]
    public async Task GivenACallerOfTheRouteTenantWithoutTheAdminRole_WhenReloaded_Then403AndNothingIsSent(string? roles)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = MultiTenant().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();
        int atStartup = requests.Count;

        using HttpResponseMessage response = await ReloadAsync(client, 1, Bearer(tenants: "1", roles: roles));

        (await response.ShouldBeOpenEhrErrorAsync(403)).ShouldBe("You are not authorized to access this resource.");
        requests.Count.ShouldBe(atStartup);
    }

    [Fact]
    public async Task GivenAnAdminOfAnotherTenant_WhenReloaded_Then403()
    {
        await using OpenEhrFactory factory = MultiTenant();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await ReloadAsync(client, 1, Bearer(tenants: "2", roles: "openehr.admin"));

        await response.ShouldBeOpenEhrErrorAsync(403);
    }

    // In single-tenant mode the tenant check passes without a tenant claim, so the admin role alone decides.
    [Fact]
    public async Task GivenSingleTenantJwtWithoutTheAdminRole_WhenReloaded_Then403()
    {
        await using OpenEhrFactory factory = _fhirConnect.Configure(OpenEhrFactory.SingleTenantJwt(), 1);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await ReloadAsync(
            client, 1, ("Authorization", $"Bearer {TestTokens.Valid(TestTokens.Claim("roles", "reader"))}"));

        (await response.ShouldBeOpenEhrErrorAsync(403)).ShouldBe("You are not authorized to access this resource.");
    }

    [Fact]
    public async Task GivenSingleTenantJwtWithTheAdminRole_WhenReloaded_Then200()
    {
        await using OpenEhrFactory factory = _fhirConnect.Configure(OpenEhrFactory.SingleTenantJwt(), 1);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await ReloadAsync(
            client, 1, ("Authorization", $"Bearer {TestTokens.Valid(TestTokens.Claim("roles", "openehr.admin"))}"));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await response.Content.ReadAsStringAsync()).ShouldBe(Counts);
    }

    [Fact]
    public async Task GivenNoToken_WhenReloaded_Then401()
    {
        await using OpenEhrFactory factory = MultiTenant();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await ReloadAsync(client, 1);

        await response.ShouldBeOpenEhrErrorAsync(401);
    }

    [Fact]
    public async Task GivenConfiguredAdminRoleSettings_WhenReloaded_ThenTheConfiguredClaimAndRoleAreRequired()
    {
        await using OpenEhrFactory factory = MultiTenant()
            .WithSetting("OpenEhr:Authentication:AdminRoleClaim", "groups")
            .WithSetting("OpenEhr:Authentication:AdminRole", "ehr-operators");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage withDefault = await ReloadAsync(client, 1, Bearer(tenants: "1", roles: "openehr.admin"));
        using HttpResponseMessage withConfigured = await ReloadAsync(
            client, 1, ("Authorization", $"Bearer {TestTokens.Valid(TestTokens.Claim("tenant_id", "1"), TestTokens.Claim("groups", "ehr-operators"))}"));

        withDefault.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        withConfigured.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    // Outside Development the policy is met only with the role: LocalDemo cannot start there, and a JwtBearer caller with
    // the tenant claim but no admin role is refused.
    [Fact]
    public async Task GivenProductionWithJwtBearer_WhenACallerWithTheTenantClaimButNoAdminRoleReloads_Then403()
    {
        await using OpenEhrFactory factory = MultiTenant().WithEnvironment("Production");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage withoutRole = await ReloadAsync(client, 1, Bearer(tenants: "1", roles: null));
        using HttpResponseMessage withRole = await ReloadAsync(client, 1, Bearer(tenants: "1", roles: "openehr.admin"));

        await withoutRole.ShouldBeOpenEhrErrorAsync(403);
        withRole.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public void GivenLocalDemoInProduction_WhenHostStarts_ThenItFailsSoNoAnonymousAdminExists()
    {
        using OpenEhrFactory factory = _fhirConnect.Configure(OpenEhrFactory.LocalDemo().WithEnvironment("Production"), 1);

        Exception failure = Should.Throw<Exception>(() => factory.CreateClient().Dispose());

        Flatten(failure).ShouldContain(message => message.Contains("LocalDemo is allowed only in the Development environment", StringComparison.Ordinal));
    }

    // LocalDemo is the anonymous local demo of the Development environment, where admin is allowed.
    [Fact]
    public async Task GivenLocalDemoInDevelopment_WhenReloaded_Then200()
    {
        await using OpenEhrFactory factory = _fhirConnect.Configure(OpenEhrFactory.LocalDemo(), 1);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await ReloadAsync(client, 1);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await response.Content.ReadAsStringAsync()).ShouldBe(Counts);
    }

    // A refused reload keeps the engine in place and lists the fixed sentences.
    [Fact]
    public async Task GivenAnOptTheBootstrapRefuses_WhenReloaded_Then400WithTheErrorsAndTheEngineIsKept()
    {
        await using OpenEhrFactory factory = MultiTenant();
        using HttpClient client = factory.CreateClient();
        FhirConnectEngineRegistry registry = factory.Services.GetRequiredService<FhirConnectEngineRegistry>();
        registry.TryGet(new TenantId(1), out FhirConnectTenantEngine? before).ShouldBeTrue();
        await File.WriteAllTextAsync(Path.Combine(_fhirConnect.TenantFolder(1), "templates", "broken.opt"), "not an OPT");

        using HttpResponseMessage response = await ReloadAsync(client, 1, Bearer(tenants: "1", roles: "openehr.admin"));

        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe("The request is not valid.");
        errors.ShouldHaveSingleItem().ShouldStartWith("The OPT file templates/broken.opt is refused: ");
        errors.ShouldAllBe(error => !error.Contains(_fhirConnect.Root, StringComparison.OrdinalIgnoreCase));
        registry.TryGet(new TenantId(1), out FhirConnectTenantEngine? after).ShouldBeTrue();
        after.ShouldBeSameAs(before);
    }

    [Fact]
    public async Task GivenATenantWithoutFhirIntegration_WhenReloaded_Then501()
    {
        await using OpenEhrFactory factory = MultiTenant();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await ReloadAsync(client, 2, Bearer(tenants: "2", roles: "openehr.admin"));

        (await response.ShouldBeOpenEhrErrorAsync(501)).ShouldBe("FHIR Connect is not configured for this tenant.");
    }

    [Fact]
    public async Task GivenABody_WhenReloaded_Then415()
    {
        await using OpenEhrFactory factory = MultiTenant();
        using HttpClient client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/tenant/1/admin/fhir-connect/$reload")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new("Bearer", TestTokens.Valid(TestTokens.Claim("tenant_id", "1"), TestTokens.Claim("roles", "openehr.admin")));

        using HttpResponseMessage response = await client.SendAsync(request);

        (await response.ShouldBeOpenEhrErrorAsync(415)).ShouldBe("This resource accepts no request body.");
    }

    [Theory]
    [InlineData("/admin/fhir-connect/$reload")]
    [InlineData("/tenant/0/admin/fhir-connect/$reload")]
    [InlineData("/openehr/v1/admin/fhir-connect/$reload")]
    public async Task GivenARouteThatIsNotTenantQualified_WhenReloaded_Then404(string uri)
    {
        await using OpenEhrFactory factory = _fhirConnect.Configure(OpenEhrFactory.LocalDemo(), 1);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.PostAsync(uri, content: null);

        await response.ShouldBeOpenEhrErrorAsync(404);
    }

    public void Dispose() => _fhirConnect.Dispose();

    private static (string Name, string Value) Bearer(string tenants, string? roles)
    {
        System.Security.Claims.Claim[] claims = roles is null
            ? [TestTokens.Claim("tenant_id", tenants)]
            : [TestTokens.Claim("tenant_id", tenants), TestTokens.Claim("roles", roles)];

        return ("Authorization", $"Bearer {TestTokens.Valid(claims)}");
    }

    private static async Task<HttpResponseMessage> ReloadAsync(HttpClient client, int tenant, params (string Name, string Value)[] headers)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/tenant/{tenant}/admin/fhir-connect/$reload");
        foreach ((string name, string value) in headers)
        {
            request.Headers.TryAddWithoutValidation(name, value).ShouldBeTrue();
        }

        return await client.SendAsync(request);
    }

    private static IEnumerable<string> Flatten(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            yield return current.Message;
            if (current is AggregateException aggregate)
            {
                foreach (string inner in aggregate.InnerExceptions.SelectMany(Flatten))
                {
                    yield return inner;
                }
            }
        }
    }

    private OpenEhrFactory MultiTenant() => _fhirConnect.Configure(OpenEhrFactory.MultiTenantJwt(), 1);
}
