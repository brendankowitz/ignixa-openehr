// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>
/// Integer intervals of the OPT (occurrences, existence, cardinality) are read by their effective inclusive bounds: an
/// excluded lower bound is one more and an excluded upper bound one less, as the template validator reads them.
/// </summary>
public class WebTemplateGeneratorIntervalBoundTests
{
    private const string Observation = "openEHR-EHR-OBSERVATION.sdt_inline.v1";

    [Fact]
    public void GivenTheOnlyEventWithAnExcludedUpperOccurrenceOfTwo_WhenGenerated_ThenItOccursAtMostOnceAndCollapses()
    {
        var tree = OptXml.Single("data", OptXml.Complex("ITEM_TREE", "at0003", OptXml.Multiple("items", OptXml.Element("at0004")), lower: 1), lower: 1);
        var anyEvent = OptXml.Complex("EVENT", "at0002", tree, lower: 0, upper: 2, upperIncluded: false);
        var data = OptXml.Single("data", OptXml.Complex("HISTORY", "at0001", OptXml.Multiple("events", anyEvent), lower: 1), lower: 1, upper: 1);
        var terms = OptXml.Term("at0000", "Inline observation") + OptXml.Term("at0001", "History") + OptXml.Term("at0002", "Any event")
            + OptXml.Term("at0003", "Tree") + OptXml.Term("at0004", "Leaf");
        var parsed = OptFixtures.Parse(OptXml.Composition(OptXml.Root("OBSERVATION", Observation, data, terms)));

        var observation = WebTemplateGenerator.Generate(parsed).ByPath("/content[" + Observation + "]");

        observation.ChildIds().ShouldBe(["leaf", "time", "language", "encoding", "subject"]);
        observation.At("leaf").AqlPath.ShouldBe("/content[" + Observation + "]/data[at0001]/events[at0002]/data[at0003]/items[at0004]/value");
    }

    [Fact]
    public void GivenAnElementWithBothOccurrenceBoundsExcluded_WhenGenerated_ThenItsMinAndMaxAreTheInclusiveBounds()
    {
        var element = OptXml.Complex(
            "ELEMENT", "at0001", OptXml.Single("value", OptXml.Complex("DV_TEXT", string.Empty, lower: 1)), lower: 0, upper: 3, lowerIncluded: false, upperIncluded: false);
        var parsed = OptFixtures.Parse(OptXml.Template(element, OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Text")));

        var text = WebTemplateGenerator.Generate(parsed).ByPath(OptXml.Cluster + "/items[at0001]/value");

        (text.Min, text.Max).ShouldBe((1, 2));
    }

    [Fact]
    public void GivenAValueWhoseExistenceExcludesItsOnlyUpperBound_WhenGenerated_ThenTheValueIsProhibited()
    {
        var element = OptXml.Complex("ELEMENT", "at0001", OptXml.Single("value", string.Empty, lower: 0, upper: 1, upperIncluded: false));
        var parsed = OptFixtures.Parse(OptXml.Template(element, OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Nothing")));

        var node = WebTemplateGenerator.Generate(parsed).ByPath(OptXml.Cluster + "/items[at0001]");

        node.RmType.ShouldBe("ELEMENT");
        node.Children.ShouldBeEmpty();
    }

    [Fact]
    public void GivenIntervalBoundsWithExcludedExistenceBounds_WhenGenerated_ThenTheLowerIsRequiredAndTheUpperProhibited()
    {
        const string interval = "DV_INTERVAL&lt;DV_COUNT&gt;";
        var bounds = OptXml.Single("lower", string.Empty, lower: 0, upper: 1, lowerIncluded: false)
            + OptXml.Single("upper", string.Empty, lower: 0, upper: 1, upperIncluded: false);
        var element = OptXml.Complex("ELEMENT", "at0001", OptXml.Single("value", OptXml.Complex(interval, string.Empty, bounds, lower: 1)));
        var parsed = OptFixtures.Parse(OptXml.Template(element, OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Span")));

        var range = WebTemplateGenerator.Generate(parsed).ByPath(OptXml.Cluster + "/items[at0001]/value");

        range.ChildIds().ShouldBe(["lower"]);
        (range.At("lower").Min, range.At("lower").Max).ShouldBe((1, 1));
    }

    [Fact]
    public void GivenACardinalityWithBothBoundsExcluded_WhenGenerated_ThenItIsCarriedWithItsInclusiveBounds()
    {
        // 1 excluded to 3 excluded is exactly 2 of the 3 alternatives.
        var items = OptXml.Element("at0001") + OptXml.Element("at0002") + OptXml.Element("at0003");
        var cluster = OptXml.Root(
            "CLUSTER",
            OptXml.ClusterId,
            OptXml.Multiple("items", items, lower: 1, upper: 3, lowerIncluded: false, upperIncluded: false),
            OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "One") + OptXml.Term("at0002", "Two") + OptXml.Term("at0003", "Three"));

        var node = WebTemplateGenerator.Generate(OptFixtures.Parse(OptXml.Composition(cluster))).ByPath(OptXml.Cluster);

        var cardinality = node.Cardinalities.ShouldHaveSingleItem();
        (cardinality.Min, cardinality.Max).ShouldBe((2, 2));
        cardinality.Ids.ShouldBe(["one", "two", "three"]);
    }
}
