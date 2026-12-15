// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.Json;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

public class ToOpenEhrSourceSummaryTests
{
    private const string Inputs = "vendor/openfhir-fixtures/kds/laborbericht/toOpenEHR/input/";
    private const string Observation = """{"resourceType":"Observation","id":"obs","meta":{"versionId":"3"},"subject":{"reference":"Patient/p"}}""";
    private static readonly FhirConnectEngine Engine = new(ToOpenEhrWalkTests.Repository(ToOpenEhrWalkTests.PressureMappings), null, [InboundTemplate.Template]);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAnAdmittedSource_WhenConvertedThroughEachIngress_ThenSummaryDescribesTheSuppliedRoot(bool bundle)
    {
        var json = bundle
            ? $$"""{"resourceType":"Bundle","id":"b","meta":{"versionId":"7"},"entry":[{"resource":{{Observation}}}]}"""
            : Observation;
        using var doc = JsonDocument.Parse(json);
        var templateId = InboundTemplate.TemplateId;
        var context = InboundHarness.Context(templateId);
        var results = new[]
        {
            Convert(json),
            Engine.ToOpenEhr(doc.RootElement, FhirVersion.R4, templateId, context),
            Engine.ToOpenEhr(InboundHarness.Node(json), templateId, context),
        };
        foreach (var result in results)
        {
            result.SourceAdmitted.ShouldBeTrue();
            result.SourceRoot.ShouldBe(bundle ? new FhirSourceRoot("Bundle", "b", "7") : new FhirSourceRoot("Observation", "obs", "3"));
            result.Subject.ShouldBe(new FhirSubjectIdentity("Patient", "p", null));
        }
    }

    [Fact]
    public void GivenAllTenMiiInputs_WhenHtestIsCarried_ThenTheEstablishedPatientIsNamed()
    {
        var template = EngineFixtures.Template(EngineFixtures.KdsOpt);
        var engine = new FhirConnectEngine(EngineFixtures.KdsRepository, null, [template], EngineFixtures.KdsSettings);
        foreach (var number in Enumerable.Range(1, 10))
        {
            var bytes = File.ReadAllBytes(RepoRoot.Combine(Inputs + $"DiagnosticReport-mii-exa-test-data-patient-{number}-labreport-1.json"));
            var result = engine.ToOpenEhr(bytes, FhirVersion.R4, template.TemplateId, InboundHarness.Context(template.TemplateId));
            result.SourceAdmitted.ShouldBeTrue();
            result.SourceRoot.ShouldBe(new FhirSourceRoot("Bundle", $"mii-exa-test-data-bundle-pat-{number}", null));
            result.Subject.ShouldBe(new FhirSubjectIdentity("Patient", number == 1 ? "mii-exa-test-data-patient-1" : $"mii-exa-test-data-patient-{number}",
                "https://www.medizininformatik-initiative.de/"));
        }
    }

    [Fact]
    public void GivenTheF104Aggregate_WhenRejected_ThenNoReceiptIdentityIsPublished()
    {
        var bytes = File.ReadAllBytes(RepoRoot.Combine(Inputs + "KDS_Laborbericht_bundle.json"));
        var result = Engine.ToOpenEhr(bytes, FhirVersion.R4, InboundTemplate.TemplateId, InboundHarness.Context(InboundTemplate.TemplateId));
        ShouldHaveNoSummary(result);
    }

    [Fact]
    public void GivenOversizedOrUnexaminedInput_WhenConverted_ThenNeitherHasReceiptIdentity()
    {
        var id = InboundTemplate.TemplateId;
        var context = InboundHarness.Context(id);
        ShouldHaveNoSummary(Engine.ToOpenEhr(new byte[SourceLimits.MaxRawBytes + 1], FhirVersion.R4, id, context));
        ShouldHaveNoSummary(Engine.ToOpenEhr(InboundHarness.Node(Observation), "unconfigured-template", context));
    }

    [Theory]
    [InlineData("""{"resourceType":"Observation","id":7}""")]
    [InlineData("""{"resourceType":"Bundle","id":"b","_id":{"id":7}}""")]
    [InlineData("""{"resourceType":"Bundle","meta":{"versionId":"1","_versionId":{"id":7}}}""")]
    [InlineData("""{"resourceType":"Observation","meta":{"security":[{"system":"urn:l","code":"r"}]}}""")]
    [InlineData("""{"resourceType":"Bundle","entry":[{"resource":{"resourceType":"Organization","meta":{"security":[{"system":"urn:l","code":"r"}]}}}]}""")]
    public void GivenRejectedRootIdentityOrProtectedContent_WhenConverted_ThenNoSummaryIsPublished(string json) =>
        ShouldHaveNoSummary(Convert(json));

    [Theory]
    [InlineData("\"org\"", false)]
    [InlineData("7", true)]
    public void GivenAVisibleSubjectBesideALabelledEntry_WhenPublishing_ThenOnlyAdmittedContentGatesTheSummary(string organizationId, bool expectSummary)
    {
        var result = Convert($$$"""
            {"resourceType":"Bundle","id":"b","entry":[
              {"resource":{{{Observation}}}},
              {"resource":{"resourceType":"Organization","id":{{{organizationId}}},"meta":{"security":[{"system":"urn:l","code":"r"}]} } }]}
            """);
        if (!expectSummary)
        {
            ShouldHaveNoSummary(result);
            return;
        }

        result.SourceAdmitted.ShouldBeTrue();
        result.SourceRoot.ShouldBe(new FhirSourceRoot("Bundle", "b", null));
        result.Subject.ShouldBeNull(); // The unreadable entry id leaves the Bundle's reference namespace uncertain.
    }

    [Fact]
    public void GivenProtectedEvidence_WhenOnlyItsValuesChange_ThenTheSummaryIsIdentical()
    {
        foreach (var id in new[] { "p", "q" })
        {
            foreach (var mrn in new[] { "A", "B" })
            {
                foreach (var version in new[] { "1", "2" })
                {
                    var json = $$$"""
                        {"resourceType":"Bundle","id":"b","entry":[
                          {"resource":{"resourceType":"Observation","subject":{"reference":"Patient/p/_history/1"} } },
                          {"resource":{"resourceType":"Patient","id":"p","meta":{"versionId":"{{{version}}}","security":[{"system":"urn:l","code":"r"}]},
                            "identifier":[{"system":"urn:mrn","value":"{{{mrn}}}"}],"generalPractitioner":[{"reference":"Practitioner/{{{id}}}"}]}}]}
                        """;
                    ShouldHaveNoSummary(Convert(json));
                }
            }
        }
    }

    [Theory]
    [InlineData("""{"identifier":{"value":"p"}}""")]
    [InlineData("""{"reference":"Patient/%70"}""")]
    [InlineData("""{"reference":"Group/p"}""")]
    [InlineData("""{"reference":"Patient/p","type":"Group"}""")]
    [InlineData("""{"reference":"Patient?identifier=urn:mrn|A"}""")]
    public void GivenNoEstablishedPatientAddress_WhenAdmitted_ThenSubjectIsNull(string subject)
    {
        var result = Convert($$"""{"resourceType":"Observation","subject":{{subject}}}""");
        result.SourceAdmitted.ShouldBeTrue();
        result.SourceRoot.ShouldBe(new FhirSourceRoot("Observation", null, null));
        result.Subject.ShouldBeNull();
    }

    [Fact]
    public void GivenDistinctPatientNamesAgreeingOnlyOnIdentifier_WhenAdmitted_ThenNeitherIsPublished()
    {
        var result = Convert("""
            {"resourceType":"Account","subject":[
              {"reference":"Patient/a","identifier":{"system":"urn:mrn","value":"A"}},
              {"reference":"Patient/b","identifier":{"system":"urn:mrn","value":"A"}}]}
            """);
        result.SourceAdmitted.ShouldBeTrue();
        result.Subject.ShouldBeNull();
    }

    [Theory]
    [InlineData("urn:mrn", true)]
    [InlineData("urn:other", false)]
    public void GivenALogicalOnlySubjectBesideANamedPatient_WhenAdmitted_ThenItsIdentifierMustCorroborateTheName(string system, bool corroborates)
    {
        var result = Convert($$$"""
            {"resourceType":"Account","subject":[
              {"reference":"https://example.org/fhir/Patient/p","identifier":{"system":"urn:mrn","value":"1"}},
              {"identifier":{"system":"{{{system}}}","value":"1"}}]}
            """);
        result.SourceAdmitted.ShouldBeTrue();
        result.Subject.ShouldBe(corroborates ? new FhirSubjectIdentity("Patient", "p", "https://example.org/fhir/") : null);
    }

    [Fact]
    public void GivenAVersionedName_WhenThePatientVersionIsMissing_ThenNamesUnreadDoesNotPublishEvenAlone()
    {
        var result = Convert("""
            {"resourceType":"Bundle","entry":[
              {"resource":{"resourceType":"Patient","id":"p","meta":{"versionId":"1"}}},
              {"resource":{"resourceType":"Observation","subject":{"reference":"Patient/p/_history/2"}}}]}
            """);
        result.SourceAdmitted.ShouldBeTrue();
        result.Subject.ShouldBeNull();
    }

    [Theory]
    [InlineData("""{"resourceType":"Account","subject":[{"reference":"Patient/a"},{"reference":"Patient/b"}]}""",
        "Account", "the resources of the source name more than one subject, so none of them is read")]
    [InlineData("""{"resourceType":"Observation","subject":{"reference":"Patient/p","foo":1}}""",
        "Observation", "a subject or patient of the source, the resource one names, or an identifier of that resource cannot be read, so one subject is not established and none of the source is read")]
    public void GivenARefusedSubject_WhenTheTemplateAllowsAContextOnlyComposition_ThenTheCompositionDoesNotImplyAdmission(string json, string path, string reason)
    {
        var result = Convert(json);
        result.Issues.ShouldContain(issue => issue.Severity == FhirConnectIssueSeverity.Error && issue.Code == FhirConnectIssueCodes.InvalidValue
            && issue.FhirPath == path && issue.Message == reason);
        result.Value.ShouldNotBeNull();
        ShouldHaveNoSummary(result);
    }

    [Fact]
    public void GivenContainedPatient_WhenResolved_ThenNoReceiptUsesItsContainerLocalId()
    {
        var result = Convert("""{"resourceType":"Observation","contained":[{"resourceType":"Patient","id":"p"}],"subject":{"reference":"#p"}}""");
        result.SourceAdmitted.ShouldBeTrue();
        result.Subject.ShouldBeNull();
    }

    [Fact]
    public void GivenAnAbsoluteReferenceAnsweredByABundleLocalAlias_WhenAdmitted_ThenNoRestBaseIsInvented()
    {
        var result = Convert("""
            {"resourceType":"Bundle","entry":[
              {"fullUrl":"https://example.org/fhir/Observation/o","resource":{"resourceType":"Observation","id":"o",
                "subject":{"reference":"https://example.org/fhir/Patient/p"}}},
              {"resource":{"resourceType":"Patient","id":"p"}}]}
            """);
        result.Subject.ShouldBe(new FhirSubjectIdentity("Patient", "p", null));
    }

    [Theory]
    [InlineData(true, null, null, "Patient/p")] // N6: inner hit
    [InlineData(false, null, null, "Patient/p")] // N7: inner miss
    [InlineData(false, "urn:uuid:00000000-0000-4000-8000-000000000001", null, "Patient/p")] // N10
    [InlineData(true, null, "urn:oid:2.5.1", "urn:oid:2.5.1")]
    public void GivenNestedLocalPatientName_WhenPublishing_ThenItIsNotAnAddressInTheRootBundle(
        bool innerPatient, string? outerUrl, string? innerUrl, string reference)
    {
        static string FullUrl(string? url) => url is null ? "" : $"\"fullUrl\":\"{url}\",";
        var target = innerPatient ? $$$"""
            { {{{FullUrl(innerUrl)}}} "resource":{"resourceType":"Patient","id":"p","identifier":[{"system":"urn:mrn","value":"B"}]} },
            """ : "";
        var result = Convert($$$"""
            {"resourceType":"Bundle","id":"outer","entry":[
              { {{{FullUrl(outerUrl)}}} "resource":{"resourceType":"Patient","id":"p","identifier":[{"system":"urn:mrn","value":"A"}]} },
              {"resource":{"resourceType":"Bundle","entry":[{{{target}}}
                {"resource":{"resourceType":"Observation","subject":{"reference":"{{{reference}}}"} } }]} }]}
            """);

        result.SourceRoot.ShouldBe(new FhirSourceRoot("Bundle", "outer", null));
        result.Subject.ShouldBeNull();
    }

    [Fact]
    public void GivenNestedAbsolutePatientName_WhenPublishing_ThenItsBaseIsPreserved()
    {
        var result = Convert("""
            {"resourceType":"Bundle","entry":[{"resource":{"resourceType":"Bundle","entry":[
              {"resource":{"resourceType":"Observation","subject":{"reference":"https://example.org/fhir/Patient/p"}}}]}}]}
            """);
        result.Subject.ShouldBe(new FhirSubjectIdentity("Patient", "p", "https://example.org/fhir/"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenAGroupOnlySubjectElement_WhenPublishing_ThenOnlyAnOccupiedReferenceRestrictsTheReceipt(bool hasReference)
    {
        var choice = hasReference ? """ "subjectReference":{"reference":"Patient/p"} """
            : """ "subjectCodeableConcept":{"text":"group"} """;
        var result = Convert($$$"""
            {"resourceType":"Bundle","entry":[
              {"resource":{"resourceType":"ActivityDefinition","status":"active",{{{choice}}} } },
              {"resource":{"resourceType":"Observation","subject":{"reference":"Patient/p"} } }]}
            """);
        result.SourceAdmitted.ShouldBeTrue();
        result.Subject.ShouldBe(hasReference ? null : new FhirSubjectIdentity("Patient", "p", null));
    }

    private static FhirConnectResult<Composition> Convert(string json) =>
        Engine.ToOpenEhr(Encoding.UTF8.GetBytes(json), FhirVersion.R4, InboundTemplate.TemplateId, InboundHarness.Context(InboundTemplate.TemplateId));

    private static void ShouldHaveNoSummary(FhirConnectResult<Composition> result)
    {
        result.SourceAdmitted.ShouldBeFalse();
        result.SourceRoot.ShouldBeNull();
        result.Subject.ShouldBeNull();
    }
}
