// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// The identity form of a bracketed host that System.Uri cannot represent. Such a host is never admitted as a fullUrl,
/// so its form is visible only through cleanup lookups; these pin that the host is kept whole rather than corrupted.
/// </summary>
public class UriIdentityTests
{
    [Theory]
    [InlineData("https://[::/64]/fhir/Patient/p", "https://[::/64]/fhir/Patient/p")]
    [InlineData("HTTPS://[2001:DB8::A/64]:8443/fhir/Patient/p", "https://[2001:db8::a/64]:8443/fhir/Patient/p")]
    [InlineData("file://[FE80::1%25ETH0]/fixtures/p.json", "file://[fe80::1%25eth0]/fixtures/p.json")]
    [InlineData("https://[::1?X]/fhir/Patient/p?Q", "https://[::1?x]/fhir/Patient/p?Q")]
    [InlineData("https://[::1#X]/fhir/Patient/p#F", "https://[::1#x]/fhir/Patient/p#F")]
    [InlineData("https://User@[2001:DB8::A/64]/fhir/Patient/p", "https://User@[2001:db8::a/64]/fhir/Patient/p")]
    [InlineData("https://Us[er@A.EXAMPLE/fhir/Patient/p", "https://Us[er@a.example/fhir/Patient/p")]
    [InlineData("https://[2001:DB8::1]/fhir/Patient/p", "https://[2001:db8::1]/fhir/Patient/p")]
    [InlineData("https://[A::1@X]/fhir/Patient/p", "https://[a::1@x]/fhir/Patient/p")]
    [InlineData("https://U[/x]@A.EXAMPLE/p", "https://u[/x]@A.EXAMPLE/p")]
    public void GivenABracketedHost_WhenCanonicalizing_ThenTheWholeHostIsLowerCasedAndNothingElseIsSplitOff(string text, string expected) =>
        UriIdentity.Canonical(text).ShouldBe(expected);
}
