// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>Container cardinalities (design C.10), template defaults (C.3) and parser warnings (C.1).</summary>
public class WebTemplateGeneratorConstraintTests
{
    private const string Shapes = "/content[openEHR-EHR-CLUSTER.sdt_shapes.v1]";
    private const string PulseOximetry = "/content[openEHR-EHR-SECTION.vital_signs.v1]/items[openEHR-EHR-OBSERVATION.pulse_oximetry.v1]";

    [Fact]
    public void GivenContentAllowingOneOfSixSections_WhenGenerated_ThenTheCompositionCarriesTheCardinalityOverTheirIds()
    {
        var template = WebTemplateTrees.Generate(OptFixtures.CardinalityOfSection);

        var cardinality = template.Tree.Cardinalities.ShouldHaveSingleItem();
        (cardinality.Min, cardinality.Max).ShouldBe((1, 1));
        cardinality.Ids.ShouldBe(
        [
            "validation_section_test_0", "validation_section_test_1", "validation_section_test_2",
            "validation_section_test_3", "validation_section_test_4", "validation_section_test_5",
        ]);
    }

    [Fact]
    public void GivenContentRequiringAtLeastSix_WhenGenerated_ThenTheCardinalityHasMinSixAndNoMax()
    {
        var template = WebTemplateTrees.Generate(OptFixtures.CompositionEvaluation);

        var cardinality = template.Tree.Cardinalities.ShouldHaveSingleItem();
        (cardinality.Min, cardinality.Max).ShouldBe((6, -1));
        cardinality.Ids.ShouldBe(["section_0", "section_1", "section_2", "section_3", "section_4", "section_5"]);
    }

    [Fact]
    public void GivenCardinalityOverSlotsOnly_WhenGenerated_ThenNoCardinalityIsCarried()
    {
        var cluster = OptXml.Root(
            "CLUSTER",
            OptXml.ClusterId,
            OptXml.Multiple("items", OptXml.Slot("CLUSTER", "at0001") + OptXml.Slot("ELEMENT", "at0002"), lower: 2),
            OptXml.Term("at0000", "Inline cluster"));

        var template = WebTemplateGenerator.Generate(OptFixtures.Parse(OptXml.Composition(cluster)));

        var node = template.ByPath(OptXml.Cluster);
        node.Children.ShouldBeEmpty();
        node.Cardinalities.ShouldBeEmpty();
    }

    [Fact]
    public void GivenTrivialCardinalities_WhenGenerated_ThenNoNodeCarriesOne()
    {
        var template = WebTemplateTrees.Generate(OptFixtures.BloodPressure);

        template.Tree.SelfAndDescendants().ShouldAllBe(node => node.Cardinalities.Count == 0);
    }

    [Fact]
    public void GivenOneRepeatableMemberUnderACardinalityOfAtMostTwo_WhenGenerated_ThenTheCardinalityIsCarriedOverIt()
    {
        var node = InlineClusterNode(OptXml.Multiple("items", OptXml.Element("at0001", upper: null), upper: 2));

        var cardinality = node.Cardinalities.ShouldHaveSingleItem();
        (cardinality.Min, cardinality.Max).ShouldBe((0, 2));
        cardinality.Ids.ShouldBe(["member"]);
        var member = node.At("member");
        (member.Min, member.Max).ShouldBe((0, -1));

        // The attribute constraint also stays on the member's route, for a data format that validates against it.
        member.Route[0].Constraint.ShouldNotBeNull().Cardinality.ShouldNotBeNull().Interval.Upper.ShouldBe(2);
    }

    [Fact]
    public void GivenOneMemberOfAtMostOneWithTwoListedNamesUnderACardinalityOfAtMostOne_WhenGenerated_ThenTheCardinalityIsCarriedOverBothNodes()
    {
        // The one OPT object is generated as two nodes, one per listed name, each occurring at most once; together they
        // allow two members, so the attribute's bound of one is not implied by them.
        var node = InlineClusterNode(OptXml.Multiple("items", OptXml.Element("at0001", attributes: OptXml.NameList(false, "Alpha", "Beta")), upper: 1));

        node.ChildIds().ShouldBe(["alpha", "beta"]);
        node.Children.ShouldAllBe(child => child.Max == 1);
        var cardinality = node.Cardinalities.ShouldHaveSingleItem();
        (cardinality.Min, cardinality.Max).ShouldBe((0, 1));
        cardinality.Ids.ShouldBe(["alpha", "beta"]);
    }

    [Theory]
    [InlineData("two members of at most one each, at most two in all", 0, 1, 2, 2)]
    [InlineData("one member of at most two, at most two in all", 1, 2, 1, 2)]
    [InlineData("one member of at most two, at most three in all", 0, 2, 1, 3)]
    public void GivenACardinalityTheMembersOccurrencesAlreadyImply_WhenGenerated_ThenNoneIsCarried(
        string shape, int memberLower, int memberUpper, int members, int cardinalityUpper)
    {
        var items = string.Concat(Enumerable.Range(1, members).Select(index => OptXml.Element($"at000{index}", lower: memberLower, upper: memberUpper)));

        var node = InlineClusterNode(OptXml.Multiple("items", items, upper: cardinalityUpper));

        node.Cardinalities.ShouldBeEmpty(shape);
    }

    [Fact]
    public void GivenTemplateDefaultForAProportion_WhenGenerated_ThenItPresetsTheNumeratorAndDenominator()
    {
        var template = WebTemplateTrees.Generate(OptFixtures.VitalSigns);
        var path = PulseOximetry + "/data[at0001]/events[at0002]/data[at0003]/items[at0006]/value";

        var node = template.ByPath(path);
        node.RmType.ShouldBe("DV_PROPORTION");
        node.Inputs.Single(input => input.Suffix == "numerator").DefaultValue.ShouldBe(WebTemplateScalar.FromDecimal(0.0));
        node.Inputs.Single(input => input.Suffix == "denominator").DefaultValue.ShouldBe(WebTemplateScalar.FromDecimal(0.0));
        template.Issues.ShouldNotContain(issue => issue.Path == path);
    }

    [Fact]
    public void GivenTemplateDefaults_WhenGenerated_ThenOneThatMapsIsPresetAndOneThatDoesNotIsWarnedAtItsPath()
    {
        var template = WebTemplateTrees.Generate(OptFixtures.GeneratorShapes);

        template.Tree.At("shapes_cluster", "count_with_default").InputsJson().ShouldBe("[{\"type\":\"INTEGER\",\"defaultValue\":7}]");
        template.Tree.At("shapes_cluster", "quantity_with_text_default").Inputs.ShouldAllBe(input => input.DefaultValue == null);
        template.Warnings().ShouldContain("unrepresented-constraint@" + Shapes + "/items[at0005]/value");
    }

    [Fact]
    public void GivenTemplateTheParserWarnedAbout_WhenGenerated_ThenTheParserWarningIsCopiedAtTheRootWithAFixedMessage()
    {
        var parsed = OptFixtures.Parse(OptXml.Composition(OptXml.Root(
            "CLUSTER",
            OptXml.ClusterId,
            OptXml.Complex("ELEMENT", "at0001"),
            OptXml.Term("at0000", "Inline cluster"))));
        parsed.Issues.ShouldContain(issue => issue.Code == "unaddressable-children");

        var template = WebTemplateGenerator.Generate(parsed);

        var copied = template.Issues.Where(issue => issue.Code == "unaddressable-children").ToArray();
        copied.Length.ShouldBe(parsed.Issues.Count(issue => issue.Code == "unaddressable-children"));
        copied.ShouldAllBe(issue => issue.Path == "/" && issue.Message == "The template parser left out part of the template; it is not in the web template.");
    }

    /// <summary>The inline cluster with <paramref name="items"/> (members named Member, Second, Third), generated.</summary>
    private static WebTemplateNode InlineClusterNode(string items) =>
        WebTemplateGenerator.Generate(OptFixtures.Parse(OptXml.Composition(OptXml.Root(
        "CLUSTER",
        OptXml.ClusterId,
        items,
        OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Member") + OptXml.Term("at0002", "Second") + OptXml.Term("at0003", "Third")))))
        .ByPath(OptXml.Cluster);
}
