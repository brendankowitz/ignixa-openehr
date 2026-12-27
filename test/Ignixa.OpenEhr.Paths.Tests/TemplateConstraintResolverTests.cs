// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;
using static Ignixa.OpenEhr.Paths.Tests.TemplateXml;

namespace Ignixa.OpenEhr.Paths.Tests;

/// <summary>Template descent through ARCHETYPE_INTERNAL_REF nodes (F12), over small synthetic OPTs.</summary>
public class TemplateConstraintResolverTests
{
    private const string Section = "openEHR-EHR-SECTION.resolver.v1";
    private const string Observation = "openEHR-EHR-OBSERVATION.resolver.v1";
    private const string NestedCluster = "openEHR-EHR-CLUSTER.nested.v1";
    private const string SharedData = "/data[at0001]/events[at0002]/data[at0003]";

    // A section holding two instances of the same observation archetype. Only the second has refs, and its
    // shared ITEM_TREE has items (at0005, at0020) the first lacks, so resolving in the wrong instance shows.
    private static readonly OperationalTemplate Scoped = Parse(
        Attribute("content", Root("SECTION", Section, Attribute("items", FirstObservationXml(), SecondObservationXml()))));

    private static readonly CObject FirstObservation = Child(Child(Scoped.Definition, "content", 0), "items", 0);

    private static readonly CObject SecondObservation = Child(Child(Scoped.Definition, "content", 0), "items", 1);

    [Fact]
    public void GivenSeparateDeclarationsOfOneAttribute_WhenBuilderLooksThemUpTwice_ThenItReusesThemInOrder()
    {
        var template = Parse(
            Attribute("content", Object("SECTION", "at0001")),
            Attribute("context", Object("EVENT_CONTEXT", "at0003")),
            Attribute("content", Object("SECTION", "at0002")));
        var root = TemplateNode.Root(template);

        var declarations = CompositionPlan.Declarations(root, "content");
        CompositionPlan.Declarations(root, "content").ShouldBeSameAs(declarations);
        declarations.Select(a => a.Children.Single().NodeId).ShouldBe(["at0001", "at0002"]);
        TemplateConstraintResolver.Children(root, "content", null).Nodes.Select(n => n.NodeId).ShouldBe(["at0001", "at0002"]);
    }

    [Fact]
    public void GivenAnonymousRefInTheSecondInstanceOfAnArchetype_WhenDescendingToIt_ThenTheTargetComesFromThatInstance()
    {
        var node = Descend(SecondInstance(), ("data", "at0001"), ("events", "at0006"), ("data", "at0003")).Nodes.ShouldHaveSingleItem();

        node.UseSite.ShouldBeOfType<ArchetypeInternalRef>().TargetPath.ShouldBe(SharedData);
        node.Effective.ShouldBeSameAs(SharedTree(SecondObservation));
        node.Effective.ShouldNotBeSameAs(SharedTree(FirstObservation));
        node.Archetype.ShouldBeSameAs(SecondObservation);
        node.NodeId.ShouldBe("at0003");
        node.Occurrences.Lower.ShouldBe(0);
        node.Occurrences.Upper.ShouldBe(1);
    }

    [Fact]
    public void GivenNamedRef_WhenMatchingByNodeId_ThenOnlyItsUseSiteIdMatches()
    {
        var byUseSiteId = Descend(SecondInstance(), ("data", "at0001"), ("events", "at0007"), ("data", "at0099"));
        var byTargetId = Descend(SecondInstance(), ("data", "at0001"), ("events", "at0007"), ("data", "at0003"));

        var node = byUseSiteId.Nodes.ShouldHaveSingleItem();
        node.NodeId.ShouldBe("at0099");
        node.Effective.ShouldBeSameAs(SharedTree(SecondObservation));
        byTargetId.Issue.ShouldBeNull();
        byTargetId.Nodes.ShouldBeEmpty();
    }

    [Fact]
    public void GivenResolvedRef_WhenDescendingBelowIt_ThenChildrenComeFromItsTargetInTheSameInstance()
    {
        var data = Descend(SecondInstance(), ("data", "at0001"), ("events", "at0006"), ("data", "at0003")).Nodes.ShouldHaveSingleItem();

        var element = TemplateConstraintResolver.Children(data, "items", "at0005").Nodes.ShouldHaveSingleItem();

        element.UseSite.ShouldBeSameAs(Child(SharedTree(SecondObservation), "items", 1));
        element.Effective.ShouldBeSameAs(element.UseSite);
        element.Archetype.ShouldBeSameAs(SecondObservation);
    }

    [Fact]
    public void GivenRefToANamedRef_WhenDescending_ThenItEndsAtTheFinalTargetAndAdoptsTheNamedRefsId()
    {
        var node = Descend(SecondInstance(), ("data", "at0001"), ("events", "at0008"), ("data", null)).Nodes.ShouldHaveSingleItem();

        node.UseSite.ShouldBeOfType<ArchetypeInternalRef>().TargetPath.ShouldBe("/data[at0001]/events[at0007]/data[at0099]");
        node.Effective.ShouldBeSameAs(SharedTree(SecondObservation));
        node.NodeId.ShouldBe("at0099");
    }

    [Fact]
    public void GivenTargetPathThroughAnotherRef_WhenDescending_ThenItContinuesInsideThatRefsTarget()
    {
        var node = Descend(SecondInstance(), ("protocol", "at0030"), ("items", "at0020")).Nodes.ShouldHaveSingleItem();

        node.UseSite.ShouldBeOfType<ArchetypeInternalRef>();
        node.Effective.ShouldBeSameAs(Child(SharedTree(SecondObservation), "items", 2));
        node.NodeId.ShouldBe("at0020");
        node.Archetype.ShouldBeSameAs(SecondObservation);
    }

    [Fact]
    public void GivenRecursiveRef_WhenDescendingThroughItTwice_ThenEachLevelResolvesToTheSameTarget()
    {
        var template = WithProtocolItems(Object("CLUSTER", "at0020", Attribute("items", Ref("CLUSTER", "at0021", "/protocol[at0010]/items[at0020]"))));

        var node = Descend(ObservationOf(template), ("protocol", "at0010"), ("items", "at0020"), ("items", "at0021"), ("items", "at0021"))
            .Nodes.ShouldHaveSingleItem();

        node.Effective.ShouldBeSameAs(Child(Child(Child(template.Definition, "content", 0), "protocol", 0), "items", 0));
        node.NodeId.ShouldBe("at0021");
    }

    [Theory]
    [InlineData(4096, true)]
    [InlineData(4097, false)]
    public void GivenLongReferenceTarget_WhenDescending_ThenOnlyTheResolverAppliesItsLengthLimit(int length, bool resolves)
    {
        var (target, path) = NestedTarget(length);
        path.Length.ShouldBe(length);
        var template = Parse(target, Attribute("content", Ref("SECTION", "at0002", path)));

        template.FindByPath(path).ShouldNotBeNull();
        var descent = TemplateConstraintResolver.Children(TemplateNode.Root(template), "content", "at0002");
        if (resolves)
        {
            descent.Nodes.ShouldHaveSingleItem();
            descent.Issue.ShouldBeNull();
        }
        else
        {
            descent.Issue.ShouldNotBeNull().Kind.ShouldBe(TemplateReferenceIssueKind.InvalidTargetPath);
        }
    }

    // A chain of nested SECTION objects whose /name[atNNNN] path is exactly `length` characters. The parser bounds
    // each attribute name (ConstraintReader.MaxIdentifierLength), so the path is spread over many maximum-length steps.
    private static (string Attributes, string Path) NestedTarget(int length)
    {
        const int StepOverhead = 9; // "/" and "[at0001]"
        var steps = new List<(string Name, string NodeId)>();
        for (var remaining = length; remaining > 0; remaining -= StepOverhead + steps[^1].Name.Length)
        {
            steps.Add((new string('a', Math.Min(ConstraintReader.MaxIdentifierLength, remaining - StepOverhead)), $"at{steps.Count + 1:D4}"));
        }

        var attributes = string.Empty;
        for (var i = steps.Count - 1; i >= 0; i--)
        {
            attributes = Attribute(steps[i].Name, Object("SECTION", steps[i].NodeId, attributes));
        }

        return (attributes, string.Concat(steps.Select(step => $"/{step.Name}[{step.NodeId}]")));
    }

    [Theory]
    [InlineData("ITEM_TREE", "/data[at0001]/events[at0002]/data[at0099]", nameof(TemplateReferenceIssueKind.MissingTarget))]
    [InlineData("EVENT_CONTEXT", "/context[at0050]", nameof(TemplateReferenceIssueKind.MissingTarget))]
    [InlineData("CLUSTER", "/data[at0001]/events[at0002]/data[at0003]/items[" + NestedCluster + "]", nameof(TemplateReferenceIssueKind.MissingTarget))]
    [InlineData("EVENT", "/data[at0001]/events", nameof(TemplateReferenceIssueKind.AmbiguousTarget))]
    [InlineData("CLUSTER", "/data[at0001]/events[at0002]/data[at0003]", nameof(TemplateReferenceIssueKind.IncompatibleTarget))]
    [InlineData("ITEM_TREE", "data[at0001]/events[at0002]/data[at0003]", nameof(TemplateReferenceIssueKind.InvalidTargetPath))]
    [InlineData("ITEM_TREE", "/data[at0001]/events[at0002]/data[at0003]/items/..", nameof(TemplateReferenceIssueKind.InvalidTargetPath))]
    [InlineData("ITEM_TREE", "/data[at0001]/events[at0002,'Any event']/data[at0003]", nameof(TemplateReferenceIssueKind.InvalidTargetPath))]
    [InlineData("ITEM_TREE", "/data[at0001]/events[at0002][1]/data[at0003]", nameof(TemplateReferenceIssueKind.InvalidTargetPath))]
    [InlineData("ITEM_TREE", "/data[at0001", nameof(TemplateReferenceIssueKind.InvalidTargetPath))]
    public void GivenRefWithUnusableTarget_WhenDescendingToIt_ThenTheStepFailsNamingTheRef(string rmType, string target, string kind)
    {
        var template = WithProtocolItems(Ref(rmType, "at0011", target), Object("ELEMENT", "at0012"));

        var descent = Descend(ObservationOf(template), ("protocol", "at0010"), ("items", "at0011"));

        descent.Issue.ShouldNotBeNull().Kind.ToString().ShouldBe(kind);
        descent.Issue.Reference.TargetPath.ShouldBe(target);
        descent.Nodes.ShouldBeEmpty();
    }

    [Fact]
    public void GivenRefWhoseTargetIsASubtypeOfItsRmType_WhenDescendingToIt_ThenItResolves()
    {
        var template = WithProtocolItems(Ref("ITEM_STRUCTURE", "at0011", "/data[at0001]/events[at0002]/data[at0003]"));

        var node = Descend(ObservationOf(template), ("protocol", "at0010"), ("items", "at0011")).Nodes.ShouldHaveSingleItem();

        node.Effective.RmTypeName.ShouldBe("ITEM_TREE");
        node.Effective.NodeId.ShouldBe("at0003");
    }

    [Theory]
    [InlineData("DV_INTERVAL<DV_ORDERED>", "DV_INTERVAL<DV_QUANTITY>")]
    [InlineData("DV_INTERVAL<DV_QUANTIFIED>", "DV_INTERVAL<DV_COUNT>")]
    [InlineData("DV_INTERVAL", "DV_INTERVAL<DV_QUANTITY>")]
    [InlineData("DATA_VALUE", "DV_INTERVAL<DV_QUANTITY>")]
    public void GivenRefToAValueWhoseClosureConformsCovariantly_WhenDescendingToIt_ThenItResolves(string refType, string targetType)
    {
        var descent = DescendToIntervalRef(refType, targetType);

        descent.Issue.ShouldBeNull();
        descent.Nodes.ShouldHaveSingleItem().Effective.RmTypeName.ShouldBe(targetType);
    }

    [Theory]
    [InlineData("DV_INTERVAL<DV_QUANTITY>", "DV_INTERVAL<DV_COUNT>")]
    [InlineData("DV_INTERVAL<DV_QUANTITY>", "DV_INTERVAL<DV_ORDERED>")]
    [InlineData("DV_INTERVAL<DV_QUANTITY>", "DV_QUANTITY")]
    public void GivenRefToAValueWhoseClosureDoesNotConform_WhenDescendingToIt_ThenTheTargetIsIncompatible(string refType, string targetType)
    {
        var descent = DescendToIntervalRef(refType, targetType);

        descent.Issue.ShouldNotBeNull().Kind.ShouldBe(TemplateReferenceIssueKind.IncompatibleTarget);
        descent.Issue.Reference.RmTypeName.ShouldBe(refType);
        descent.Nodes.ShouldBeEmpty();
    }

    [Fact]
    public void GivenBrokenRefWithAnotherNodeId_WhenDescendingToASibling_ThenTheSiblingIsReturned()
    {
        var template = WithProtocolItems(Ref("CLUSTER", "at0011", "/missing[at0001]"), Object("ELEMENT", "at0012"));

        var node = Descend(ObservationOf(template), ("protocol", "at0010"), ("items", "at0012")).Nodes.ShouldHaveSingleItem();

        node.UseSite.RmTypeName.ShouldBe("ELEMENT");
    }

    [Fact]
    public void GivenBrokenAnonymousRef_WhenDescendingToASibling_ThenTheStepFailsBecauseTheRefsIdIsUnknown()
    {
        var template = WithProtocolItems(Ref("CLUSTER", string.Empty, "/missing[at0001]"), Object("ELEMENT", "at0012"));

        var descent = Descend(ObservationOf(template), ("protocol", "at0010"), ("items", "at0012"));

        descent.Issue.ShouldNotBeNull().Kind.ShouldBe(TemplateReferenceIssueKind.MissingTarget);
    }

    [Fact]
    public void GivenRefToItself_WhenDescendingToIt_ThenACycleIsReported()
    {
        var template = WithProtocolItems(Ref("CLUSTER", "at0011", "/protocol[at0010]/items[at0011]"));

        var descent = Descend(ObservationOf(template), ("protocol", "at0010"), ("items", "at0011"));

        descent.Issue.ShouldNotBeNull().Kind.ShouldBe(TemplateReferenceIssueKind.Cycle);
        descent.Issue.Reference.NodeId.ShouldBe("at0011");
    }

    [Fact]
    public void GivenTwoRefsTargetingEachOther_WhenDescendingToOne_ThenACycleIsReportedAtTheReenteredRef()
    {
        var template = WithProtocolItems(
            Ref("CLUSTER", "at0011", "/protocol[at0010]/items[at0012]"),
            Ref("CLUSTER", "at0012", "/protocol[at0010]/items[at0011]"));

        var descent = Descend(ObservationOf(template), ("protocol", "at0010"), ("items", "at0011"));

        descent.Issue.ShouldNotBeNull().Kind.ShouldBe(TemplateReferenceIssueKind.Cycle);
        descent.Issue.Reference.NodeId.ShouldBe("at0011");
    }

    [Fact]
    public void GivenAnonymousRefWhoseTargetPathPassesThroughItself_WhenDescendingToIt_ThenACycleIsReported()
    {
        var template = WithProtocol(Ref("ITEM_TREE", string.Empty, "/protocol/items[at0011]"));

        var descent = Descend(ObservationOf(template), ("protocol", null));

        descent.Issue.ShouldNotBeNull().Kind.ShouldBe(TemplateReferenceIssueKind.Cycle);
    }

    [Fact]
    public void GivenAnonymousRefBesideTheClusterItsTargetPassesThrough_WhenDescendingToIt_ThenItResolvesWithTheTargetsId()
    {
        var template = WithProtocolItems(
            Object("CLUSTER", "at0020", Attribute("items", Object("ELEMENT", "at0030"))),
            Ref("ELEMENT", string.Empty, "/protocol[at0010]/items[at0020]/items[at0030]"));
        var protocol = Descend(ObservationOf(template), ("protocol", "at0010")).Nodes.ShouldHaveSingleItem();

        var node = TemplateConstraintResolver.Children(protocol, "items", "at0030").Nodes.ShouldHaveSingleItem();
        var cluster = TemplateConstraintResolver.Children(protocol, "items", "at0020").Nodes.ShouldHaveSingleItem();

        node.UseSite.ShouldBeOfType<ArchetypeInternalRef>();
        node.Effective.ShouldBeSameAs(Child(cluster.Effective, "items", 0));
        node.NodeId.ShouldBe("at0030");
        cluster.UseSite.ShouldBeOfType<CComplexObject>();
    }

    [Fact]
    public void GivenFiveAnonymousRefsSharingATargetPrefix_WhenDescending_ThenEachReachesItsOwnTerminalNode()
    {
        string[] ids = ["at0030", "at0031", "at0032", "at0033", "at0034"];
        var cluster = Object("CLUSTER", "at0020", Attribute("items", ids.Select(id => Object("ELEMENT", id)).ToArray()));
        var template = WithProtocolItems(
            [cluster, .. ids.Select(id => Ref("ELEMENT", string.Empty, $"/protocol[at0010]/items[at0020]/items[{id}]"))]);

        var descent = Descend(ObservationOf(template), ("protocol", "at0010"), ("items", null));

        descent.Issue.ShouldBeNull();
        descent.Nodes.Select(n => n.NodeId).ShouldBe(["at0020", .. ids]);
        for (var i = 0; i < ids.Length; i++)
        {
            descent.Nodes[i + 1].UseSite.ShouldBeOfType<ArchetypeInternalRef>();
            descent.Nodes[i + 1].Effective.ShouldBeSameAs(Child(descent.Nodes[0].Effective, "items", i));
        }
    }

    [Fact]
    public void GivenAnonymousRefBesideTheClusterItTargets_WhenDescendingToIt_ThenItsTargetIsAmbiguous()
    {
        var template = WithProtocolItems(Object("CLUSTER", "at0020"), Ref("CLUSTER", string.Empty, "/protocol[at0010]/items[at0020]"));

        var descent = Descend(ObservationOf(template), ("protocol", "at0010"), ("items", "at0020"));

        descent.Issue.ShouldNotBeNull().Kind.ShouldBe(TemplateReferenceIssueKind.AmbiguousTarget);
        descent.Issue.Reference.NodeId.ShouldBeNull();
    }

    [Fact]
    public void GivenAnonymousRefWhoseTargetIdOnlyItWouldHave_WhenDescendingToASibling_ThenACycleIsReported()
    {
        var template = WithProtocolItems(Object("CLUSTER", "at0020"), Ref("CLUSTER", string.Empty, "/protocol[at0010]/items[at0021]"));

        var descent = Descend(ObservationOf(template), ("protocol", "at0010"), ("items", "at0020"));

        descent.Issue.ShouldNotBeNull().Kind.ShouldBe(TemplateReferenceIssueKind.Cycle);
        descent.Issue.Reference.NodeId.ShouldBeNull();
    }

    [Fact]
    public void GivenChainOfRefsAtTheHopLimit_WhenDescendingToItsStart_ThenTheFinalTargetIsReached()
    {
        var template = Chain(TemplateConstraintResolver.MaxHops);

        var node = TemplateConstraintResolver.Children(TemplateNode.Root(template), "content", ChainId(1)).Nodes.ShouldHaveSingleItem();

        node.Effective.ShouldBeOfType<CComplexObject>().NodeId.ShouldBe(ChainId(TemplateConstraintResolver.MaxHops + 1));
        node.NodeId.ShouldBe(ChainId(1));
        node.Archetype.ShouldBeSameAs(template.Definition);
    }

    [Fact]
    public void GivenChainOfRefsOneBeyondTheHopLimit_WhenDescendingToItsStart_ThenTheHopLimitIsReported()
    {
        var template = Chain(TemplateConstraintResolver.MaxHops + 1);

        var descent = TemplateConstraintResolver.Children(TemplateNode.Root(template), "content", ChainId(1));

        descent.Issue.ShouldNotBeNull().Kind.ShouldBe(TemplateReferenceIssueKind.HopLimitExceeded);
        descent.Nodes.ShouldBeEmpty();
    }

    private static TemplateNode SecondInstance()
    {
        var section = TemplateConstraintResolver.Children(TemplateNode.Root(Scoped), "content", Section).Nodes.ShouldHaveSingleItem();
        var observations = TemplateConstraintResolver.Children(section, "items", Observation).Nodes;
        observations.Count.ShouldBe(2);
        observations[1].UseSite.ShouldBeSameAs(SecondObservation);
        return observations[1];
    }

    private static TemplateNode ObservationOf(OperationalTemplate template) =>
        TemplateConstraintResolver.Children(TemplateNode.Root(template), "content", Observation).Nodes.ShouldHaveSingleItem();

    /// <summary>
    /// Two protocol ELEMENTs: at0012's value is a <paramref name="targetType"/>, at0013's value is an anonymous
    /// <paramref name="refType"/> ref to it. ELEMENT.value is a DATA_VALUE, so every placement is RM-valid.
    /// </summary>
    private static TemplateDescent DescendToIntervalRef(string refType, string targetType)
    {
        var template = WithProtocolItems(
            Object("ELEMENT", "at0012", Attribute("value", Object(targetType, string.Empty))),
            Object("ELEMENT", "at0013", Attribute("value", Ref(refType, string.Empty, "/protocol[at0010]/items[at0012]/value"))));

        return Descend(ObservationOf(template), ("protocol", "at0010"), ("items", "at0013"), ("value", null));
    }

    /// <summary>Descends every step but the last to a single node, and returns the last step's descent.</summary>
    private static TemplateDescent Descend(TemplateNode from, params (string Attribute, string? NodeId)[] steps)
    {
        foreach (var (attribute, nodeId) in steps[..^1])
        {
            from = TemplateConstraintResolver.Children(from, attribute, nodeId).Nodes.ShouldHaveSingleItem();
        }

        return TemplateConstraintResolver.Children(from, steps[^1].Attribute, steps[^1].NodeId);
    }

    private static string FirstObservationXml() => Root(
        "OBSERVATION",
        Observation,
        Attribute("data", History(Object("ITEM_TREE", "at0003", Attribute("items", Object("ELEMENT", "at0004"))))));

    private static string SecondObservationXml()
    {
        var shared = Object(
            "ITEM_TREE",
            "at0003",
            Attribute("items", Object("ELEMENT", "at0004"), Object("ELEMENT", "at0005"), Object("CLUSTER", "at0020")));
        var history = History(
            shared,
            Object("INTERVAL_EVENT", "at0006", Attribute("data", Ref("ITEM_STRUCTURE", string.Empty, SharedData))),
            Object("INTERVAL_EVENT", "at0007", Attribute("data", Ref("ITEM_TREE", "at0099", SharedData))),
            Object("INTERVAL_EVENT", "at0008", Attribute("data", Ref("ITEM_STRUCTURE", string.Empty, "/data[at0001]/events[at0007]/data[at0099]"))));
        var protocol = Object(
            "ITEM_TREE",
            "at0030",
            Attribute("items", Ref("CLUSTER", string.Empty, "/data[at0001]/events[at0006]/data[at0003]/items[at0020]")));
        return Root("OBSERVATION", Observation, Attribute("data", history), Attribute("protocol", protocol));
    }

    /// <summary>HISTORY at0001 whose first event, EVENT at0002, has <paramref name="eventData"/> as its data.</summary>
    private static string History(string eventData, params string[] otherEvents) =>
        Object("HISTORY", "at0001", Attribute("events", [Object("EVENT", "at0002", Attribute("data", eventData)), .. otherEvents]));

    // An observation in a composition that also has a context; the observation has two events and a nested
    // archetype, so targets in the composition, ambiguous targets and targets across archetypes are testable.
    private static OperationalTemplate WithProtocol(string protocol) => Parse(
        Attribute("context", Object("EVENT_CONTEXT", "at0050")),
        Attribute("content", Root(
            "OBSERVATION",
            Observation,
            Attribute("data", History(
                Object("ITEM_TREE", "at0003", Attribute("items", Root("CLUSTER", NestedCluster, Attribute("items", Object("ELEMENT", "at0001"))))),
                Object("EVENT", "at0004"))),
            Attribute("protocol", protocol))));

    private static OperationalTemplate WithProtocolItems(params string[] items) =>
        WithProtocol(Object("ITEM_TREE", "at0010", Attribute("items", items)));

    /// <summary>Content refs 1..<paramref name="refs"/>, each targeting the next, ending at a SECTION.</summary>
    private static OperationalTemplate Chain(int refs) => Parse(Attribute(
        "content",
        [.. Enumerable.Range(1, refs).Select(i => Ref("SECTION", ChainId(i), $"/content[{ChainId(i + 1)}]")), Object("SECTION", ChainId(refs + 1))]));

    private static string ChainId(int index) => $"at{1000 + index}";

    private static CObject SharedTree(CObject observation) => Child(Child(Child(observation, "data", 0), "events", 0), "data", 0);

    private static CObject Child(CObject parent, string attribute, int index) =>
        parent.Children.Single(a => a.RmAttributeName == attribute).Children[index];
}
