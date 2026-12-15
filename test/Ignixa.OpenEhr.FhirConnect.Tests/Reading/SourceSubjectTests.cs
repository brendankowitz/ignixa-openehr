// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Reading;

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
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"https://a.example:443/fhir/Patient/p"}}},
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

    [Theory]
    [InlineData("""{"reference":"Patient/q"}""")]
    [InlineData("""{"reference":"Patient/q/_history/1"}""")]
    public void GivenASubjectThatResolvesThroughAUuidFullUrl_WhenAnotherNamesAnIdentityNotInTheBundle_ThenTheLiteralsStillConflict(string otherSubject)
    {
        var source = SourceFixture.Read($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"urn:uuid:0d4d2f3a-1b2c-4d5e-8f90-a1b2c3d4e5f6","resource":{"resourceType":"Patient","id":"p"}},
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/p"}}},
              {"resource":{"resourceType":"Observation","status":"final","subject":{{{{otherSubject}}}}}}]}
            """);

        source.Entries.ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Bundle.entry")]);
    }

    [Fact]
    public void GivenTwoSpellingsOfOneResolvedSubject_WhenOneIsItsUuidFullUrl_ThenTheyAgree()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"urn:uuid:0d4d2f3a-1b2c-4d5e-8f90-a1b2c3d4e5f6","resource":{"resourceType":"Patient","id":"p"}},
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/p"}}},
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"urn:uuid:0d4d2f3a-1b2c-4d5e-8f90-a1b2c3d4e5f6"}}}]}
            """);

        source.Entries.Count.ShouldBe(3);
        source.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenTwoPatientsWithOneRelativeAlias_WhenSubjectsResolveByDistinctFullUrls_ThenTheBundleIsRejected()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"urn:uuid:10000000-0000-4000-8000-000000000001","resource":{"resourceType":"Patient","id":"p","identifier":[{"system":"http://mrn","value":"1"}]}},
              {"fullUrl":"urn:uuid:10000000-0000-4000-8000-000000000002","resource":{"resourceType":"Patient","id":"p","identifier":[{"system":"http://mrn","value":"2"}]}},
              {"resource":{"resourceType":"Observation","subject":{"reference":"urn:uuid:10000000-0000-4000-8000-000000000001"}}},
              {"resource":{"resourceType":"Observation","subject":{"reference":"urn:uuid:10000000-0000-4000-8000-000000000002"}}}]}
            """);

        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Bundle.entry")]);
        source.Entries.ShouldBeEmpty();
        source.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenTwoNestedBundlesEachWithItsOwnPatientP_WhenTheirIdentifiersDiffer_ThenTheSubjectsConflict()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Bundle","type":"collection","entry":[
                {"resource":{"resourceType":"Patient","id":"p","identifier":[{"system":"http://mrn","value":"1"}]}},
                {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/p"}}}]}},
              {"resource":{"resourceType":"Bundle","type":"collection","entry":[
                {"resource":{"resourceType":"Patient","id":"p","identifier":[{"system":"http://mrn","value":"2"}]}},
                {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/p"}}}]}}]}
            """);

        source.Entries.ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Bundle.entry")]);
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("2", false)]
    public void GivenUnresolvedSubjectsInASharedRestBase_WhenTheirRelativeLiteralsAgree_ThenTheirMrnsMustAgree(string other, bool agrees)
    {
        var source = SourceFixture.Read($$$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Bundle","type":"collection","entry":[
                {"fullUrl":"https://a.example/fhir/Observation/a","resource":{"resourceType":"Observation","id":"a",
                 "subject":{"reference":"Patient/p","identifier":{"system":"http://mrn","value":"1"}}}}]}},
              {"resource":{"resourceType":"Bundle","type":"collection","entry":[
                {"fullUrl":"https://a.example/fhir/Observation/b","resource":{"resourceType":"Observation","id":"b",
                 "subject":{"reference":"Patient/p","identifier":{"system":"http://mrn","value":"{{{{{other}}}}}"}}}}]}}]}
            """);

        if (agrees)
        {
            source.Entries.Count.ShouldBe(2);
            source.Issues.ShouldBeEmpty();
        }
        else
        {
            AssertMixedSubjects(source);
        }
    }

    [Theory]
    [InlineData("Patient/p")]
    [InlineData("https://a.example/fhir/Patient/p")]
    public void GivenOriginsInOneRestBase_WhenEachSubjectResolvesOnlyInItsOwnBundle_ThenDifferentPatientsConflict(string reference)
    {
        string Entry(int n) => $$$$"""
            {"resource":{"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"urn:uuid:10000000-0000-4000-8000-00000000000{{{{n}}}}","resource":{"resourceType":"Patient","id":"p",
               "identifier":[{"system":"http://mrn","value":"{{{{n}}}}"}]}},
              {"fullUrl":"https://a.example/fhir/Observation/o{{{{n}}}}","resource":{"resourceType":"Observation","id":"o{{{{n}}}}",
               "subject":{"reference":"{{{{reference}}}}"}}}
            ]}}
            """;
        var source = SourceFixture.Read($$"""{"resourceType":"Bundle","type":"collection","entry":[{{Entry(1)}},{{Entry(2)}}]}""");

        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Bundle.entry")]);
        source.Entries.ShouldBeEmpty();
        source.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenAnUnresolvedRelativeSubjectInAnotherBundle_WhenCompared_ThenItIsNotComparableWithANestedOne()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Bundle","type":"collection","entry":[
                {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/p"}}}]}},
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/q"}}}]}
            """);

        source.Entries.Count.ShouldBe(2);
        source.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenTwoObservationsEachContainingItsOwnPatientP_WhenTheirIdentifiersDiffer_ThenTheSubjectsConflict()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"#p"},
                 "contained":[{"resourceType":"Patient","id":"p","identifier":[{"system":"http://mrn","value":"1"}]}]}},
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"#p"},
                 "contained":[{"resourceType":"Patient","id":"p","identifier":[{"system":"http://mrn","value":"2"}]}]}}]}
            """);

        source.Entries.ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Bundle.entry")]);
    }

    [Fact]
    public void GivenTwoObservationsEachContainingItsOwnPatientP_WhenTheirIdentifiersAgree_ThenTheSourceIsRead()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"#p"},
                 "contained":[{"resourceType":"Patient","id":"p","identifier":[{"system":"http://mrn","value":"1"}]}]}},
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"#p"},
                 "contained":[{"resourceType":"Patient","id":"p","identifier":[{"system":"http://mrn","value":"1"}]}]}}]}
            """);

        source.Entries.Count.ShouldBe(2);
        source.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenOneLargeIdentifierNamedByAThousandSubjects_WhenRead_ThenItsFactIsBuiltOnce()
    {
        // A Patient with one 512 KiB identifier value, and 1,000 Observations naming it.
        var value = new string('v', 512 * 1024);
        var entries = Enumerable.Range(0, 1_000)
            .Select(_ => """{"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/p"}}}""")
            .Prepend("""{"resource":{"resourceType":"Patient","id":"p","identifier":[{"system":"http://x","value":" """.TrimEnd() + value + "\"}]}}");
        var json = SourceFixture.Parse("""{"resourceType":"Bundle","type":"collection","entry":[""" + string.Join(",", entries) + "]}");
        _ = SourceFixture.Read("""{"resourceType":"Patient"}""");

        var start = GC.GetAllocatedBytesForCurrentThread();
        var source = SourceFixture.Read(json);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - start;

        source.Entries.Count.ShouldBe(1_001);
        source.Issues.ShouldBeEmpty();
        bytes.ShouldBeLessThan(64L * 1024 * 1024);
    }

    [Fact]
    public void GivenAnOverlongLocalSubjectReference_WhenItsContainerHoldsManyResources_ThenItIsNotCopiedPerCandidate()
    {
        var contained = string.Join(",", Enumerable.Range(0, 256).Select(i => $$"""{"resourceType":"Patient","id":"c{{i}}"}"""));
        var json = SourceFixture.Parse("""{"resourceType":"Observation","status":"final","subject":{"reference":"#""" + new string('a', 512 * 1024)
            + "\"},\"contained\":[" + contained + "]}");
        _ = SourceFixture.Read("""{"resourceType":"Patient"}""");

        var start = GC.GetAllocatedBytesForCurrentThread();
        var source = SourceFixture.Read(json);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - start;

        source.Entries.ShouldHaveSingleItem();
        source.Select("subject.resolve()", source.Entries[0].Element).ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.UnresolvedReference, "Observation.subject")]);
        bytes.ShouldBeLessThan(64L * 1024 * 1024);
    }

    [Fact]
    public void GivenASubjectLookupThatMisses_WhenTheSourceIsRead_ThenItIsChargedToTheCallsReferenceResolutions()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Patient","id":"p"}},
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/missing"},"focus":[{"reference":"Patient/p"}]}}]}
            """);
        var focus = source.Select("focus", source.Entries[1].Element).ShouldHaveSingleItem();

        // The subject lookup was the first of the call's 4,096 resolutions.
        for (var attempt = 2; attempt <= 4_096; attempt++)
        {
            source.Resolve(focus, null, ReferenceTrail.Empty, SourceFixture.Origin).ShouldNotBeNull();
        }

        source.Resolve(focus, null, ReferenceTrail.Empty, SourceFixture.Origin).ShouldBeNull();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.MappingLimit, "Bundle.entry[1].resource.focus[0]")]);
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(400, false)]
    public void GivenSubjectsThatOnlyPairwiseComparisonCanTellApart_WhenComparingThemExceedsTheWorkBudget_ThenNothingIsRead(int observations, bool read)
    {
        // Every Observation names Patient/p (not in the Bundle) and its own system x/i; Patient/q has one identifier
        // from every system. Each pair shares a fact, but no fact is shared by all, so each subject is compared with
        // all others: about 2 × n² steps.
        var identifiers = string.Join(",", Enumerable.Range(0, observations).Select(i => $$"""{"system":"http://x/{{i}}","value":"v"}"""));
        var entries = Enumerable.Range(0, observations)
            .Select(i => """{"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/p","identifier":{"system":"http://x/""" + i + "\",\"value\":\"v\"}}}}")
            .Append("""{"resource":{"resourceType":"Patient","id":"q","identifier":[""" + identifiers + "]}}")
            .Append("""{"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/q"}}}""");

        var source = SourceFixture.Read($$"""{"resourceType":"Bundle","type":"collection","entry":[{{string.Join(",", entries)}}]}""");

        source.Entries.Count.ShouldBe(read ? observations + 2 : 0);
        source.Codes().ShouldBe(read ? [] : [(FhirConnectIssueCodes.InputLimit, "Bundle.entry")]);
        source.Fidelity.ShouldBe(read ? Fidelity.Lossless : Fidelity.Unmapped);
    }

    [Fact]
    public void GivenManySubjectsOfDistinctIdentifierSystems_WhenRead_ThenNoneIsComparedWithAnotherAndTheSourceIsRead()
    {
        var entries = Enumerable.Range(0, 800)
            .Select(i => """{"resource":{"resourceType":"Observation","status":"final","subject":{"identifier":{"system":"http://x/""" + i + "\",\"value\":\"v\"}}}}");

        var source = SourceFixture.Read($$"""{"resourceType":"Bundle","type":"collection","entry":[{{string.Join(",", entries)}}]}""");

        source.Entries.Count.ShouldBe(800);
        source.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("""{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/a"}}""", """{"resourceType":"Account","status":"active","subject":[{"reference":"Patient/b"}]}""")]
    [InlineData("""{"resourceType":"Account","status":"active","subject":[{"reference":"Patient/a"}]}""", """{"resourceType":"Account","status":"active","subject":[{"reference":"Patient/b"}]}""")]
    [InlineData("""{"resourceType":"Account","status":"active","subject":[{"reference":"Patient/a"},{"reference":"Patient/b"}]}""", """{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/a"}}""")]
    [InlineData("""{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/a"}}""", """{"resourceType":"Contract","subject":[{"reference":"Patient/a"},{"reference":"Patient/b"}]}""")]
    public void GivenARepeatingSubjectMemberNamingAnotherSubject_WhenRead_ThenNoEntryIsRead(string first, string second)
    {
        var source = SourceFixture.Read($$"""{"resourceType":"Bundle","type":"collection","entry":[{"resource":{{first}}},{"resource":{{second}}}]}""");

        source.Entries.ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Bundle.entry")]);
        source.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenARepeatingSubjectMemberNamingTheSameSubject_WhenRead_ThenTheSourceIsRead()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/a"}}},
              {"resource":{"resourceType":"Account","status":"active","subject":[{"reference":"Patient/a"},{"reference":"Patient/a"}]}}]}
            """);

        source.Entries.Count.ShouldBe(2);
        source.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenARepeatingSubjectMemberWhoseRepetitionsCostMoreThanTheWork_WhenRead_ThenNothingIsRead()
    {
        // 80 repetitions resolve to one Patient with 2,000 identifiers: each costs about 4,000 steps of the 250,000.
        const string subject = "urn:uuid:9b1c3f52-1d1e-4a5b-8c3d-2e4f5a6b7c8d";
        var identifiers = string.Join(",", Enumerable.Range(0, 2_000).Select(i => $$"""{"system":"urn:example:id","value":"v{{i}}"}"""));
        var subjects = string.Join(",", Enumerable.Repeat($$"""{"reference":"{{subject}}"}""", 80));

        var source = SourceFixture.Read($$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"{{{subject}}}","resource":{"resourceType":"Patient","id":"p","identifier":[{{{identifiers}}}]}},
              {"resource":{"resourceType":"Account","status":"active","subject":[{{{subjects}}}]}}]}
            """);

        source.Entries.ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InputLimit, "Bundle.entry")]);
    }

    [Theory]
    [InlineData("""{"resourceType":"Account","status":"active","subject":[{"reference":"Patient/b"},null]}""")]
    [InlineData("""{"resourceType":"Account","status":"active","subject":[{"reference":"Patient/b"},5]}""")]
    [InlineData("""{"resourceType":"Account","status":"active","subject":{"reference":"Patient/b"}}""")]
    [InlineData("""{"resourceType":"Observation","status":"final","subject":"Patient/b"}""")]
    [InlineData("""{"resourceType":"Observation","status":"final","subject":{"reference":5}}""")]
    [InlineData("""{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/a","identifier":{"value":5}}}""")]
    public void GivenASubjectAdmissionDropped_WhenRead_ThenOneSubjectIsNotEstablishedAndNoEntryIsRead(string other)
    {
        var source = SourceFixture.Read($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/a"}}},
              {"resource":{{{{other}}}}}]}
            """);

        source.Entries.ShouldBeEmpty();
        source.Codes()[^1].ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
        source.Issues[^1].Message.ShouldBe("a subject or patient of the source, the resource one names, or an identifier of that resource cannot be read, so one subject is not established and none of the source is read");
        source.Issues[^1].Severity.ShouldBe(FhirConnectIssueSeverity.Error);
        source.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenMoreDroppedElementsThanAreRetained_WhenRead_ThenOneSubjectIsNotEstablishedAndNothingIsRead()
    {
        var notes = string.Join(",", Enumerable.Range(0, SourceLimits.MaxRejectedPositions + 1).Select(i => "{\"text\":" + i.ToString(CultureInfo.InvariantCulture) + "}"));

        var source = SourceFixture.Read("""{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/a"},"note":[""" + notes + "]}");

        source.Entries.ShouldBeEmpty();
        source.Codes().ShouldContain((FhirConnectIssueCodes.InputLimit, "Observation"));
        source.Codes().ShouldContain((FhirConnectIssueCodes.InvalidValue, "Observation"));
    }

    [Fact]
    public void GivenADroppedElementOutsideEverySubject_WhenRead_ThenTheSourceIsRead()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/a"},"issued":5}}]}
            """);

        source.Entries.ShouldHaveSingleItem();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Bundle.entry[0].resource.issued")]);
    }

    [Theory]
    [InlineData("""{"sytem":"urn:x","value":"7"}""", """{"sytem":"urn:y","value":"7"}""")]
    [InlineData("""{"system":5,"value":"7"}""", """{"system":6,"value":"7"}""")]
    [InlineData("""{"system":"urn:x","value":"7","period":5}""", """{"system":"urn:x","value":"7"}""")]
    public void GivenTwoPatientsWhoseIdentifiersAdmissionTookAMemberFrom_WhenEachIsNamedBySubjects_ThenOneSubjectIsNotEstablished(string first, string second)
    {
        var source = SourceFixture.Read(TwoPatients(first, second));

        source.Entries.ShouldBeEmpty();
        source.Codes()[^1].ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
        source.Issues[^1].Severity.ShouldBe(FhirConnectIssueSeverity.Error);
        source.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenAPatientWhoseIdentifierElementAdmissionDropped_WhenNamedBySubjects_ThenOneSubjectIsNotEstablished()
    {
        var source = SourceFixture.Read(TwoPatients("""{"system":"urn:x","value":"7"}""", """{"system":"urn:x","value":"7"}""").Replace("\"identifier\":[{\"system\":\"urn:x\",\"value\":\"7\"}]}},{\"fullUrl\":\"http://x.example/fhir/Patient/b\"", "\"identifier\":{\"system\":\"urn:x\",\"value\":\"7\"}}},{\"fullUrl\":\"http://x.example/fhir/Patient/b\"", StringComparison.Ordinal));

        source.Entries.ShouldBeEmpty();
        source.Codes()[^1].ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
    }

    [Theory]
    [InlineData("""{"system":"urn:x","value":"7"}""", """{"system":"urn:y","value":"7"}""", false)]
    [InlineData("""{"system":"urn:x","value":"7"}""", """{"system":"urn:x","value":"7"}""", true)]
    [InlineData("""{"value":"7"}""", """{"value":"7"}""", false)]
    [InlineData("""{"value":"7"}""", """{"system":"urn:x","value":"7"}""", false)]
    public void GivenTwoPatientsWithWholeIdentifiers_WhenEachIsNamedBySubjects_ThenOnlyAnIdentifierWithASystemDecides(string first, string second, bool read)
    {
        var source = SourceFixture.Read(TwoPatients(first, second));

        source.Entries.Count.ShouldBe(read ? 4 : 0);
        source.Codes().ShouldBe(read ? [] : [(FhirConnectIssueCodes.InvalidValue, "Bundle.entry")]);
    }

    [Fact]
    public void GivenTwoSubjectReferencesNamingDifferentPatientsWithOneValueOnlyIdentifier_WhenRead_ThenTheyAreNotMerged()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/a","identifier":{"value":"7"}}}},
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/b","identifier":{"value":"7"}}}}]}
            """);

        source.Entries.ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Bundle.entry")]);
    }

    [Theory]
    [InlineData("1", "2")]
    [InlineData("7", "7")]
    public void GivenTwoSubjectsKnownOnlyByIdentifiersWithoutASystem_WhenRead_ThenTheyConflictAndNothingIsRead(string first, string second)
    {
        // Each is someone, and nothing shows them to be the same person: a value-only identifier conflicts, never merges.
        string Entry(string value) => "{\"resource\":{\"resourceType\":\"Observation\",\"status\":\"final\",\"subject\":{\"identifier\":{\"value\":\"" + value + "\"}}}}";
        var source = SourceFixture.Read("{\"resourceType\":\"Bundle\",\"type\":\"collection\",\"entry\":[" + Entry(first) + "," + Entry(second) + "]}");

        source.Entries.ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Bundle.entry")]);
        source.Issues[0].Message.ShouldBe("the resources of the source name more than one subject, so none of them is read");
    }

    [Fact]
    public void GivenTwoSubjectsWithOneLiteralReferenceAndValueOnlyIdentifiers_WhenRead_ThenTheLiteralDecidesAndTheSourceIsRead()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/a","identifier":{"value":"1"}}}},
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/a","identifier":{"value":"2"}}}}]}
            """);

        source.Entries.Count.ShouldBe(2);
        source.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenOneSubjectKnownOnlyByAValueOnlyIdentifier_WhenTheOtherHasASystemIdentifier_ThenTheyAreNotComparable()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","status":"final","subject":{"identifier":{"value":"1"}}}},
              {"resource":{"resourceType":"Observation","status":"final","subject":{"identifier":{"system":"urn:x","value":"2"}}}}]}
            """);

        source.Entries.Count.ShouldBe(2);
        source.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(4_095, FhirConnectIssueCodes.InvalidValue)]
    [InlineData(4_096, FhirConnectIssueCodes.InputLimit)]
    [InlineData(4_097, FhirConnectIssueCodes.InputLimit)]
    public void GivenSubjectRepetitionsThatSpendTheReferenceResolutions_WhenALaterSubjectNamesAnotherPatient_ThenTheSourceIsRefused(int repetitions, string code)
    {
        // R11d, with distinct literals since R11e (m) looks a repeated literal up once: an Account names its contained
        // Patient p and then distinct Patients the source does not hold, all with one MRN; an Observation names
        // Patient/b. Below the 4,096 resolutions Patient/b conflicts with them; once they are spent, Patient/b cannot be
        // looked up, so the source is refused as a limit instead.
        var subjects = string.Join(",", Enumerable.Range(0, repetitions).Select(i => i == 0
            ? """{"reference":"#p","identifier":{"system":"urn:mrn","value":"1"}}"""
            : "{\"reference\":\"Patient/x" + i.ToString(CultureInfo.InvariantCulture) + "\",\"identifier\":{\"system\":\"urn:mrn\",\"value\":\"1\"}}"));
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"http://x.example/fhir/Account/acc","resource":{"resourceType":"Account","id":"acc","status":"active",
                "contained":[{"resourceType":"Patient","id":"p"}],"subject":[
            """ + subjects + """
            ]}},
              {"fullUrl":"http://x.example/fhir/Patient/b","resource":{"resourceType":"Patient","id":"b"}},
              {"fullUrl":"http://x.example/fhir/Observation/o","resource":{"resourceType":"Observation","id":"o","status":"final","subject":{"reference":"Patient/b"}}}]}
            """);

        source.Entries.ShouldBeEmpty();
        source.Codes().ShouldBe([(code, "Bundle.entry")]);
        source.Issues[0].Severity.ShouldBe(FhirConnectIssueSeverity.Error);
    }

    [Fact]
    public void GivenIdenticalSubjectRepetitionsBeyondTheResolutions_WhenALaterSubjectNamesAContainedPatient_ThenTheyAreComparedAndConflict()
    {
        // R11e (m), replacing the R11d cached-repetition case: Patient/b repeated past the 4,096 resolutions is looked up
        // once, so the Observation's #p is still looked up and the two patients conflict.
        var subjects = string.Join(",", Enumerable.Repeat("""{"reference":"Patient/b"}""", SourceLimits.MaxDereferences + 1_000));
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"http://x.example/fhir/Patient/b","resource":{"resourceType":"Patient","id":"b"}},
              {"fullUrl":"http://x.example/fhir/Account/acc","resource":{"resourceType":"Account","id":"acc","status":"active","subject":[
            """ + subjects + """
            ]}},
              {"fullUrl":"http://x.example/fhir/Observation/o","resource":{"resourceType":"Observation","id":"o","status":"final",
                "contained":[{"resourceType":"Patient","id":"p"}],"subject":{"reference":"#p"}}}]}
            """);

        source.Entries.ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Bundle.entry")]);
        source.Issues[0].Message.ShouldBe("the resources of the source name more than one subject, so none of them is read");
    }

    [Fact]
    public void GivenAContainedPatientRepeatedBeyondTheResolutions_WhenALaterSubjectNamesAnotherPatient_ThenTheyAreComparedAndConflict()
    {
        // Kite's R11d probe past the budget: #p is looked up once, so Patient/b is still looked up.
        var subjects = string.Join(",", Enumerable.Repeat("""{"reference":"#p"}""", SourceLimits.MaxDereferences + 1_000));
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"http://x.example/fhir/Account/acc","resource":{"resourceType":"Account","id":"acc","status":"active",
                "contained":[{"resourceType":"Patient","id":"p"}],"subject":[
            """ + subjects + """
            ]}},
              {"fullUrl":"http://x.example/fhir/Patient/b","resource":{"resourceType":"Patient","id":"b"}},
              {"fullUrl":"http://x.example/fhir/Observation/o","resource":{"resourceType":"Observation","id":"o","status":"final","subject":{"reference":"Patient/b"}}}]}
            """);

        source.Entries.ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Bundle.entry")]);
    }

    [Fact]
    public void GivenASinglePatientAccountWithMoreRepetitionsThanResolutions_WhenRead_ThenItIsRead()
    {
        var subjects = string.Join(",", Enumerable.Repeat("""{"reference":"Patient/b"}""", SourceLimits.MaxDereferences + 1_000));
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"http://x.example/fhir/Patient/b","resource":{"resourceType":"Patient","id":"b"}},
              {"fullUrl":"http://x.example/fhir/Account/acc","resource":{"resourceType":"Account","id":"acc","status":"active","subject":[
            """ + subjects + """
            ]}},
              {"fullUrl":"http://x.example/fhir/Observation/o","resource":{"resourceType":"Observation","id":"o","status":"final","subject":{"reference":"Patient/b"}}}]}
            """);

        source.Entries.Count.ShouldBe(3);
        source.Issues.ShouldBeEmpty();
    }
    [Theory]
    [InlineData("""{"fullUrl":"http://x.example/fhir/Patient/b","resource":{"resourceType":"Patient","id":"b","meta":{"versionId":5}}}""")]
    [InlineData("""{"fullUrl":"http://x.example/fhir/Patient/c","resource":{"resourceType":"Patient","id":"b"}}""")]
    [InlineData("""{"fullUrl":"http://x.example/fhir/Patient/b","resource":{"resourceType":"Patient","id":5}}""")]
    public void GivenASubjectNamingAPatientAdmissionDidNotRead_WhenAnotherSubjectNamesAContainedPatient_ThenOneSubjectIsNotEstablished(string patient)
    {
        // Patient/b was supplied, so it is someone; read, it would conflict with p. Not read (its metadata has no R4 form,
        // its fullUrl names another resource, its id cannot be read), it must not be taken for a literal naming nothing.
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"http://x.example/fhir/Account/acc","resource":{"resourceType":"Account","id":"acc","status":"active",
                "contained":[{"resourceType":"Patient","id":"p"}],"subject":[{"reference":"#p"}]}},
            """ + patient + """
            ,
              {"fullUrl":"http://x.example/fhir/Observation/o","resource":{"resourceType":"Observation","id":"o","status":"final","subject":{"reference":"Patient/b"}}}]}
            """);

        source.Entries.ShouldBeEmpty();
        source.Codes()[^1].ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
        source.Issues[^1].Message.ShouldBe("a subject or patient of the source, the resource one names, or an identifier of that resource cannot be read, so one subject is not established and none of the source is read");
    }

    [Fact]
    public void GivenTheOnlySubjectNamingAPatientAdmissionDidNotRead_WhenRead_ThenTheSourceIsRead()
    {
        // One person, unknown: nothing to tell apart.
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"http://x.example/fhir/Patient/b","resource":{"resourceType":"Patient","id":"b","meta":{"versionId":5}}},
              {"fullUrl":"http://x.example/fhir/Observation/o","resource":{"resourceType":"Observation","id":"o","status":"final","subject":{"reference":"Patient/b"}}},
              {"fullUrl":"http://x.example/fhir/Observation/o2","resource":{"resourceType":"Observation","id":"o2","status":"final","subject":{"reference":"Patient/b"}}}]}
            """);

        source.Entries.Count.ShouldBe(2);
    }

    [Fact]
    public void GivenASubjectNamingAPatientTheSourceDoesNotHold_WhenAnotherSubjectNamesAContainedPatient_ThenTheyAreNotComparable()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"http://x.example/fhir/Account/acc","resource":{"resourceType":"Account","id":"acc","status":"active",
                "contained":[{"resourceType":"Patient","id":"p"}],"subject":[{"reference":"#p"}]}},
              {"fullUrl":"http://x.example/fhir/Observation/o","resource":{"resourceType":"Observation","id":"o","status":"final","subject":{"reference":"Patient/b"}}}]}
            """);

        source.Entries.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData("""{"sytem":"urn:x","value":"7"}""", null, "Unreadable")]
    [InlineData("""{"system":5,"value":"7"}""", null, "Unreadable")]
    [InlineData("""{"system":"urn:x","value":"1"}""", """{"system":"urn:x","value":"2"}""", "Several")]
    [InlineData("""{"system":"urn:x","value":"1"}""", """{"system":"urn:x","value":"1"}""", "One")]
    public void GivenASubjectResolvingToAResourceWithASingleIdentifier_WhenRead_ThenItIsHeldToTheIdentifierRules(string identifier, string? other, string expected)
    {
        // A Contract's subject may be any resource; a Composition's identifier is 0..1, not an array.
        var observation = other is null ? string.Empty
            : ",{\"fullUrl\":\"http://x.example/fhir/Observation/o\",\"resource\":{\"resourceType\":\"Observation\",\"id\":\"o\",\"status\":\"final\",\"subject\":{\"identifier\":" + other + "}}}";
        var source = SourceFixture.Read("{\"resourceType\":\"Bundle\",\"type\":\"collection\",\"entry\":["
            + "{\"fullUrl\":\"http://x.example/fhir/Composition/a\",\"resource\":{\"resourceType\":\"Composition\",\"id\":\"a\",\"identifier\":" + identifier + "}},"
            + "{\"fullUrl\":\"http://x.example/fhir/Contract/c\",\"resource\":{\"resourceType\":\"Contract\",\"id\":\"c\",\"subject\":[{\"reference\":\"Composition/a\"}]}}"
            + observation + "]}");

        if (expected == "One")
        {
            source.Entries.Count.ShouldBe(3);
            source.Issues.ShouldBeEmpty();
            return;
        }

        source.Entries.ShouldBeEmpty();
        source.Codes()[^1].ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
        source.Issues[^1].Message.ShouldBe(expected == "Several"
            ? "the resources of the source name more than one subject, so none of them is read"
            : "a subject or patient of the source, the resource one names, or an identifier of that resource cannot be read, so one subject is not established and none of the source is read");
    }

    [Theory]
    [InlineData("""{"reference":"#p"}""", "\"contained\":[{\"resourceType\":\"Patient\",\"id\":\"p\"}],")]
    [InlineData("""{"reference":"Patient/b"}""", "")]
    public void GivenASubjectNamingTwoReadPatientsAtOnce_WhenAnotherSubjectIsDistinct_ThenOneSubjectIsNotEstablished(string other, string contained)
    {
        // Two read entries claim Patient/a with different identifiers: which person the literal names is unknown.
        var source = SourceFixture.Read(AmbiguousPatients(
            """{"fullUrl":"http://x.example/fhir/Observation/o1","resource":{"resourceType":"Observation","id":"o1","status":"final","subject":{"reference":"Patient/a"}}}""",
            """{"fullUrl":"http://x.example/fhir/Observation/o2","resource":{"resourceType":"Observation","id":"o2","status":"final",""" + contained + "\"subject\":" + other + "}}"));

        source.Entries.ShouldBeEmpty();
        source.Codes()[^1].ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
        source.Issues[^1].Message.ShouldBe("a subject or patient of the source, the resource one names, or an identifier of that resource cannot be read, so one subject is not established and none of the source is read");
    }

    [Fact]
    public void GivenSubjectsNamingTwoReadPatientsAtOnceByOneLiteral_WhenNoOtherSubjectIsDistinct_ThenTheSourceIsRead()
    {
        var source = SourceFixture.Read(AmbiguousPatients(
            """{"fullUrl":"http://x.example/fhir/Observation/o1","resource":{"resourceType":"Observation","id":"o1","status":"final","subject":{"reference":"Patient/a"}}}""",
            """{"fullUrl":"http://x.example/fhir/Observation/o2","resource":{"resourceType":"Observation","id":"o2","status":"final","subject":{"reference":"Patient/a"}}}"""));

        source.Entries.Count.ShouldBe(5);
        source.Codes().ShouldNotContain((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
    }

    // Two read Patient entries with one identity (the same fullUrl) and different identifiers, then the given entries.
    private static string AmbiguousPatients(params string[] entries) =>
        "{\"resourceType\":\"Bundle\",\"type\":\"collection\",\"entry\":["
        + "{\"fullUrl\":\"http://x.example/fhir/Patient/a\",\"resource\":{\"resourceType\":\"Patient\",\"id\":\"a\",\"identifier\":[{\"system\":\"urn:x\",\"value\":\"1\"}]}},"
        + "{\"fullUrl\":\"http://x.example/fhir/Patient/a\",\"resource\":{\"resourceType\":\"Patient\",\"id\":\"a\",\"identifier\":[{\"system\":\"urn:x\",\"value\":\"2\"}]}},"
        + "{\"fullUrl\":\"http://x.example/fhir/Patient/b\",\"resource\":{\"resourceType\":\"Patient\",\"id\":\"b\"}},"
        + string.Join(",", entries) + "]}";

    [Theory]
    [InlineData("ambiguous")]
    [InlineData("not-read")]
    [InlineData("identity-unknown")]
    [InlineData("hit")]
    public void GivenTwoNestedBundlesWhosePatientPNamesDifferentPeople_WhenEachLookupFailsOrHits_ThenTheSourceIsRefused(string shape)
    {
        // R11e: each nested Bundle answers Patient/p from its own no-base index. A failed lookup is still that Bundle's
        // Patient/p, never one identity across both Bundles, so MRN A and MRN B are never merged.
        string Nested(int n, string mrn)
        {
            string Patient(int i, string extra) => "{\"fullUrl\":\"urn:uuid:10000000-0000-4000-8000-0000000000" + n.ToString(CultureInfo.InvariantCulture) + i.ToString(CultureInfo.InvariantCulture)
                + "\",\"resource\":{\"resourceType\":\"Patient\",\"id\":\"p\"," + extra + "\"identifier\":[{\"system\":\"urn:mrn\",\"value\":\"" + mrn + "\"}]}}";
            var patients = shape switch
            {
                "ambiguous" => Patient(1, string.Empty) + "," + Patient(2, string.Empty),
                "not-read" => Patient(1, "\"meta\":{\"versionId\":5},"),
                "identity-unknown" => Patient(1, string.Empty) + """,{"resource":{"resourceType":"Basic","id":5}}""",
                _ => Patient(1, string.Empty),
            };
            return "{\"resource\":{\"resourceType\":\"Bundle\",\"type\":\"collection\",\"entry\":[" + patients
                + ",{\"fullUrl\":\"http://x.example/fhir/Observation/o" + n.ToString(CultureInfo.InvariantCulture)
                + "\",\"resource\":{\"resourceType\":\"Observation\",\"id\":\"o" + n.ToString(CultureInfo.InvariantCulture) + "\",\"status\":\"final\",\"subject\":{\"reference\":\"Patient/p\"}}}]}}";
        }

        var source = SourceFixture.Read("{\"resourceType\":\"Bundle\",\"type\":\"collection\",\"entry\":[" + Nested(1, "A") + "," + Nested(2, "B") + "]}");

        source.Entries.ShouldBeEmpty();
        source.Codes().ShouldNotContain(code => code.Item2 != null && code.Item2.EndsWith(".fullUrl", StringComparison.Ordinal));
        source.Codes()[^1].ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
        source.Issues[^1].Severity.ShouldBe(FhirConnectIssueSeverity.Error);
    }

    [Theory]
    [InlineData("Patient/p/%5Fhistory/1")]
    [InlineData("Patient/%70")]
    [InlineData("Patient?identifier=urn:mrn%7CB")]
    [InlineData("Patient?identifier=urn:mrn|B&active=true")]
    [InlineData("Patient?identifier=urn:mrn|B&identifier=urn:mrn|C")]
    [InlineData("Patient?name=B")]
    [InlineData("Patient?identifier=urn:mrn")]
    [InlineData("Patient?identifier=urn:mrn|")]
    [InlineData("Patient?identifier=|B")]
    [InlineData("Patient?identifier=urn:mrn|B|C")]
    [InlineData("Patient?identifier=urn:mrn|B,C")]
    [InlineData("Patient?identifier=urn:mrn|B+C")]
    [InlineData("Patient?identifier=urn:mrn,other|B")]
    [InlineData("Patient?identifier=urn:mrn+other|B")]
    public void GivenASubjectLiteralTheCheckCannotIdentify_WhenAnotherSubjectNamesAContainedPatient_ThenOneSubjectIsNotEstablished(string literal)
    {
        // DECISION p11 R11e (o): an escape in its type, id or history segment, or a search form other than exactly
        // Type?identifier=system|value, cannot be identified without decoding it; it is never decoded.
        var source = SourceFixture.Read(BesideContained(literal));

        source.Entries.ShouldBeEmpty();
        source.Codes()[^1].ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
        source.Issues[^1].Message.ShouldBe("a subject or patient of the source, the resource one names, or an identifier of that resource cannot be read, so one subject is not established and none of the source is read");
    }

    [Theory]
    [InlineData("Patient/p/%5Fhistory/1")]
    [InlineData("Patient?identifier=urn:mrn%7CB")]
    [InlineData("Patient?identifier=urn:mrn|B&active=true")]
    [InlineData("./Patient/p")]
    public void GivenASubjectLiteralTheCheckCannotIdentify_WhenItStandsAlone_ThenTheSourceIsRead(string literal)
    {
        var source = SourceFixture.Read("{\"resourceType\":\"Bundle\",\"type\":\"collection\",\"entry\":["
            + "{\"resource\":{\"resourceType\":\"Observation\",\"status\":\"final\",\"subject\":{\"reference\":\"" + literal + "\"}}},"
            + "{\"resource\":{\"resourceType\":\"Observation\",\"status\":\"final\",\"subject\":{\"reference\":\"" + literal + "\"}}}]}");

        source.Entries.Count.ShouldBe(2);
        source.Codes().ShouldNotContain((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
    }

    [Fact]
    public void GivenTheRecognizedSearchForm_WhenBesideAContainedPatientWithTheSameIdentifier_ThenItIsReadAsWrittenAndAgrees()
    {
        var source = SourceFixture.Read(BesideContained("Patient?identifier=urn:mrn|B", ""","identifier":[{"system":"urn:mrn","value":"B"}]"""));

        source.Entries.Count.ShouldBe(2);
        source.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("http://a.example/fhir/", "http://b.example/fhir/", "Patient/%70")]
    [InlineData("http://a.example/%7E/", "http://a.example/~/", "Patient/%70")]
    [InlineData("http://a.example/%7E/", "http://a.example/~/", "./Patient/p")]
    public void GivenIdenticalOpaqueRelativeSubjectsInDifferentRawRestBases_WhenRead_ThenOneSubjectIsNotEstablished(string first, string second, string literal)
    {
        var source = SourceFixture.Read($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"{{{{first}}}}Patient/p","resource":{"resourceType":"Patient","id":"p","identifier":[{"system":"urn:mrn","value":"A"}]}},
              {"fullUrl":"{{{{second}}}}Patient/p","resource":{"resourceType":"Patient","id":"p","identifier":[{"system":"urn:mrn","value":"B"}]}},
              {"fullUrl":"{{{{first}}}}Observation/a","resource":{"resourceType":"Observation","id":"a","subject":{"reference":"{{{{literal}}}}"}}},
              {"fullUrl":"{{{{second}}}}Observation/b","resource":{"resourceType":"Observation","id":"b","subject":{"reference":"{{{{literal}}}}"}}}]}
            """);

        source.Entries.ShouldBeEmpty();
        source.Codes()[^1].ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
    }

    [Fact]
    public void GivenAnEscapedLocalSubjectBesideAnotherMrn_WhenRead_ThenOneSubjectIsNotEstablished()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","contained":[{"resourceType":"Patient","id":"p","identifier":[{"system":"urn:mrn","value":"A"}]}],"subject":{"reference":"#%70"}}},
              {"resource":{"resourceType":"Observation","subject":{"identifier":{"system":"urn:mrn","value":"B"}}}}]}
            """);

        source.Entries.ShouldBeEmpty();
        source.Codes()[^1].ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
    }

    [Fact]
    public void GivenNestedBundlesWithOneAbsolutePatientUrlAndDifferentMrns_WhenRead_ThenSubjectsConflict()
    {
        static string Nested(string mrn) => $$$$"""
            {"resource":{"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"http://x.example/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p","identifier":[{"system":"urn:mrn","value":"{{{{mrn}}}}"}]}},
              {"resource":{"resourceType":"Observation","subject":{"reference":"http://x.example/fhir/Patient/p"}}}]}}
            """;

        var source = SourceFixture.Read("""{"resourceType":"Bundle","type":"collection","entry":[""" + Nested("A") + "," + Nested("B") + "]}");

        AssertMixedSubjects(source);
    }

    [Fact]
    public void GivenVersionedSubjectsWithOneVersionlessUrlAndDifferentMrns_WhenRead_ThenSubjectsConflict()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"http://x.example/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p","meta":{"versionId":"1"},"identifier":[{"system":"urn:mrn","value":"A"}]}},
              {"fullUrl":"http://x.example/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p","meta":{"versionId":"2"},"identifier":[{"system":"urn:mrn","value":"B"}]}},
              {"resource":{"resourceType":"Observation","subject":{"reference":"http://x.example/fhir/Patient/p/_history/1"}}},
              {"resource":{"resourceType":"Observation","subject":{"reference":"http://x.example/fhir/Patient/p/_history/2"}}}]}
            """);

        AssertMixedSubjects(source);
    }

    [Theory]
    [InlineData("ambiguous", "Patient/p")]
    [InlineData("ambiguous", "http://x.example/fhir/Patient/p")]
    [InlineData("not-read", "Patient/p")]
    [InlineData("not-read", "http://x.example/fhir/Patient/p")]
    [InlineData("identity-unknown", "http://x.example/fhir/Patient/p")]
    public void GivenFailedFullUrlClaimsInDifferentBundles_WhenRead_ThenTheyAreNotOneSubject(string failure, string literal)
    {
        string Nested(string mrn)
        {
            var meta = failure == "not-read" ? """ "meta":{"versionId":5},""" : string.Empty;
            var patient = $$$$"""
                {"fullUrl":"http://x.example/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p",{{{{meta}}}}"identifier":[{"system":"urn:mrn","value":"{{{{mrn}}}}"}]}}
                """;
            var patients = failure switch
            {
                "ambiguous" => patient + "," + patient,
                "identity-unknown" => patient + """,{"resource":{"resourceType":"Basic","id":5}}""",
                _ => patient,
            };
            return $$$$"""
                {"resource":{"resourceType":"Bundle","type":"collection","entry":[{{{{patients}}}},
                  {"fullUrl":"http://x.example/fhir/Observation/o","resource":{"resourceType":"Observation","id":"o","subject":{"reference":"{{{{literal}}}}"}}}]}}
                """;
        }

        var source = SourceFixture.Read("""{"resourceType":"Bundle","type":"collection","entry":[""" + Nested("A") + "," + Nested("B") + "]}");

        source.Entries.ShouldBeEmpty();
        source.Codes()[^1].ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
    }

    [Fact]
    public void GivenTwoAmbiguousVersionsOfANoBaseAlias_WhenRead_ThenTheyAreNotTheSameUnknownSubject()
    {
        static string Candidates(string version, string mrn)
        {
            var patient = $$$$"""
                {"resource":{"resourceType":"Patient","id":"p","meta":{"versionId":"{{{{version}}}}"},"identifier":[{"system":"urn:mrn","value":"{{{{mrn}}}}"}]}}
                """;
            return patient + "," + patient;
        }

        var source = SourceFixture.Read($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[{{{{Candidates("1", "A")}}}},{{{{Candidates("2", "B")}}}},
              {"resource":{"resourceType":"Observation","subject":{"reference":"Patient/p/_history/1"}}},
              {"resource":{"resourceType":"Observation","subject":{"reference":"Patient/p/_history/2"}}}]}
            """);

        source.Entries.ShouldBeEmpty();
        source.Codes()[^1].ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenAMissingPatientVersionBesideADifferentRestPatient_WhenRead_ThenNeitherObservationIsRead(bool withMrns)
    {
        static string Mrn(bool include, string value) =>
            include ? $$$""","identifier":[{"system":"urn:mrn","value":"{{{value}}}"}]""" : string.Empty;

        var source = SourceFixture.Read($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"http://x.example/fhir/Patient/a","resource":{"resourceType":"Patient","id":"a","meta":{"versionId":"1"}{{{{Mrn(withMrns, "A")}}}}}},
              {"fullUrl":"http://x.example/fhir/Patient/b","resource":{"resourceType":"Patient","id":"b","meta":{"versionId":"1"}{{{{Mrn(withMrns, "B")}}}}}},
              {"resource":{"resourceType":"Observation","subject":{"reference":"http://x.example/fhir/Patient/a/_history/2"}}},
              {"resource":{"resourceType":"Observation","subject":{"reference":"http://x.example/fhir/Patient/b"}}}]}
            """);

        source.Entries.ShouldBeEmpty();
        source.Codes()[^1].ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
    }

    [Theory]
    [InlineData("Patient/%70")]
    [InlineData("./Patient/p")]
    public void GivenIdenticalWrittenBasesButDifferentEffectiveBases_WhenSubjectsAreOpaque_ThenOneSubjectIsNotEstablished(string literal)
    {
        var source = SourceFixture.Read($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"http://h.example/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p","identifier":[{"system":"urn:mrn","value":"A"}]}},
              {"fullUrl":"http://h.example/fhir/Observation/x/Patient/p","resource":{"resourceType":"Patient","id":"p","identifier":[{"system":"urn:mrn","value":"B"}]}},
              {"fullUrl":"http://h.example/fhir/Observation/x/../o1","resource":{"resourceType":"Observation","id":"o1","subject":{"reference":"{{{{literal}}}}"}}},
              {"fullUrl":"http://h.example/fhir/Observation/x/Observation/o2","resource":{"resourceType":"Observation","id":"o2","subject":{"reference":"{{{{literal}}}}"}}}]}
            """);

        source.Entries.ShouldBeEmpty();
        source.Codes()[^1].ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
    }

    [Theory]
    [InlineData("./Patient/p")]
    [InlineData("../fhir/Patient/p")]
    [InlineData("Patient/p/")]
    [InlineData("patient/p")]
    [InlineData("Patient//p")]
    [InlineData("Patient/p;x")]
    public void GivenTwoHostsWithTheSameUnsupportedRelativeSubject_WhenRead_ThenTheirPatientsNeverMerge(string literal)
    {
        var source = SourceFixture.Read($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"http://a.example/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p","identifier":[{"system":"urn:mrn","value":"A"}]}},
              {"fullUrl":"http://b.example/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p","identifier":[{"system":"urn:mrn","value":"B"}]}},
              {"fullUrl":"http://a.example/fhir/Observation/a","resource":{"resourceType":"Observation","id":"a","subject":{"reference":"{{{{literal}}}}"}}},
              {"fullUrl":"http://b.example/fhir/Observation/b","resource":{"resourceType":"Observation","id":"b","subject":{"reference":"{{{{literal}}}}"}}}]}
            """);

        source.Entries.ShouldBeEmpty();
        source.Codes()[^1].ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
        source.Issues[^1].Severity.ShouldBe(FhirConnectIssueSeverity.Error);
    }

    [Fact]
    public void GivenEveryReferenceOutcome_WhenClassifiedForSubjects_ThenOnlyAHitOrAnOrdinaryMissIsReadable()
    {
        foreach (var failure in Enum.GetValues<ReferenceFailure>())
        {
            FhirSource.NamesUnreadSubject(failure).ShouldBe(failure is not (ReferenceFailure.None or ReferenceFailure.NotFound), failure.ToString());
        }
    }

    [Theory]
    [InlineData("http://x.example/fhir/Patient/p/")]
    [InlineData("http://x.example/fhir/Patient//p")]
    [InlineData("http://x.example/fhir/Patient/p;x")]
    [InlineData("http://x.example/fhir/Patient/p#x")]
    [InlineData("HTTP://x.example/fhir/Patient/p")]
    [InlineData("http://X.EXAMPLE/fhir/Patient/p")]
    [InlineData("http://x.example./fhir/Patient/p")]
    [InlineData("http://x.example/fhir/Patient/p", "http://x.example./fhir/Patient/p")]
    [InlineData("https://x.example.:8443/fhir/Patient/p", "https://x.example:8443/fhir/Patient/p")]
    [InlineData("https://x.example:8443/fhir/Patient/p", "https://x.example.:8443/fhir/Patient/p")]
    public void GivenTwoPublishersWithTheSameNoncanonicalAbsoluteSubject_WhenRead_ThenTheirSubjectsAreUnidentifiable(string spelling, string fullUrl = "http://x.example/fhir/Patient/p")
    {
        string Publisher(string mrn) => $$$$"""
            {"resource":{"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"{{{{fullUrl}}}}","resource":{"resourceType":"Patient","id":"p","identifier":[{"system":"urn:mrn","value":"{{{{mrn}}}}"}]}},
              {"resource":{"resourceType":"Observation","subject":{"reference":"{{{{spelling}}}}"}}}]}}
            """;
        var source = SourceFixture.Read("""{"resourceType":"Bundle","type":"collection","entry":[""" + Publisher("A") + "," + Publisher("B") + "]}");

        source.Entries.ShouldBeEmpty();
        source.Codes()[^1].ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
        source.Issues[^1].Message.ShouldContain("one subject is not established");
    }

    [Fact]
    public void GivenOnlyARootDottedClaim_WhenFollowingAnUndottedSubject_ThenItIsNotAResolutionAlias()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"http://x.example./fhir/Patient/p","resource":{"resourceType":"Patient","id":"p"}},
              {"resource":{"resourceType":"Observation","subject":{"reference":"http://x.example/fhir/Patient/p"}}}]}
            """);

        source.Entries.Count.ShouldBe(2); // One unknown subject alone is not a conflict.
        source.Select("subject.resolve()", source.Entries[1].Element).ShouldBeEmpty();
    }

    [Fact]
    public void GivenADotDotVersionAndTwoDistinctIdentifierFreeTargets_WhenRead_ThenTheyNeverMerge()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Bundle","type":"collection","entry":[
                {"fullUrl":"http://x.example/fhir/Patient/p/","resource":{"resourceType":"Patient","id":"p"}},
                {"resource":{"resourceType":"Observation","subject":{"reference":"http://x.example/fhir/Patient/p/_history/.."}}}]}},
              {"resource":{"resourceType":"Bundle","type":"collection","entry":[
                {"fullUrl":"http://x.example/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p"}},
                {"resource":{"resourceType":"Observation","subject":{"reference":"http://x.example/fhir/Patient/p"}}}]}}]}
            """);

        source.Entries.ShouldBeEmpty();
        source.Codes()[^1].ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
    }

    [Theory]
    [InlineData("Patient/P.a-1/_history/V2", true)]
    [InlineData("https://[::1]:8443/a-b/Patient/p/_history/1", true)]
    [InlineData("urn:uuid:0d4d2f3a-1b2c-4d5e-8f90-a1b2c3d4e5f6", true)]
    [InlineData("urn:oid:1.2.3", true)]
    [InlineData("#P.a-1", true)]
    [InlineData("/Patient?identifier=urn:mrn|A", true)]
    [InlineData("//Patient?identifier=urn:mrn|A", false)]
    [InlineData("/Patient/p", false)]
    [InlineData("NotAnR4Type?identifier=urn:mrn|A", false)]
    [InlineData("Patient/.", false)]
    [InlineData("Patient/p/_history/..", false)]
    [InlineData("#", false)]
    [InlineData("#..", false)]
    [InlineData("urn:uuid:0D4D2F3A-1B2C-4D5E-8F90-A1B2C3D4E5F6", false)]
    [InlineData("urn:oid:1.02.3", false)]
    [InlineData("ftp://x.example/fhir/Patient/p", false)]
    [InlineData("http://user@x.example/fhir/Patient/p", false)]
    [InlineData("http://x.example/a/../fhir/Patient/p", false)]
    [InlineData("http://x.example/./fhir/Patient/p", false)]
    [InlineData("http://x.example/a;b/Patient/p", false)]
    [InlineData("http://x.example/a//b/Patient/p", false)]
    [InlineData("http://x.example/%61/Patient/p", false)]
    [InlineData("http://x..example/fhir/Patient/p", false)]
    [InlineData("http://.x.example/fhir/Patient/p", false)]
    [InlineData("http://127.0.0.1.:8443/fhir/Patient/p", false)]
    [InlineData("http://127.0.0.1:8443/fhir/Patient/p", true)]
    public void GivenCorroboratedSubjectSpellings_WhenRead_ThenOnlyTheWrittenGrammarCanEstablishAgreement(string text, bool readable)
    {
        var source = SourceFixture.Read($$$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","subject":{"reference":"{{{{{text}}}}}","identifier":{"system":"urn:control","value":"1"}}}},
              {"resource":{"resourceType":"Observation","subject":{"identifier":{"system":"urn:control","value":"1"}}}}]}
            """);

        source.Entries.Count.ShouldBe(readable ? 2 : 0);
        source.IsRefused.ShouldBe(!readable);
    }

    [Fact]
    public void GivenABackslashEscapeInTheSearchValue_WhenBesideTheLiteralIdentifier_ThenTheyDoNotEstablishAgreement()
    {
        // After JSON parsing both strings contain two backslashes. In a FHIR search token that pair
        // denotes one backslash; in Identifier.value it still denotes two.
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","subject":{"reference":"Patient?identifier=urn:mrn|A\\\\B"}}},
              {"resource":{"resourceType":"Observation","subject":{"identifier":{"system":"urn:mrn","value":"A\\\\B"}}}}]}
            """);

        source.Entries.ShouldBeEmpty();
        source.Codes()[^1].ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
        source.Issues[^1].Message.ShouldContain("one subject is not established");
    }

    [Fact]
    public void GivenABackslashInTheSearchSystem_WhenBesideAContainedSubject_ThenOneSubjectIsNotEstablished()
    {
        var source = SourceFixture.Read(BesideContained("""Patient?identifier=urn:mrn\\other|A"""));

        source.Entries.ShouldBeEmpty();
        source.Codes()[^1].ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
    }

    [Theory]
    [InlineData("http://x.example./fhir/")]
    [InlineData("http://x.example.:80/fhir/")]
    public void GivenTwoRootDottedOrigins_WhenReadingRelativeSubjects_ThenTheSubjectsStayInTheirBundles(string originBase)
    {
        string Publisher(string id, string mrn) => $$$$"""
            {"resource":{"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"http://x.example/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p","identifier":[{"system":"urn:mrn","value":"{{{{mrn}}}}"}]}},
              {"fullUrl":"{{{{originBase}}}}Observation/{{{{id}}}}","resource":{"resourceType":"Observation","id":"{{{{id}}}}","subject":{"reference":"Patient/p"}}}]}}
            """;
        var source = SourceFixture.Read("""{"resourceType":"Bundle","type":"collection","entry":[""" + Publisher("o1", "A") + "," + Publisher("o2", "B") + "]}");

        AssertUnestablishedSubject(source);
    }

    [Theory]
    [InlineData("\"http://x..example/fhir/Observation/o1\"")]
    [InlineData("\"http://x.example/fhir/Observation/different-id\"")]
    [InlineData("5")]
    public void GivenARejectedOriginFullUrl_WhenItsRelativeSubjectIsBesideAKnownPatient_ThenTheSourceIsRefused(string rejectedUrl)
    {
        var source = SourceFixture.Read($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"http://x.example/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p","identifier":[{"system":"urn:mrn","value":"A"}]}},
              {"fullUrl":"http://x.example/fhir/Patient/q","resource":{"resourceType":"Patient","id":"q","identifier":[{"system":"urn:mrn","value":"B"}]}},
              {"fullUrl":{{{{rejectedUrl}}}},"resource":{"resourceType":"Observation","id":"o1","subject":{"reference":"Patient/p"}}},
              {"fullUrl":"http://x.example/fhir/Observation/o2","resource":{"resourceType":"Observation","id":"o2","subject":{"reference":"Patient/q"}}}]}
            """);

        AssertUnestablishedSubject(source);
    }

    [Theory]
    [InlineData("http://X.EXAMPLE/fhir/", "http://x.example/fhir/")]
    [InlineData("http://x.example/%66hir/", "http://x.example/fhir/")]
    [InlineData("http://x.example/x/../fhir/", "http://x.example/fhir/")]
    public void GivenAHitOnlyThroughANonstrictFullUrlAlias_WhenComparedWithItsMrn_ThenTheAliasCannotEstablishAgreement(string claimed, string requested)
    {
        var source = SourceFixture.Read($$$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"{{{{{claimed}}}}}Patient/p","resource":{"resourceType":"Patient","id":"p","identifier":[{"system":"urn:mrn","value":"A"}]}},
              {"resource":{"resourceType":"Observation","subject":{"reference":"{{{{{requested}}}}}Patient/p"}}},
              {"resource":{"resourceType":"Observation","subject":{"identifier":{"system":"urn:mrn","value":"A"}}}}]}
            """);

        AssertUnestablishedSubject(source);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenValidAndOpaqueOriginsWithOneEffectiveBase_WhenReadInEitherOrder_ThenCachedFactsDoNotCrossOrigins(bool strictFirst)
    {
        var firstBase = strictFirst ? "http://x.example/fhir/" : "http://X.EXAMPLE/fhir/";
        var secondBase = strictFirst ? "http://X.EXAMPLE/fhir/" : "http://x.example/fhir/";
        var source = SourceFixture.Read($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"http://x.example/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p"}},
              {"fullUrl":"{{{{firstBase}}}}Observation/o1","resource":{"resourceType":"Observation","id":"o1","subject":{"reference":"Patient/p"}}},
              {"fullUrl":"{{{{secondBase}}}}Observation/o2","resource":{"resourceType":"Observation","id":"o2","subject":{"reference":"Patient/p"}}}]}
            """);

        AssertUnestablishedSubject(source);
    }

    [Theory]
    [InlineData("x..example", "x..example")]
    [InlineData("x..example", "y..example")]
    public void GivenSeparateUnparseableOrigins_WhenTheSameSubjectRepeats_ThenEvenIdenticalWrittenBasesAreIsolated(string first, string second)
    {
        var source = SourceFixture.Read($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"http://{{{{first}}}}/fhir/Observation/o1","resource":{"resourceType":"Observation","id":"o1","subject":{"reference":"Patient/p"}}},
              {"fullUrl":"http://{{{{second}}}}/fhir/Observation/o2","resource":{"resourceType":"Observation","id":"o2","subject":{"reference":"Patient/p"}}}]}
            """);

        AssertUnestablishedSubject(source);
    }

    [Fact]
    public void GivenAContainedSubjectInAnOpaqueEntry_WhenBesideADistinctSubject_ThenItInheritsTheEntryBaseRule()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"http://x..example/fhir/Observation/o1","resource":{"resourceType":"Observation","id":"o1",
                "contained":[{"resourceType":"Specimen","id":"s","subject":{"reference":"Patient/p"}}]}},
              {"resource":{"resourceType":"Observation","subject":{"identifier":{"system":"urn:mrn","value":"B"}}}}]}
            """);

        AssertUnestablishedSubject(source);
    }

    [Fact]
    public void GivenIndependentLocalAliasHits_WhenTargetsHaveTheSameNonRestFullUrl_ThenItCannotMergeTheirIdentities()
    {
        const string Publisher = """
            {"resource":{"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"urn:example:shared","resource":{"resourceType":"Patient","id":"p"}},
              {"resource":{"resourceType":"Observation","subject":{"reference":"Patient/p"}}}]}}
            """;
        var source = SourceFixture.Read("""{"resourceType":"Bundle","type":"collection","entry":[""" + Publisher + "," + Publisher + "]}");

        AssertMixedSubjects(source);
    }

    [Theory]
    [InlineData("")]
    [InlineData(""" "fullUrl":"urn:uuid:10000000-0000-4000-8000-000000000001",""")]
    [InlineData(""" "fullUrl":"urn:oid:2.5.1",""")]
    [InlineData(""" "fullUrl":"http://x.example:80/fhir/Observation/o",""")]
    public void GivenAnEligibleOrigin_WhenItsRelativeSubjectResolvesLocally_ThenItsTargetCanEstablishAgreement(string origin)
    {
        var source = SourceFixture.Read($$$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Patient","id":"p","identifier":[{"system":"urn:mrn","value":"A"}]}},
              { {{{{{origin}}}}}"resource":{"resourceType":"Observation","id":"o","subject":{"reference":"Patient/p"}}},
              {"resource":{"resourceType":"Observation","subject":{"identifier":{"system":"urn:mrn","value":"A"}}}}]}
            """);

        source.Entries.Count.ShouldBe(3);
        source.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenTwoOriginVerdictsForOneAbsoluteHit_WhenRead_ThenTheySpendOneSubjectResolution()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"http://x.example/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p"}},
              {"fullUrl":"http://x.example/fhir/Observation/a","resource":{"resourceType":"Observation","id":"a","subject":{"reference":"http://x.example/fhir/Patient/p"}}},
              {"fullUrl":"http://X.EXAMPLE/fhir/Observation/b","resource":{"resourceType":"Observation","id":"b","subject":{"reference":"http://x.example/fhir/Patient/p"}}}]}
            """);

        source.Entries.Count.ShouldBe(3);
        var reference = source.Select("subject", source.Entries[1].Element).ShouldHaveSingleItem();
        for (var attempt = 2; attempt <= SourceLimits.MaxDereferences; attempt++)
        {
            source.Resolve(reference, null, ReferenceTrail.Empty, SourceFixture.Origin).ShouldNotBeNull();
        }

        source.Resolve(reference, null, ReferenceTrail.Empty, SourceFixture.Origin).ShouldBeNull();
    }

    [Fact]
    public void GivenRejectedAndAdmittedOriginsWithOneWrittenBase_WhenTheirRelativeSubjectsHaveDifferentTargets_ThenTheyNeverMerge()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"http://x.example/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p","identifier":[{"system":"urn:mrn","value":"A"}]}},
              {"resource":{"resourceType":"Patient","id":"p","identifier":[{"system":"urn:mrn","value":"B"}]}},
              {"fullUrl":"http://X.example/fhir/Observation/o1","resource":{"resourceType":"Observation","id":"o1","subject":{"reference":"Patient/p"}}},
              {"fullUrl":"http://X.example/fhir/Observation/wrong","resource":{"resourceType":"Observation","id":"o2","subject":{"reference":"Patient/p"}}}]}
            """);

        AssertUnestablishedSubject(source);
    }

    [Theory]
    [InlineData("5")]
    [InlineData("\"http://X.example/fhir/Account/wrong\"")]
    public void GivenTwoRepetitionsInOneRejectedOrigin_WhenRead_ThenTheyStillShareThatOrigin(string fullUrl)
    {
        var source = SourceFixture.Read($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":{{{{fullUrl}}}},"resource":{"resourceType":"Account","id":"a","status":"active",
                "subject":[{"reference":"Patient/p"},{"reference":"Patient/p"}]}}]}
            """);

        source.Entries.ShouldHaveSingleItem();
        source.IsRefused.ShouldBeFalse();
    }

    [Fact]
    public void GivenTwoUnrecoverableFullUrls_WhenTheSameSubjectRepeats_ThenTheEntriesRemainIsolated()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":5,"resource":{"resourceType":"Observation","id":"o1","subject":{"reference":"Patient/p"}}},
              {"fullUrl":5,"resource":{"resourceType":"Observation","id":"o2","subject":{"reference":"Patient/p"}}}]}
            """);

        AssertUnestablishedSubject(source);
    }

    private static void AssertUnestablishedSubject(FhirSource source)
    {
        source.Entries.ShouldBeEmpty();
        source.Codes()[^1].ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
        source.Issues[^1].Message.ShouldContain("one subject is not established");
    }

    private static void AssertMixedSubjects(FhirSource source)
    {
        source.Entries.ShouldBeEmpty();
        source.Codes()[^1].ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
        source.Issues[^1].Severity.ShouldBe(FhirConnectIssueSeverity.Error);
        source.Issues[^1].Message.ShouldBe("the resources of the source name more than one subject, so none of them is read");
    }

    // An Observation whose subject is the literal, beside one naming its own contained Patient c.
    private static string BesideContained(string literal, string identifier = "") =>
        "{\"resourceType\":\"Bundle\",\"type\":\"collection\",\"entry\":["
        + "{\"resource\":{\"resourceType\":\"Observation\",\"status\":\"final\",\"subject\":{\"reference\":\"" + literal + "\"}}},"
        + "{\"resource\":{\"resourceType\":\"Observation\",\"status\":\"final\",\"contained\":[{\"resourceType\":\"Patient\",\"id\":\"c\"" + identifier + "}],\"subject\":{\"reference\":\"#c\"}}}]}";

    // Patient/a and Patient/b in one REST base, each named by one Observation's subject.
    private static string TwoPatients(string first, string second) =>
        "{\"resourceType\":\"Bundle\",\"type\":\"collection\",\"entry\":["
        + "{\"fullUrl\":\"http://x.example/fhir/Patient/a\",\"resource\":{\"resourceType\":\"Patient\",\"id\":\"a\",\"identifier\":[" + first + "]}},"
        + "{\"fullUrl\":\"http://x.example/fhir/Patient/b\",\"resource\":{\"resourceType\":\"Patient\",\"id\":\"b\",\"identifier\":[" + second + "]}},"
        + "{\"fullUrl\":\"http://x.example/fhir/Observation/o1\",\"resource\":{\"resourceType\":\"Observation\",\"id\":\"o1\",\"status\":\"final\",\"subject\":{\"reference\":\"Patient/a\"}}},"
        + "{\"fullUrl\":\"http://x.example/fhir/Observation/o2\",\"resource\":{\"resourceType\":\"Observation\",\"id\":\"o2\",\"status\":\"final\",\"subject\":{\"reference\":\"Patient/b\"}}}]}";

    private static JsonObject ReadKds(string file) => JsonNode.Parse(File.ReadAllText(RepoRoot.Combine(Kds + file)))!.AsObject();
}
