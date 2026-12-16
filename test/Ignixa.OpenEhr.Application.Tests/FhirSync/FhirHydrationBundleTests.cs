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
        byte[]? bundle = FhirHydrationBundle.Create(Base, Entry, "p1", patientVersion: null, Encoding.UTF8.GetBytes("""{"resourceType":"Patient","id":"p1"}"""));

        JsonNode json = JsonNode.Parse(bundle.ShouldNotBeNull())!;
        json["type"]!.GetValue<string>().ShouldBe("collection");
        json["entry"]!.AsArray().Select(e => e!["fullUrl"]!.GetValue<string>()).ShouldBe([$"{Base}/Observation/bp", $"{Base}/Patient/p1"]);
    }

    [Theory]
    [InlineData("""{"resourceType":"Patient","id":"\ud800"}""")]
    [InlineData("""{"resourceType":"\ud800","id":"p1"}""")]
    [InlineData("""{"resourceType":"Patient","id":"p2"}""")]
    [InlineData("""{"resourceType":"Observation","id":"p1"}""")]
    [InlineData("""["Patient"]""")]
    [InlineData("not json")]
    public void GivenAReadThatIsNotThePatient_WhenCreating_ThenThereIsNoBundle(string body)
    {
        byte[]? bundle = FhirHydrationBundle.Create(Base, Entry, "p1", patientVersion: null, Encoding.UTF8.GetBytes(body));

        bundle.ShouldBeNull();
    }

    [Theory]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":"1"}}""", true)]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":"2"}}""", false)]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":1}}""", false)]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{}}""", false)]
    [InlineData("""{"resourceType":"Patient","id":"p1"}""", false)]
    public void GivenAVersionedRead_WhenCreating_ThenThereIsABundleOnlyWhenThePatientIsThatVersion(string body, bool bundled)
    {
        byte[]? bundle = FhirHydrationBundle.Create(Base, Entry, "p1", patientVersion: "1", Encoding.UTF8.GetBytes(body));

        (bundle is not null).ShouldBe(bundled);
    }

    [Theory]
    [InlineData("""{"subject":{"reference":"Patient/p1/_history/1"}}""", "1")]
    [InlineData("""{"subject":{"reference":"https://fhir.example.org/r4/Patient/p1/_history/v-1.a"}}""", "v-1.a")]
    [InlineData("""{"patient":{"reference":"Patient/p1/_history/7"}}""", "7")]
    [InlineData("""{"subject":[{"reference":"Patient/p1"},{"reference":"Patient/p1/_history/3"}]}""", "3")]
    [InlineData("""{"subject":{"reference":"Patient/p1/_history/1"},"patient":{"reference":"Patient/p1"}}""", "1")]
    [InlineData("""{"subject":{"reference":"Patient/p1/_history/1"},"patient":{"reference":"Patient/p1/_history/1"}}""", "1")]
    [InlineData("""{"subject":{"reference":"Patient/p1/_history/1"},"patient":{"reference":"Patient/p1/_history/2"}}""", null)]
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
    public void GivenTheResourcesSubjectReferences_WhenReadingTheVersionTheyName_ThenItIsTheOneVersionWrittenExactlyForThePatient(
        string members, string? expected)
    {
        string resource = """{"resourceType":"Observation","id":"bp",""" + members[1..];
        FhirHistoryEntry entry = Entry with { Resource = Encoding.UTF8.GetBytes(resource) };

        FhirHydrationBundle.SubjectVersion(Base, entry, "p1").ShouldBe(expected);
    }
}
