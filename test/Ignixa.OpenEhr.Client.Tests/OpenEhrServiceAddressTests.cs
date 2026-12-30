// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Client.Tests;

public sealed class OpenEhrServiceAddressTests
{
    [Theory]
    [InlineData("https://ehr.example.org", "https://ehr.example.org/openehr/v1/")]
    [InlineData("https://ehr.example.org/", "https://ehr.example.org/openehr/v1/")]
    [InlineData("http://localhost:5080/ehrbase", "http://localhost:5080/ehrbase/openehr/v1/")]
    [InlineData("https://ehr.example.org/api/", "https://ehr.example.org/api/openehr/v1/")]
    public void GivenServerRoot_WhenSingleTenant_ThenBaseIsOpenEhrV1UnderTheRoot(string serverRoot, string expected)
    {
        OpenEhrServiceAddress address = OpenEhrServiceAddress.SingleTenant(new Uri(serverRoot));

        address.BaseUri.AbsoluteUri.ShouldBe(expected);
    }

    [Theory]
    [InlineData("https://ehr.example.org", 1, "https://ehr.example.org/tenant/1/openehr/v1/")]
    [InlineData("https://ehr.example.org/api", 2147483647, "https://ehr.example.org/api/tenant/2147483647/openehr/v1/")]
    public void GivenTenantId_WhenForTenant_ThenBaseIsTenantQualified(string serverRoot, int tenantId, string expected)
    {
        OpenEhrServiceAddress address = OpenEhrServiceAddress.ForTenant(new Uri(serverRoot), tenantId);

        address.BaseUri.AbsoluteUri.ShouldBe(expected);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GivenNonPositiveTenantId_WhenForTenant_ThenThrows(int tenantId)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => OpenEhrServiceAddress.ForTenant(new Uri("https://ehr.example.org"), tenantId))
            .ParamName.ShouldBe("tenantId");
    }

    [Theory]
    [InlineData("ftp://ehr.example.org/")]
    [InlineData("https://user:secret@ehr.example.org/")]
    [InlineData("https://ehr.example.org/?x=1")]
    [InlineData("https://ehr.example.org/#frag")]
    public void GivenUnusableServerRoot_WhenSingleTenant_ThenThrowsWithoutEchoingIt(string serverRoot)
    {
        ArgumentException exception = Should.Throw<ArgumentException>(() => OpenEhrServiceAddress.SingleTenant(new Uri(serverRoot)));

        exception.ParamName.ShouldBe("serverRoot");
        exception.Message.ShouldNotContain("secret");
    }

    [Fact]
    public void GivenRelativeServerRoot_WhenForTenant_ThenThrows()
    {
        Should.Throw<ArgumentException>(() => OpenEhrServiceAddress.ForTenant(new Uri("/api", UriKind.Relative), 1))
            .ParamName.ShouldBe("serverRoot");
    }

    [Theory]
    [InlineData("https://ehr.example.org/tenant/00")]
    [InlineData("https://ehr.example.org/tenant/1/")]
    [InlineData("https://ehr.example.org/TENANT/1")]
    [InlineData("https://ehr.example.org/api/Tenant/7/")]
    [InlineData("https://ehr.example.org/tenant")]
    [InlineData("https://ehr.example.org/%74enant/1")]
    [InlineData("https://ehr.example.org/te%6Eant/1")]
    [InlineData("https://ehr.example.org/tenant%2F1")]
    [InlineData("https://ehr.example.org/tenant%2f1/")]
    [InlineData("https://ehr.example.org/api%2FTenant/7")]
    [InlineData("https://ehr.example.org/tenant%5C1")]
    public void GivenServerRootWithTenantSegment_WhenSingleTenant_ThenThrowsPointingToForTenantWithoutEchoingIt(string serverRoot)
    {
        ArgumentException exception = Should.Throw<ArgumentException>(() => OpenEhrServiceAddress.SingleTenant(new Uri(serverRoot)));

        exception.ParamName.ShouldBe("serverRoot");
        exception.Message.ShouldContain(nameof(OpenEhrServiceAddress.ForTenant));
        exception.Message.ShouldNotContain("example.org");
        exception.Message.ShouldNotContain("/tenant/", Case.Insensitive);
        exception.Message.ShouldNotContain("%");
    }

    [Theory]
    [InlineData("https://ehr.example.org/tenants/1", "https://ehr.example.org/tenants/1/openehr/v1/")]
    [InlineData("https://ehr.example.org/my-tenant/", "https://ehr.example.org/my-tenant/openehr/v1/")]
    [InlineData("https://ehr.example.org/my%2Ftenants", "https://ehr.example.org/my%2Ftenants/openehr/v1/")]
    [InlineData("https://tenant.example.org/", "https://tenant.example.org/openehr/v1/")]
    public void GivenTenantOnlyAsPartOfALongerNameOrHost_WhenSingleTenant_ThenAccepts(string serverRoot, string expected)
    {
        OpenEhrServiceAddress.SingleTenant(new Uri(serverRoot)).BaseUri.AbsoluteUri.ShouldBe(expected);
    }
}
