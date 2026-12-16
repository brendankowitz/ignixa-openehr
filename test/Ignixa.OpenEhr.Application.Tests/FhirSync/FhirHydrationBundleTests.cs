// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Application.FhirSync;

namespace Ignixa.OpenEhr.Application.Tests.FhirSync;

/// <summary><see cref="FhirHydrationBundle"/>: the Patient read is checked for its identity before it is bundled.</summary>
public sealed class FhirHydrationBundleTests
{
    private const string Base = FhirSyncTestSettings.HttpsSource;
    private const string Observation = """{"resourceType":"Observation","id":"bp","subject":{"reference":"Patient/p1"}}""";

    private static readonly FhirHistoryEntry Entry = new(
        FhirHistoryOperation.Upsert,
        "Observation",
        "bp",
        "1",
        new DateTimeOffset(2026, 3, 1, 10, 0, 0, TimeSpan.Zero),
        Encoding.UTF8.GetBytes(Observation),
        HasForeignFullUrl: false);

    [Fact]
    public void GivenThePatientRead_WhenCreating_ThenTheBundleHoldsTheResourceAndThePatientWithTheirSourceUrls()
    {
        FhirHydrationBundle.TryCreate(Base, Entry, "p1", patientVersion: null, Encoding.UTF8.GetBytes("""{"resourceType":"Patient","id":"p1"}"""), out byte[]? bundle, out _, out _).ShouldBeTrue();

        JsonNode json = JsonNode.Parse(bundle.ShouldNotBeNull())!;
        json["type"]!.GetValue<string>().ShouldBe("collection");
        json["entry"]!.AsArray().Select(e => e!["fullUrl"]!.GetValue<string>()).ShouldBe([$"{Base}/Observation/bp", $"{Base}/Patient/p1"]);
    }

    [Theory]
    [InlineData("""{"resourceType":"Patient","id":"\ud800"}""")]
    [InlineData("""{"resourceType":"\ud800","id":"p1"}""")]
    [InlineData("""{"resourceType":"Patient","id":"p2"}""")]
    [InlineData("""{"resourceType":"Observation","id":"p1"}""")]
    [InlineData("""{"resourceType":"Patient","id":"other","id":"p1"}""")]
    [InlineData("""{"resourceType":"Patient","id":"p1","id":"p1"}""")]
    [InlineData("""{"resourceType":"Observation","resourceType":"Patient","id":"p1"}""")]
    [InlineData("""{"\ud800":1,"resourceType":"Patient","id":"p1"}""")]
    [InlineData("""["Patient"]""")]
    [InlineData("not json")]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":"2","versionId":"2"}}""")]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":"1","versionId":"2"}}""")]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":"2"},"meta":{"versionId":"2"}}""")]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{},"meta":{}}""")]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":"\ud800"}}""")]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":"2","\ud800":"x"}}""")]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":2}}""")]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":null}}""")]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":"a b"}}""")]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":""}}""")]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":["versionId"]}""")]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":null}""")]
    public void GivenAReadThatIsNotThePatient_WhenCreating_ThenThereIsNoBundle(string body)
    {
        // F196-r2: a latest read requires no version, but a meta or versionId it supplies is read as strictly as a
        // versioned read's (once, decodable, a FHIR id), since the engine drops a Patient whose version it cannot read.
        FhirHydrationBundle.TryCreate(Base, Entry, "p1", patientVersion: null, Encoding.UTF8.GetBytes(body), out byte[]? bundle, out byte[]? patientValue, out FhirHydrationBundle.Refusal refusal)
            .ShouldBeFalse();

        bundle.ShouldBeNull();
        patientValue.ShouldBeNull();
        refusal.ShouldBe(FhirHydrationBundle.Refusal.NotThePatient);
    }

    [Theory]
    [InlineData("  \n\t{\"resourceType\":\"Patient\",\"id\":\"p1\",\"name\":[ {\"family\": \"A  B\"} ]}\r\n  ")]
    [InlineData("""{"resourceType":"Patient","id":"p1"}""")]
    public void GivenThePatientRead_WhenCreating_ThenThePatientValueIsExactlyTheBytesTheBundleEmbedsWithoutTheWhitespaceAroundIt(string body)
    {
        FhirHydrationBundle.TryCreate(Base, Entry, "p1", patientVersion: null, Encoding.UTF8.GetBytes(body), out byte[]? bundle, out byte[]? patientValue, out _).ShouldBeTrue();

        string value = Encoding.UTF8.GetString(patientValue.ShouldNotBeNull());
        value.ShouldBe(body.Trim());
        Encoding.UTF8.GetString(bundle.ShouldNotBeNull()).ShouldEndWith($"\"resource\":{value}}}]}}");
    }

    [Theory]
    [InlineData("""{"resourceType":"Patient","id":"p1"}""")]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{}}""")]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":"2"}}""")]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":"v-2.a","source":"\ud800"}}""")]
    public void GivenALatestRead_WhenCreating_ThenThereIsABundleWhateverVersionIsSuppliedOrNone(string body)
    {
        FhirHydrationBundle.TryCreate(Base, Entry, "p1", patientVersion: null, Encoding.UTF8.GetBytes(body), out byte[]? bundle, out _, out _).ShouldBeTrue();

        bundle.ShouldNotBeNull();
    }

    [Theory]
    [InlineData("""{"resourceType":"Observation","id":"bp",""")]
    [InlineData("""{"resourceType":"Observation","id":"bp"}}""")]
    [InlineData("""{"resourceType":"Observation","id":"bp",}""")]
    [InlineData("not json")]
    [InlineData("")]
    public void GivenAnEntryResourceThatIsNotJson_WhenCreating_ThenThereIsNoBundleAndNothingIsThrown(string resource)
    {
        // F196-r2: the entry's resource bytes are copied raw; bytes the writer cannot read are a refusal, never an
        // exception out of the run (and not the Patient's fault: the Patient read below is the Patient).
        FhirHistoryEntry entry = Entry with { Resource = Encoding.UTF8.GetBytes(resource) };

        byte[]? bundle = null;
        FhirHydrationBundle.Refusal refusal = FhirHydrationBundle.Refusal.NotThePatient;
        bool built = Should.NotThrow(() => FhirHydrationBundle.TryCreate(
            Base, entry, "p1", patientVersion: null, Encoding.UTF8.GetBytes("""{"resourceType":"Patient","id":"p1"}"""), out bundle, out _, out refusal));

        built.ShouldBeFalse();
        bundle.ShouldBeNull();
        refusal.ShouldBe(FhirHydrationBundle.Refusal.UnreadableEntry);
    }

    [Theory]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":"1"}}""", true)]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":"2"}}""", false)]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":1}}""", false)]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{}}""", false)]
    [InlineData("""{"resourceType":"Patient","id":"p1"}""", false)]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":"1","\ud800 an undecodable name":"x"}}""", false)]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":"2","versionId":"1"}}""", false)]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":"1","versionId":"1"}}""", false)]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":"1"},"meta":{"versionId":"1"}}""", false)]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":"\ud800"}}""", false)]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":"1","source":"\ud800"}}""", true)]
    public void GivenAVersionedRead_WhenCreating_ThenThereIsABundleOnlyWhenThePatientIsThatVersion(string body, bool bundled)
    {
        FhirHydrationBundle.TryCreate(Base, Entry, "p1", patientVersion: "1", Encoding.UTF8.GetBytes(body), out byte[]? bundle, out _, out _).ShouldBe(bundled);

        (bundle is not null).ShouldBe(bundled);
    }

    [Theory]
    [InlineData("""{"subject":{"reference":"Patient/p1/_history/1"}}""", "1")]
    [InlineData("""{"subject":{"reference":"https://fhir.example.org/r4/Patient/p1/_history/v-1.a"}}""", "v-1.a")]
    [InlineData("""{"subject":{"reference":"https://fhir.example.org:443/r4/Patient/p1/_history/1"}}""", "1")]
    [InlineData("""{"subject":{"reference":"HTTPS://FHIR.Example.ORG/r4/Patient/p1/_history/1"}}""", "1")]
    [InlineData("""{"subject":{"reference":"https://fhir.example.org/r4/./Patient/p1/_history/1"}}""", null)]
    [InlineData("""{"subject":{"reference":"https://fhir.example.org/r4/x/../Patient/p1/_history/1"}}""", null)]
    [InlineData("""{"subject":{"reference":"https://fhir.example.org/r4//Patient/p1/_history/1"}}""", null)]
    [InlineData("""{"subject":{"reference":"https://fhir.example.org/R4/Patient/p1/_history/1"}}""", null)]
    [InlineData("""{"subject":{"reference":"https://fhir.example.org/%72%34/Patient/p1/_history/1"}}""", null)]
    [InlineData("""{"subject":{"reference":"https://fhir.example.org\\r4/Patient/p1/_history/1"}}""", null)]
    [InlineData("""{"subject":{"reference":"https://user@fhir.example.org/r4/Patient/p1/_history/1"}}""", null)]
    [InlineData("""{"subject":{"reference":"https://fhir.example.org:8443/r4/Patient/p1/_history/1"}}""", null)]
    [InlineData("""{"subject":{"reference":"http://fhir.example.org/r4/Patient/p1/_history/1"}}""", null)]
    [InlineData("""{"patient":{"reference":"Patient/p1/_history/7"}}""", null)]
    [InlineData("""{"subject":{"reference":"Patient/p1"},"patient":{"reference":"Patient/p1/_history/1"}}""", null)]
    [InlineData("""{"subject":{"reference":"Patient/p1/_history/1"},"patient":{"reference":"Patient/p1/_history/2"}}""", "1")]
    [InlineData("""{"subject":[{"reference":"Patient/p1/_history/3"}]}""", null)]
    [InlineData("""{"subject":{"reference":"Patient/p1/_history/1"},"subject":{"reference":"Patient/p1/_history/1"}}""", null)]
    [InlineData("""{"\ud800":1,"subject":{"reference":"Patient/p1/_history/1"}}""", null)]
    [InlineData("""{"subject":{"reference":"Patient/p1/_history/1","reference":"Patient/p1/_history/1"}}""", null)]
    [InlineData("""{"subject":{"reference":"Patient/p1/_history/1"},"contained":[{"resourceType":"Observation","id":"c","subject":{"reference":"Patient/p1/_history/1"}}]}""", "1")]
    [InlineData("""{"subject":{"reference":"Patient/p1/_history/1"},"contained":[{"resourceType":"Observation","id":"c","subject":{"reference":"Patient/p1"}}]}""", "1")]
    [InlineData("""{"subject":{"reference":"Patient/p1/_history/1"},"contained":[{"resourceType":"Observation","id":"c","subject":{"reference":"Patient/p1/_history/2"}}]}""", "1")]
    [InlineData("""{"subject":{"reference":"Patient/p1/_history/1"},"contained":[{"resourceType":"AllergyIntolerance","id":"c","patient":{"reference":"Patient/p1"}}]}""", "1")]
    [InlineData("""{"subject":{"reference":"Patient/p1/_history/1"},"contained":[{"resourceType":"Parameters","id":"ps","parameter":[{"name":"x","resource":{"resourceType":"Observation","id":"o","subject":{"reference":"Patient/p1"}}},null]}]}""", "1")]
    [InlineData("""{"subject":{"reference":"Patient/p1"},"contained":[{"resourceType":"Observation","id":"c","subject":{"reference":"Patient/p1/_history/1"}}]}""", null)]
    [InlineData("""{"contained":[{"resourceType":"Observation","id":"c","subject":{"reference":"Patient/p1/_history/1"}}]}""", null)]
    [InlineData("""{"subject":{"reference":"Patient/p1/_history/1"},"contained":[{"resourceType":"Observation","id":"c","patient":{"reference":"Patient/p1"}}]}""", "1")]
    [InlineData("""{"subject":{"reference":"Patient/p1/_history/1"},"identifier":[{"assigner":{"reference":"Patient/p1"}}]}""", "1")]
    [InlineData("""{"subject":{"reference":"Patient/p1/_history/1","identifier":{"system":"s","value":"v"}},"focus":[{"reference":"Patient/p1"}]}""", "1")]
    [InlineData("""{"subject":{"reference":"Patient/p1"}}""", null)]
    [InlineData("""{"subject":{"reference":"Patient/p2/_history/1"}}""", null)]
    [InlineData("""{"subject":{"reference":"https://elsewhere.example.org/r4/Patient/p1/_history/1"}}""", null)]
    [InlineData("""{"subject":{"reference":"/Patient/p1/_history/1"}}""", null)]
    [InlineData("""{"subject":{"reference":"Patient/p1/_history/"}}""", null)]
    [InlineData("""{"subject":{"reference":"Patient/p1/_history/.."}}""", null)]
    [InlineData("""{"subject":{"reference":"Patient/p1/_history/."}}""", null)]
    [InlineData("""{"subject":{"reference":"Patient/p1/_history/1/x"}}""", null)]
    [InlineData("""{"subject":{"reference":"Patient/p1/_history/1?x"}}""", null)]
    [InlineData("""{"subject":{"reference":"Patient/p1/_history/\ud800"}}""", null)]
    [InlineData("""{"subject":{"reference":1}}""", null)]
    [InlineData("""{"subject":"Patient/p1/_history/1"}""", null)]
    [InlineData("""{"performer":{"reference":"Patient/p1/_history/1"}}""", null)]
    public void GivenTheResourcesSubjectReferences_WhenReadingTheVersionTheyName_ThenItIsTheOneVersionEveryReferenceToThePatientInTheResourcesOwnSubjectElementsNames(
        string members, string? expected)
    {
        string resource = """{"resourceType":"Observation","id":"bp",""" + members[1..];
        FhirHistoryEntry entry = Entry with { Resource = Encoding.UTF8.GetBytes(resource) };

        FhirHydrationBundle.SubjectVersion(Base, entry, "p1").ShouldBe(expected);
    }

    [Theory]
    [InlineData("""{"resourceType":"AllergyIntolerance","id":"a","patient":{"reference":"Patient/p1/_history/7"}}""", "7")]
    [InlineData("""{"resourceType":"AllergyIntolerance","id":"a","patient":{"reference":"Patient/p1"}}""", null)]
    [InlineData("""{"resourceType":"AllergyIntolerance","id":"a","patient":{"reference":"Patient/p1/_history/7"},"subject":{"reference":"Patient/p1"}}""", "7")]
    [InlineData("""{"resourceType":"Account","id":"a","subject":[{"reference":"Patient/p1/_history/3"},{"reference":"Patient/p1/_history/3"}]}""", "3")]
    [InlineData("""{"resourceType":"Account","id":"a","subject":[{"reference":"Patient/p1"},{"reference":"Patient/p1/_history/3"}]}""", null)]
    [InlineData("""{"resourceType":"Account","id":"a","subject":[{"reference":"Patient/p1/_history/3"},{"reference":"Patient/p1/_history/4"}]}""", null)]
    [InlineData("""{"resourceType":"Account","id":"a","subject":{"reference":"Patient/p1/_history/3"}}""", null)]
    [InlineData("""{"resourceType":"Bundle","id":"b","type":"collection","entry":[{"resource":{"resourceType":"Observation","id":"o","subject":{"reference":"Patient/p1/_history/5"}}}]}""", null)]
    [InlineData("""{"resourceType":"Bundle","id":"b","type":"collection","entry":[{"resource":{"resourceType":"Observation","id":"o","subject":{"reference":"Patient/p1/_history/5"}}},{"resource":{"resourceType":"Observation","id":"q","subject":{"reference":"Patient/p1"}}}]}""", null)]
    [InlineData("""{"resourceType":"Parameters","id":"ps","parameter":[{"name":"x","resource":{"resourceType":"Observation","id":"o","subject":{"reference":"Patient/p1/_history/5"}}}]}""", null)]
    public void GivenAResourceType_WhenReadingTheVersionItsSubjectNames_ThenOnlyTheTopLevelSubjectElementsOfThatTypeAreRead(string resource, string? expected)
    {
        FhirHistoryEntry entry = Entry with { Resource = Encoding.UTF8.GetBytes(resource) };

        FhirHydrationBundle.SubjectVersion(Base, entry, "p1").ShouldBe(expected);
    }
}
