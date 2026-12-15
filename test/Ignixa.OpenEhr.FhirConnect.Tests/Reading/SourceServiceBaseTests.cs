// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

/// <summary>
/// R11b-5: a relative reference is identified in its origin's REST base, which comes from a fullUrl and can be as long as
/// the source. Canonicalizing the base with every reference in it cost the base's length times their number, while each
/// was charged only by its own length. The base is now canonicalized once and charged with every lookup, so the
/// canonicalization of a source is bounded by its length, counted rather than timed.
/// </summary>
public class SourceServiceBaseTests
{
    [Theory]
    [InlineData("https://x.example:443/fhir/Patient/p")]
    [InlineData("https://x.example:443/fhir/Patient/p/_history/2")]
    public void GivenAnAbsoluteSubjectWithNoClaim_WhenRead_ThenItsFactReusesTheIndexKey(string literal)
    {
        // No entry fullUrls or targets: only this one literal needs a canonical key. A second pass on its
        // versionless spelling would be an independent derivation, in the opposite order for history.
        var json = SourceFixture.Parse($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","subject":{"reference":"{{{{literal}}}}"}}},
              {"resource":{"resourceType":"Observation","subject":{"reference":"{{{{literal}}}}"}}}]}
            """);
        var before = UriIdentity.CanonicalizedChars;
        var source = SourceFixture.Read(json);
        var inspected = UriIdentity.CanonicalizedChars - before;

        source.Entries.Count.ShouldBe(2);
        inspected.ShouldBe(literal.Length);
    }

    [Theory]
    [InlineData(64 * 1024, 4_000, false)]
    [InlineData(64 * 1024, 4_000, true)]
    [InlineData(1024 * 1024, 1_000, false)]
    [InlineData(1024 * 1024, 1_000, true)]
    public void GivenManyRelativeSubjectsInALongRestBase_WhenRead_ThenTheBaseIsCanonicalizedAFewTimesAndEachLookupIsCharged(int baseLength, int references, bool distinct)
    {
        var json = Source(baseLength, references, distinct);

        var before = UriIdentity.CanonicalizedChars;
        var source = SourceFixture.Read(json);
        var canonicalized = UriIdentity.CanonicalizedChars - before;

        // The fullUrl's own identity, and the base once with a probe: a few times the base, not once per reference.
        canonicalized.ShouldBeLessThan(8L * baseLength);

        // Each lookup is charged by the base it is made in, so the references are not all compared within the work.
        source.Entries.ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InputLimit, "Bundle.entry")]);
    }

    [Fact]
    public void GivenRelativeSubjectsInAShortRestBase_WhenTheyNameOnePatient_ThenTheSourceIsRead()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"http://x.example/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p"}},
              {"fullUrl":"http://x.example/fhir/Account/a","resource":{"resourceType":"Account","id":"a","status":"active","subject":[{"reference":"Patient/p"},{"reference":"Patient/p"}]}},
              {"fullUrl":"http://x.example/fhir/Observation/o","resource":{"resourceType":"Observation","id":"o","status":"final","subject":{"reference":"Patient/p"}}}]}
            """);

        source.Entries.Count.ShouldBe(3);
        source.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("http://x.example/fhir/", "Patient/p")]
    [InlineData("HTTP://X.EXAMPLE:80/fhir/", "Patient/p-1.2")]
    [InlineData("https://x.example:443/a%7eb/%2f/", "Observation/A-b.c")]
    [InlineData("https://[2001:DB8::1]:8443/fhir/", "Patient/p")]
    [InlineData("https://user@x.example/r4/", "Encounter/e")]
    [InlineData("https://x.example/fhir/", "Patient/p.")]
    [InlineData("https://x.example/fhir/", "Patient/..")]
    [InlineData("https://x.example/fhir/", "Patient/.")]
    [InlineData("https://x.example/_history/", "Patient/p")]
    public void GivenARelativeReferenceInARestBase_WhenItsIdentityIsComposed_ThenItIsTheCanonicalIdentityOfTheWhole(string serviceBase, string relative)
    {
        var index = BundleSourceIndex.Build(new SourceResource(0, "Bundle", [], "Bundle", []), new SourceDiagnostics(), null);

        // Twice: the first composes after probing the base, the second from the cached base.
        index.KeyInBase(serviceBase, relative).ShouldBe(ReferenceIdentity.Key(serviceBase + relative));
        index.KeyInBase(serviceBase, relative).ShouldBe(ReferenceIdentity.Key(serviceBase + relative));
    }

    private static string Source(int baseLength, int references, bool distinct)
    {
        var subjects = string.Join(",", Enumerable.Range(0, references).Select(i => distinct
            ? string.Create(CultureInfo.InvariantCulture, $"{{\"reference\":\"Patient/p{i}\"}}")
            : "{\"reference\":\"Patient/p\"}"));
        return "{\"resourceType\":\"Bundle\",\"type\":\"collection\",\"entry\":[{\"fullUrl\":\"http://x.example/" + new string('b', baseLength)
            + "/Account/a\",\"resource\":{\"resourceType\":\"Account\",\"id\":\"a\",\"status\":\"active\",\"subject\":[" + subjects + "]}}]}";
    }
}
