// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The probe checks the stack the user named, so a configured system proxy must not stand in for it: a proxy would
/// misclassify reachability. The proxy is set through <c>HttpClient.DefaultProxy</c> (what <c>HTTP_PROXY</c> feeds, but
/// read once per process, so the environment variable cannot be changed from inside a running test run).
/// </summary>
[Collection(ProcessWideNetworkSettings.Name)]
public sealed class E2EProbeProxyTests
{
    [Fact]
    public void GivenSystemProxyAnswering502_WhenResolveHealthyStack_ThenTheProbeBypassesTheProxy()
    {
        using var proxy = new StubHttpServer(HttpStatusCode.BadGateway);
        using var stack = new StubHttpServer(HttpStatusCode.OK);
        IWebProxy original = HttpClient.DefaultProxy;
        StackTarget target;
        try
        {
            HttpClient.DefaultProxy = new WebProxy(proxy.Root);
            target = E2EEnvironment.Resolve(stack.Root.ToString());
        }
        finally
        {
            HttpClient.DefaultProxy = original;
        }

        target.SkipReason.ShouldBeNull();
        target.FailureReason.ShouldBeNull();
        target.BaseUri.ShouldNotBeNull().AbsoluteUri.ShouldBe(stack.Root.AbsoluteUri);
    }

    // The probe and the tests must take the same route to the stack. The shared transport is built by CreateHttpClient,
    // so a transport made after the proxy is set shows whether it honours it.
    [Fact]
    public async Task GivenSystemProxyAnswering502_WhenRequestThroughTheSharedTransport_ThenItReachesTheStackDirectly()
    {
        using var proxy = new StubHttpServer(HttpStatusCode.BadGateway);
        using var stack = new StubHttpServer(HttpStatusCode.OK);
        IWebProxy original = HttpClient.DefaultProxy;
        HttpStatusCode status;
        try
        {
            HttpClient.DefaultProxy = new WebProxy(proxy.Root);
            using HttpClient http = E2EStack.CreateHttpClient();
            using HttpResponseMessage response = await http.GetAsync(new Uri(stack.Root, "/health/live"));
            status = response.StatusCode;
        }
        finally
        {
            HttpClient.DefaultProxy = original;
        }

        status.ShouldBe(HttpStatusCode.OK);
    }
}
