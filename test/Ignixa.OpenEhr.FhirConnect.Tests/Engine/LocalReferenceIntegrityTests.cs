// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineFixtures;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineHarness;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

public class LocalReferenceIntegrityTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void GivenALiteralLocalReference_WhenItsTargetIsMissingOrWithheld_ThenTheWholeReferenceIsRemoved(bool createTarget, bool withhold)
    {
        const string Literal = """
            - name: status
              with: { fhir: '$resource.status', value: final }
            - name: literal
              with: { fhir: '$resource.focus' }
              manual:
                - name: fields
                  fhir:
                    - { path: display, value: 'sample display' }
                    - { path: reference, value: '#1' }
            """;
        const string Target = """
            - name: child
              with: { fhir: '$resource.derivedFrom' }
              reference:
                resourceType: Observation
                mappings:
                  - name: childStatus
                    with: { fhir: '$fhirRoot.status', value: final }
            """;
        const string Refused = "\n      - name: label\n        with: { fhir: '$fhirRoot.meta.security', value: TEST }";
        var mappings = Literal + (createTarget ? "\n" + Target + (withhold ? Refused : "") : "");
        var result = Run(Load(MapModel("OBSERVATION.a", ObservationArchetype, "Observation", mappings),
            Context("OBSERVATION.a", ["OBSERVATION.a"])), TestComposition(Observation()));

        if (withhold)
        {
            Resources(result.Value.ShouldNotBeNull()).ShouldBeEmpty();
            result.Fidelity.ShouldBe(Fidelity.Unmapped);
            result.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.ResourceWithheld && i.MappingName == "label");
            return;
        }

        var owner = SingleResource(result);
        if (createTarget)
        {
            Text(owner, "contained", "id").ShouldBe("1");
            Text(owner, "focus", "reference").ShouldBe("#1");
            Text(owner, "focus", "display").ShouldBe("sample display");
            result.Issues.ShouldBeEmpty();
            return;
        }

        owner.ToJsonString().ShouldBe("""{"resourceType":"Observation","status":"final"}""");
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        var issue = result.Issues.Single(i => i.MappingName == "literal");
        (issue.File, issue.FhirPath).ShouldBe(("maps/OBSERVATION.a.yml", "Observation.focus.reference"));
        issue.Line.ShouldBeGreaterThan(0);
        issue.Column.ShouldBeGreaterThan(0);
        issue.OpenEhrPath.ShouldNotBeNullOrEmpty();
        issue.Message.ShouldNotContain("sample display");
        issue.Message.ShouldNotContain("#1");
    }
}
