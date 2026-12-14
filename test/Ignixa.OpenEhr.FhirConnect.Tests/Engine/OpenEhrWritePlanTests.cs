// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Text;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Engine;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.PlanFixture;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// The FHIR → openEHR write plan (sub-task 11.8): every write is preflighted against the template and the RM before it
/// reaches the composition builder, so one bad write is omitted with a positioned issue instead of poisoning the build,
/// and the accepted writes are replayed with occurrence keys and hints in template and source order.
/// </summary>
public class OpenEhrWritePlanTests
{
    private const string Marker = "PATIENT-MARKER-4711";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenManagedOnlyContextMissingASelectedRequirement_WhenBuilt_ThenItsProducersAreDropped(bool merge)
    {
        var fixture = new PlanFixture(ContextTemplate());
        const string start = "/context[at0001]/start_time";
        const string missing = "/context[at0001]/other_context";
        fixture.Stage(10, (start, Time("2025-01-01T00:00:00Z"))).ShouldBeTrue();
        if (merge)
        {
            fixture.Stage(11, (start, Time("2025-01-01T00:00:00Z")), ("/composer", new PartyIdentified { Name = "Lab" })).ShouldBeTrue();
        }

        // After the groups are dropped, the caller's context still cannot meet this single branch's requirement.
        fixture.Plan.Build(Context(), CancellationToken.None).ShouldBeNull();
        fixture.Issues().Where(issue => issue.Line > 0).ShouldBe(merge
            ? [(FhirConnectIssueCodes.TemplateConstraint, 10, missing), (FhirConnectIssueCodes.TemplateConstraint, 11, missing)]
            : [(FhirConnectIssueCodes.TemplateConstraint, 10, missing)]);
    }

    [Fact]
    public void GivenSiblingContextWithoutTheNestedNoteConstraint_WhenWritingTheSelectedBranch_ThenBothTargetsAreRefused()
    {
        var fixture = new PlanFixture(ContextTemplate(withSibling: true));
        const string start = "/context[at0001]/start_time";
        const string note = "/context[at0001]/other_context[at0003]/item[at0004]";

        Write(17, start, Time("2025-01-01T00:00:00Z"));
        Write(18, note, Text("wrong"));

        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.UnsupportedConstraint, 17, start), (FhirConnectIssueCodes.UnsupportedConstraint, 18, note)]);
        fixture.Diagnostics.Issues.ShouldAllBe(issue => issue.Category == FhirConnectIssueCategory.Configuration);
        fixture.Diagnostics.Issues.ShouldAllBe(issue => !issue.Message.Contains("wrong") && !issue.Message.Contains("expected"));
        var context = fixture.Build().Context!;
        context.OtherContext.ShouldBeNull();
        context.StartTime!.Value.ShouldBe("2024-01-02T03:04:05Z");

        void Write(int line, string path, object value)
        {
            if (fixture.Plan.Resolve(Path(path), Origin(line)) is { } target)
            {
                fixture.Plan.Stage(Origin(line), OpenEhrScope.Root, [new OpenEhrWrite(target, value)]);
            }
        }
    }

    [Fact]
    public void GivenIncompatibleValuesNextToGoodSiblings_WhenBuilt_ThenOnlyTheIncompatibleWritesAreOmitted()
    {
        var fixture = new PlanFixture();
        var scope = fixture.Event(0);
        fixture.StageEvent(scope);

        fixture.Stage(10, scope, (PlanTemplate.Reading, Quantity(120))).ShouldBeTrue();
        fixture.Stage(11, scope, (PlanTemplate.Taken, Text(Marker))).ShouldBeFalse();
        fixture.Stage(12, scope, (PlanTemplate.Reading, Coded(Marker, "local", "at9"))).ShouldBeFalse();
        var analyte = scope.Enter(fixture.Target(PlanTemplate.Analyte), 0);
        fixture.Stage(13, analyte, (PlanTemplate.AnalyteName, Text("sodium"))).ShouldBeTrue();
        fixture.Stage(14, analyte, (PlanTemplate.AnalyteValue, new DvQuantity { Magnitude = 140, Units = Marker, UnitsSystem = Marker })).ShouldBeFalse();

        var composition = fixture.Build();

        Select(composition, PlanTemplate.Reading + "/value").ShouldHaveSingleItem().ShouldBeOfType<DvQuantity>().Magnitude.ShouldBe(120);
        Select(composition, PlanTemplate.Taken).ShouldBeEmpty();
        Select(composition, PlanTemplate.AnalyteName + "/value").ShouldHaveSingleItem().ShouldBeOfType<DvText>().Value.ShouldBe("sodium");
        Select(composition, PlanTemplate.AnalyteValue).ShouldBeEmpty();
        fixture.Issues().ShouldBe(
        [
            (FhirConnectIssueCodes.TemplateConstraint, 11, PlanTemplate.Taken),
            (FhirConnectIssueCodes.TemplateConstraint, 12, PlanTemplate.Reading),
            (FhirConnectIssueCodes.TemplateConstraint, 14, PlanTemplate.AnalyteValue),
        ]);
        fixture.Diagnostics.Fidelity.ShouldBe(Fidelity.Unmapped);
        fixture.Diagnostics.HasFatal.ShouldBeFalse();
        AssertValueFree(fixture);
    }

    [Fact]
    public void GivenValueStagedBeforeItsEventTime_WhenBuilt_ThenTheEventHintIsReplayedFirstAndBothAlternativesResolve()
    {
        var fixture = new PlanFixture();
        var first = fixture.Event(0);
        var second = fixture.Event(1);
        fixture.Stage(10, first, (PlanTemplate.Reading, Quantity(120))).ShouldBeTrue();
        fixture.Stage(11, second, (PlanTemplate.Reading, Text("not measured"))).ShouldBeTrue();
        fixture.Stage(12, OpenEhrScope.Root, (PlanTemplate.History + "/origin", Time("2024-01-02T03:04:05Z"))).ShouldBeTrue();
        fixture.Stage(13, second, (PlanTemplate.Event, Time("2024-01-02T04:00:00Z"))).ShouldBeTrue();
        fixture.Stage(14, first, (PlanTemplate.Event, Time("2024-01-02T03:04:05Z"))).ShouldBeTrue();

        var composition = fixture.Build();

        var events = Select(composition, PlanTemplate.Event);
        events.Count.ShouldBe(2);
        events.ShouldAllBe(e => e is PointEvent<ItemStructure>);
        Select(composition, PlanTemplate.Event + "/time").Cast<DvDateTime>().Select(time => time.Value)
            .ShouldBe(["2024-01-02T03:04:05Z", "2024-01-02T04:00:00Z"]);
        var readings = Select(composition, PlanTemplate.Reading + "/value");
        readings[0].ShouldBeOfType<DvQuantity>();
        readings[1].ShouldBeOfType<DvText>();
        fixture.Diagnostics.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenEventWithoutTime_WhenBuilt_ThenItsWritesAreOmittedBeforeConstruction()
    {
        // Both readings are projected (an undeclared unit system is dropped); only the surviving one may say so. The
        // pruned group reports its omission alone, never that the rest of its value was kept.
        var fixture = new PlanFixture();
        fixture.StageEvent(fixture.Event(0));
        fixture.Plan.Stage(Origin(10), fixture.Event(0), [ProjectableReading(fixture, 120)]).ShouldBeTrue();
        fixture.Plan.Stage(Origin(11), fixture.Event(1), [ProjectableReading(fixture, 80)]).ShouldBeTrue();

        var composition = fixture.Build();

        Select(composition, PlanTemplate.Event).ShouldHaveSingleItem();
        Select(composition, PlanTemplate.Reading + "/value").ShouldHaveSingleItem().ShouldBeOfType<DvQuantity>().Magnitude.ShouldBe(120);
        fixture.Issues().ShouldBe(
        [
            (FhirConnectIssueCodes.TemplateConstraint, 11, PlanTemplate.Event + "/time"),
            (FhirConnectIssueCodes.UndeclaredMember, 10, PlanTemplate.Reading + "/value/units_system"),
        ]);
        fixture.Diagnostics.Issues[0].Severity.ShouldBe(FhirConnectIssueSeverity.Warning);
        fixture.Diagnostics.Fidelity.ShouldBe(Fidelity.Unmapped);

        static OpenEhrWrite ProjectableReading(PlanFixture fixture, double magnitude) =>
            new(fixture.Target(PlanTemplate.Reading), new DvQuantity { Magnitude = magnitude, Units = "mm[Hg]", UnitsSystem = "http://unitsofmeasure.org" }) { Projectable = true };
    }

    [Fact]
    public void GivenAProjectedValue_WhenTheBuildFailsFatally_ThenNoDropIsReported()
    {
        // No composition is returned, so no value kept "the rest" of itself.
        var fixture = new PlanFixture();
        fixture.StageEvent(fixture.Event(0));
        fixture.Plan.Stage(Origin(10), fixture.Event(0),
            [new OpenEhrWrite(fixture.Target(PlanTemplate.Reading), new DvQuantity { Magnitude = 1, Units = "mm[Hg]", UnitsSystem = "http://unitsofmeasure.org" }) { Projectable = true }])
            .ShouldBeTrue();

        fixture.Plan.Build(Context() with { Composer = null }, CancellationToken.None).ShouldBeNull();

        fixture.Diagnostics.Issues.ShouldNotContain(issue => issue.Code == FhirConnectIssueCodes.UndeclaredMember);
    }

    [Fact]
    public void GivenHistoryWithoutOrigin_WhenBuilt_ThenTheObservationIsOmittedAndTheCompositionStillBuilds()
    {
        var fixture = new PlanFixture();
        fixture.Stage(10, fixture.Event(0), (PlanTemplate.Event, Time("2024-01-02T03:04:05Z"))).ShouldBeTrue();
        fixture.Stage(11, fixture.Event(0), (PlanTemplate.Reading, Quantity(120))).ShouldBeTrue();
        fixture.Stage(12, OpenEhrScope.Root, (PlanTemplate.ContextNote, Text("kept"))).ShouldBeTrue();

        var composition = fixture.Build();

        composition.Content.ShouldBeNull();
        Select(composition, PlanTemplate.ContextNote + "/value").ShouldHaveSingleItem().ShouldBeOfType<DvText>().Value.ShouldBe("kept");
        fixture.Issues().Select(issue => (issue.Code, issue.Line)).ShouldBe(
            [(FhirConnectIssueCodes.TemplateConstraint, 10), (FhirConnectIssueCodes.TemplateConstraint, 11)]);
        fixture.Issues().ShouldAllBe(issue => issue.OpenEhrPath == PlanTemplate.History + "/origin");
    }

    [Fact]
    public void GivenNestedRepeats_WhenBuilt_ThenEachSourceOccurrencePairHasItsOwnOccurrenceInSourceOrder()
    {
        var fixture = new PlanFixture();
        var analyte = fixture.Target(PlanTemplate.Analyte);
        var comment = fixture.Target(PlanTemplate.AnalyteComment);
        fixture.StageEvent(fixture.Event(0));
        fixture.StageEvent(fixture.Event(1), "2024-01-02T05:00:00Z");

        // Staged out of source order: (0,1) before (0,0); the analyte of (1,0) between them.
        fixture.Stage(10, fixture.Event(0).Enter(analyte, 1), (PlanTemplate.AnalyteName, Text("e0-a1"))).ShouldBeTrue();
        fixture.Stage(11, fixture.Event(1).Enter(analyte, 0), (PlanTemplate.AnalyteName, Text("e1-a0"))).ShouldBeTrue();
        fixture.Stage(12, fixture.Event(0).Enter(analyte, 0), (PlanTemplate.AnalyteName, Text("e0-a0"))).ShouldBeTrue();
        fixture.Stage(13, fixture.Event(0).Enter(analyte, 1).Enter(comment, 1), (PlanTemplate.AnalyteComment, Text("e0-a1-c1"))).ShouldBeTrue();
        fixture.Stage(14, fixture.Event(0).Enter(analyte, 1).Enter(comment, 0), (PlanTemplate.AnalyteComment, Text("e0-a1-c0"))).ShouldBeTrue();

        var composition = fixture.Build();

        var events = Select(composition, PlanTemplate.Event);
        events.Count.ShouldBe(2);
        Names(composition, PlanTemplate.Event + "[1]").ShouldBe(["e0-a0", "e0-a1"]);
        Names(composition, PlanTemplate.Event + "[2]").ShouldBe(["e1-a0"]);
        Select(composition, PlanTemplate.Event + "[1]/data[at0003]/items[" + PlanTemplate.AnalyteArchetype + "][2]/items[at0003]/value")
            .Cast<DvText>().Select(text => text.Value).ShouldBe(["e0-a1-c0", "e0-a1-c1"]);
        Select(composition, PlanTemplate.AnalyteComment).Count.ShouldBe(2);
        fixture.Diagnostics.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenOrdinalsThatWouldConcatenateAlike_WhenBuilt_ThenTheyStayDistinctOccurrences()
    {
        var fixture = new PlanFixture();
        var analyte = fixture.Target(PlanTemplate.Analyte);
        fixture.StageEvent(fixture.Event(0));
        fixture.Stage(10, fixture.Event(0).Enter(analyte, 1).Enter(analyte, 2), (PlanTemplate.AnalyteName, Text("one-two"))).ShouldBeTrue();
        fixture.Stage(11, fixture.Event(0).Enter(analyte, 12), (PlanTemplate.AnalyteName, Text("twelve"))).ShouldBeTrue();
        fixture.Stage(12, fixture.Event(0).Enter(analyte, 1).Enter(analyte, 2), (PlanTemplate.AnalyteValue, Quantity(1, "mmol/l"))).ShouldBeTrue();

        var composition = fixture.Build();

        Names(composition, PlanTemplate.Event).ShouldBe(["one-two", "twelve"]);
        Select(composition, PlanTemplate.Event + "/data[at0003]/items[" + PlanTemplate.AnalyteArchetype + "][1]/items[at0001]/value").ShouldHaveSingleItem();
        Select(composition, PlanTemplate.Event + "/data[at0003]/items[" + PlanTemplate.AnalyteArchetype + "][2]/items[at0001]").ShouldBeEmpty();
    }

    [Fact]
    public void GivenRepetitionDrivingASingleton_WhenBuilt_ThenItIsNotKeyedAndTheFirstValueWins()
    {
        var fixture = new PlanFixture();
        var reading = fixture.Target(PlanTemplate.Reading);
        var scope = fixture.Event(0);
        fixture.StageEvent(scope);

        fixture.Stage(10, scope.Enter(reading, 0), (PlanTemplate.Reading, Quantity(120))).ShouldBeTrue();
        fixture.Stage(11, scope.Enter(reading, 1), (PlanTemplate.Reading, Quantity(130))).ShouldBeFalse();
        fixture.Stage(12, scope.Enter(reading, 2), (PlanTemplate.Reading, Quantity(120))).ShouldBeTrue();

        var composition = fixture.Build();

        Select(composition, PlanTemplate.Reading + "/value").ShouldHaveSingleItem().ShouldBeOfType<DvQuantity>().Magnitude.ShouldBe(120);
        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.OpenEhrConflict, 11, PlanTemplate.Reading)]);
        fixture.Diagnostics.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenDistinctTemplateSiblingsStagedInReverse_WhenBuilt_ThenTheyFollowTemplateOrder()
    {
        var fixture = new PlanFixture();
        var scope = fixture.Event(0);
        fixture.Stage(10, scope.Enter(fixture.Target(PlanTemplate.Analyte), 0), (PlanTemplate.AnalyteName, Text("sodium"))).ShouldBeTrue();
        fixture.Stage(11, scope, (PlanTemplate.Taken, Time("2024-01-02T03:00:00Z"))).ShouldBeTrue();
        fixture.Stage(12, scope, (PlanTemplate.Reading, Quantity(120))).ShouldBeTrue();
        fixture.StageEvent(scope);

        var composition = fixture.Build();

        PathReader.Select(composition, Path(PlanTemplate.Event + "/data[at0003]/items")).Select(item => ((Locatable)item.Node).ArchetypeNodeId)
            .ShouldBe(["at0004", "at0005", PlanTemplate.AnalyteArchetype]);
    }

    [Fact]
    public void GivenMoreRepeatsThanTheTemplateAllows_WhenStaged_ThenTheExtraOccurrenceIsRefusedBeforeConstruction()
    {
        var fixture = new PlanFixture();
        var analyte = fixture.Event(0).Enter(fixture.Target(PlanTemplate.Analyte), 0);
        var comment = fixture.Target(PlanTemplate.AnalyteComment);
        fixture.StageEvent(fixture.Event(0));

        fixture.Stage(10, analyte.Enter(comment, 0), (PlanTemplate.AnalyteComment, Text("first"))).ShouldBeTrue();
        fixture.Stage(11, analyte.Enter(comment, 1), (PlanTemplate.AnalyteComment, Text("second"))).ShouldBeTrue();
        fixture.Stage(12, analyte.Enter(comment, 2), (PlanTemplate.AnalyteComment, Text(Marker))).ShouldBeFalse();

        var composition = fixture.Build();

        Select(composition, PlanTemplate.AnalyteComment + "/value").Cast<DvText>().Select(text => text.Value).ShouldBe(["first", "second"]);
        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.TemplateConstraint, 12, PlanTemplate.AnalyteComment)]);
        AssertValueFree(fixture);
    }

    [Fact]
    public void GivenAtomicGroupWithOneBadWrite_WhenStaged_ThenNoneOfItsWritesIsKept()
    {
        var fixture = new PlanFixture();
        var scope = fixture.Event(0);
        fixture.StageEvent(scope);

        fixture.Stage(10, scope, (PlanTemplate.Reading, Quantity(120)), (PlanTemplate.Taken, Text(Marker))).ShouldBeFalse();

        var composition = fixture.Build();

        Select(composition, PlanTemplate.Reading).ShouldBeEmpty();
        Select(composition, PlanTemplate.Event).ShouldBeEmpty();

        // With its only data write refused, the event lacks its mandatory data, so its time is omitted too.
        fixture.Issues().ShouldBe(
        [
            (FhirConnectIssueCodes.TemplateConstraint, 10, PlanTemplate.Taken),
            (FhirConnectIssueCodes.TemplateConstraint, 91, PlanTemplate.Event + "/data"),
        ]);
    }

    [Fact]
    public void GivenMappedManagedFields_WhenBuilt_ThenMappedValuesWinAndTheCallerContextIsUnchanged()
    {
        var fixture = new PlanFixture();
        var caller = Context();
        var snapshot = caller with { };
        var callerComposer = caller.Composer;
        var performer = new PartyIdentified { Name = "Lab" };
        fixture.Stage(10, ("/composer", performer)).ShouldBeTrue();
        fixture.Stage(11, ("/context/start_time", Time("2022-02-03T04:05:06+01:00"))).ShouldBeTrue();
        fixture.Stage(12, ("/context/health_care_facility", new PartyIdentified { Name = "Lab" })).ShouldBeTrue();
        fixture.Stage(13, ("/composer", new PartyIdentified { Name = "Lab" })).ShouldBeTrue();
        fixture.Stage(14, ("/composer", new PartyIdentified { Name = Marker })).ShouldBeFalse();

        var composition = fixture.Build(caller);

        composition.Composer.ShouldBeOfType<PartyIdentified>().Name.ShouldBe("Lab");
        composition.Context!.StartTime!.Value.ShouldBe("2022-02-03T04:05:06+01:00");
        composition.Context.HealthCareFacility!.Name.ShouldBe("Lab");
        composition.Language!.CodeString.ShouldBe("en");
        composition.Uid.ShouldBeNull();
        caller.ShouldBe(snapshot);
        caller.Composer.ShouldBeSameAs(callerComposer);
        caller.StartTime!.Value.ShouldBe("2024-01-02T03:04:05Z");
        caller.HealthCareFacility.ShouldBeNull();
        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.OpenEhrConflict, 14, "/composer")]);
        AssertValueFree(fixture);
    }

    [Fact]
    public void GivenPredicateSelectedContext_WhenAnotherSourceAddsAManagedField_ThenItConflictsWithTheContextOwner()
    {
        var fixture = new PlanFixture(ContextTemplate());
        const string selected = "/context[at0001]";
        const string note = selected + "/other_context[at0003]/item[at0004]";
        const string facility = selected + "/health_care_facility";
        const string start = "2024-01-03T04:05:06Z";
        var context = fixture.Target(selected);
        var first = OpenEhrScope.Root.Enter(context, "encounter", 0);
        var second = OpenEhrScope.Root.Enter(context, "encounter", 1);

        fixture.Stage(10, first, (note, Text("expected")), (selected + "/start_time", Time(start))).ShouldBeTrue();
        fixture.Stage(11, second, (facility, new PartyIdentified { Name = "Other lab" })).ShouldBeFalse();
        fixture.Stage(12, second, (selected + "/start_time", Time(start))).ShouldBeTrue();

        var composition = fixture.Build();
        composition.Context!.HealthCareFacility.ShouldBeNull();
        composition.Context.StartTime!.Value.ShouldBe(start);
        composition.Context.OtherContext.ShouldBeOfType<ItemSingle>().Item!.Value.ShouldBeOfType<DvText>().Value.ShouldBe("expected");
        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.OpenEhrConflict, 11, facility)]);
    }

    [Fact]
    public void GivenLeafSelectedByNodeId_WhenBuilt_ThenReplayKeepsTheSelector()
    {
        var fixture = new PlanFixture();
        var first = fixture.Event(0);
        var second = fixture.Event(1);
        fixture.StageEvent(first);
        fixture.StageEvent(second, "2024-01-02T05:00:00Z");

        fixture.Stage(10, first, (PlanTemplate.Reading + "/value[at0090]", Text("not measured"))).ShouldBeTrue();
        fixture.Stage(11, second, (PlanTemplate.Reading + "/value[at0090]", Quantity(120))).ShouldBeFalse();
        fixture.Stage(12, second, (PlanTemplate.Reading, Text("bare"))).ShouldBeTrue();

        var composition = fixture.Build();

        Select(composition, PlanTemplate.Reading + "/value").Cast<DvText>().Select(text => text.Value).ShouldBe(["not measured", "bare"]);
        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.TemplateConstraint, 11, PlanTemplate.Reading + "/value[at0090]")]);
    }

    [Fact]
    public void GivenNullReasonForAnElement_WhenStagedWithOrWithoutAValue_ThenOnlyANullElementKeepsIt()
    {
        var fixture = new PlanFixture();
        var withValue = fixture.Event(0);
        var withFlavour = fixture.Event(1);
        var reasonOnly = fixture.Event(2);
        fixture.StageEvent(withValue);
        fixture.StageEvent(withFlavour, "2024-01-02T05:00:00Z");
        fixture.StageEvent(reasonOnly, "2024-01-02T06:00:00Z");
        var reason = Text("not measured");

        fixture.Stage(10, withValue, (PlanTemplate.Reading, Quantity(120))).ShouldBeTrue();
        fixture.Stage(11, withValue, (PlanTemplate.Reading + "/null_reason", reason)).ShouldBeFalse();
        fixture.Stage(12, withFlavour, (PlanTemplate.Reading + "/null_reason", reason), (PlanTemplate.Reading + "/null_flavour", Coded("unknown", "openehr", "253"))).ShouldBeTrue();
        fixture.Stage(13, reasonOnly, (PlanTemplate.Reading + "/null_reason", reason)).ShouldBeTrue();
        fixture.Stage(14, reasonOnly, (PlanTemplate.Taken, Time("2024-01-02T06:00:00Z"))).ShouldBeTrue();
        fixture.Stage(15, withFlavour, (PlanTemplate.Reading, Quantity(80))).ShouldBeFalse();

        var composition = fixture.Build();

        var readings = Select(composition, PlanTemplate.Reading).Cast<Element>().ToList();
        readings.Count.ShouldBe(2);
        readings[0].Value.ShouldBeOfType<DvQuantity>();
        readings[0].NullReason.ShouldBeNull();
        readings[1].Value.ShouldBeNull();
        readings[1].NullFlavour.ShouldNotBeNull();
        readings[1].NullReason!.Value.ShouldBe("not measured");
        Select(composition, PlanTemplate.Taken).ShouldHaveSingleItem();
        fixture.Issues().ShouldBe(
        [
            (FhirConnectIssueCodes.OpenEhrConflict, 11, PlanTemplate.Reading + "/null_reason"),
            (FhirConnectIssueCodes.OpenEhrConflict, 15, PlanTemplate.Reading),
            (FhirConnectIssueCodes.TemplateConstraint, 13, PlanTemplate.Reading + "/null_flavour"),
        ]);
    }

    [Fact]
    public void GivenEqualValueStillProducedByALiveGroup_WhenAnotherProducerIsOmitted_ThenTheValueIsKept()
    {
        var fixture = new PlanFixture();
        var kept = fixture.Event(0);
        var orphan = fixture.Event(1);
        fixture.StageEvent(kept);
        fixture.Stage(9, kept, (PlanTemplate.Reading, Quantity(120))).ShouldBeTrue();

        fixture.Stage(10, orphan, ("/composer", new PartyIdentified { Name = "Lab" }), (PlanTemplate.Reading, Quantity(80))).ShouldBeTrue();
        fixture.Stage(11, OpenEhrScope.Root, ("/composer", new PartyIdentified { Name = "Lab" })).ShouldBeTrue();
        fixture.Stage(12, orphan, (PlanTemplate.ContextNote, Text("shared")), (PlanTemplate.Taken, Time("2024-01-02T03:00:00Z"))).ShouldBeTrue();
        fixture.Stage(13, OpenEhrScope.Root, (PlanTemplate.ContextNote, Text("shared"))).ShouldBeTrue();

        var composition = fixture.Build();

        composition.Composer.ShouldBeOfType<PartyIdentified>().Name.ShouldBe("Lab");
        Select(composition, PlanTemplate.ContextNote + "/value").ShouldHaveSingleItem().ShouldBeOfType<DvText>().Value.ShouldBe("shared");
        Select(composition, PlanTemplate.Event).ShouldHaveSingleItem();
        fixture.Issues().ShouldBe(
        [
            (FhirConnectIssueCodes.TemplateConstraint, 10, PlanTemplate.Event + "/time"),
            (FhirConnectIssueCodes.TemplateConstraint, 12, PlanTemplate.Event + "/time"),
        ]);
    }

    [Fact]
    public void GivenManagedValueOfTheWrongType_WhenStaged_ThenItIsRefused()
    {
        var fixture = new PlanFixture();

        fixture.Stage(10, ("/context/start_time", Text(Marker))).ShouldBeFalse();
        fixture.Stage(11, ("/composer", new PartyIdentified())).ShouldBeFalse();

        fixture.Build().Composer.ShouldBeOfType<PartySelf>();
        fixture.Issues().ShouldBe(
        [
            (FhirConnectIssueCodes.TemplateConstraint, 10, "/context/start_time"),
            (FhirConnectIssueCodes.TemplateConstraint, 11, "/composer"),
        ]);
    }

    [Fact]
    public void GivenCallerContextWithoutStartTimeAndNoMapping_WhenBuilt_ThenNoTimeIsInventedAndTheBuildIsFatal()
    {
        var fixture = new PlanFixture();
        fixture.Stage(10, (PlanTemplate.ContextNote, Text("note"))).ShouldBeTrue();

        fixture.Plan.Build(Context() with { StartTime = null }, CancellationToken.None).ShouldBeNull();

        fixture.Diagnostics.HasFatal.ShouldBeTrue();
        fixture.Diagnostics.Issues.ShouldContain(issue => issue.Severity == FhirConnectIssueSeverity.Fatal
            && issue.Code == FhirConnectIssueCodes.TemplateConstraint && issue.OpenEhrPath == "/context/start_time");
    }

    [Fact]
    public void GivenCallerContextForAnotherTemplate_WhenBuilt_ThenTheBuildIsFatal()
    {
        var fixture = new PlanFixture();

        fixture.Plan.Build(Context() with { TemplateId = "other.v1" }, CancellationToken.None).ShouldBeNull();

        fixture.Diagnostics.HasFatal.ShouldBeTrue();
    }

    [Fact]
    public void GivenAbsentTargets_WhenResolvedForAMapping_ThenOneValueFreeIssueEachAndTheBuildIsUnaffected()
    {
        var fixture = new PlanFixture();
        var missingCode = Path(PlanTemplate.Event + "/data[at0003]/items[at0073]");
        var typo = Path("/perfomer");

        fixture.Plan.Resolve(missingCode, Origin(20)).ShouldBeNull();
        fixture.Plan.Resolve(missingCode, Origin(20)).ShouldBeNull();
        fixture.Plan.Resolve(typo, Origin(21)).ShouldBeNull();
        fixture.Plan.Resolve(typo, Origin(22)).ShouldBeNull();
        fixture.Plan.Resolve(Path(PlanTemplate.UnfilledSlot), Origin(23)).ShouldBeNull();
        fixture.Stage(10, (PlanTemplate.ContextNote, Text("note"))).ShouldBeTrue();

        fixture.Build();

        fixture.Issues().ShouldBe(
        [
            (FhirConnectIssueCodes.UnresolvedPath, 20, missingCode.Text),
            (FhirConnectIssueCodes.UnresolvedPath, 21, "/perfomer"),
            (FhirConnectIssueCodes.UnresolvedPath, 22, "/perfomer"),
            (FhirConnectIssueCodes.UnsupportedConstruct, 23, PlanTemplate.UnfilledSlot),
        ]);
        fixture.Diagnostics.Issues.ShouldAllBe(issue => issue.Severity == FhirConnectIssueSeverity.Warning && issue.MappingName == "mapping");
    }

    [Fact]
    public void GivenUndeclaredNullFlavourTarget_WhenStagedAndBuilt_ThenTheElementCarriesItWithoutAValue()
    {
        var fixture = new PlanFixture();
        var scope = fixture.Event(0);
        fixture.StageEvent(scope);

        fixture.Stage(30, scope, (PlanTemplate.Taken + "/null_flavour", Coded("unknown", "openehr", "253"))).ShouldBeTrue();

        var composition = fixture.Build();

        var taken = Select(composition, PlanTemplate.Taken).ShouldHaveSingleItem().ShouldBeOfType<Element>();
        taken.Value.ShouldBeNull();
        taken.NullFlavour.ShouldNotBeNull().DefiningCode.ShouldNotBeNull().CodeString.ShouldBe("253");
        fixture.Issues().ShouldBeEmpty();
    }

    [Fact]
    public void GivenUndeclaredNullFlavourAndAValue_WhenStaged_ThenTheContradictingWriteIsRefused()
    {
        var fixture = new PlanFixture();
        var scope = fixture.Event(0);
        fixture.StageEvent(scope);

        fixture.Stage(30, scope, (PlanTemplate.Taken, Time("2024-01-02T03:00:00Z"))).ShouldBeTrue();
        fixture.Stage(31, scope, (PlanTemplate.Taken + "/null_flavour", Coded("unknown", "openehr", "253"))).ShouldBeFalse();

        var composition = fixture.Build();

        var taken = Select(composition, PlanTemplate.Taken).ShouldHaveSingleItem().ShouldBeOfType<Element>();
        taken.Value.ShouldBeOfType<DvDateTime>();
        taken.NullFlavour.ShouldBeNull();
        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.OpenEhrConflict, 31, PlanTemplate.Taken + "/null_flavour")]);
    }

    /// <summary>
    /// Guard for DECISION D2 (null_flavour: test first). Since Paths p7k the builder admits an ELEMENT's whole
    /// DV_CODED_TEXT <c>null_flavour</c> that the template neither declares nor prohibits; the plan resolves such a
    /// terminal target (above), and this pins the builder behaviour it relies on.
    /// </summary>
    [Fact]
    public void GivenUndeclaredNullFlavour_WhenWrittenThroughTheBuilder_ThenTheBuilderAdmitsIt()
    {
        var result = BuildTakenWithNullFlavour(Coded("unknown", "openehr", "253"));

        result.Issues.ShouldBeEmpty();
        var taken = Select(result.Composition.ShouldNotBeNull(), PlanTemplate.Taken).ShouldHaveSingleItem().ShouldBeOfType<Element>();
        taken.Value.ShouldBeNull();
        taken.NullFlavour.ShouldNotBeNull().DefiningCode.ShouldNotBeNull().CodeString.ShouldBe("253");
        taken.NullFlavour.DefiningCode!.TerminologyId!.Value.ShouldBe("openehr");
    }

    private static BuildResult BuildTakenWithNullFlavour(DvCodedText nullFlavour)
    {
        var builder = new CompositionBuilder(PlanTemplate.Template, Context());
        var history = builder.Bind(Path(PlanTemplate.History));
        builder.SetValue(history, Path("origin"), Time("2024-01-02T03:04:05Z"));
        var point = builder.Bind(Path(PlanTemplate.Event), new OccurrenceKey("e"));
        builder.SetValue(point, Path("time"), Time("2024-01-02T03:04:05Z"), "POINT_EVENT");
        var taken = builder.Bind(Path(PlanTemplate.Taken), new OccurrenceKey("e"));
        builder.SetValue(taken, Path("null_flavour"), nullFlavour);

        return builder.Finalize();
    }

    [Fact]
    public void GivenValueAndNullFlavourForOneElement_WhenStaged_ThenTheContradictingWriteIsRefused()
    {
        var fixture = new PlanFixture();
        var first = fixture.Event(0);
        var second = fixture.Event(1);
        fixture.StageEvent(first);
        fixture.StageEvent(second, "2024-01-02T05:00:00Z");
        var nullFlavour = Coded("unknown", "openehr", "253");

        fixture.Stage(10, first, (PlanTemplate.Reading, Quantity(120))).ShouldBeTrue();
        fixture.Stage(11, first, (PlanTemplate.Reading + "/null_flavour", nullFlavour)).ShouldBeFalse();
        fixture.Stage(12, second, (PlanTemplate.Reading + "/null_flavour", nullFlavour), (PlanTemplate.Reading, Quantity(80))).ShouldBeFalse();
        fixture.Stage(13, second, (PlanTemplate.Reading + "/null_flavour", nullFlavour)).ShouldBeTrue();
        fixture.Stage(14, second, (PlanTemplate.Reading, Quantity(80))).ShouldBeFalse();

        var composition = fixture.Build();

        var readings = Select(composition, PlanTemplate.Reading).Cast<Element>().ToList();
        readings.Count.ShouldBe(2);
        readings[0].Value.ShouldBeOfType<DvQuantity>();
        readings[0].NullFlavour.ShouldBeNull();
        readings[1].Value.ShouldBeNull();
        readings[1].NullFlavour!.DefiningCode!.CodeString.ShouldBe("253");
        fixture.Issues().ShouldBe(
        [
            (FhirConnectIssueCodes.OpenEhrConflict, 11, PlanTemplate.Reading + "/null_flavour"),
            (FhirConnectIssueCodes.OpenEhrConflict, 12, PlanTemplate.Reading),
            (FhirConnectIssueCodes.OpenEhrConflict, 14, PlanTemplate.Reading),
        ]);
    }

    [Fact]
    public void GivenValueOutsideItsTemplateDomain_WhenBuilt_ThenTemplateValidationIsTheFatalFinalGate()
    {
        var fixture = new PlanFixture();
        var scope = fixture.Event(0);
        fixture.StageEvent(scope);
        fixture.Stage(10, scope, (PlanTemplate.Reading, Quantity(120, "kg"))).ShouldBeTrue();

        fixture.Plan.Build(Context(), CancellationToken.None).ShouldBeNull();

        fixture.Diagnostics.HasFatal.ShouldBeTrue();
        fixture.Diagnostics.Issues.ShouldAllBe(issue => issue.Severity == FhirConnectIssueSeverity.Fatal && issue.Code == FhirConnectIssueCodes.TemplateConstraint);
        AssertValueFree(fixture);
    }

    [Fact]
    public void GivenTheSameStaging_WhenBuiltTwice_ThenTheCompositionsAreIdentical()
    {
        OpenEhrJson.Serialize(BuildSample()).ShouldBe(OpenEhrJson.Serialize(BuildSample()));

        static Composition BuildSample()
        {
            var fixture = new PlanFixture();
            var analyte = fixture.Target(PlanTemplate.Analyte);
            fixture.StageEvent(fixture.Event(0));
            fixture.Stage(10, fixture.Event(0), (PlanTemplate.Reading, Quantity(120))).ShouldBeTrue();
            fixture.Stage(11, fixture.Event(0).Enter(analyte, 1), (PlanTemplate.AnalyteName, Text("b"))).ShouldBeTrue();
            fixture.Stage(12, fixture.Event(0).Enter(analyte, 0), (PlanTemplate.AnalyteName, Text("a"))).ShouldBeTrue();
            return fixture.Build();
        }
    }

    [Fact]
    public void GivenStagedValue_WhenTheCallerChangesItAfterBuild_ThenTheCompositionKeepsItsCopy()
    {
        var fixture = new PlanFixture();
        var value = Text("before");
        fixture.Stage(10, (PlanTemplate.ContextNote, value)).ShouldBeTrue();

        var composition = fixture.Build();
        value.Value = "after";

        Select(composition, PlanTemplate.ContextNote + "/value").ShouldHaveSingleItem().ShouldBeOfType<DvText>().Value.ShouldBe("before");
    }

    [Fact]
    public void GivenWriteBudgetSpent_WhenStaged_ThenOneLimitIssueAndFurtherGroupsAreRefused()
    {
        var fixture = new PlanFixture();
        var note = fixture.Target(PlanTemplate.ContextNote);
        var write = new OpenEhrWrite(note, Text("same"));
        for (var i = 0; i < OpenEhrWritePlan.MaxWrites; i++)
        {
            fixture.Plan.Stage(Origin(10), OpenEhrScope.Root, [write]).ShouldBeTrue();
        }

        fixture.Plan.Stage(Origin(11), OpenEhrScope.Root, [write]).ShouldBeFalse();
        fixture.Plan.Stage(Origin(12), OpenEhrScope.Root, [write]).ShouldBeFalse();

        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.MappingLimit, 11, PlanTemplate.ContextNote)]);
        fixture.Build();
    }

    [Fact]
    public void GivenWriteBudgetNearlySpent_WhenALargerGroupIsRefused_ThenLaterSmallerGroupsAreRefusedToo()
    {
        var fixture = new PlanFixture();
        var write = new OpenEhrWrite(fixture.Target(PlanTemplate.ContextNote), Text("same"));
        for (var i = 0; i < OpenEhrWritePlan.MaxWrites - 1; i++)
        {
            fixture.Plan.Stage(Origin(10), OpenEhrScope.Root, [write]).ShouldBeTrue();
        }

        fixture.Plan.Stage(Origin(11), OpenEhrScope.Root, [write, write]).ShouldBeFalse();
        fixture.Plan.Stage(Origin(12), OpenEhrScope.Root, [write]).ShouldBeFalse();

        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.MappingLimit, 11, PlanTemplate.ContextNote)]);
    }

    [Fact]
    public void GivenValueTooLargeToPreflight_WhenStaged_ThenItIsRefusedWithinTheWorkBudgetAndLaterGroupsToo()
    {
        var fixture = new PlanFixture(PlanTemplate.BoundedTemplate);
        var mapping = new TermMapping { Match = '=', Target = Code("http://loinc.org", "1234-5") };
        var huge = new DvText { Value = "x", Mappings = [.. Enumerable.Repeat(mapping, 200_000)] };

        fixture.Stage(10, (PlanTemplate.BoundedNote, huge)).ShouldBeFalse();
        fixture.Stage(11, (PlanTemplate.BoundedNote, Text("small"))).ShouldBeFalse();

        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.MappingLimit, 10, PlanTemplate.BoundedNote)]);
        var caller = Context() with { TemplateId = PlanTemplate.BoundedTemplateId, HealthCareFacility = new PartyIdentified { Name = "Lab" } };
        fixture.Plan.Build(caller, CancellationToken.None).ShouldBeNull();
        fixture.Diagnostics.Issues[^1].Severity.ShouldBe(FhirConnectIssueSeverity.Fatal);
        fixture.Diagnostics.Issues[^1].Code.ShouldBe(FhirConnectIssueCodes.MappingLimit);
    }

    [Fact]
    public void GivenManyEqualWrites_WhenStaged_ThenEveryLaterOneCostsTheSamePlanningWork()
    {
        var fixture = new PlanFixture();
        var write = new OpenEhrWrite(fixture.Target(PlanTemplate.ContextNote), Text("same"));
        fixture.Plan.Stage(Origin(10), OpenEhrScope.Root, [write]).ShouldBeTrue();
        var costs = new HashSet<long>();
        for (var i = 0; i < 2_000; i++)
        {
            var before = fixture.Plan.Work;
            fixture.Plan.Stage(Origin(10), OpenEhrScope.Root, [write]).ShouldBeTrue();
            costs.Add(fixture.Plan.Work - before);
        }

        // Merging into a value with 2,000 producers costs what merging into one with a single producer does.
        costs.ShouldHaveSingleItem().ShouldBeGreaterThan(0);
    }

    [Fact]
    public void GivenSharedCategoryMappings_WhenComparedForMerge_ThenEachSharedListIsComparedOnce()
    {
        // Isolate equality's distinct-pair bound from admission's deliberately different expanded-tree bound.
        var units = 0;
        RmValueEquality.Equal(SharedCategory(10, boundedReads: true), SharedCategory(10, boundedReads: true), charge =>
        {
            units += charge;
            return units <= OpenEhrWritePlan.MaxWork;
        }).ShouldBeTrue();
        units.ShouldBeGreaterThanOrEqualTo(80);
    }

    [Fact]
    public void GivenSmallSharedCategory_WhenStagedAndBuilt_ThenSharingIsAdmitted()
    {
        var fixture = new PlanFixture(PlanTemplate.BareTemplate);
        fixture.Stage(10, ("/category", SharedCategory(2))).ShouldBeTrue();
        fixture.Stage(11, ("/category", SharedCategory(2))).ShouldBeTrue();

        fixture.Build(Context() with { TemplateId = PlanTemplate.BareTemplateId }).Category!.Mappings!.Count.ShouldBe(8);
        fixture.Diagnostics.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAmplifiedCategory_WhenStaged_ThenTheExpandedVisitsSpendAndLatchTheBudget()
    {
        var fixture = new PlanFixture(PlanTemplate.BareTemplate);

        fixture.Stage(17, ("/composer", new PartyIdentified { Name = Marker }), ("/category", SharedCategory(10))).ShouldBeFalse();
        fixture.Plan.Work.ShouldBe(OpenEhrWritePlan.MaxWork);
        fixture.Stage(18, ("/composer", new PartySelf())).ShouldBeFalse();
        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.MappingLimit, 17, "/category")]);
        AssertValueFree(fixture);
    }

    [Theory]
    [InlineData(true, FhirConnectIssueCodes.TemplateConstraint)]
    [InlineData(false, FhirConnectIssueCodes.MappingLimit)]
    public void GivenCyclicOrTooDeepCategory_WhenStaged_ThenTheGroupRollsBackWithoutLatching(bool cycle, string code)
    {
        var fixture = new PlanFixture(PlanTemplate.BareTemplate);
        var category = cycle ? CyclicCategory() : SharedCategory(65, shared: false);

        fixture.Stage(17, ("/composer", new PartyIdentified { Name = Marker }), ("/category", category)).ShouldBeFalse();
        fixture.Stage(18, ("/category", Coded("accepted", "local", "ok"))).ShouldBeTrue();

        var composition = fixture.Build(Context() with { TemplateId = PlanTemplate.BareTemplateId });
        composition.Category!.Value.ShouldBe("accepted");
        composition.Composer.ShouldBeOfType<PartySelf>();
        fixture.Issues().ShouldBe([(code, 17, "/category")]);
        AssertValueFree(fixture);
    }

    [Theory]
    [InlineData(true, FhirConnectIssueCodes.TemplateConstraint)]
    [InlineData(false, FhirConnectIssueCodes.MappingLimit)]
    public void GivenCyclicOrAmplifiedCallerCategory_WhenBuilt_ThenNoCompositionIsReturned(bool cycle, string code)
    {
        var fixture = new PlanFixture(PlanTemplate.BareTemplate);
        var caller = Context() with { TemplateId = PlanTemplate.BareTemplateId, Category = cycle ? CyclicCategory() : SharedCategory(10) };

        // Assert on presence, not the value: a diagnostic must not format an unbounded graph even on failure.
        (fixture.Plan.Build(caller, CancellationToken.None) is null).ShouldBeTrue();

        var issue = fixture.Diagnostics.Issues.ShouldHaveSingleItem();
        issue.Severity.ShouldBe(FhirConnectIssueSeverity.Fatal);
        issue.Code.ShouldBe(code);
        issue.OpenEhrPath.ShouldBe("/category");
        AssertValueFree(fixture);
    }

    [Fact]
    public void GivenWorkRunsOutComparingValues_WhenAGroupIsStaged_ThenItRollsBackAndLatchesTheLimit()
    {
        var fixture = new PlanFixture();
        var scope = Deep(fixture, 32);
        const string start = "2024-01-03T04:05:06Z";
        fixture.Stage(10, scope, ("/context/start_time", Time(start))).ShouldBeTrue();
        var copy = new OpenEhrWrite(fixture.Target("/context/start_time"), Time(start));
        var composer = new OpenEhrWrite(fixture.Target("/composer"), new PartyIdentified { Name = "uncommitted" });

        // Admissions and producer credits fit. Comparing the distinct time objects must spend the remaining work.
        fixture.Plan.Stage(Origin(11), scope, [composer, .. Enumerable.Repeat(copy, 25_000)]).ShouldBeFalse();
        fixture.Plan.Work.ShouldBe(OpenEhrWritePlan.MaxWork);
        fixture.Stage(12, ("/composer", new PartyIdentified { Name = "Later" })).ShouldBeFalse();

        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.MappingLimit, 11, "/context/start_time")]);
        // Even with no credits left to admit caller values, the missing required field proves group rollback.
        AssertMissingAfterRollback(fixture, Context() with { Composer = null }, "/composer");
    }

    [Theory]
    [InlineData("/composer")]
    [InlineData(PlanTemplate.ContextNote)]
    public void GivenDistinctEqualLongStrings_WhenMerged_ThenTextWorkRollsBackTheGroupAndLatchesTheLimit(string path)
    {
        var fixture = new PlanFixture();
        var name = new string('x', 1_000_000);
        var equalName = new string('x', name.Length);
        ReferenceEquals(name, equalName).ShouldBeFalse();
        object Value(string text) => path == "/composer" ? new PartyIdentified { Name = text } : Text(text);
        fixture.Stage(10, (path, Value(name))).ShouldBeTrue();

        var copy = new OpenEhrWrite(fixture.Target(path), Value(equalName));
        var start = new OpenEhrWrite(fixture.Target("/context/start_time"), Time("2025-01-01T00:00:00Z"));
        // 300 admissions fit, as would 300 comparisons alone. Together they exceed the work cap, not the write cap.
        fixture.Plan.Stage(Origin(11), OpenEhrScope.Root, [start, .. Enumerable.Repeat(copy, 300)]).ShouldBeFalse();
        fixture.Plan.Work.ShouldBeLessThanOrEqualTo(OpenEhrWritePlan.MaxWork);
        fixture.Stage(12, ("/context/health_care_facility", new PartyIdentified { Name = "Later" })).ShouldBeFalse();

        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.MappingLimit, 11, path)]);
        var composition = fixture.Build();
        composition.Context!.StartTime!.Value.ShouldBe("2024-01-02T03:04:05Z");
        composition.Context.HealthCareFacility.ShouldBeNull();
        var retained = path == "/composer" ? composition.Composer.ShouldBeOfType<PartyIdentified>().Name
            : Select(composition, PlanTemplate.ContextNote + "/value").ShouldHaveSingleItem().ShouldBeOfType<DvText>().Value;
        retained.ShouldBe(name);
    }

    [Fact]
    public void GivenAmbiguousValue_WhenRefused_ThenScanningItsAlternativesWasCharged()
    {
        var fixture = new PlanFixture(PlanTemplate.BoundedTemplate);
        var before = fixture.Plan.Work;

        fixture.Stage(10, (PlanTemplate.BoundedTwin, Text("either"))).ShouldBeFalse();

        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.AmbiguousType, 10, PlanTemplate.BoundedTwin)]);
        (fixture.Plan.Work - before).ShouldBeGreaterThanOrEqualTo(4);
    }

    [Fact]
    public void GivenOneGroupOf32768IdenticalContextWritesInA32FrameScope_WhenStaged_ThenItIsRefusedWithinTheWorkBudget()
    {
        var fixture = new PlanFixture();
        var scope = Deep(fixture, 32);
        var start = new OpenEhrWrite(fixture.Target("/context/start_time"), Time("2022-02-03T04:05:06Z"));

        fixture.Plan.Stage(Origin(10), scope, [.. Enumerable.Repeat(start, OpenEhrWritePlan.MaxWrites)]).ShouldBeFalse();
        fixture.Plan.Stage(Origin(11), OpenEhrScope.Root, [new OpenEhrWrite(fixture.Target(PlanTemplate.ContextNote), Text("later"))]).ShouldBeFalse();

        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.MappingLimit, 10, "/context/start_time")]);
        fixture.Plan.Work.ShouldBeLessThanOrEqualTo(OpenEhrWritePlan.MaxWork);
        AssertMissingAfterRollback(fixture, Context() with { StartTime = null }, "/context/start_time");
    }

    [Fact]
    public void GivenGroupWhoseMergeCreditsAloneExceedTheWorkBudget_WhenStaged_ThenNothingOfItCommits()
    {
        var probe = new PlanFixture();
        var start = new OpenEhrWrite(probe.Target("/context/start_time"), Time("2022-02-03T04:05:06Z"));
        probe.Plan.Stage(Origin(9), Deep(probe, 32), [start]).ShouldBeTrue();
        var cost = probe.Plan.Work;
        // Leave enough credits for the small caller context at Build, but not for the group's merge credits.
        var count = (int)((OpenEhrWritePlan.MaxWork + 1) / (cost + 1)) - 3;
        var beforeCredits = count * cost + count - 1;

        // All admissions and count - 1 reference-identical pair checks fit; crediting those merges does not.
        count.ShouldBeLessThanOrEqualTo(OpenEhrWritePlan.MaxWrites);
        (OpenEhrWritePlan.MaxWork - beforeCredits).ShouldBeInRange(0, count - 2);

        var fixture = new PlanFixture();
        var write = new OpenEhrWrite(fixture.Target("/context/start_time"), Time("2022-02-03T04:05:06Z"));
        fixture.Plan.Stage(Origin(10), Deep(fixture, 32), [.. Enumerable.Repeat(write, count)]).ShouldBeFalse();

        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.MappingLimit, 10, "/context/start_time")]);
        fixture.Plan.Work.ShouldBe(beforeCredits);
        fixture.Build().Context!.StartTime!.Value.ShouldBe("2024-01-02T03:04:05Z");
    }

    [Fact]
    public void GivenIssueListFull_WhenTheBuildFailsFatally_ThenTheFirstFatalIsListedWithinTheCap()
    {
        var fixture = new PlanFixture();
        var taken = fixture.Target(PlanTemplate.Taken);
        for (var i = 0; i < 254; i++)
        {
            fixture.Plan.Stage(Origin(10), fixture.Event(0), [new OpenEhrWrite(taken, Text(Marker))]).ShouldBeFalse();
        }

        fixture.Plan.Build(Context() with { Composer = null, StartTime = null, Setting = null }, CancellationToken.None).ShouldBeNull();

        var issues = fixture.Diagnostics.Issues;
        issues.Count.ShouldBeLessThanOrEqualTo(256);
        issues.Where(issue => issue.Severity == FhirConnectIssueSeverity.Fatal).ShouldHaveSingleItem().OpenEhrPath.ShouldBe("/composer");
        issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.InputLimit);
        fixture.Diagnostics.HasFatal.ShouldBeTrue();
        fixture.Diagnostics.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenOccurrenceBudgetSpent_WhenStaged_ThenTheGroupThatWouldExceedItIsRefused()
    {
        var fixture = new PlanFixture();
        var analyte = fixture.Target(PlanTemplate.Analyte);
        var name = fixture.Target(PlanTemplate.AnalyteName);
        var scope = fixture.Event(0);
        fixture.StageEvent(scope);
        var accepted = 0;
        for (var i = 0; i < OpenEhrWritePlan.MaxOccurrences; i++)
        {
            if (!fixture.Plan.Stage(Origin(10), scope.Enter(analyte, i), [new OpenEhrWrite(name, Text("n"))]))
            {
                break;
            }

            accepted++;
        }

        // observation, history, event and its tree are four occurrences; each analyte adds a cluster and an element.
        accepted.ShouldBe((OpenEhrWritePlan.MaxOccurrences - 4) / 2);
        fixture.Issues().ShouldBe([(FhirConnectIssueCodes.MappingLimit, 10, PlanTemplate.AnalyteName)]);
    }

    private static Templates.OperationalTemplate ContextTemplate(bool withSibling = false)
    {
        const string bounds = "<lower_unbounded>false</lower_unbounded><upper_unbounded>false</upper_unbounded><lower>0</lower><upper>1</upper>";
        static string Child(string type, string id, string attributes = "") =>
            $"<children xsi:type=\"C_COMPLEX_OBJECT\"><rm_type_name>{type}</rm_type_name><occurrences>{bounds}</occurrences><node_id>{id}</node_id>{attributes}</children>";
        static string Single(string name, string children, int lower = 0, int upper = 1) =>
            $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>{name}</rm_attribute_name><existence>" +
            $"<lower_unbounded>false</lower_unbounded><upper_unbounded>false</upper_unbounded><lower>{lower}</lower><upper>{upper}</upper></existence>{children}</attributes>";

        var literal = $"<children xsi:type=\"C_PRIMITIVE_OBJECT\"><rm_type_name>STRING</rm_type_name><occurrences>{bounds}</occurrences>" +
            "<node_id></node_id><item xsi:type=\"C_STRING\"><list>expected</list></item></children>";
        var note = Child("ELEMENT", "at0004", Single("value", Child("DV_TEXT", string.Empty, Single("value", literal))));
        var otherContext = Single("other_context", Child("ITEM_SINGLE", "at0003", Single("item", note)), lower: 1);
        var first = Child("EVENT_CONTEXT", "at0001", otherContext);
        var xml = $"""
            <template xmlns="http://schemas.openehr.org/v1" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
              <language><terminology_id><value>ISO_639-1</value></terminology_id><code_string>en</code_string></language>
              <template_id><value>{PlanTemplate.TemplateId}</value></template_id><concept>Context alternatives</concept>
              <definition>
                <rm_type_name>COMPOSITION</rm_type_name><occurrences>{bounds}</occurrences><node_id>at0000</node_id>
                {Single("context", withSibling ? first + Child("EVENT_CONTEXT", "at0002") : first)}
                <archetype_id><value>{PlanTemplate.CompositionArchetype}</value></archetype_id>
                <term_definitions code="at0000"><items id="text">Context alternatives</items></term_definitions>
                <term_definitions code="at0003"><items id="text">Extension</items></term_definitions>
                <term_definitions code="at0004"><items id="text">Note</items></term_definitions>
              </definition>
            </template>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        return Templates.OperationalTemplateParser.Parse(stream);
    }

    private static DvCodedText SharedCategory(int levels, bool shared = true, bool boundedReads = false)
    {
        var purpose = Coded("purpose", "local", "p");
        for (var i = 0; i < levels; i++)
        {
            var mapping = new TermMapping { Match = '=', Target = Code("local", "x"), Purpose = purpose };
            purpose = Coded("category", "local", "c");
            purpose.Mappings = shared ? new ReadBoundedMappings(mapping, boundedReads ? 8 : OpenEhrWritePlan.MaxWork) : [mapping];
        }

        return purpose;
    }

    private static DvCodedText CyclicCategory()
    {
        var category = Coded(Marker, "local", "c");
        category.Mappings = [new TermMapping { Match = '=', Target = Code("local", "x"), Purpose = category }];
        return category;
    }

    private static OpenEhrScope Deep(PlanFixture fixture, int frames)
    {
        var root = fixture.Target("/");
        var scope = OpenEhrScope.Root;
        for (var i = 0; i < frames; i++)
        {
            scope = scope.Enter(root, "report", i);
        }

        return scope;
    }

    private static string[] Names(Composition composition, string eventPath) =>
        [.. Select(composition, eventPath + "/data[at0003]/items[" + PlanTemplate.AnalyteArchetype + "]/items[at0002]/value")
            .Cast<DvText>().Select(text => text.Value!)];

    private static void AssertValueFree(PlanFixture fixture) =>
        fixture.Diagnostics.Issues.ShouldAllBe(issue =>
            !issue.Message.Contains(Marker) && (issue.OpenEhrPath == null || !issue.OpenEhrPath.Contains(Marker)));

    private static void AssertMissingAfterRollback(PlanFixture fixture, ConstructionContext caller, string path)
    {
        fixture.Plan.Build(caller, CancellationToken.None).ShouldBeNull();
        var missing = fixture.Diagnostics.Issues.Where(issue => issue.Severity == FhirConnectIssueSeverity.Fatal).ShouldHaveSingleItem();
        missing.Code.ShouldBe(FhirConnectIssueCodes.TemplateConstraint);
        missing.OpenEhrPath.ShouldBe(path);
    }

    // Stop a broken traversal without waiting for a timeout: equality can read this list once, admission at most its work budget.
    private sealed class ReadBoundedMappings(TermMapping mapping, int maxReads) : List<TermMapping>(Enumerable.Repeat(mapping, 8)), IList
    {
        private int _reads;

        object? IList.this[int index]
        {
            get => ++_reads <= maxReads ? this[index] : throw new InvalidOperationException("Shared mapping list exceeded its read bound.");
            set => throw new NotSupportedException();
        }
    }
}
