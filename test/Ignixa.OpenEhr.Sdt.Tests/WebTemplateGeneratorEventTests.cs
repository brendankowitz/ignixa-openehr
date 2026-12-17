// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>Level removal (Simplified Formats 4.6): history and item structures always, an event only when it is single.</summary>
public class WebTemplateGeneratorEventTests
{
    private const string MinimalObservation = "/content[openEHR-EHR-OBSERVATION.minimal.v1]";
    private const string TimeSeries = "/content[openEHR-EHR-OBSERVATION.time_series.v1]";

    [Fact]
    public void GivenTheOnlyEventWithMaxOne_WhenGenerated_ThenItCollapsesIntoTheObservationWithItsTime()
    {
        var template = WebTemplateTrees.Generate(OptFixtures.MinimalObservation);
        var observation = template.Tree.At("minimal");

        observation.ChildIds().ShouldBe(["text", "time", "language", "encoding", "subject"]);

        var text = observation.At("text");
        text.RmType.ShouldBe("DV_TEXT");
        text.AqlPath.ShouldBe(MinimalObservation + "/data[at0001]/events[at0002]/data[at0003]/items[at0004]/value");
        text.RouteAttributes().ShouldBe(["data", "events", "data", "items", "value"]);
        text.Route[1].Predicate.ShouldBe("at0002");
        text.Route[1].RmType.ShouldBe("EVENT");

        var time = observation.At("time");
        time.AqlPath.ShouldBe(MinimalObservation + "/data[at0001]/events[at0002]/time");
        time.InContext.ShouldBeTrue();
        time.RouteAttributes().ShouldBe(["data", "events", "time"]);
    }

    [Fact]
    public void GivenAnEventThatRepeats_WhenGenerated_ThenItIsKeptWithItsDataAndTime()
    {
        var template = WebTemplateTrees.Generate(OptFixtures.TimeSeries);
        var observation = template.Tree.At("time_series");

        observation.ChildIds().ShouldBe(["any_event", "language", "encoding", "subject"]);
        var anyEvent = observation.At("any_event");
        anyEvent.RmType.ShouldBe("EVENT");
        (anyEvent.Min, anyEvent.Max).ShouldBe((0, -1));
        anyEvent.AqlPath.ShouldBe(TimeSeries + "/data[at0001]/events[at0002]");
        anyEvent.ChildIds().ShouldBe(["quantity", "time"]);
        anyEvent.At("quantity").AqlPath.ShouldBe(TimeSeries + "/data[at0001]/events[at0002]/data[at0003]/items[at0004]/value");
        anyEvent.At("quantity").RouteAttributes().ShouldBe(["data", "items", "value"]);
    }

    [Fact]
    public void GivenCollapsedEventWithStateBesideAProtocol_WhenGenerated_ThenItsStateDependsOnItsDataAndTheProtocolOnAllItsChildren()
    {
        var observation = WebTemplateTrees.Generate(OptFixtures.CollapsedEvent).Tree.At("pulse_check");

        observation.ChildIds().ShouldBe(["rate", "exertion", "time", "device", "language", "encoding", "subject"]);
        observation.At("rate").DependsOn.ShouldBeEmpty();
        observation.At("exertion").DependsOn.ShouldBe(["rate"]);
        observation.At("time").DependsOn.ShouldBeEmpty();
        observation.At("time").InContext.ShouldBeTrue();
        observation.At("device").DependsOn.ShouldBe(["rate", "exertion", "time"]);
        observation.At("exertion").RouteAttributes().ShouldBe(["data", "events", "state", "items", "value"]);
    }

    [Fact]
    public void GivenCollapsedLevels_WhenGenerated_ThenNoHistoryItemStructureOrSingleEventNodeRemains()
    {
        var template = WebTemplateTrees.Generate(OptFixtures.MinimalObservation);

        template.Tree.SelfAndDescendants().Select(node => node.RmType).Intersect(["HISTORY", "ITEM_TREE", "EVENT"]).ShouldBeEmpty();
    }

    [Fact]
    public void GivenSplicedChildWhoseIdMatchesASibling_WhenGenerated_ThenTheLaterSiblingGetsASuffix()
    {
        const string evaluation = "openEHR-EHR-EVALUATION.sdt_inline.v1";
        var data = OptXml.Single("data", OptXml.Complex("ITEM_TREE", "at0001", OptXml.Multiple("items", OptXml.Element("at0002")), lower: 1), lower: 1, upper: 1);
        var terms = OptXml.Term("at0000", "Inline evaluation") + OptXml.Term("at0001", "Tree") + OptXml.Term("at0002", "Language");
        var parsed = OptFixtures.Parse(OptXml.Composition(OptXml.Root("EVALUATION", evaluation, data, terms)));

        var node = WebTemplateGenerator.Generate(parsed).ByPath("/content[" + evaluation + "]");

        node.ChildIds().ShouldBe(["language", "language_1", "encoding", "subject"]);
        node.At("language").AqlPath.ShouldBe("/content[" + evaluation + "]/data[at0001]/items[at0002]/value");
        node.At("language").RouteAttributes().ShouldBe(["data", "items", "value"]);
        node.At("language_1").AqlPath.ShouldBe("/content[" + evaluation + "]/language");
        node.At("language_1").Kind.ShouldBe(WebTemplateNodeKind.SyntheticAttribute);
    }
}
