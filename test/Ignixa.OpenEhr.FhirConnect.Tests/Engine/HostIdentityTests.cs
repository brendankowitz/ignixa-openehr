// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Fhir.DataTypes;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineHarness;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

public class HostIdentityTests
{
    [Theory]
    [InlineData(false, "absent")]
    [InlineData(false, "declined")]
    [InlineData(false, "valid")]
    [InlineData(true, "absent")]
    [InlineData(true, "declined")]
    [InlineData(true, "valid")]
    public void GivenAMappedTopLevelId_WhenTheHostDecidesIdentity_ThenItsDecisionWinsWithoutChangingContainedIds(bool bundleStart, string decision)
    {
        const string Fields = """
            - name: status
              with: { fhir: '$fhirRoot.status', value: final }
            - name: assigned
              with: { fhir: '$fhirRoot.id', value: mapped }
            - name: child
              with: { fhir: '$fhirRoot.subject' }
              reference:
                resourceType: Patient
                mappings:
                  - name: active
                    with: { fhir: '$fhirRoot.active', value: 'true' }
            """;
        var mappings = bundleStart ? "- name: entry\n  with: { fhir: '$resource.entry.resource' }\n  reference:\n    resourceType: Observation\n    mappings:\n      " +
            Fields.Replace("\n", "\n      ", StringComparison.Ordinal) : Fields;
        var ctx = decision == "absent" ? null : new ToFhirContext
        {
            ResourceIdProvider = _ => decision == "declined" ? null : new ResourceIdentity("host", "urn:test:host"),
        };
        var result = Run(Repository(bundleStart ? "Bundle" : "Observation", mappings), TestComposition(Observation()), ctx);

        var owner = SingleResource(result);
        ((string?)owner["id"]).ShouldBe(decision == "valid" ? "host" : null);
        ((string?)result.Value!["entry"]![0]!["fullUrl"]).ShouldBe(decision == "valid" ? "urn:test:host" : null);
        ((string?)owner["contained"]![0]!["id"]).ShouldBe("1");
        ((string?)owner["subject"]!["reference"]).ShouldBe("#1");
    }

    [Fact]
    public void GivenAnOmittedEntryWithADeclinedIdentity_WhenCheckingIncomingEdges_ThenTheMappedIdIsNotAnIdentity()
    {
        var result = Run(Repository("Bundle", """
            - name: lost
              with: { fhir: '$resource.entry.resource' }
              reference:
                resourceType: Patient
                mappings:
                  - name: assigned
                    with: { fhir: '$fhirRoot.id', value: mapped }
                  - name: refused
                    with: { fhir: '$fhirRoot.meta.security', value: TEST }
            - name: source
              with: { fhir: '$resource.entry.resource' }
              reference:
                resourceType: Observation
                mappings:
                  - name: status
                    with: { fhir: '$fhirRoot.status', value: final }
                  - name: subject
                    with: { fhir: '$fhirRoot.subject.reference', value: 'Patient/mapped' }
            """), TestComposition(Observation()));

        ((string?)SingleResource(result)["subject"]?["reference"]).ShouldBe("Patient/mapped");
        result.Issues.ShouldNotContain(i => i.Code == FhirConnectIssueCodes.UnresolvedReference);
    }

    [Fact]
    public void GivenReferencesInMappedIdMetadata_WhenNoIdIsAssigned_ThenTheyNeverEnterIntegrityChecking()
    {
        var metadata = JsonNode.Parse("""{"extension":[{"url":"urn:test","valueReference":{"reference":"#missing"}}]}""")!.AsObject();
        var converter = new StubConverter(new ConversionResult<FhirValue>(new FhirValue("id", Ignixa.Abstractions.FhirVersion.R4,
            JsonValue.Create("mapped"), metadata), Fidelity.Lossless, []));
        var result = Run(Repository("Observation", """
            - name: status
              with: { fhir: '$resource.status', value: final }
            - name: assigned
              with: { fhir: '$resource.id', openehr: '$archetype/name' }
            """), TestComposition(Observation()), converter: converter);

        SingleResource(result).ToJsonString().ShouldBe("""{"resourceType":"Observation","status":"final"}""");
        result.Issues.ShouldNotContain(i => i.Code == FhirConnectIssueCodes.UnresolvedReference);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenNoHostId_WhenAnUnpublishedRestFullUrlCompetesWithTheOnlyAdmittedBase_ThenTheRelativeReferenceUsesTheAdmittedBase(bool invalidOverride)
    {
        var repository = Repository("Bundle", """
            - name: source
              with: { fhir: '$resource.entry.resource' }
              reference:
                resourceType: Observation
                mappings:
                  - { name: id, with: { fhir: '$fhirRoot.id', value: mapped } }
                  - { name: status, with: { fhir: '$fhirRoot.status', value: final } }
                  - { name: subject, with: { fhir: '$fhirRoot.subject.reference', value: 'Patient/p' } }
            - name: withheld
              with: { fhir: '$resource.entry.resource' }
              reference: { resourceType: Patient, mappings: [] }
            - name: admitted
              with: { fhir: '$resource.entry.resource' }
              reference:
                resourceType: Patient
                mappings: [{ name: active, with: { fhir: '$fhirRoot.active', value: 'true' } }]
            - name: mismatch
              with: { fhir: '$resource.entry.resource' }
              reference:
                resourceType: Patient
                mappings: [{ name: active, with: { fhir: '$fhirRoot.active', value: 'true' } }]
            """);
        var result = Run(repository, TestComposition(Observation()), new ToFhirContext
        {
            ResourceIdProvider = request => request.MappingName.Split('/')[^1] switch
            {
                "source" => invalidOverride ? new ResourceIdentity("not_an_id", "https://b.example/fhir/Observation/mapped") : null,
                "withheld" => new ResourceIdentity("p", "https://a.example/fhir/Patient/p"),
                "admitted" => new ResourceIdentity("q", "https://a.example/fhir/Patient/q"),
                "mismatch" => new ResourceIdentity("p", "https://b.example/fhir/Patient/wrong"),
                _ => throw new InvalidOperationException("Unexpected entry"),
            },
        });

        var entries = result.Value!["entry"]!.AsArray();
        entries.Select(e => (string?)e!["fullUrl"]).ShouldBe([null, "https://a.example/fhir/Patient/q", null]);
        var source = entries[0]!["resource"]!.AsObject();
        source.ContainsKey("id").ShouldBeFalse();
        source.ContainsKey("subject").ShouldBeFalse();
        result.Issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference && i.FhirPath == "Observation.subject.reference").ShouldBe(1);
    }

    private static FhirConnectRepository Repository(string type, string mappings) =>
        Load(MapModel("OBSERVATION.a", ObservationArchetype, type, mappings), Context("OBSERVATION.a", ["OBSERVATION.a"]));
}
