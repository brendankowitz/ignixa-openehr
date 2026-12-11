// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Fhir.DataTypes;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

/// <summary>
/// One conversion reads one person's data (D4, ADR 2612 decision 10). When the resources of a source positively name
/// different subjects, nothing of the source is read: no subject is selected and no subset is returned. Subjects that
/// cannot be compared are not a proven conflict.
/// </summary>
public class SourceSubjectTests
{
    private const string Kds = "vendor/openfhir-fixtures/kds/laborbericht/toOpenEHR/input/";

    [Theory]
    [InlineData("""{"reference":"Patient/q"}""")]
    [InlineData("""{"reference":"Patient/x"}""")]
    [InlineData("""{"identifier":{"system":"http://x","value":"other"}}""")]
    [InlineData("""{"reference":"Patient?identifier=http://x|other"}""")]
    public void GivenEntriesPositivelyNamingDifferentSubjects_WhenRead_ThenNoEntryIsRead(string otherSubject)
    {
        var source = SourceFixture.Read($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Patient","id":"p","identifier":[{"system":"http://x","value":"p"}]}},
              {"resource":{"resourceType":"Patient","id":"q"}},
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/p"}}},
              {"resource":{"resourceType":"Condition","subject":{{{{otherSubject}}}}}}]}
            """);

        source.Entries.ShouldBeEmpty();
        source.Select("entry.resource").ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Bundle.entry")]);
        source.Issues[0].Severity.ShouldBe(FhirConnectIssueSeverity.Error);
        source.Fidelity.ShouldBe(Fidelity.Unmapped);
        source.HasFatal.ShouldBeFalse();
    }

    [Theory]
    [InlineData("""{"identifier":{"system":"http://x","value":"p"}}""")]
    [InlineData("""{"reference":"Patient?identifier=http://x|p"}""")]
    [InlineData("""{"reference":"Patient/p","identifier":{"system":"http://x","value":"p"}}""")]
    [InlineData("""{"reference":"https://elsewhere.example/fhir/Patient/p"}""")]
    [InlineData("""{"identifier":{"system":"http://y","value":"z"}}""")]
    [InlineData("""{"display":"someone"}""")]
    public void GivenSubjectsThatAgreeOrCannotBeCompared_WhenRead_ThenTheSourceIsRead(string otherSubject)
    {
        var source = SourceFixture.Read($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Patient","id":"p","identifier":[{"system":"http://x","value":"p"}]}},
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/p"}}},
              {"resource":{"resourceType":"Condition","subject":{{{{otherSubject}}}}}}]}
            """);

        source.Entries.Count.ShouldBe(3);
        source.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAContainedResourceOfAnotherSubject_WhenABareResourceIsRead_ThenNothingIsRead()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Observation","status":"final","subject":{"reference":"Patient/p"},
             "contained":[{"resourceType":"Specimen","id":"s","subject":{"reference":"Patient/q"}}]}
            """);

        source.Entries.ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Observation")]);
    }

    [Fact]
    public void GivenOneSubjectSpelledDifferently_WhenEveryReferenceNamesTheSameEntry_ThenTheSourceIsRead()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"https://a.example/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p"}},
              {"fullUrl":"https://a.example/fhir/Observation/o","resource":{"resourceType":"Observation","id":"o","status":"final","subject":{"reference":"Patient/p"}}},
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"HTTPS://A.EXAMPLE/fhir/Patient/p"}}},
              {"resource":{"resourceType":"AllergyIntolerance","patient":{"reference":"https://a.example/fhir/Patient/p"}}}]}
            """);

        source.Entries.Count.ShouldBe(4);
        source.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("3")]
    [InlineData("4")]
    [InlineData("5")]
    [InlineData("6")]
    [InlineData("7")]
    [InlineData("8")]
    [InlineData("9")]
    [InlineData("10")]
    public void GivenAnMiiLabReportBundle_WhenRead_ThenItIsReadWholeAndEachResultResolvesToAnObservation(string patient)
    {
        var source = SourceFixture.Read(ReadKds($"DiagnosticReport-mii-exa-test-data-patient-{patient}-labreport-1.json"));

        source.Issues.ShouldBeEmpty();
        var report = source.Entries.Single(entry => entry.ResourceType == "DiagnosticReport");
        var results = source.Select("result.resolve()", report.Element);
        results.Count.ShouldBe(source.Select("result", report.Element).Count);
        results.Select(result => result.Owner.ResourceType).Distinct().ShouldBe(["Observation"]);
        results.Select(result => result.Owner).Distinct().Count().ShouldBe(results.Count);
        source.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenTheKdsExampleBundle_WhenRead_ThenItsSpecimenOfAnotherPatientRejectsTheWholeBundle()
    {
        // The vendored example is not R4 (Observation.specimen repeats, Specimen.encounter is R5), and its Specimen's
        // subject identifier differs from the report's: a positive conflict, so nothing is read (D4).
        var source = SourceFixture.Read(ReadKds("KDS_Laborbericht_bundle.json"));

        source.Entries.ShouldBeEmpty();
        source.Codes().ShouldBe([
            (FhirConnectIssueCodes.InvalidValue, "Bundle.entry[2].resource.specimen"),
            (FhirConnectIssueCodes.InvalidValue, "Bundle.entry[3].resource"),
            (FhirConnectIssueCodes.InvalidValue, "Bundle.entry"),
        ]);
    }

    private static JsonObject ReadKds(string file) => JsonNode.Parse(File.ReadAllText(RepoRoot.Combine(Kds + file)))!.AsObject();
}
