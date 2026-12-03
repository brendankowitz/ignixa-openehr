// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

public class TypedDocumentTests
{
    [Fact]
    public void GivenMinimalModel_WhenReading_ThenTypedModelDocument()
    {
        const string yaml = """
            grammar: FHIRConnect/v1.0.0
            type: model
            metadata:
              name: OBSERVATION.blood_pressure.v2
              version: 1.0.0
            spec:
              system: FHIR
              version: R4
              openEhrConfig:
                archetype: openEHR-EHR-OBSERVATION.blood_pressure.v2
                revision: 2.1.7
              fhirConfig:
                structureDefinition: http://hl7.org/fhir/StructureDefinition/Observation
            mappings:
              - name: systolic
                with:
                  fhir: $resource.component.value
                  openehr: $archetype/data[at0001]/events[at0006]/data[at0003]/items[at0004]
                  type: quantity
              - name: dateTime
                type: DATETIME
                unidirectional: fhir->openehr
                with:
                  fhir: $resource.effective
                  openehr: $archetype/data[at0001]/events[at0006]/time
            """;

        var result = DocumentReading.Read(yaml);

        result.Issues.ShouldBeEmpty();
        var document = result.Document.ShouldBeOfType<ModelDocument>();
        document.Kind.ShouldBe(FhirConnectDocumentKind.Model);
        document.Grammar.ShouldBe("FHIRConnect/v1.0.0");
        document.Metadata.ShouldBe(new MappingMetadata("OBSERVATION.blood_pressure.v2", "1.0.0"));
        document.Spec.ShouldBe(new MappingSpec(
            "FHIR",
            "R4",
            null,
            null,
            "openEHR-EHR-OBSERVATION.blood_pressure.v2",
            "2.1.7",
            "http://hl7.org/fhir/StructureDefinition/Observation"));
        document.Preprocessor.ShouldBeNull();
        document.Location.ShouldBe(new SourceLocation(DocumentReading.File, 1, 1));
        document.Mappings.Count.ShouldBe(2);

        var systolic = document.Mappings[0];
        systolic.Name.ShouldBe("systolic");
        systolic.Type.ShouldBe(MappingType.Quantity);
        systolic.With.ShouldBe(new WithClause("$resource.component.value", "$archetype/data[at0001]/events[at0006]/data[at0003]/items[at0004]", null));
        systolic.Location.ShouldBe(new SourceLocation(DocumentReading.File, 15, 5));
        systolic.Manual.ShouldBeEmpty();
        systolic.FollowedBy.ShouldBeEmpty();
        (systolic.Extension, systolic.AppendTo, systolic.Unidirectional, systolic.Reference).ShouldBe((null, null, null, null));
        (systolic.FhirCondition, systolic.OpenEhrCondition, systolic.SlotArchetype, systolic.SlotContext).ShouldBe((null, null, null, null));

        var dateTime = document.Mappings[1];
        dateTime.Type.ShouldBe(MappingType.DateTime);
        dateTime.Unidirectional.ShouldBe(MappingDirection.FhirToOpenEhr);
    }

    [Fact]
    public void GivenModelWithoutMappings_WhenReading_ThenMappingsAreEmpty()
    {
        var result = DocumentReading.Read(DocumentReading.ModelHeader);

        result.Issues.ShouldBeEmpty();
        result.Document.ShouldBeOfType<ModelDocument>().Mappings.ShouldBeEmpty();
    }

    [Fact]
    public void GivenExtension_WhenReading_ThenTypedExtensionDocumentWithMethods()
    {
        const string yaml = """
            grammar: FHIRConnect/v1.0.0
            type: extension
            metadata:
              name: KDS_laboratory_report
              version: 1.0.0
            spec:
              system: FHIR
              version: R4
              extends: OBSERVATION.laboratory_test_result.v1
            mappings:
              - name: status
                extension: overwrite
                with:
                  fhir: $resource.status
                  openehr: $archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]
              - name: category
                extension: append
                appendTo: eventParent.category
                followedBy:
                  mappings:
                    - name: categoryCoding
                      with:
                        fhir: coding
                        openehr: defining_code
              - name: identifier
                extension: add
                with:
                  fhir: $resource.identifier
                  openehr: $archetype/protocol[at0004]/items[at0068]
            """;

        var result = DocumentReading.Read(yaml);

        result.Issues.ShouldBeEmpty();
        var document = result.Document.ShouldBeOfType<ModelDocument>();
        document.Kind.ShouldBe(FhirConnectDocumentKind.Extension);
        document.Spec.Extends.ShouldBe("OBSERVATION.laboratory_test_result.v1");
        document.Mappings.Select(m => m.Extension).ShouldBe([ExtensionMethod.Overwrite, ExtensionMethod.Append, ExtensionMethod.Add]);
        document.Mappings[1].AppendTo.ShouldBe("eventParent.category");
        var appended = document.Mappings[1].FollowedBy.ShouldHaveSingleItem();
        appended.Name.ShouldBe("categoryCoding");
        appended.With.ShouldBe(new WithClause("coding", "defining_code", null));
        appended.Location.ShouldBe(new SourceLocation(DocumentReading.File, 21, 11));
        document.Mappings[1].With.ShouldBe(new WithClause(null, null, null));
    }

    [Fact]
    public void GivenContext_WhenReading_ThenTypedContextDocument()
    {
        const string yaml = """
            grammar: FHIRConnect/v1.0.0
            type: context
            metadata:
              name: IPS_problem.context
              version: 1.0.0
            spec:
              system: FHIR
              version: R4
            context:
              scope: sub
              profile:
                url: http://hl7.org/fhir/uv/ips/StructureDefinition/Condition-uv-ips
                version: 2.0.0
              template:
                id: International Patient Summary
                sem_ver: 1.0.0
              archetypes:
                - EVALUATION.problem_diagnosis.v1
                - CLUSTER.anatomical_location.v1
              extensions:
                - IPS_problem
              contexts:
                - IPS_nested.context
              start: EVALUATION.problem_diagnosis.v1
            """;

        var result = DocumentReading.Read(yaml);

        result.Issues.ShouldBeEmpty();
        var document = result.Document.ShouldBeOfType<ContextDocument>();
        document.Kind.ShouldBe(FhirConnectDocumentKind.Context);
        document.Metadata.Name.ShouldBe("IPS_problem.context");
        document.Spec.ShouldBe(new MappingSpec("FHIR", "R4", null, null, null, null, null));
        document.Scope.ShouldBe(ContextScope.Sub);
        document.Profile.ShouldBe(new ContextProfile("http://hl7.org/fhir/uv/ips/StructureDefinition/Condition-uv-ips", "2.0.0"));
        document.Template.ShouldBe(new ContextTemplate("International Patient Summary", "1.0.0"));
        document.Archetypes.ShouldBe(["EVALUATION.problem_diagnosis.v1", "CLUSTER.anatomical_location.v1"]);
        document.Extensions.ShouldBe(["IPS_problem"]);
        document.Contexts.ShouldBe(["IPS_nested.context"]);
        document.Start.ShouldBe("EVALUATION.problem_diagnosis.v1");
    }

    [Fact]
    public void GivenContextWithoutScopeExtensionsOrContexts_WhenReading_ThenRootScopeAndEmptyLists()
    {
        const string yaml = """
            grammar: FHIRConnect/v1.0.0
            type: context
            metadata:
              name: Blood Pressure
              version: 0.0.1a
            spec:
              system: FHIR
              version: R4
            context:
              profile:
                url: Bundle
              template:
                id: Blood Pressure
              archetypes:
                - openEHR-EHR-COMPOSITION.blood_pressure.v0
              start: openEHR-EHR-COMPOSITION.blood_pressure.v0
            """;

        var document = DocumentReading.Read(yaml).Document.ShouldBeOfType<ContextDocument>();

        document.Scope.ShouldBe(ContextScope.Root);
        document.Profile.ShouldBe(new ContextProfile("Bundle", null));
        document.Template.ShouldBe(new ContextTemplate("Blood Pressure", null));
        document.Extensions.ShouldBeEmpty();
        document.Contexts.ShouldBeEmpty();
    }

    [Fact]
    public void GivenFollowedByWithReferenceAndSlot_WhenReading_ThenNestedMappingsAreTyped()
    {
        const string mappings = """
              - name: bpParent
                with:
                  fhir: $resource.entry
                  openehr: $composition/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]
                fhirCondition:
                  targetRoot: $resource.entry
                  targetAttribute: resource
                  operator: type
                  criterias:
                    - Observation
                followedBy:
                  mappings:
                    - name: iterateBpObservations
                      with:
                        fhir: resource
                        openehr: $reference
                      reference:
                        resourceType: Observation
                        mappings:
                          - name: bpSlot
                            with:
                              fhir: $fhirRoot
                              openehr: $composition/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]
                            slotArchetype: OBSERVATION.blood_pressure.v2
              - name: problemSlot
                with:
                  fhir: $resource.entry
                  openehr: $composition/content
                slotContext: IPS_problem.context
            """;

        var result = DocumentReading.ReadModel(mappings);

        result.Issues.ShouldBeEmpty();
        var document = result.Document.ShouldBeOfType<ModelDocument>();
        var iterate = document.Mappings[0].FollowedBy.ShouldHaveSingleItem();
        iterate.With.OpenEhr.ShouldBe("$reference");
        var reference = iterate.Reference.ShouldNotBeNull();
        reference.ResourceType.ShouldBe("Observation");
        var slot = reference.Mappings.ShouldHaveSingleItem();
        slot.Name.ShouldBe("bpSlot");
        slot.SlotArchetype.ShouldBe("OBSERVATION.blood_pressure.v2");
        slot.Location.ShouldBe(new SourceLocation(DocumentReading.File, 29, 17));
        document.Mappings[1].SlotContext.ShouldBe("IPS_problem.context");
    }
}
