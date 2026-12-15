// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using static Ignixa.OpenEhr.FhirConnect.Tests.DocumentReading;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineHarness;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>
/// Load-time checks of forward (openEHR to FHIR) targets against what the engine will actually address: the R4 type of a
/// resource root, the elements of R4 Meta, and the resource types a reference creates. Reverse-only mappings are exempt.
/// </summary>
public class EffectiveTargetValidationTests
{
    private const string ModelFile = "maps/OBSERVATION.a.yml";
    private const string Status = "- name: status\n  with: { fhir: '$resource.status', value: final }\n";

    [Theory]
    [InlineData("$resource.as(Quantity).value")]
    [InlineData("$resource.as(Meta).security.code")]
    [InlineData("$resource.ofType(Meta).security.code")]
    [InlineData("$fhirRoot.as(FHIR.Coding).code")]
    [InlineData("$resource.as(DomainResource).id")]
    [InlineData("$resource.as(quantitytype).value")]
    public void GivenARootCastToANonResourceType_WhenLoadingAResourceStart_ThenTheTargetIsRejectedAtItsField(string target)
    {
        var load = LoadObservation(Status + $$"""
            - name: cast
              with: { fhir: "{{target}}", value: R }
            """);

        AssertSingleFatal(load, FhirConnectIssueCodes.FhirPath, ModelFile, "/mappings/1/with/fhir");
    }

    [Theory]
    [InlineData("- name: cast\n          with: { fhir: '$fhirRoot.as(HumanName).text', value: R }", "/mappings/0/reference/mappings/0/with/fhir")]
    [InlineData("- name: cast\n          with: { fhir: '$fhirRoot' }\n          manual:\n            - name: set\n              fhir: { path: 'ofType(Quantity).unit', value: R }", "/mappings/0/reference/mappings/0/manual/0/fhir/path")]
    public void GivenARootCastInsideAReference_WhenReadingTheModel_ThenTheReferencedResourceRootIsChecked(string child, string field)
    {
        var issue = ReadModel($$"""
              - name: subject
                with: { fhir: '$resource.subject' }
                reference:
                  resourceType: Patient
                  mappings:
                    {{child}}
            """).SingleIssue();

        (issue.Severity, issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.FhirPath, field));
        issue.Line.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void GivenASlottedModelBoundAtAResourceRoot_WhenItCastsItsRootToADatatype_ThenTheComposedTargetIsRejectedInTheSlottedFile()
    {
        var load = FhirConnectRepository.Load([
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", Status + """
                - name: subject
                  with: { fhir: '$resource.subject' }
                  reference:
                    resourceType: Patient
                    mappings:
                      - name: slot
                        with: { fhir: '$fhirRoot' }
                        slotArchetype: CLUSTER.x
                """),
            MapModel("CLUSTER.x", ClusterArchetype, "BackboneElement", """
                - name: cast
                  with: { fhir: '$resource.as(Quantity).unit', value: R }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a", "CLUSTER.x"])]);

        AssertSingleFatal(load, FhirConnectIssueCodes.FhirPath, "maps/CLUSTER.x.yml", "/mappings/0/with/fhir");
    }

    [Fact]
    public void GivenResourceAndDatatypeCasts_WhenTheyNameTheTypeTheEngineWrites_ThenTheForwardModelLoads()
    {
        Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", Status + """
                - name: own
                  with: { fhir: '$resource.as(Observation).code.text', value: sample }
                - name: qualified
                  with: { fhir: '$fhirRoot.ofType(FHIR.Observation).issued', value: '2020-01-01T00:00:00Z' }
                - name: value
                  with: { fhir: '$resource.value.as(Quantity).unit', value: mm }
                - name: subject
                  with: { fhir: '$resource.subject' }
                  reference:
                    resourceType: Patient
                    mappings:
                      - name: active
                        with: { fhir: '$fhirRoot.as(Patient).active', value: 'true' }
                - name: slot
                  with: { fhir: '$resource.value' }
                  slotArchetype: CLUSTER.x
                """),
            MapModel("CLUSTER.x", ClusterArchetype, "Quantity", """
                - name: unit
                  with: { fhir: '$resource.as(Quantity).unit', value: mm }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a", "CLUSTER.x"]));
    }

    [Fact]
    public void GivenARootCastToADatatypeInAReverseOnlyMapping_WhenLoading_ThenItIsNotValidatedAsAWrite()
    {
        Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", Status + """
                - name: read
                  unidirectional: 'fhir->openehr'
                  with: { fhir: '$resource.as(Quantity).value' }
                - name: subject
                  unidirectional: 'fhir->openehr'
                  with: { fhir: '$resource.subject' }
                  reference:
                    resourceType: Patient
                    mappings:
                      - name: name
                        with: { fhir: '$fhirRoot.as(HumanName).text' }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));
    }

    [Fact]
    public void GivenRootCastsSpelledAsTheWriterMatchesThem_WhenLoadingAndRunning_ThenEachWritesItsResource()
    {
        // The writer matches a cast's type in any case and with a trailing "Type" (HAPI class names), as R4Schema.MatchType does.
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: lower
                  with: { fhir: '$resource.as(observation).status', value: final }
                - name: hapi
                  with: { fhir: '$fhirRoot.ofType(FHIR.ObservationType).code.text', value: sample }
                - name: subject
                  with: { fhir: '$resource.subject' }
                  reference:
                    resourceType: Patient
                    mappings:
                      - name: active
                        with: { fhir: '$fhirRoot.as(patientType).active', value: 'true' }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation()));
        SingleResource(result).ToJsonString().ShouldBe(
            """{"resourceType":"Observation","contained":[{"resourceType":"Patient","id":"1","active":true}],"status":"final","code":{"text":"sample"},"subject":{"reference":"#1"}}""");
        result.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("$resource.meta.securityLabel.code")]
    [InlineData("$resource.meta.foo")]
    [InlineData("$fhirRoot.meta.label.code")]
    [InlineData("$resource.entry.resource.meta.tags.code")]
    public void GivenAMetaElementThatR4DoesNotDefine_WhenReading_ThenTheTargetIsRejectedAtItsField(string target)
    {
        var issue = ReadModel($$"""
              - name: metadata
                with: { fhir: "{{target}}", value: R }
            """).SingleIssue();

        (issue.Severity, issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.FhirPath, "/mappings/0/with/fhir"));
        issue.Line.ShouldBe(11);
    }

    [Theory]
    [InlineData("followedBy:\n      mappings:\n        - name: child\n          with: { fhir: 'foo', value: R }", "/mappings/0/followedBy/mappings/0/with/fhir")]
    [InlineData("manual:\n      - name: set\n        fhir: { path: 'securityLabel.code', value: R }", "/mappings/0/manual/0/fhir/path")]
    public void GivenAComposedMetaChildThatR4DoesNotDefine_WhenReading_ThenTheChildIsRejected(string children, string field)
    {
        var issue = ReadModel($$"""
              - name: metadata
                with: { fhir: '$resource.meta' }
                {{children}}
            """).SingleIssue();

        (issue.Severity, issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.FhirPath, field));
    }

    [Theory]
    [InlineData("- name: m\n    with: { fhir: '$resource.meta.security.notACodingField', value: R }", "/mappings/0/with/fhir")]
    [InlineData("- name: m\n    with: { fhir: '$fhirRoot.meta.tag.text', value: R }", "/mappings/0/with/fhir")]
    [InlineData("- name: m\n    with: { fhir: '$resource.meta.profile.code', value: R }", "/mappings/0/with/fhir")]
    [InlineData("- name: m\n    with: { fhir: '$resource.meta.security' }\n    followedBy:\n      mappings:\n        - name: c\n          with: { fhir: 'notACodingField', value: R }", "/mappings/0/followedBy/mappings/0/with/fhir")]
    [InlineData("- name: m\n    with: { fhir: '$resource.meta' }\n    followedBy:\n      mappings:\n        - name: c\n          with: { fhir: 'security.notACodingField', value: R }", "/mappings/0/followedBy/mappings/0/with/fhir")]
    [InlineData("- name: m\n    with: { fhir: '$resource.meta.tag' }\n    manual:\n      - name: set\n        fhir: { path: 'notACodingField', value: R }", "/mappings/0/manual/0/fhir/path")]
    public void GivenAMetaSubelementThatTheMembersR4TypeDoesNotDefine_WhenReading_ThenTheTargetIsRejectedAtItsField(string mapping, string field)
    {
        var issue = ReadModel("  " + mapping + "\n").SingleIssue();

        (issue.Severity, issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.FhirPath, field));
        issue.Line.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void GivenASlotBoundAtAMetaMember_WhenTheSlottedModelWritesAFieldItsTypeDoesNotDefine_ThenTheSlottedFileIsRejected()
    {
        var load = FhirConnectRepository.Load([
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", Status + """
                - name: slot
                  with: { fhir: '$resource.meta.tag' }
                  slotArchetype: CLUSTER.x
                """),
            MapModel("CLUSTER.x", ClusterArchetype, "Coding", """
                - name: code
                  with: { fhir: '$resource.code', value: T }
                - name: bad
                  with: { fhir: '$resource.notACodingField', value: T }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a", "CLUSTER.x"])]);

        AssertSingleFatal(load, FhirConnectIssueCodes.FhirPath, "maps/CLUSTER.x.yml", "/mappings/1/with/fhir");
    }

    [Fact]
    public void GivenCodingFieldsBelowAMetaMemberThroughEveryComposition_WhenLoadingAndRunning_ThenTheLabelIsWritten()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", Status + """
                - name: label
                  with: { fhir: '$resource.meta.security' }
                  followedBy:
                    mappings:
                      - name: system
                        with: { fhir: 'system', value: 'urn:s' }
                      - name: code
                        with: { fhir: 'code', value: R }
                - name: tag
                  with: { fhir: '$resource.meta.tag' }
                  manual:
                    - name: set
                      fhir:
                        - { path: 'code', value: T }
                        - { path: 'display', value: Tag }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation()));
        SingleResource(result).ToJsonString().ShouldBe(
            """{"resourceType":"Observation","meta":{"security":[{"system":"urn:s","code":"R"}],"tag":[{"code":"T","display":"Tag"}]},"status":"final"}""");
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenEveryWritableR4MetaElementAndAReverseOnlyUnknownOne_WhenReading_ThenTheModelLoads()
    {
        var result = ReadModel("""
              - name: versionId
                with: { fhir: '$resource.meta.versionId', value: '1' }
              - name: lastUpdated
                with: { fhir: '$resource.meta.lastUpdated', value: '2020-01-01T00:00:00Z' }
              - name: source
                with: { fhir: '$resource.meta.source', value: 'urn:test' }
              - name: profile
                with: { fhir: '$resource.meta.profile', value: 'urn:test' }
              - name: security
                with: { fhir: '$resource.meta.security.code', value: R }
              - name: tag
                with: { fhir: '$resource.meta.tag.code', value: T }
              - name: read
                unidirectional: 'fhir->openehr'
                with: { fhir: '$resource.meta.foo' }
            """);

        result.Document.ShouldNotBeNull(string.Join("\n", result.Issues));
        result.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("label", "/mappings/0/reference/mappings/1/followedBy/mappings/1/with/fhir")]
    [InlineData("structural", "/mappings/0/reference/mappings/1/followedBy/mappings/0/with/fhir|/mappings/0/reference/mappings/1/followedBy/mappings/0/followedBy/mappings/0/with/fhir")]
    [InlineData("direct", "/mappings/0/reference/mappings/1/with/fhir")]
    [InlineData("manual", "/mappings/0/reference/mappings/1/manual/0/fhir/path")]
    public void GivenABundleTypedInlineEntry_WhenItsReferenceMappingsAddressAnInnerEntryResourceMeta_ThenTheWriteIsRejectedAtItsField(string placement, string fields)
    {
        var inner = placement switch
        {
            "label" => """
                - name: inner
                  with: { fhir: '$fhirRoot.entry' }
                  followedBy:
                    mappings:
                      - name: secret
                        with: { fhir: 'fullUrl', value: 'urn:uuid:aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa' }
                      - name: label
                        with: { fhir: 'resource.meta.security.code', value: R }
                """,
            "structural" => """
                - name: inner
                  with: { fhir: '$fhirRoot.entry' }
                  followedBy:
                    mappings:
                      - name: meta
                        with: { fhir: 'resource.meta' }
                        followedBy:
                          mappings:
                            - name: label
                              with: { fhir: 'security.code', value: R }
                """,
            "direct" => """
                - name: label
                  with: { fhir: '$fhirRoot.entry.resource.meta.security.code', value: R }
                """,
            _ => """
                - name: inner
                  with: { fhir: '$fhirRoot.entry' }
                  manual:
                    - name: label
                      fhir: { path: 'resource.meta.security.code', value: R }
                """,
        };

        // The structural parent is rejected, and so is the label below it, which composes from the rejected parent.
        var load = LoadInlineBundleEntry(inner);
        var issues = load.Issues.Where(i => i.Code != FhirConnectIssueCodes.DependencyRejected).ToList();
        issues.ShouldAllBe(i => i.Severity == FhirConnectIssueSeverity.Fatal && i.Code == FhirConnectIssueCodes.FhirPath && i.File == ModelFile && i.Line > 0);
        issues.Select(i => i.Pointer).ShouldBe(fields.Split('|'));
        load.Repository.TryGetRootContextByTemplateId("T", out _, out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenASlotBoundAtAnInlineBundleEntry_WhenTheSlottedModelAddressesAnInnerEntryResourceMeta_ThenTheSlottedFileIsRejected()
    {
        var load = FhirConnectRepository.Load([
            MapModel("OBSERVATION.a", ObservationArchetype, "Bundle", """
                - name: entry
                  with: { fhir: '$resource.entry.resource' }
                  reference:
                    resourceType: Bundle
                    mappings:
                      - name: slot
                        with: { fhir: '$fhirRoot' }
                        slotArchetype: CLUSTER.x
                """),
            MapModel("CLUSTER.x", ClusterArchetype, "Bundle", """
                - name: label
                  with: { fhir: '$resource.entry.resource.meta.security.code', value: R }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a", "CLUSTER.x"])]);

        AssertSingleFatal(load, FhirConnectIssueCodes.FhirPath, "maps/CLUSTER.x.yml", "/mappings/0/with/fhir");
    }

    [Fact]
    public void GivenABundleStart_WhenTheReferencedEntryWriterIsLabelledThroughTheBloodPressureRoute_ThenTheModelLoadsAndTheEntryCarriesTheLabel()
    {
        // The BP entry-creation route: entry, then resource with a reference; the referenced writer, not the placeholder, owns meta.
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Bundle", """
                - name: parent
                  type: NONE
                  with: { fhir: '$resource.entry' }
                  followedBy:
                    mappings:
                      - name: entry
                        with: { fhir: 'resource' }
                        reference:
                          resourceType: Observation
                          mappings:
                            - name: status
                              with: { fhir: '$fhirRoot.status', value: final }
                            - name: label
                              with: { fhir: '$fhirRoot.meta.security.code', value: R }
                - name: read
                  unidirectional: 'fhir->openehr'
                  with: { fhir: '$resource.entry.resource.meta.security.code' }
                - name: inline
                  unidirectional: 'fhir->openehr'
                  with: { fhir: '$resource.entry.resource' }
                  reference:
                    resourceType: Bundle
                    mappings:
                      - name: read
                        with: { fhir: '$fhirRoot.entry.resource.meta.security.code' }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation()));
        SingleResource(result).ToJsonString().ShouldBe("""{"resourceType":"Observation","meta":{"security":[{"code":"R"}]},"status":"final"}""");
        result.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Bundle")]
    [InlineData((string?)null)]
    public void GivenTheResultBundleOrAnUntypedRoot_WhenARelativeTargetAddressesTheEntryPlaceholdersMeta_ThenItIsRejectedAtItsField(string? resource)
    {
        var load = FhirConnectRepository.Load([
            MapModel("OBSERVATION.a", ObservationArchetype, resource, """
                - name: collection
                  type: NONE
                  with: { fhir: 'entry' }
                  followedBy:
                    mappings:
                      - name: label
                        with: { fhir: 'resource.meta.security.code', value: R }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"])]);

        AssertSingleFatal(load, FhirConnectIssueCodes.FhirPath, ModelFile, "/mappings/0/followedBy/mappings/0/with/fhir");
    }

    [Theory]
    [InlineData("- name: label\n  with: { fhir: '$resource.meta.security.code', value: R }", "/mappings/0/with/fhir")]
    [InlineData("- name: label\n  with: { fhir: '$resource.entry.resource.meta.security.code', value: R }", "/mappings/0/with/fhir")]
    [InlineData("- name: label\n  with: { fhir: '$fhirRoot.entry.resource.meta.profile', value: 'urn:p' }", "/mappings/0/with/fhir")]
    [InlineData("- name: meta\n  with: { fhir: '$resource.entry.resource.meta' }\n  manual:\n    - name: set\n      fhir: { path: 'security.code', value: R }", "/mappings/0/with/fhir|/mappings/0/manual/0/fhir/path")]
    [InlineData("- name: entry\n  with: { fhir: '$resource.entry.resource' }\n  reference:\n    resourceType: Observation\n    mappings:\n      - name: label\n        with: { fhir: '$resource.entry.resource.meta.security.code', value: R }", "/mappings/0/reference/mappings/0/with/fhir")]
    public void GivenABundleStart_WhenAMappingWritesMetadataOnTheBundleOrItsEntryPlaceholder_ThenTheWriteIsRejectedAtItsField(string mappings, string fields)
    {
        var load = FhirConnectRepository.Load([
            MapModel("OBSERVATION.a", ObservationArchetype, "Bundle", mappings), Context("OBSERVATION.a", ["OBSERVATION.a"])]);

        var issues = load.Issues.Where(i => i.Code != FhirConnectIssueCodes.DependencyRejected).ToList();
        issues.ShouldAllBe(i => i.Severity == FhirConnectIssueSeverity.Fatal && i.Code == FhirConnectIssueCodes.FhirPath && i.File == ModelFile && i.Line > 0);
        issues.Select(i => i.Pointer).ShouldBe(fields.Split('|'));
        load.Repository.TryGetRootContextByTemplateId("T", out _, out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("$resource.dosage")]
    [InlineData("$resource.status")]
    [InlineData("$fhirRoot")]
    [InlineData("$RESOURCE")]
    public void GivenAForwardHierarchyThatDoesNotSplitAtTheResourceRoot_WhenReading_ThenItsWithFhirIsRejected(string target)
    {
        var issue = Read(ModelHeader + "\n" + $$"""
            preprocessor:
              hierarchy:
                with: { fhir: "{{target}}", openehr: '$archetype/data[at0001]/events[at0002]' }
                split:
                  fhir: { create: resource }
            mappings: []
            """).SingleIssue();

        (issue.Severity, issue.Code, issue.Pointer, issue.Line).ShouldBe(
            (FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.FhirPath, "/preprocessor/hierarchy/with/fhir", 11));
        issue.Column.ShouldBeGreaterThan(0);
    }

    [Theory]
    [InlineData("fhir: '$resource', ", "split: { fhir: { create: resource } }")]
    [InlineData("", "split: { fhir: { create: resource } }")]
    [InlineData("fhir: '$resource', ", "")]
    [InlineData("fhir: '$resource.dosage', ", "split: { openehr: { create: event } }")]
    public void GivenAForwardHierarchyConstant_WhenReading_ThenItsWithValueIsRejectedAsAnUnsupportedCombination(string fhir, string split)
    {
        var issue = Read(ModelHeader + "\n" + $$"""
            preprocessor:
              hierarchy:
                with: { {{fhir}}openehr: '$archetype/data[at0001]/events[at0002]', value: constant }
                {{split}}
            mappings: []
            """).SingleIssue();

        (issue.Severity, issue.Code, issue.FeatureId, issue.Pointer, issue.Line).ShouldBe(
            (FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.UnsupportedFeature, FhirConnectFeatures.WithValueCombination, "/preprocessor/hierarchy/with/value", 11));
        issue.Column.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void GivenAHierarchyInASlottedModel_WhenItSplitsBelowItsRoot_ThenTheSlottedFileIsRejectedAtWithFhir()
    {
        var load = FhirConnectRepository.Load([
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", Status + """
                - name: slot
                  with: { fhir: '$resource.code' }
                  slotArchetype: CLUSTER.x
                """),
            MapModel("CLUSTER.x", ClusterArchetype, "CodeableConcept", "", """
                preprocessor:
                  hierarchy:
                    with: { fhir: '$resource.coding', openehr: '$archetype' }
                    split:
                      fhir: { create: resource }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a", "CLUSTER.x"])]);

        AssertSingleFatal(load, FhirConnectIssueCodes.FhirPath, "maps/CLUSTER.x.yml", "/preprocessor/hierarchy/with/fhir");
    }

    [Theory]
    [InlineData("fhir: '$resource', ", "resource")]
    [InlineData("", "resource")]
    [InlineData("", "Resource")]
    public void GivenAForwardHierarchyAtTheResourceRoot_WhenLoadingAndRunning_ThenItSplitsOneResourcePerEvent(string fhir, string create)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", Status, $$"""
                preprocessor:
                  hierarchy:
                    with: { {{fhir}}openehr: '$archetype/data[at0001]/events[at0002]' }
                    split:
                      fhir: { create: {{create}} }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z"), Event("2024-02-15T11:00:00Z"))));
        Engine.EngineFixtures.Resources(result.Value.ShouldNotBeNull()).Count.ShouldBe(2);
        result.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("", "fhir: { create: event }", FhirConnectIssueCodes.InvalidValue, "/preprocessor/hierarchy/split/fhir/create")]
    [InlineData("", "fhir: { create: resources }", FhirConnectIssueCodes.InvalidValue, "/preprocessor/hierarchy/split/fhir/create")]
    [InlineData("", "fhir: {}", FhirConnectIssueCodes.MissingKey, "/preprocessor/hierarchy/split/fhir")]
    [InlineData("", "fhir: { unique: [route] }", FhirConnectIssueCodes.MissingKey, "/preprocessor/hierarchy/split/fhir")]
    [InlineData("  unidirectional: 'openehr->fhir'", "fhir: { create: event }", FhirConnectIssueCodes.InvalidValue, "/preprocessor/hierarchy/split/fhir/create")]
    [InlineData("  unidirectional: 'openehr->fhir'", "openehr: { create: event }", FhirConnectIssueCodes.MissingKey, "/preprocessor/hierarchy/split")]
    public void GivenAForwardSplitThatCannotCreateResources_WhenReading_ThenItIsRejectedAtTheSplit(string spec, string split, string code, string field)
    {
        var issue = Read((spec.Length == 0 ? ModelHeader : ModelHeaderWithSpec(spec)) + "\n" + $$"""
            preprocessor:
              hierarchy:
                with: { fhir: '$resource', openehr: '$archetype/data[at0001]/events[at0002]' }
                split:
                  {{split}}
            mappings: []
            """).SingleIssue();

        (issue.Severity, issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueSeverity.Fatal, code, field));
        issue.Line.ShouldBeGreaterThan(0);
        issue.Column.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void GivenAForwardOnlyHierarchyWithoutAnySplit_WhenReading_ThenItIsRejectedAtTheHierarchy()
    {
        var issue = Read(ModelHeaderWithSpec("  unidirectional: 'openehr->fhir'") + "\n" + """
            preprocessor:
              hierarchy:
                with: { fhir: '$resource', openehr: '$archetype/data[at0001]/events[at0002]' }
            mappings: []
            """).SingleIssue();

        (issue.Severity, issue.Code, issue.Pointer, issue.Line).ShouldBe(
            (FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.MissingKey, "/preprocessor/hierarchy", 11));
    }

    [Fact]
    public void GivenAnObservationStartWhoseSplitCreatesEvents_WhenLoading_ThenItIsRejectedInsteadOfMappingTwoEventsToOneObservation()
    {
        var load = FhirConnectRepository.Load([
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", Status, """
                preprocessor:
                  hierarchy:
                    with: { fhir: '$resource', openehr: '$archetype/data[at0001]/events[at0002]' }
                    split:
                      fhir: { create: event }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"])]);

        AssertSingleFatal(load, FhirConnectIssueCodes.InvalidValue, ModelFile, "/preprocessor/hierarchy/split/fhir/create");
    }

    [Theory]
    [InlineData("", "split:\n      openehr: { create: event }")]
    [InlineData("", "")]
    [InlineData("  unidirectional: 'fhir->openehr'", "split:\n      fhir: { create: event }")]
    [InlineData("  unidirectional: 'fhir->openehr'", "split:\n      fhir: {}")]
    [InlineData("  unidirectional: 'fhir->openehr'", "")]
    public void GivenABidirectionalModelWithoutAForwardSplitOrAReverseOnlyModel_WhenReading_ThenTheHierarchyLoads(string spec, string split)
    {
        var result = Read((spec.Length == 0 ? ModelHeader : ModelHeaderWithSpec(spec)) + "\n" + $$"""
            preprocessor:
              hierarchy:
                with: { fhir: '$resource', openehr: '$archetype/data[at0001]/events[at0002]' }
                {{split}}
            mappings: []
            """);

        result.Document.ShouldNotBeNull(string.Join("\n", result.Issues));
        result.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("$resource.dosage")]
    [InlineData("$resource")]
    public void GivenABidirectionalHierarchyThatOnlySplitsOpenEhr_WhenLoadingAndRunningForward_ThenItMapsUnsplitAndLossless(string fhir)
    {
        // Without split.fhir the hierarchy is the inbound side's (a FHIR read and an openEHR split); forward ignores it silently.
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", Status, $$"""
                preprocessor:
                  hierarchy:
                    with: { fhir: '{{fhir}}', openehr: '$archetype/data[at0001]/events[at0002]' }
                    split:
                      openehr: { create: event }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z"), Event("2024-02-15T11:00:00Z"))));

        SingleResource(result).ToJsonString().ShouldBe("""{"resourceType":"Observation","status":"final"}""");
        result.Issues.ShouldBeEmpty();
        result.Fidelity.ShouldBe(Fidelity.Lossless);
    }

    [Fact]
    public void GivenABidirectionalBundleStartWithAnOpenEhrOnlyHierarchy_WhenRunningForward_ThenItMapsWithoutAWarning()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Bundle", """
                - name: entry
                  with: { fhir: '$resource.entry.resource' }
                  reference:
                    resourceType: Observation
                    mappings:
                      - name: status
                        with: { fhir: '$fhirRoot.status', value: final }
                """, """
                preprocessor:
                  hierarchy:
                    with: { fhir: '$resource.entry', openehr: '$archetype/data[at0001]/events[at0002]' }
                    split:
                      openehr: { create: event }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z"))));

        SingleResource(result).ToJsonString().ShouldBe("""{"resourceType":"Observation","status":"final"}""");
        result.Issues.ShouldBeEmpty();
        result.Fidelity.ShouldBe(Fidelity.Lossless);
    }

    [Fact]
    public void GivenAForwardOnlyModelWithAnOpenEhrOnlyHierarchyBelowTheRoot_WhenReading_ThenBothTheSelectorAndTheMissingSplitAreRejected()
    {
        var result = Read(ModelHeaderWithSpec("  unidirectional: 'openehr->fhir'") + "\n" + """
            preprocessor:
              hierarchy:
                with: { fhir: '$resource.dosage', openehr: '$archetype/data[at0001]/events[at0002]', value: constant }
                split:
                  openehr: { create: event }
            mappings: []
            """);

        result.Document.ShouldBeNull();
        result.Issues.Select(i => (i.Code, i.Pointer)).ShouldBe([
            (FhirConnectIssueCodes.FhirPath, "/preprocessor/hierarchy/with/fhir"),
            (FhirConnectIssueCodes.UnsupportedFeature, "/preprocessor/hierarchy/with/value"),
            (FhirConnectIssueCodes.MissingKey, "/preprocessor/hierarchy/split")], ignoreOrder: true);
    }

    [Theory]
    [InlineData("status")]
    [InlineData("$resource")]
    [InlineData("'meta'.profile")]
    public void GivenAForwardHierarchySplitWithAFhirPath_WhenReading_ThenThePathIsRejectedBecauseTheEngineWouldNotSplit(string path)
    {
        var issue = Read(ModelHeader + "\n" + $$"""
            preprocessor:
              hierarchy:
                with: { fhir: '$resource', openehr: '$archetype/data[at0001]/events[at0002]' }
                split:
                  fhir: { create: resource, path: "{{path}}" }
            mappings: []
            """).SingleIssue();

        (issue.Severity, issue.Code, issue.Pointer, issue.Line).ShouldBe(
            (FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.FhirPath, "/preprocessor/hierarchy/split/fhir/path", 13));
    }

    [Fact]
    public void GivenAForwardStartModelWhoseSplitHasAPath_WhenLoading_ThenItIsRejectedInsteadOfMappingTwoEventsToOneResource()
    {
        var load = FhirConnectRepository.Load([
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", Status, """
                preprocessor:
                  hierarchy:
                    with: { fhir: '$resource', openehr: '$archetype/data[at0001]/events[at0002]' }
                    split:
                      fhir: { create: resource, path: status }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"])]);

        AssertSingleFatal(load, FhirConnectIssueCodes.FhirPath, ModelFile, "/preprocessor/hierarchy/split/fhir/path");
    }

    [Fact]
    public void GivenAReverseOnlyModel_WhenItsHierarchySelectsBelowTheRootWithAConstant_ThenItLoads()
    {
        var result = Read(ModelHeaderWithSpec("  unidirectional: 'fhir->openehr'") + "\n" + """
            preprocessor:
              hierarchy:
                with: { fhir: '$resource.dosage', openehr: '$archetype/data[at0001]/events[at0002]', value: constant }
                split:
                  fhir: { create: resource, path: 'dosage.text' }
            mappings: []
            """);

        result.Document.ShouldNotBeNull(string.Join("\n", result.Issues));
        result.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Quantity")]
    [InlineData("Unknown")]
    [InlineData("DomainResource")]
    [InlineData("observation")]
    public void GivenABundleStartReferenceToANonResourceType_WhenLoading_ThenItsResourceTypeIsRejectedAtTheKey(string type)
    {
        var load = FhirConnectRepository.Load([
            MapModel("OBSERVATION.a", ObservationArchetype, "Bundle", $$"""
                - name: entry
                  with: { fhir: '$resource.entry.resource' }
                  reference:
                    resourceType: {{type}}
                    mappings:
                      - name: status
                        with: { fhir: '$fhirRoot.status', value: final }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"])]);

        AssertSingleFatal(load, FhirConnectIssueCodes.InvalidValue, ModelFile, "/mappings/0/reference/resourceType");
    }

    [Theory]
    [InlineData("- name: subject\n  with: { fhir: '$resource.subject' }\n  reference:\n    resourceType: HumanName\n    mappings: []", "/mappings/0/reference/resourceType")]
    [InlineData("- name: subject\n  with: { fhir: '$resource.subject' }\n  reference:\n    resourceType: Patient\n    mappings:\n      - name: org\n        with: { fhir: '$fhirRoot.managingOrganization' }\n        reference:\n          resourceType: Resource\n          mappings: []", "/mappings/0/reference/mappings/0/reference/resourceType")]
    public void GivenAContainedReferenceToANonResourceType_WhenReading_ThenItsResourceTypeIsRejectedAtTheKey(string mappings, string field)
    {
        var issue = Read(ModelHeader + "\nmappings:\n" + mappings).SingleIssue();

        (issue.Severity, issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.InvalidValue, field));
        issue.Line.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void GivenAReverseOnlyReferenceToANonResourceType_WhenLoading_ThenItIsNotCheckedAsAWrite()
    {
        Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Bundle", """
                - name: entry
                  with: { fhir: '$resource.entry.resource' }
                  reference:
                    resourceType: Observation
                    mappings:
                      - name: status
                        with: { fhir: '$fhirRoot.status', value: final }
                - name: read
                  unidirectional: 'fhir->openehr'
                  with: { fhir: '$resource.entry.resource' }
                  reference:
                    resourceType: Quantity
                    mappings: []
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));
    }

    private static FhirConnectLoadResult LoadObservation(string mappings) =>
        FhirConnectRepository.Load([MapModel("OBSERVATION.a", ObservationArchetype, "Observation", mappings), Context("OBSERVATION.a", ["OBSERVATION.a"])]);

    /// <summary>A Bundle start whose entry is itself a Bundle, written through an ordinary writer; <paramref name="inner"/> follows its <c>type</c> mapping.</summary>
    private static FhirConnectLoadResult LoadInlineBundleEntry(string inner) => FhirConnectRepository.Load([
        MapModel("OBSERVATION.a", ObservationArchetype, "Bundle", """
            - name: entry
              with: { fhir: '$resource.entry.resource' }
              reference:
                resourceType: Bundle
                mappings:
                  - name: type
                    with: { fhir: '$fhirRoot.type', value: collection }
            """ + "\n" + string.Concat(inner.Split('\n').Select(line => "      " + line + "\n"))),
        Context("OBSERVATION.a", ["OBSERVATION.a"])]);

    private static void AssertSingleFatal(FhirConnectLoadResult load, string code, string file, string pointer)
    {
        // A file rejected on its own also makes the context that lists it report a dependency-rejected cascade.
        var issue = load.Issues.Where(i => i.Code != FhirConnectIssueCodes.DependencyRejected).ShouldHaveSingleItem(string.Join("\n", load.Issues));
        (issue.Severity, issue.Code, issue.File, issue.Pointer).ShouldBe((FhirConnectIssueSeverity.Fatal, code, file, pointer));
        issue.Line.ShouldBeGreaterThan(0);
        issue.Column.ShouldBeGreaterThan(0);
        load.Repository.TryGetRootContextByTemplateId("T", out _, out _).ShouldBeFalse();
    }
}
