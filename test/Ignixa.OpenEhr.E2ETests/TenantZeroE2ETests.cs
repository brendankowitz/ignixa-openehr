// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using Ignixa.OpenEhr.Client;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// Tenant 0 is never addressable. Each route test asks the same path under tenant 1 first, so a 404 under tenant 0
/// (or 00) cannot come from a wrong path, a missing resource or a down service.
/// </summary>
[Trait("Category", "E2E")]
public sealed class TenantZeroE2ETests
{
    [E2EFact]
    public void GivenTenantZero_WhenBuildAddress_ThenClientRefusesIt()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => OpenEhrServiceAddress.ForTenant(E2EEnvironment.RequireHealthyBaseUri(), 0));
    }

    [E2EFact]
    public async Task GivenTemplateListRoute_WhenGetUnderTenantZero_ThenNotFoundWhileTenantOneAnswers()
    {
        const string path = "openehr/v1/definition/template/adl1.4";

        await AssertStatusAsync($"tenant/1/{path}", HttpStatusCode.OK);
        await AssertStatusAsync($"tenant/0/{path}", HttpStatusCode.NotFound);
        await AssertStatusAsync($"tenant/00/{path}", HttpStatusCode.NotFound);
    }

    [E2EFact]
    public async Task GivenEhrInTenantOne_WhenGetItUnderTenantZero_ThenNotFoundWhileTenantOneAnswers()
    {
        string path = $"openehr/v1/ehr/{await E2EStack.CreateEhrAsync()}";

        await AssertStatusAsync($"tenant/1/{path}", HttpStatusCode.OK);
        await AssertStatusAsync($"tenant/0/{path}", HttpStatusCode.NotFound);
        await AssertStatusAsync($"tenant/00/{path}", HttpStatusCode.NotFound);
    }

    private static async Task AssertStatusAsync(string pathAfterRoot, HttpStatusCode expected)
    {
        using HttpResponseMessage response = await E2EStack.GetRawAsync(pathAfterRoot);

        response.StatusCode.ShouldBe(expected, pathAfterRoot);
    }
}
