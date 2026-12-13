// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Engine;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.PlanFixture;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// The plan's projection of a converted value (DECISION p11-value-projection): a copy without the undeclared optional
/// members, the converted objects untouched, the walk charged to the staging work budget before it is done.
/// </summary>
public class OpenEhrPlanProjectionTests
{
    [Fact]
    public void GivenAQuantityWithAnUndeclaredUnitSystem_WhenProjected_ThenACopyWithoutItIsChargedReportedAndStaged()
    {
        var fixture = new PlanFixture();
        var leaf = fixture.Target(PlanTemplate.Reading + "/value");
        var converted = new DvQuantity { Magnitude = 120, Units = "mm[Hg]", UnitsSystem = "http://unitsofmeasure.org" };
        var before = fixture.Plan.Work;

        var projected = fixture.Plan.Project(Origin(10), leaf, converted, "Observation.valueQuantity").ShouldBeOfType<DvQuantity>();

        projected.ShouldNotBeSameAs(converted);
        (projected.Magnitude, projected.Units, projected.UnitsSystem).ShouldBe((120d, "mm[Hg]", (string?)null));
        converted.UnitsSystem.ShouldBe("http://unitsofmeasure.org");
        (fixture.Plan.Work - before).ShouldBeGreaterThan(0);
        var issue = fixture.Diagnostics.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.Severity, issue.Line, issue.MappingName, issue.FhirPath, issue.OpenEhrPath).ShouldBe(
            (FhirConnectIssueCodes.UndeclaredMember, FhirConnectIssueSeverity.Warning, 10, "mapping", "Observation.valueQuantity", PlanTemplate.Reading + "/value/units_system"));
        fixture.Diagnostics.Fidelity.ShouldBe(Fidelity.Lossy);
        fixture.Plan.Stage(Origin(10), OpenEhrScope.Root, [new OpenEhrWrite(leaf, projected)]).ShouldBeTrue();
    }

    [Fact]
    public void GivenAValueWithNothingUndeclared_WhenProjected_ThenTheSameInstanceIsReturnedWithoutAnIssue()
    {
        var fixture = new PlanFixture();
        var converted = Quantity(120);

        fixture.Plan.Project(Origin(10), fixture.Target(PlanTemplate.Reading + "/value"), converted, null).ShouldBeSameAs(converted);

        fixture.Diagnostics.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAConstructionContextField_WhenProjected_ThenItIsReturnedUnchanged()
    {
        var fixture = new PlanFixture();
        var setting = Coded("other care", "openehr", "238");
        setting.DefiningCode!.PreferredTerm = "other care";

        fixture.Plan.Project(Origin(10), fixture.Target("/context/setting"), setting, null).ShouldBeSameAs(setting);

        setting.DefiningCode.PreferredTerm.ShouldBe("other care");
        fixture.Diagnostics.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAListLongerThanTheWorkBudget_WhenProjected_ThenItIsRefusedWithOneMappingLimitAndTheBudgetStaysSpent()
    {
        // The Note's DV_TEXT declares its mappings but not a mapping's target, so every one of the repeated items is
        // walked (and its target's preferred term dropped) until the staging budget runs out.
        var fixture = new PlanFixture(PlanTemplate.BoundedTemplate);
        var leaf = fixture.Target(PlanTemplate.BoundedNote + "/value");
        var target = Code("SNOMED-CT", "1");
        target.PreferredTerm = "one";
        var mapping = new TermMapping { Match = '=', Target = target };
        var text = new DvText { Value = "note", Mappings = [.. Enumerable.Repeat(mapping, 200_000)] };

        fixture.Plan.Project(Origin(10), leaf, text, null).ShouldBeNull();

        fixture.Plan.Work.ShouldBeLessThanOrEqualTo(OpenEhrWritePlan.MaxWork);
        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.MappingLimit, 10, PlanTemplate.BoundedNote + "/value")]);
        target.PreferredTerm.ShouldBe("one");

        var later = Quantity(1);
        fixture.Plan.Project(Origin(11), leaf, later, null).ShouldBeSameAs(later);
        fixture.Stage(12, (PlanTemplate.BoundedNote, Text("later"))).ShouldBeFalse();
        fixture.Issues().ShouldHaveSingleItem();
    }
}
