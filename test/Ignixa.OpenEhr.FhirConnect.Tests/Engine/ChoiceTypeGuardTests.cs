// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineFixtures;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineHarness;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// openFHIR's fhirCondition type guard reads populated output only (F41(2)): a choice a <c>NONE</c> mapping cast but no
/// child wrote is pending, so it reaches nothing and the guard passes; once written, its type counts.
/// </summary>
public class ChoiceTypeGuardTests
{
    private const string Item = "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0005]";

    [Theory]
    [InlineData("$fhirRoot")]
    [InlineData("$fhirRoot.as(Quantity)")]
    [InlineData("$resource.value")]
    [InlineData("$resource.value.ofType(Quantity)")]
    public void GivenAPendingChoiceCastUnderNone_WhenATypeGuardReadsIt_ThenTheGuardPasses(string targetRoot)
    {
        var result = Run(Repository(targetRoot, criterion: "string", writeUnit: false), Composition());

        ((string?)SingleResource(result)["status"]).ShouldBe("final");
        result.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("$fhirRoot", "string", false)]
    [InlineData("$fhirRoot", "Quantity", true)]
    [InlineData("$fhirRoot.as(Quantity)", "string", false)]
    [InlineData("$resource.value", "string", false)]
    public void GivenAPopulatedChoiceCastUnderNone_WhenATypeGuardReadsIt_ThenItsTypeDecides(string targetRoot, string criterion, bool runs)
    {
        var result = Run(Repository(targetRoot, criterion, writeUnit: true), Composition());

        var resource = SingleResource(result);
        resource["valueQuantity"]!.ToJsonString().ShouldBe("""{"unit":"mg"}""");
        ((string?)resource["status"]).ShouldBe(runs ? "final" : null);
        result.Issues.Select(issue => (issue.Code, issue.MappingName)).ShouldBe(runs ? [] : [(FhirConnectIssueCodes.MappingSkipped, "guarded")]);
    }

    private static FhirConnectRepository Repository(string targetRoot, string criterion, bool writeUnit)
    {
        // The guarded mapping's children list is indented under followedBy.mappings (column 6).
        var unit = writeUnit ? "      - name: unit\n        with: { fhir: \"$fhirRoot.unit\", value: mg }\n" : string.Empty;
        return Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: quantity
                  with: { fhir: "$resource.value.as(Quantity)", openehr: "{{Item}}", type: NONE }
                  followedBy:
                    mappings:
                {{unit}}      - name: guarded
                        with: { fhir: "$resource.status", value: final }
                        fhirCondition:
                          targetRoot: "{{targetRoot}}"
                          operator: type
                          criteria: "{{criterion}}"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));
    }

    private static Ignixa.OpenEhr.Rm.Composition Composition() =>
        TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0005", DvText("a string value")))));
}
