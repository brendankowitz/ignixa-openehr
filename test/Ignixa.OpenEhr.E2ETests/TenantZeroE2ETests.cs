// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using Ignixa.OpenEhr.Client;

namespace Ignixa.OpenEhr.E2ETests;

[Trait("Category", "E2E")]
public sealed class TenantZeroE2ETests
{
    [E2EFact]
    public void GivenTenantZero_WhenBuildAddress_ThenClientRefusesIt()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => OpenEhrServiceAddress.ForTenant(new Uri("http://localhost:18080"), 0));
    }

    [E2EFact]
    public async Task GivenTenantZeroRoute_WhenGetEhrWithRawHttp_ThenNotFound()
    {
        using HttpResponseMessage response = await E2EStack.GetRawAsync($"tenant/0/openehr/v1/ehr/{Guid.NewGuid()}");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [E2EFact]
    public async Task GivenEhrInTenantOne_WhenGetItThroughTenantZeroRoute_ThenNotFound()
    {
        string ehrId = await E2EStack.CreateEhrAsync();

        using HttpResponseMessage response = await E2EStack.GetRawAsync($"tenant/0/openehr/v1/ehr/{ehrId}");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
