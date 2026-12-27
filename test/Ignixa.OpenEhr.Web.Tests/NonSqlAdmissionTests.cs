// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;

namespace Ignixa.OpenEhr.Web.Tests;

public sealed class NonSqlAdmissionTests
{
    [Fact]
    public async Task GivenInMemoryAndLocalDemo_WhenSqlIsUnavailable_ThenHealthAndTheEhrApiRemainAdmitted()
    {
        await using WebFactory factory = new WebFactory()
            .WithSetting("OpenEhr:Authentication:Mode", "LocalDemo")
            .WithSetting("OpenEhr:Storage:Provider", "InMemory")
            .WithSetting("OpenEhr:Storage:SqlServer:ConnectionString", "invalid");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage ready = await client.GetAsync("/health/ready");
        using HttpResponseMessage create = await client.PostAsync("/openehr/v1/ehr", null);

        ready.StatusCode.ShouldBe(HttpStatusCode.OK);
        create.StatusCode.ShouldBe(HttpStatusCode.Created);
    }
}
