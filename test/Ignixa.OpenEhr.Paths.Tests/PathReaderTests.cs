// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Paths.Tests;

public class PathReaderTests
{
    private const string BloodPressure = "openEHR-EHR-OBSERVATION.blood_pressure.v2";

    [Fact]
    public void GivenRootPath_WhenSelecting_ThenReturnsTheRootItself()
    {
        var observation = Observation(PointEvent("at0006", "Any event", Tree(Quantity("at0004", "Systolic", 120))));

        var selection = Select(observation, "/").ShouldHaveSingleItem();

        selection.Node.ShouldBeSameAs(observation);
        selection.RmTypeName.ShouldBe("OBSERVATION");
        selection.Parent.ShouldBeNull();
        selection.Path.Text.ShouldBe("/");
        selection.Path.IsRoot.ShouldBeTrue();
    }

    [Fact]
    public void GivenRepeatedEvents_WhenSelecting_ThenEachOccurrenceIsReturnedInOrderWithItsOwnPath()
    {
        var first = PointEvent("at0006", "Any event", Tree(Quantity("at0004", "Systolic", 120)));
        var second = PointEvent("at0006", "Any event", Tree(Quantity("at0004", "Systolic", 130)));
        var observation = Observation(first, second);

        var events = Select(observation, "/data[at0001]/events[at0006]");

        events.Count.ShouldBe(2);
        events[0].Node.ShouldBeSameAs(first);
        events[1].Node.ShouldBeSameAs(second);
        events[0].RmTypeName.ShouldBe("POINT_EVENT<ITEM_STRUCTURE>");
        events[0].Path.Text.ShouldBe("/data[at0001]/events[at0006][1]");
        events[1].Path.Text.ShouldBe("/data[at0001]/events[at0006][2]");

        var history = events[0].Parent.ShouldNotBeNull();
        events[1].Parent.ShouldBeSameAs(history);
        history.Node.ShouldBeSameAs(observation.Data);
        history.RmTypeName.ShouldBe("HISTORY<ITEM_STRUCTURE>");
        history.Path.Text.ShouldBe("/data[at0001]");
        history.Parent.ShouldNotBeNull().Node.ShouldBeSameAs(observation);
        history.Parent.Parent.ShouldBeNull();

        // A single-valued attribute holds at most one value, so only position 1 can match and none is emitted.
        Select(observation, "/data[1]").ShouldHaveSingleItem().Path.Text.ShouldBe("/data[at0001]");
        Select(observation, "/data[2]").ShouldBeEmpty();
    }

    [Fact]
    public void GivenMixedEvents_WhenSelectingByPosition_ThenPositionCountsOnlyNodesMatchingTheNodeId()
    {
        var first = PointEvent("at0006", "Any event", Tree());
        var interval = IntervalEvent("at1042", "Maximum", Tree());
        var second = PointEvent("at0006", "Any event", Tree());
        var observation = Observation(first, interval, second);

        var byId = Select(observation, "/data/events[at0006][2]").ShouldHaveSingleItem();
        byId.Node.ShouldBeSameAs(second);
        byId.Path.Text.ShouldBe("/data[at0001]/events[at0006][2]");

        var byPosition = Select(observation, "/data/events[2]").ShouldHaveSingleItem();
        byPosition.Node.ShouldBeSameAs(interval);
        byPosition.RmTypeName.ShouldBe("INTERVAL_EVENT<ITEM_STRUCTURE>");
        byPosition.Path.Text.ShouldBe("/data[at0001]/events[at1042][1]");

        Select(observation, "/data/events[at0006][3]").ShouldBeEmpty();
        Select(observation, "/data/events[at1042][1]").ShouldHaveSingleItem().Node.ShouldBeSameAs(interval);
    }

    [Fact]
    public void GivenSeveralParents_WhenSelectingByPosition_ThenPositionIsScopedToEachParent()
    {
        var systolic1 = Quantity("at0004", "Systolic", 120);
        var diastolic1 = Quantity("at0005", "Diastolic", 80);
        var systolic2 = Quantity("at0004", "Systolic", 130);
        var diastolic2 = Quantity("at0005", "Diastolic", 85);
        var observation = Observation(
            PointEvent("at0006", "Any event", Tree(systolic1, diastolic1)),
            PointEvent("at0006", "Any event", Tree(systolic2, diastolic2)));

        var second = Select(observation, "/data/events/data/items[2]");

        second.Select(s => s.Node).ShouldBe([diastolic1, diastolic2]);
        second.Select(s => s.Path.Text).ShouldBe(
        [
            "/data[at0001]/events[at0006][1]/data[at0003]/items[at0005][1]",
            "/data[at0001]/events[at0006][2]/data[at0003]/items[at0005][1]",
        ]);

        Select(observation, "/data/events/data/items")
            .Select(s => s.Node)
            .ShouldBe([systolic1, diastolic1, systolic2, diastolic2]);
    }

    [Fact]
    public void GivenRepeatedNames_WhenFilteringByName_ThenPositionCountsAfterIdAndNameFiltering()
    {
        var a = Text("at0010", "Comment", "a");
        var b = Text("at0010", "Note", "b");
        var c = Text("at0010", "Comment", "c");
        var other = Text("at0011", "Comment", "d");
        var observation = Observation(PointEvent("at0006", "Any event", Tree(a, b, c, other)));

        Select(observation, "/data/events/data/items[at0010,'Comment']").Select(s => s.Node).ShouldBe([a, c]);
        Select(observation, "/data/events/data/items[name/value='Comment']").Select(s => s.Node).ShouldBe([a, c, other]);
        Select(observation, "/data/events/data/items[at0010 and name/value='Note']").ShouldHaveSingleItem().Node.ShouldBeSameAs(b);
        Select(observation, "/data/events/data/items[name/value='Missing']").ShouldBeEmpty();
        Select(observation, "/data/events/data/items[name/value='comment']").ShouldBeEmpty();

        var secondComment = Select(observation, "/data/events/data/items[at0010,'Comment'][2]").ShouldHaveSingleItem();
        secondComment.Node.ShouldBeSameAs(c);
        secondComment.Path.Text.ShouldBe("/data[at0001]/events[at0006][1]/data[at0003]/items[at0010][3]");
        Select(observation, "/data/events/data/items[name/value='Comment'][3]").ShouldHaveSingleItem().Node.ShouldBeSameAs(other);
    }

    [Fact]
    public void GivenClusterOfElements_WhenSelectingThroughIt_ThenNestedItemsAreReturned()
    {
        var device = Text("at0021", "Device name", "cuff");
        var cluster = new Cluster { ArchetypeNodeId = "at0020", Name = Name("Device"), Items = [device] };
        var observation = Observation(PointEvent("at0006", "Any event", Tree(cluster)));

        var selected = Select(observation, "/data/events/data/items[at0020]/items[at0021]").ShouldHaveSingleItem();

        selected.Node.ShouldBeSameAs(device);
        selected.RmTypeName.ShouldBe("ELEMENT");
        selected.Parent.ShouldNotBeNull().Node.ShouldBeSameAs(cluster);
        selected.Parent.RmTypeName.ShouldBe("CLUSTER");
        selected.Path.Text.ShouldBe("/data[at0001]/events[at0006][1]/data[at0003]/items[at0020][1]/items[at0021][1]");
    }

    [Fact]
    public void GivenPrimitiveAttributes_WhenSelecting_ThenValuesAreReturnedWithTheirDeclaredRmTypes()
    {
        var systolic = Quantity("at0004", "Systolic", 120);
        var quantity = (DvQuantity)systolic.Value!;
        quantity.Accuracy = 0.5;
        var observation = Observation(PointEvent("at0006", "Any event", Tree(systolic)));

        var value = Select(observation, "/data/events/data/items[at0004]/value").ShouldHaveSingleItem();
        value.Node.ShouldBeSameAs(quantity);
        value.RmTypeName.ShouldBe("DV_QUANTITY");
        value.Path.Text.ShouldBe("/data[at0001]/events[at0006][1]/data[at0003]/items[at0004][1]/value");

        var magnitude = Select(observation, "/data/events/data/items[at0004]/value/magnitude").ShouldHaveSingleItem();
        magnitude.Node.ShouldBe(120.0);
        magnitude.RmTypeName.ShouldBe("Real");
        magnitude.Parent.ShouldNotBeNull().Node.ShouldBeSameAs(quantity);

        var units = Select(observation, "/data/events/data/items[at0004]/value/units").ShouldHaveSingleItem();
        units.Node.ShouldBe("mm[Hg]");
        units.RmTypeName.ShouldBe("String");

        // DV_QUANTITY.accuracy is declared as Real but generated as object; the declared name is still reported.
        var accuracy = Select(observation, "/data/events/data/items[at0004]/value/accuracy").ShouldHaveSingleItem();
        accuracy.Node.ShouldBe(0.5);
        accuracy.RmTypeName.ShouldBe("Real");

        var name = Select(observation, "/name/value").ShouldHaveSingleItem();
        name.Node.ShouldBe("Blood pressure");
        name.RmTypeName.ShouldBe("String");
        name.Path.Text.ShouldBe("/name/value");
        name.Parent.ShouldNotBeNull().RmTypeName.ShouldBe("DV_TEXT");
    }

    [Fact]
    public void GivenContainerOfPrimitives_WhenSelecting_ThenEveryElementIsReturnedWithItsPosition()
    {
        var multimedia = new DvMultimedia { Data = [7, 8, 9] };

        var bytes = Select(multimedia, "/data");

        bytes.Select(s => s.Node).ShouldBe([(byte)7, (byte)8, (byte)9]);
        bytes.Select(s => s.RmTypeName).ShouldAllBe(n => n == "Octet");
        bytes.Select(s => s.Path.Text).ShouldBe(["/data[1]", "/data[2]", "/data[3]"]);
        Select(multimedia, "/data[2]").ShouldHaveSingleItem().Node.ShouldBe((byte)8);
    }

    [Fact]
    public void GivenNullElementsInContainer_WhenSelecting_ThenTheyAreSkippedAndNotCounted()
    {
        var first = Text("at0010", "Comment", "a");
        var second = Text("at0010", "Comment", "b");
        var tree = Tree(first);
        tree.Items!.Add(null!);
        tree.Items.Add(second);
        var observation = Observation(PointEvent("at0006", "Any event", tree));

        Select(observation, "/data/events/data/items").Select(s => s.Node).ShouldBe([first, second]);

        var selected = Select(observation, "/data/events/data/items[2]").ShouldHaveSingleItem();
        selected.Node.ShouldBeSameAs(second);
        selected.Path.Text.ShouldBe("/data[at0001]/events[at0006][1]/data[at0003]/items[at0010][2]");
    }

    [Theory]
    [InlineData("/protocol")]
    [InlineData("/no_such_attribute")]
    [InlineData("/data/events[at9999]")]
    [InlineData("/data/events[5]")]
    [InlineData("/data[at0002]")]
    [InlineData("/data[at0001,'Other']")]
    [InlineData("/name/value/length")]
    [InlineData("/data/events/data/items[at0004]/value/magnitude/value")]
    [InlineData("/..")]
    [InlineData("/../data")]
    [InlineData("/data/../..")]
    public void GivenPathWithNoMatch_WhenSelecting_ThenReturnsEmpty(string path)
    {
        var observation = Observation(PointEvent("at0006", "Any event", Tree(Quantity("at0004", "Systolic", 120))));

        Select(observation, path).ShouldBeEmpty();
    }

    [Fact]
    public void GivenSelection_WhenSelectingRelativePath_ThenItStartsFromThatSelectionAndKeepsAbsolutePaths()
    {
        var systolic1 = Quantity("at0004", "Systolic", 120);
        var systolic2 = Quantity("at0004", "Systolic", 130);
        var observation = Observation(
            PointEvent("at0006", "Any event", Tree(systolic1)),
            PointEvent("at0006", "Any event", Tree(systolic2)));
        var secondEvent = Select(observation, "/data/events[2]").ShouldHaveSingleItem();

        var selected = PathReader.Select(secondEvent, Parse("data/items[at0004]")).ShouldHaveSingleItem();

        selected.Node.ShouldBeSameAs(systolic2);
        selected.Path.Text.ShouldBe("/data[at0001]/events[at0006][2]/data[at0003]/items[at0004][1]");
        selected.Parent.ShouldNotBeNull().Parent.ShouldBeSameAs(secondEvent);
    }

    [Fact]
    public void GivenSelection_WhenSelectingAbsolutePath_ThenItStartsFromTheOriginalRoot()
    {
        var observation = Observation(
            PointEvent("at0006", "Any event", Tree(Quantity("at0004", "Systolic", 120))),
            PointEvent("at0006", "Any event", Tree(Quantity("at0004", "Systolic", 130))));
        var element = Select(observation, "/data/events[2]/data/items[1]").ShouldHaveSingleItem();
        var root = element.Parent!.Parent!.Parent!.Parent!;

        var events = PathReader.Select(element, Parse("/data/events"));
        events.Count.ShouldBe(2);
        events[0].Parent.ShouldNotBeNull().Parent.ShouldBeSameAs(root);

        PathReader.Select(element, Parse("/")).ShouldHaveSingleItem().ShouldBeSameAs(root);
    }

    [Fact]
    public void GivenParentStep_WhenSelecting_ThenReturnsTheLinkedParentSelectionsOnceEach()
    {
        var observation = Observation(
            PointEvent("at0006", "Any event", Tree(Quantity("at0004", "Systolic", 120), Quantity("at0005", "Diastolic", 80))),
            PointEvent("at0006", "Any event", Tree(Quantity("at0004", "Systolic", 130))));
        var events = Select(observation, "/data/events");
        var items = PathReader.Select(events[0], Parse("data/items"));

        PathReader.Select(items[1], Parse("..")).ShouldHaveSingleItem().ShouldBeSameAs(items[0].Parent);
        PathReader.Select(items[1], Parse("../..")).ShouldHaveSingleItem().ShouldBeSameAs(events[0]);
        PathReader.Select(items[0], Parse("../items[at0005]")).ShouldHaveSingleItem().Node.ShouldBeSameAs(items[1].Node);

        var history = Select(observation, "/data/events/..").ShouldHaveSingleItem();
        history.Node.ShouldBeSameAs(observation.Data);

        Select(observation, "/data/events/data/items/../..").Select(s => s.Node).ShouldBe([events[0].Node, events[1].Node]);
        Select(observation, "/data/events/../events[at0006][2]").ShouldHaveSingleItem().Node.ShouldBeSameAs(events[1].Node);
    }

    [Fact]
    public void GivenUnregisteredSubclassInGraph_WhenSelecting_ThenItIsReportedWithItsDeclaredTypeAndNotNavigated()
    {
        var local = new LocalElement { ArchetypeNodeId = "at0004", Name = Name("Systolic") };
        var observation = Observation(PointEvent("at0006", "Any event", Tree(local)));

        var selected = Select(observation, "/data/events/data/items").ShouldHaveSingleItem();
        selected.Node.ShouldBeSameAs(local);
        selected.RmTypeName.ShouldBe("ITEM");
        selected.Path.Text.ShouldBe("/data[at0001]/events[at0006][1]/data[at0003]/items[1]");

        Select(observation, "/data/events/data/items[at0004]").ShouldBeEmpty();
        Select(observation, "/data/events/data/items/name").ShouldBeEmpty();
    }

    [Fact]
    public void GivenEverySelection_WhenReselectingItsPathFromTheRoot_ThenExactlyThatNodeIsReturned()
    {
        var observation = Observation(
            PointEvent("at0006", "Any event", Tree(Text("at0010", "Comment", "a"), Quantity("at0004", "Systolic", 120), Text("at0010", "Comment", "b"))),
            IntervalEvent("at1042", "Maximum", Tree(Quantity("at0004", "Systolic", 140))),
            PointEvent("at0006", "Any event", Tree(Quantity("at0004", "Systolic", 130))));
        observation.Data!.Events!.Add(new PointEvent<ItemStructure> { ArchetypeNodeId = "not a node id", Name = Name("Odd") });

        string[] paths =
        [
            "/", "/data", "/data/events", "/data/events/data", "/data/events/data/items", "/data/events/name",
            "/data/events/data/items/value", "/data/events/data/items/value/magnitude", "/data/events/data/items/name/value",
        ];
        var selections = paths.SelectMany(p => Select(observation, p)).ToList();
        selections.Count.ShouldBe(31);

        foreach (var selection in selections)
        {
            var reparsed = Parse(selection.Path.Text);
            reparsed.Segments.Length.ShouldBe(selection.Path.Segments.Length);
            AssertSpansMatchText(selection.Path);
            var reselected = Select(observation, selection.Path.Text).ShouldHaveSingleItem().Node;
            if (selection.Node.GetType().IsValueType)
            {
                // Value-type attributes are boxed on every read, so only equality is meaningful.
                reselected.ShouldBe(selection.Node, selection.Path.Text);
            }
            else
            {
                reselected.ShouldBeSameAs(selection.Node, selection.Path.Text);
            }

            PathReader.Select(observation, selection.Path).ShouldHaveSingleItem().Node.ShouldBe(selection.Node);
        }

        selections.Single(s => s.Node is PointEvent<ItemStructure> { Name.Value: "Odd" }).Path.Text.ShouldBe("/data[at0001]/events[4]");
    }

    [Fact]
    public void GivenNullArguments_WhenSelecting_ThenThrowsArgumentNullException()
    {
        var observation = Observation();
        var path = Parse("/data");
        var root = Select(observation, "/").Single();

        Should.Throw<ArgumentNullException>(() => PathReader.Select((object)null!, path));
        Should.Throw<ArgumentNullException>(() => PathReader.Select(observation, null!));
        Should.Throw<ArgumentNullException>(() => PathReader.Select((RmSelection)null!, path));
        Should.Throw<ArgumentNullException>(() => PathReader.Select(root, null!));
    }

    [Fact]
    public void GivenUnregisteredRoot_WhenSelecting_ThenThrowsArgumentException()
    {
        Should.Throw<ArgumentException>(() => PathReader.Select("text", Parse("/length"))).ParamName.ShouldBe("root");
        Should.Throw<ArgumentException>(() => PathReader.Select(new LocalElement(), Parse("/"))).ParamName.ShouldBe("root");
    }

    private static void AssertSpansMatchText(ArchetypePath path)
    {
        foreach (var segment in path.Segments)
        {
            var segmentText = path.Text.Substring(segment.Span.Start, segment.Span.Length);
            segmentText.ShouldStartWith(segment.Attribute!);
            segmentText.ShouldEndWith(segment.Predicates.IsEmpty ? segment.Attribute! : "]");
            if (segment.NodeId is { } nodeId)
            {
                path.Text.Substring(nodeId.Span.Start, nodeId.Span.Length).ShouldBe(nodeId.Value);
            }

            if (segment.Position is { } position)
            {
                path.Text.Substring(position.Span.Start, position.Span.Length).ShouldBe(position.ToString());
            }
        }
    }

    private static ArchetypePath Parse(string text)
    {
        var result = ArchetypePath.Parse(text);
        result.IsSuccess.ShouldBeTrue(text);
        return result.Path;
    }

    private static IReadOnlyList<RmSelection> Select(object root, string path) => PathReader.Select(root, Parse(path));

    private static DvText Name(string value) => new() { Value = value };

    private static Observation Observation(params Event<ItemStructure>[] events) => new()
    {
        ArchetypeNodeId = BloodPressure,
        Name = Name("Blood pressure"),
        Data = new History<ItemStructure> { ArchetypeNodeId = "at0001", Name = Name("History"), Events = [.. events] },
    };

    private static PointEvent<ItemStructure> PointEvent(string nodeId, string name, ItemTree data) =>
        new() { ArchetypeNodeId = nodeId, Name = Name(name), Data = data };

    private static IntervalEvent<ItemStructure> IntervalEvent(string nodeId, string name, ItemTree data) =>
        new() { ArchetypeNodeId = nodeId, Name = Name(name), Data = data };

    private static ItemTree Tree(params Item[] items) =>
        new() { ArchetypeNodeId = "at0003", Name = Name("Tree"), Items = [.. items] };

    private static Element Quantity(string nodeId, string name, double magnitude) => new()
    {
        ArchetypeNodeId = nodeId,
        Name = Name(name),
        Value = new DvQuantity { Magnitude = magnitude, Units = "mm[Hg]" },
    };

    private static Element Text(string nodeId, string name, string value) =>
        new() { ArchetypeNodeId = nodeId, Name = Name(name), Value = new DvText { Value = value } };

    /// <summary>An RM subclass the registry does not know, as a downstream library might define.</summary>
    private sealed class LocalElement : Element;
}
