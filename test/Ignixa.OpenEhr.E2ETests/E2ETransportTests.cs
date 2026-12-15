// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The transport behind every E2E request must not follow redirects, as the health probe does not: a redirect could
/// move a test's write away from the address the test named. These use loopback stubs and need no stack, so they are
/// not E2E tests and run in CI.
/// </summary>
public sealed class E2ETransportTests
{
    [Fact]
    public async Task GivenRedirectToAHealthyEndpoint_WhenRequestThroughTheSharedTransport_ThenTheRedirectIsNotFollowed()
    {
        using var target = new StubHttpServer(HttpStatusCode.OK);
        using var redirecting = StubHttpServer.Redirecting(new Uri(target.Root, "/elsewhere"));
        using HttpClient http = E2EStack.CreateHttpClient();

        using HttpResponseMessage response = await http.GetAsync(new Uri(redirecting.Root, "/ehr"));

        response.StatusCode.ShouldBe(HttpStatusCode.Found);
        response.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/elsewhere");
    }
}
