// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Engine;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.PlanFixture;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// Source-occurrence identity of the write plan (11.8 fix round 1, Critical 1): distinct FHIR source occurrences never
/// become one openEHR occurrence, neither through a repeat key that forgets an ancestor nor through a shared singleton.
/// </summary>
public class OpenEhrSourceIdentityTests
{
    [Fact]
    public void GivenEventsUnderDistinctSourcesOfASingleton_WhenStaged_ThenTheSecondSourceIsRefusedNotMerged()
    {
        var fixture = new PlanFixture();
        var observation = fixture.Target(PlanTemplate.Observation);
        var @event = fixture.Target(PlanTemplate.Event);
        var first = OpenEhrScope.Root.Enter(observation, "report", 0).Enter(@event, "effective", 0);
        var second = OpenEhrScope.Root.Enter(observation, "report", 1).Enter(@event, "effective", 0);
        fixture.Stage(19, (PlanTemplate.History + "/origin", Time("2024-01-02T03:04:05Z"))).ShouldBeTrue();
        fixture.Stage(20, first, (PlanTemplate.Event, Time("2024-01-02T03:04:05Z"))).ShouldBeTrue();
        fixture.Stage(10, first, (PlanTemplate.Reading, Quantity(120))).ShouldBeTrue();
        fixture.Stage(21, second, (PlanTemplate.Event, Time("2024-01-02T03:04:05Z"))).ShouldBeFalse();
        fixture.Stage(11, second, (PlanTemplate.Taken, Time("2024-01-02T03:00:00Z"))).ShouldBeFalse();

        var composition = fixture.Build();

        Select(composition, PlanTemplate.Event).ShouldHaveSingleItem();
        Select(composition, PlanTemplate.Reading).ShouldHaveSingleItem();
        Select(composition, PlanTemplate.Taken).ShouldBeEmpty();
        fixture.Issues().ShouldBe(
        [
            (FhirConnectIssueCodes.OpenEhrConflict, 21, PlanTemplate.Event),
            (FhirConnectIssueCodes.OpenEhrConflict, 11, PlanTemplate.Taken),
        ]);
    }

    [Fact]
    public void GivenDistinctSourcesDrivingOneSingleton_WhenStaged_ThenOnlyAgreeingValuesOfTheSecondAreMerged()
    {
        var fixture = new PlanFixture();
        var tree = fixture.Target(PlanTemplate.Event + "/data[at0003]");
        var @event = fixture.Event(0);
        fixture.StageEvent(@event);

        fixture.Stage(10, @event.Enter(tree, "component", 0), (PlanTemplate.Reading, Quantity(120))).ShouldBeTrue();
        fixture.Stage(11, @event.Enter(tree, "component", 1), (PlanTemplate.Taken, Time("2024-01-02T03:00:00Z"))).ShouldBeFalse();
        fixture.Stage(12, @event.Enter(tree, "component", 1), (PlanTemplate.Reading, Quantity(120))).ShouldBeTrue();
        fixture.Stage(13, @event.Enter(tree, "component", 0), (PlanTemplate.Taken, Time("2024-01-02T02:00:00Z"))).ShouldBeTrue();

        var composition = fixture.Build();

        Select(composition, PlanTemplate.Reading + "/value").ShouldHaveSingleItem().ShouldBeOfType<DvQuantity>().Magnitude.ShouldBe(120);
        Select(composition, PlanTemplate.Taken + "/value").ShouldHaveSingleItem().ShouldBeOfType<DvDateTime>().Value.ShouldBe("2024-01-02T02:00:00Z");
        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.OpenEhrConflict, 11, PlanTemplate.Taken)]);
    }

    [Fact]
    public void GivenContextFieldsFromDistinctSourcesOfTheContext_WhenStaged_ThenOnlyAgreeingFieldsOfTheSecondAreMerged()
    {
        var fixture = new PlanFixture(PlanTemplate.BoundedTemplate);
        var context = fixture.Target("/context");
        var first = OpenEhrScope.Root.Enter(context, "encounter", 0);
        var second = OpenEhrScope.Root.Enter(context, "encounter", 1);
        var start = Time("2024-01-02T03:04:05Z");

        fixture.Stage(10, first, (PlanTemplate.BoundedNote, Text("note")), ("/context/start_time", start)).ShouldBeTrue();
        fixture.Stage(11, second, ("/context/health_care_facility", new PartyIdentified { Name = "Other lab" })).ShouldBeFalse();
        fixture.Stage(12, second, ("/context/start_time", Time("2024-01-02T03:04:05Z"))).ShouldBeTrue();
        fixture.Stage(13, first, ("/context/setting", Coded("home", "openehr", "225"))).ShouldBeTrue();

        var composition = fixture.Build(Context() with { TemplateId = PlanTemplate.BoundedTemplateId, HealthCareFacility = new PartyIdentified { Name = "Lab" } });

        composition.Context!.HealthCareFacility!.Name.ShouldBe("Lab");
        composition.Context.StartTime!.Value.ShouldBe("2024-01-02T03:04:05Z");
        composition.Context.Setting!.DefiningCode!.CodeString.ShouldBe("225");
        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.OpenEhrConflict, 11, "/context/health_care_facility")]);
    }

    [Fact]
    public void GivenContextFieldsFromDistinctSourcesWithoutAContextNode_WhenStaged_ThenTheRmContextIsClaimedToo()
    {
        var fixture = new PlanFixture(PlanTemplate.BareTemplate);
        OpenEhrTarget.Resolve(PlanTemplate.BareTemplate, Path("/context")).Target.ShouldBeNull();
        var root = fixture.Target("/");
        var first = OpenEhrScope.Root.Enter(root, "report", 0);
        var second = OpenEhrScope.Root.Enter(root, "report", 1);

        fixture.Stage(10, first, ("/context/start_time", Time("2022-02-03T04:05:06+01:00"))).ShouldBeTrue();
        fixture.Stage(11, second, ("/context/health_care_facility", new PartyIdentified { Name = "Other lab" })).ShouldBeFalse();
        fixture.Stage(12, second, ("/context/start_time", Time("2022-02-03T04:05:06+01:00"))).ShouldBeTrue();
        fixture.Stage(13, second, ("/composer", new PartyIdentified { Name = "Lab" })).ShouldBeTrue();

        var composition = fixture.Build(Context() with { TemplateId = PlanTemplate.BareTemplateId });

        composition.Context!.StartTime!.Value.ShouldBe("2022-02-03T04:05:06+01:00");
        composition.Context.HealthCareFacility.ShouldBeNull();
        composition.Composer.ShouldBeOfType<PartyIdentified>().Name.ShouldBe("Lab");
        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.OpenEhrConflict, 11, "/context/health_care_facility")]);
    }

    [Fact]
    public void GivenTwoReadsAtTheSameOrdinal_WhenTheyDriveOneRepeat_ThenEachHasItsOwnOccurrence()
    {
        var fixture = new PlanFixture();
        var analyte = fixture.Target(PlanTemplate.Analyte);
        var @event = fixture.Event(0);
        fixture.StageEvent(@event);

        fixture.Stage(10, @event.Enter(analyte, "result", 0), (PlanTemplate.AnalyteName, Text("from result"))).ShouldBeTrue();
        fixture.Stage(11, @event.Enter(analyte, "hasMember", 0), (PlanTemplate.AnalyteName, Text("from hasMember"))).ShouldBeTrue();
        fixture.Stage(12, @event.Enter(analyte, "result", 0), (PlanTemplate.AnalyteValue, Quantity(4, "mmol/l"))).ShouldBeTrue();

        var composition = fixture.Build();

        Select(composition, PlanTemplate.AnalyteName + "/value").Cast<DvText>().Select(text => text.Value).ShouldBe(["from result", "from hasMember"]);
        Select(composition, PlanTemplate.Analyte).Count.ShouldBe(2);
        Select(composition, PlanTemplate.AnalyteValue).ShouldHaveSingleItem();
        fixture.Diagnostics.Issues.ShouldBeEmpty();
    }
}
