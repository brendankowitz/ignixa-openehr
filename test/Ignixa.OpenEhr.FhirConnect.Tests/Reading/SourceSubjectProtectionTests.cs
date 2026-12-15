// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.FhirConnect.Reading;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

public class SourceSubjectProtectionTests
{
    [Fact]
    public void GivenProtectedVersionCandidate_WhenLookingUpMatchingVersion_ThenIndexReturnsNoTarget()
    {
        var source = ReadWithProtection("""
            {"resourceType":"Bundle","entry":[{"resource":{"resourceType":"Patient","id":"p",
                "meta":{"versionId":"1","security":[{"system":"urn:labels","code":"restricted"}]}}}]}
            """);
        var index = source.Entries.Single().Namespace.ShouldNotBeNull();
        var lookup = index.Find("Patient/p/_history/1", null);
        lookup.Target.ShouldBeNull();
        lookup.Failure.ShouldBe(ReferenceFailure.Withheld);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenWithheldSubjectEvidence_WhenOnlyItsValuesChange_ThenDispositionIsIdentical(bool protectedOwner)
    {
        const string Meta = """{"security":[{"system":"urn:labels","code":"restricted"}]}""";
        const string Visible = """{"resourceType":"Observation","subject":{"reference":"Patient/p","identifier":{"system":"urn:mrn","value":"1"}}}""";
        foreach (var (id, value) in new[] { ("p", "1"), ("q", "1"), ("p", "2"), ("q", "2") })
        {
            var hidden = protectedOwner
                ? $$$$"""{"resourceType":"Observation","meta":{{{{Meta}}}},"subject":{"reference":"Patient/{{{{id}}}}","identifier":{"system":"urn:mrn","value":"{{{{value}}}}"}}}"""
                : $$$"""{"resourceType":"Patient","id":"p","meta":{{{Meta}}},"identifier":[{"system":"urn:mrn","value":"{{{value}}}"}],"generalPractitioner":[{"reference":"Practitioner/{{{id}}}"}]}""";
            var json = $$$"""{"resourceType":"Bundle","entry":[{"resource":{{{Visible}}}},{"resource":{{{hidden}}}}]}""";
            var source = ReadWithProtection(json);

            source.IsRefused.ShouldBeTrue();
            source.Entries.ShouldBeEmpty();
            source.Codes().ShouldBe([(FhirConnectIssueCodes.ResourceWithheld, "Bundle.entry")]);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void GivenVersionedSubject_WhenOnlyProtectedVersionChanges_ThenDispositionIsIdentical(bool absolute, bool visibleCandidate)
    {
        var name = absolute ? "https://h.example/Patient/p" : "Patient/p";
        var url = absolute ? "\"fullUrl\":\"https://h.example/Patient/p\"," : "";
        var other = visibleCandidate ? $$""" ,{ {{url}} "resource":{"resourceType":"Patient","id":"p","meta":{"versionId":"1"} } } """ : "";
        foreach (var version in new[] { "1", "2" })
        {
            var source = ReadWithProtection($$$"""
                {"resourceType":"Bundle","entry":[
                    {"resource":{"resourceType":"Observation","subject":{"reference":"{{{name}}}/_history/1"} } },
                    { {{{url}}} "resource":{"resourceType":"Patient","id":"p","meta":{
                        "versionId":"{{{version}}}","security":[{"system":"urn:labels","code":"restricted"}]} } } {{{other}}}]}
                """);
            source.IsRefused.ShouldBeTrue();
            source.Entries.ShouldBeEmpty();
            source.Codes().ShouldBe([(FhirConnectIssueCodes.ResourceWithheld, "Bundle.entry")]);
        }
    }

    [Theory]
    [InlineData("1")]
    [InlineData("2")]
    public void GivenProtectedCandidate_WhenResolvingMultipleReferences_ThenEarlierVisibleMatchesAreNotReturned(string version)
    {
        var source = ReadWithProtection($$$"""
            {"resourceType":"Bundle","entry":[
                {"resource":{"resourceType":"Observation","focus":[{"reference":"Patient/q"},{"reference":"Patient/p/_history/1"}]}},
                {"resource":{"resourceType":"Patient","id":"q"}},
                {"resource":{"resourceType":"Patient","id":"p","meta":{"versionId":"{{{version}}}","security":[{"system":"urn:labels","code":"restricted"}]} } }]}
            """);
        source.TrySelect("focus.resolve()", source.Entries[0].Element).ShouldBeNull();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.ResourceWithheld, "Bundle.entry[2].resource")]);
    }

    [Fact]
    public void GivenOnlyVisibleCandidates_WhenLookingUpVersion_ThenVersionStillSelectsTheTarget()
    {
        var source = ReadWithProtection("""
            {"resourceType":"Bundle","entry":[
                {"resource":{"resourceType":"Patient","id":"p","meta":{"versionId":"1"}}},
                {"resource":{"resourceType":"Patient","id":"p","meta":{"versionId":"2"}}}]}
            """);
        var index = source.Entries[0].Namespace.ShouldNotBeNull();
        index.Find("Patient/p/_history/1", null).Target.ShouldBeSameAs(source.Entries[0]);
        index.Find("Patient/p/_history/2", null).Target.ShouldBeSameAs(source.Entries[1]);
        index.Find("Patient/p/_history/3", null).Failure.ShouldBe(ReferenceFailure.WrongVersion);
    }

    private static FhirSource ReadWithProtection(string json) =>
        FhirSourceReader.Read(Encoding.UTF8.GetBytes(json), FhirVersion.R4, CancellationToken.None,
            new SourceProtection(ToOpenEhrSettings.Default.CarriedSecurityLabels));
}
