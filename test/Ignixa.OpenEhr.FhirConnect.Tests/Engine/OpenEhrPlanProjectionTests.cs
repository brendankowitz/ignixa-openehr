// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Engine;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.PlanFixture;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// The plan's projection of a projectable write (DECISION p11-value-projection): it is admitted without the undeclared
/// optional members, the converted objects stay untouched, the walk is the admission walk (charged to the staging work
/// budget before it is done), and each drop is reported only once its group is staged.
/// </summary>
public class OpenEhrPlanProjectionTests
{
    [Fact]
    public void GivenAQuantityWithAnUndeclaredUnitSystem_WhenStagedAsProjectable_ThenACopyWithoutItIsBuiltAndTheDropIsReported()
    {
        var fixture = new PlanFixture();
        var scope = fixture.Event(0);
        fixture.StageEvent(scope);
        var converted = new DvQuantity { Magnitude = 120, Units = "mm[Hg]", UnitsSystem = "http://unitsofmeasure.org" };

        fixture.Plan.Stage(Origin(10), scope, [Projectable(fixture, PlanTemplate.Reading + "/value", converted, "Observation.valueQuantity")]).ShouldBeTrue();
        fixture.Diagnostics.Issues.ShouldBeEmpty();

        var built = Select(fixture.Build(), PlanTemplate.Reading + "/value").ShouldHaveSingleItem().ShouldBeOfType<DvQuantity>();

        (built.Magnitude, built.Units, built.UnitsSystem).ShouldBe((120d, "mm[Hg]", (string?)null));
        converted.UnitsSystem.ShouldBe("http://unitsofmeasure.org");
        var issue = fixture.Diagnostics.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.Severity, issue.Line, issue.MappingName, issue.FhirPath, issue.OpenEhrPath).ShouldBe(
            (FhirConnectIssueCodes.UndeclaredMember, FhirConnectIssueSeverity.Warning, 10, "mapping", "Observation.valueQuantity", PlanTemplate.Reading + "/value/units_system"));
        fixture.Diagnostics.Fidelity.ShouldBe(Fidelity.Lossy);
    }

    [Fact]
    public void GivenTheSameValueNotProjectable_WhenStaged_ThenItIsRefusedAsBefore()
    {
        var fixture = new PlanFixture();
        var value = new DvQuantity { Magnitude = 120, Units = "mm[Hg]", UnitsSystem = "http://unitsofmeasure.org" };

        fixture.Stage(10, (PlanTemplate.Reading, value)).ShouldBeFalse();

        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.TemplateConstraint, 10, PlanTemplate.Reading)]);
    }

    [Fact]
    public void GivenAProjectableValueWithNothingUndeclared_WhenStaged_ThenNoIssueIsReported()
    {
        var fixture = new PlanFixture();

        fixture.Plan.Stage(Origin(10), OpenEhrScope.Root, [Projectable(fixture, PlanTemplate.Reading + "/value", Quantity(120))]).ShouldBeTrue();

        fixture.Diagnostics.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAProjectableConstructionContextField_WhenStaged_ThenItIsKeptAsItIs()
    {
        var fixture = new PlanFixture();
        var setting = Coded("other care", "openehr", "238");
        setting.DefiningCode!.PreferredTerm = "other care";

        fixture.Plan.Stage(Origin(10), OpenEhrScope.Root, [Projectable(fixture, "/context/setting", setting)]).ShouldBeTrue();

        fixture.Build().Context!.Setting!.DefiningCode!.PreferredTerm.ShouldBe("other care");
        fixture.Diagnostics.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenADropInAGroupThatIsRefused_WhenStaged_ThenOnlyTheRefusalIsReported()
    {
        // The first write projects; the second is refused, so the group stages nothing and reports no kept member.
        var fixture = new PlanFixture();
        var projected = Projectable(fixture, PlanTemplate.Reading + "/value", new DvQuantity { Magnitude = 1, Units = "mm[Hg]", UnitsSystem = "http://unitsofmeasure.org" });
        var refused = new OpenEhrWrite(fixture.Target(PlanTemplate.Taken), Text("not a time"));

        fixture.Plan.Stage(Origin(10), OpenEhrScope.Root, [projected, refused]).ShouldBeFalse();

        fixture.Issues().ShouldHaveSingleItem().Code.ShouldBe(FhirConnectIssueCodes.TemplateConstraint);
    }

    [Fact]
    public void GivenAListLongerThanTheWorkBudget_WhenProjected_ThenItIsRefusedWithOneMappingLimitAndTheBudgetStaysSpent()
    {
        // The Note's DV_TEXT declares its mappings (without a count) but not a mapping's target, so every one of the
        // repeated items is walked until the staging budget runs out.
        var fixture = new PlanFixture(PlanTemplate.BoundedTemplate);
        var target = Code("SNOMED-CT", "1");
        target.PreferredTerm = "one";
        var text = new DvText { Value = "note", Mappings = [.. Enumerable.Repeat(new TermMapping { Match = '=', Target = target }, 200_000)] };

        fixture.Plan.Stage(Origin(10), OpenEhrScope.Root, [Projectable(fixture, PlanTemplate.BoundedNote + "/value", text)]).ShouldBeFalse();

        fixture.Plan.Work.ShouldBeLessThanOrEqualTo(OpenEhrWritePlan.MaxWork);
        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.MappingLimit, 10, PlanTemplate.BoundedNote + "/value")]);
        target.PreferredTerm.ShouldBe("one");
        fixture.Stage(12, (PlanTemplate.BoundedNote, Text("later"))).ShouldBeFalse();
        fixture.Issues().ShouldHaveSingleItem();
    }

    [Fact]
    public void GivenManyAcceptedWritesEachDroppingManyMembers_WhenStaged_ThenWhatIsHeldForTheBuildIsSmallAndTheListedOutputUnchanged()
    {
        // 100 groups x 300 dropped preferred terms. Holding a full path per drop until the build would keep megabytes
        // of text for at most 254 listable issues; the plan keeps compact records under a conversion-wide cap instead.
        var fixture = new PlanFixture(PlanTemplate.BoundedTemplate);
        var target = Code("SNOMED-CT", "1");
        target.PreferredTerm = "one";
        var write = Projectable(fixture, PlanTemplate.BoundedNote + "/value",
            new DvText { Value = "note", Mappings = [.. Enumerable.Repeat(new TermMapping { Match = '=', Target = target }, 300)] });
        fixture.Plan.Stage(Origin(10), OpenEhrScope.Root, [write]).ShouldBeTrue();
        var before = GC.GetTotalMemory(forceFullCollection: true);

        for (var i = 1; i < 100; i++)
        {
            fixture.Plan.Stage(Origin(10 + i), OpenEhrScope.Root, [write]).ShouldBeTrue();
        }

        var held = GC.GetTotalMemory(forceFullCollection: true) - before;
        held.ShouldBeLessThan(2 * 1024 * 1024);
        fixture.Build(Context() with { TemplateId = PlanTemplate.BoundedTemplateId, HealthCareFacility = new PartyIdentified { Name = "Lab" } });
        var issues = fixture.Diagnostics.Issues;
        issues.Count.ShouldBe(SourceLimits.MaxIssues - 1);
        issues.Take(issues.Count - 1).ShouldAllBe(issue => issue.Code == FhirConnectIssueCodes.UndeclaredMember);
        (issues[0].Line, issues[0].OpenEhrPath).ShouldBe((10, PlanTemplate.BoundedNote + "/value/mappings[1]/target/preferred_term"));
        (issues[^2].Line, issues[^2].OpenEhrPath).ShouldBe((10, PlanTemplate.BoundedNote + "/value/mappings[254]/target/preferred_term"));
        (issues[^1].Code, issues[^1].Message).ShouldBe((FhirConnectIssueCodes.InputLimit, "more issues were found than are listed; the fidelity still counts them"));
        fixture.Diagnostics.Fidelity.ShouldBe(Fidelity.Lossy);
    }

    [Fact]
    public void GivenRecordsHeldByAGroupThatIsPruned_WhenTheAllowanceIsSpent_ThenASurvivingGroupsDropIsStillCountedByTheSummary()
    {
        // The second event never gets a time, so its group (6,000 dropped preferred terms of depth 3, more records than
        // the conversion keeps, leaving fewer than 2 of its nodes) is pruned. The first event's coded text then has no
        // room left for its depth-2 record, but its drop still counts.
        var fixture = new PlanFixture(ProjectionTemplate.Template);
        var first = OpenEhrScope.Root.Enter(fixture.Target(ProjectionTemplate.Event), 0);
        var second = OpenEhrScope.Root.Enter(fixture.Target(ProjectionTemplate.Event), 1);
        fixture.Stage(90, (ProjectionTemplate.History + "/origin", Time("2024-01-02T03:04:05Z"))).ShouldBeTrue();
        fixture.Stage(91, first, (ProjectionTemplate.Event, Time("2024-01-02T03:04:05Z"))).ShouldBeTrue();
        var target = Code("SNOMED-CT", "1");
        target.PreferredTerm = "one";
        var coded = new DvCodedText { Value = "coded", DefiningCode = Code("local", "at1"), Mappings = [.. Enumerable.Repeat(new TermMapping { Match = '=', Target = target }, 6_000)] };
        fixture.Plan.Stage(Origin(10), second, [Projectable(fixture, ProjectionTemplate.Mapped + "/value", coded)]).ShouldBeTrue();
        var survivor = new DvCodedText { Value = "kept", DefiningCode = Code("local", "at2") };
        survivor.DefiningCode.PreferredTerm = "kept";
        fixture.Plan.Stage(Origin(11), first, [Projectable(fixture, ProjectionTemplate.Coded + "/value", survivor)]).ShouldBeTrue();

        fixture.Build(Context() with { TemplateId = ProjectionTemplate.TemplateId });

        fixture.Issues().ShouldBe(
        [
            (FhirConnectIssueCodes.TemplateConstraint, 10, ProjectionTemplate.Event + "/time"),
            (FhirConnectIssueCodes.InputLimit, 0, null),
        ]);
        fixture.Diagnostics.Issues[^1].Message.ShouldBe("more issues were found than are listed; the fidelity still counts them");
    }

    private static OpenEhrWrite Projectable(PlanFixture fixture, string path, object value, string? fhirPath = null) =>
        new(fixture.Target(path), value) { Projectable = true, FhirPath = fhirPath };
}
