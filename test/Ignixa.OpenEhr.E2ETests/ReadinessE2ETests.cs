// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;

namespace Ignixa.OpenEhr.E2ETests;

[Trait("Category", "E2E")]
public sealed class ReadinessE2ETests
{
    [E2EFact]
    public async Task GivenStack_WhenProbeReadiness_ThenIsReady()
    {
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();

        using HttpResponseMessage ready = await E2EStack.GetRawAsync("health/ready", timeout.Token);

        // Ready only once the schema is at the server's latest version and the template authority is held.
        ready.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
