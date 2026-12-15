// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.FhirConnect;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// The FHIR Connect routes are tenant-scoped like the openEHR routes: an authenticated caller whose tenant claim names the
/// route's tenant (MultiTenant, JwtBearer), and an unknown tenant is 404 only after authorization.
/// </summary>
public sealed class FhirConnectTenancyTests : IDisposable
{
    private readonly FhirConnect _fhirConnect = new();

    [Fact]
    public async Task GivenACallerOfTheRouteTenant_WhenConvertedToOpenEhr_Then200()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PostAsync(client, ToOpenEhr(), BloodPressure, FhirJson, Bearer("1"));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("toopenehr")]
    [InlineData("commit")]
    [InlineData("tofhir")]
    public async Task GivenACallerOfAnotherTenant_WhenAnOperationIsPosted_Then403(string operation)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PostAsync(client, Uri(operation), BloodPressure, FhirJson, Bearer("2"));

        (await response.ShouldBeOpenEhrErrorAsync(403)).ShouldBe("You are not authorized to access this resource.");
    }

    [Theory]
    [InlineData("toopenehr")]
    [InlineData("commit")]
    [InlineData("tofhir")]
    public async Task GivenNoToken_WhenAnOperationIsPosted_Then401(string operation)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PostAsync(client, Uri(operation), BloodPressure);

        await response.ShouldBeOpenEhrErrorAsync(401);
    }

    [Fact]
    public async Task GivenACallerOfATenantTheHostDoesNotServe_WhenConvertedToOpenEhr_Then404()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PostAsync(client, ToOpenEhr(tenant: 9), BloodPressure, FhirJson, Bearer("9"));

        (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("Tenant 9 was not found.");
    }

    public void Dispose() => _fhirConnect.Dispose();

    private static (string Name, string Value) Bearer(string tenants) =>
        ("Authorization", $"Bearer {TestTokens.Valid(TestTokens.Claim("tenant_id", tenants))}");

    private static string Uri(string operation) => operation switch
    {
        "commit" => Commit(),
        "tofhir" => ToFhir(),
        _ => ToOpenEhr(),
    };

    private OpenEhrFactory Factory() => _fhirConnect.Configure(OpenEhrFactory.MultiTenantJwt(), 1);
}
