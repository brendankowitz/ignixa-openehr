// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.FhirSync;

namespace Ignixa.OpenEhr.Application.Tests.FhirSync;

/// <summary><see cref="FhirSyncTenant.IsUnderSourceBase"/> for the base <c>https://fhir.example.org/r4</c> and a host root.</summary>
public sealed class FhirSyncTenantTests
{
    [Theory]
    [InlineData("https://fhir.example.org/r4")]
    [InlineData("https://fhir.example.org/r4/")]
    [InlineData("https://fhir.example.org/r4/_history?_since=2026-01-01T00:00:00Z&_count=10")]
    [InlineData("https://fhir.example.org/r4/Patient/p1/_history/2")]
    [InlineData("HTTPS://FHIR.EXAMPLE.ORG/r4/Patient/p1")]
    [InlineData("https://fhir.example.org:443/r4/Patient/p1")]
    [InlineData("https://fhir.example.org/r4/a/../Patient/p1")]
    [InlineData("https://fhir.example.org/r4/Patient/p1#fragment")]
    public void GivenAUriUnderTheBase_WhenChecked_ThenItIsAccepted(string uri)
    {
        Tenant().IsUnderSourceBase(new Uri(uri, UriKind.Absolute)).ShouldBeTrue();
    }

    [Theory]
    [InlineData("http://fhir.example.org/r4/Patient/p1")]
    [InlineData("https://fhir.example.org/r4x/Patient/p1")]
    [InlineData("https://fhir.example.org/R4/Patient/p1")]
    [InlineData("https://fhir.example.org/Patient/p1")]
    [InlineData("https://fhir.example.org/r4/../admin")]
    [InlineData("https://fhir.example.org/r4/%2e%2e/admin")]
    [InlineData("https://fhir.example.org/r4/Patient%2Fp1")]
    [InlineData("https://fhir.example.org.evil.example/r4/Patient/p1")]
    [InlineData("https://evil.example/r4/x?next=https://fhir.example.org/r4/")]
    [InlineData("https://fhir.example.org:8443/r4/Patient/p1")]
    [InlineData("https://user@fhir.example.org/r4/Patient/p1")]
    public void GivenAUriNotUnderTheBase_WhenChecked_ThenItIsRefused(string uri)
    {
        Tenant().IsUnderSourceBase(new Uri(uri, UriKind.Absolute)).ShouldBeFalse();
    }

    [Fact]
    public void GivenARelativeUri_WhenChecked_ThenItIsRefused()
    {
        Tenant().IsUnderSourceBase(new Uri("/r4/Patient/p1", UriKind.Relative)).ShouldBeFalse();
    }

    [Theory]
    [InlineData("https://root.example.org", true)]
    [InlineData("https://root.example.org/", true)]
    [InlineData("https://root.example.org/Patient/p1", true)]
    [InlineData("https://root.example.org:444/Patient/p1", false)]
    [InlineData("https://other.example.org/Patient/p1", false)]
    public void GivenAHostRootBase_WhenChecked_ThenEveryPathOfTheOriginIsUnderIt(string uri, bool expected)
    {
        FhirSyncTenant tenant = FhirSyncTestSettings
            .Settings(FhirSyncTestSettings.Integration((11, "https://root.example.org")), FhirSyncTestSettings.ValidTenant(11))
            .Tenants.ShouldHaveSingleItem();

        tenant.IsUnderSourceBase(new Uri(uri, UriKind.Absolute)).ShouldBe(expected);
    }

    private static FhirSyncTenant Tenant() =>
        FhirSyncTestSettings.Settings(null, FhirSyncTestSettings.ValidTenant()).Tenants.ShouldHaveSingleItem();
}
