// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Headers;
using Ignixa.OpenEhr.Api.Tenancy;
using Ignixa.OpenEhr.Domain;
using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Tests.Headers;

public sealed class OpenEhrLocationTests
{
    [Fact]
    public void GivenATenantQualifiedRequest_WhenBuilt_ThenTheLocationIsUnderTheTenantBase()
    {
        HttpContext context = CreateContext(routeQualified: true, tenant: 2);

        OpenEhrLocation.For(context, "definition", "template", "adl1.4", "Vital Signs")
            .ShouldBe("/tenant/2/openehr/v1/definition/template/adl1.4/Vital%20Signs");
    }

    [Fact]
    public void GivenAnUnqualifiedRequest_WhenBuilt_ThenTheLocationIsUnderTheUnqualifiedBase()
    {
        HttpContext context = CreateContext(routeQualified: false, tenant: 1);

        OpenEhrLocation.For(context, "ehr", "347a5490-55ee-4da9-b91a-9bba710f730e")
            .ShouldBe("/openehr/v1/ehr/347a5490-55ee-4da9-b91a-9bba710f730e");
    }

    [Fact]
    public void GivenAPathBaseAndAHostHeader_WhenBuilt_ThenThePathBaseIsKeptAndTheHostIsNeverUsed()
    {
        HttpContext context = CreateContext(routeQualified: true, tenant: 1);
        context.Request.PathBase = "/api";
        context.Request.Host = new HostString("evil.example");

        string location = OpenEhrLocation.For(context, "ehr", "x");

        location.ShouldBe("/api/tenant/1/openehr/v1/ehr/x");
    }

    [Theory]
    [InlineData("a/b", "a%2Fb")]
    [InlineData("a?b#c", "a%3Fb%23c")]
    [InlineData("..", "%2E%2E")]
    [InlineData(".", "%2E")]
    [InlineData("uid::sys::1", "uid::sys::1")]
    [InlineData("a@b", "a@b")]
    [InlineData("a%b", "a%25b")]
    [InlineData("caf\u00e9", "caf%C3%A9")]
    public void GivenASegmentWithReservedCharacters_WhenBuilt_ThenItIsOnePercentEncodedSegment(string segment, string encoded)
    {
        HttpContext context = CreateContext(routeQualified: false, tenant: 1);

        OpenEhrLocation.For(context, segment).ShouldBe("/openehr/v1/" + encoded);
    }

    [Fact]
    public void GivenAnEndpointWithoutTheTenantScope_WhenBuilt_ThenThrowsAsAProgrammerError()
    {
        var context = new DefaultHttpContext();
        context.Features.Set(new TenantContext(new TenantId(1)));

        Should.Throw<InvalidOperationException>(() => OpenEhrLocation.For(context, "x"));
    }

    private static DefaultHttpContext CreateContext(bool routeQualified, int tenant)
    {
        var context = new DefaultHttpContext();
        context.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(new OpenEhrTenantScopeMetadata(routeQualified)), "test"));
        context.Features.Set(new TenantContext(new TenantId(tenant)));

        return context;
    }
}
