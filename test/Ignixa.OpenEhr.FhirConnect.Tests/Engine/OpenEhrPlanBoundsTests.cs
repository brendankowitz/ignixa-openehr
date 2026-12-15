// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Engine;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.PlanFixture;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// Mandatory-member pruning against real lower bounds (11.8 fix round 1, Important 5): an occurrence with fewer
/// required children than its template demands is omitted before construction, and a member the effective
/// construction context supplies counts as present.
/// </summary>
public class OpenEhrPlanBoundsTests
{
    private static readonly PartyIdentified Facility = new() { Name = "Lab" };

    [Fact]
    public void GivenFewerRequiredRepeatsThanTheLowerBound_WhenBuilt_ThenTheirOccurrenceIsOmittedBeforeConstruction()
    {
        var fixture = new PlanFixture(PlanTemplate.BoundedTemplate);
        var pair = fixture.Target(PlanTemplate.BoundedPair);
        fixture.Stage(10, (PlanTemplate.BoundedNote, Text("note"))).ShouldBeTrue();
        fixture.Stage(11, OpenEhrScope.Root.Enter(pair, 0), (PlanTemplate.BoundedPair, Text("left"))).ShouldBeTrue();

        var composition = fixture.Build(Bounded() with { HealthCareFacility = Facility });

        Select(composition, PlanTemplate.BoundedNote + "/value").ShouldHaveSingleItem().ShouldBeOfType<DvText>().Value.ShouldBe("note");
        Select(composition, PlanTemplate.BoundedPairs).ShouldBeEmpty();
        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.TemplateConstraint, 11, PlanTemplate.BoundedPair)]);
    }

    [Fact]
    public void GivenAsManyRequiredRepeatsAsTheLowerBound_WhenBuilt_ThenTheyAreKept()
    {
        var fixture = new PlanFixture(PlanTemplate.BoundedTemplate);
        var pair = fixture.Target(PlanTemplate.BoundedPair);
        fixture.Stage(11, OpenEhrScope.Root.Enter(pair, 0), (PlanTemplate.BoundedPair, Text("left"))).ShouldBeTrue();
        fixture.Stage(12, OpenEhrScope.Root.Enter(pair, 1), (PlanTemplate.BoundedPair, Text("right"))).ShouldBeTrue();

        var composition = fixture.Build(Bounded() with { HealthCareFacility = Facility });

        Select(composition, PlanTemplate.BoundedPair + "/value").Cast<DvText>().Select(text => text.Value).ShouldBe(["left", "right"]);
        fixture.Diagnostics.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenRequiredFacilityFromTheCaller_WhenBuilt_ThenTheContextContentIsKept()
    {
        var fixture = new PlanFixture(PlanTemplate.BoundedTemplate);
        fixture.Stage(10, (PlanTemplate.BoundedNote, Text("note"))).ShouldBeTrue();

        var composition = fixture.Build(Bounded() with { HealthCareFacility = Facility });

        Select(composition, PlanTemplate.BoundedNote + "/value").ShouldHaveSingleItem();
        composition.Context!.HealthCareFacility!.Name.ShouldBe("Lab");
        fixture.Diagnostics.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenRequiredFacilityFromAMapping_WhenBuilt_ThenTheContextContentIsKept()
    {
        var fixture = new PlanFixture(PlanTemplate.BoundedTemplate);
        fixture.Stage(10, (PlanTemplate.BoundedNote, Text("note"))).ShouldBeTrue();
        fixture.Stage(11, ("/context/health_care_facility", new PartyIdentified { Name = "Mapped lab" })).ShouldBeTrue();

        var composition = fixture.Build(Bounded());

        Select(composition, PlanTemplate.BoundedNote + "/value").ShouldHaveSingleItem();
        composition.Context!.HealthCareFacility!.Name.ShouldBe("Mapped lab");
        fixture.Diagnostics.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenRequiredFacilityOnlyFromAnOmittedGroup_WhenBuilt_ThenTheContextContentIsOmittedToo()
    {
        var fixture = new PlanFixture(PlanTemplate.BoundedTemplate);
        var pair = fixture.Target(PlanTemplate.BoundedPair);
        fixture.Stage(10, (PlanTemplate.BoundedNote, Text("note"))).ShouldBeTrue();
        fixture.Stage(11, OpenEhrScope.Root.Enter(pair, 0),
            ("/context/health_care_facility", new PartyIdentified { Name = "Mapped lab" }), (PlanTemplate.BoundedPair, Text("left"))).ShouldBeTrue();

        // The single pair omits group 11, which takes the only facility with it; the note's context then lacks it too.
        fixture.Plan.Build(Bounded(), CancellationToken.None).ShouldBeNull();

        fixture.Issues().Take(2).ShouldBe(
        [
            (FhirConnectIssueCodes.TemplateConstraint, 11, PlanTemplate.BoundedPair),
            (FhirConnectIssueCodes.TemplateConstraint, 10, "/context/health_care_facility"),
        ]);
        fixture.Diagnostics.HasFatal.ShouldBeTrue();
    }

    [Fact]
    public void GivenOverlappingAlternativesUnderOneAttribute_WhenOneWriteCanSatisfyBoth_ThenItIsNotPruned()
    {
        var fixture = new PlanFixture(PlanTemplate.BoundedTemplate);
        fixture.Stage(10, (PlanTemplate.BoundedOption, Text("chosen"))).ShouldBeTrue();

        var composition = fixture.Build(Bounded() with { HealthCareFacility = Facility });

        Select(composition, PlanTemplate.BoundedOption + "/value").ShouldHaveSingleItem().ShouldBeOfType<DvText>().Value.ShouldBe("chosen");
        fixture.Diagnostics.Issues.ShouldBeEmpty();
    }

    private static ConstructionContext Bounded() => Context() with { TemplateId = PlanTemplate.BoundedTemplateId };
}
