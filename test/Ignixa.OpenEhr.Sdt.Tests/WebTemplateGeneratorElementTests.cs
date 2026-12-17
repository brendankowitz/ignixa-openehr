// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>Element rules (design C.3): collapse a single value, merge coded text with text, otherwise offer choices.</summary>
public class WebTemplateGeneratorElementTests
{
    private const string AlternativeTypes = "/content[openEHR-EHR-OBSERVATION.alternative_types.v1]/data[at0001]/events[at0002]/data[at0003]/items[at0004]";
    private const string Shapes = "/content[openEHR-EHR-CLUSTER.sdt_shapes.v1]";

    private static readonly string[] AnyValueChoices =
    [
        "text_value", "coded_text_value", "multimedia_value", "parsable_value", "state_value", "boolean_value", "identifier_value",
        "uri_value", "ehr_uri_value", "duration_value", "quantity_value", "count_value", "proportion_value", "date_time_value",
        "time_value", "ordinal_value", "date_value",
    ];

    private static readonly Lazy<WebTemplate> ShapesTemplate = new(() => WebTemplateTrees.Generate(OptFixtures.GeneratorShapes));

    [Fact]
    public void GivenElementWithSeveralValueTypes_WhenGenerated_ThenTheElementIsKeptWithOneChoicePerType()
    {
        var template = WebTemplateTrees.Generate(OptFixtures.AlternativeTypes);
        var element = template.Tree.At("alternative_types", "alternative_types");

        element.RmType.ShouldBe("ELEMENT");
        element.NodeId.ShouldBe("at0004");
        element.AqlPath.ShouldBe(AlternativeTypes);
        element.Inputs.ShouldBeEmpty();
        element.ChildIds().ShouldBe(["quantity_value", "count_value", "ordinal_value"]);
        foreach (var choice in element.Children)
        {
            choice.Name.ShouldBe("Alternative types");
            choice.LocalizedName.ShouldBe("Alternative types");
            choice.LocalizedNames.ShouldBe(element.LocalizedNames);
            choice.NodeId.ShouldBe("at0004");
            (choice.Min, choice.Max).ShouldBe((0, 1));
            choice.AqlPath.ShouldBe(AlternativeTypes + "/value");
            choice.Kind.ShouldBe(WebTemplateNodeKind.ElementChoice);
            choice.ValueBranches.Count.ShouldBe(1);
            choice.RouteAttributes().ShouldBe(["value"]);
        }

        element.Children.Select(choice => choice.RmType).ShouldBe(["DV_QUANTITY", "DV_COUNT", "DV_ORDINAL"]);
        element.At("count_value").InputsJson().ShouldBe("[{\"type\":\"INTEGER\"}]");
        element.At("quantity_value").Inputs.Select(input => input.Suffix).ShouldBe(["magnitude", "unit"]);
    }

    [Fact]
    public void GivenElementWithoutValueConstraint_WhenGenerated_ThenItOffersEveryDataValueType()
    {
        var element = ShapesTemplate.Value.Tree.At("shapes_cluster", "anything");

        element.RmType.ShouldBe("ELEMENT");
        (element.Min, element.Max).ShouldBe((1, 1));
        element.AqlPath.ShouldBe(Shapes + "/items[at0003]");
        element.ChildIds().ShouldBe(AnyValueChoices);
        element.Children.Select(choice => choice.RmType).ShouldBe(
        [
            "DV_TEXT", "DV_CODED_TEXT", "DV_MULTIMEDIA", "DV_PARSABLE", "DV_STATE", "DV_BOOLEAN", "DV_IDENTIFIER", "DV_URI",
            "DV_EHR_URI", "DV_DURATION", "DV_QUANTITY", "DV_COUNT", "DV_PROPORTION", "DV_DATE_TIME", "DV_TIME", "DV_ORDINAL", "DV_DATE",
        ]);
        element.Children.ShouldAllBe(choice => choice.AqlPath == Shapes + "/items[at0003]/value" && choice.Min == 0 && choice.Max == 1);
        element.At("parsable_value").Inputs.Select(input => input.Suffix).ShouldBe(["value", "formalism"]);
        element.At("proportion_value").ProportionTypes.ShouldBe(["ratio", "unitary", "percent", "fraction", "integer_fraction"]);
    }

    [Fact]
    public void GivenElementWhoseValueIsProhibited_WhenGenerated_ThenTheElementIsKeptWithoutValueChoices()
    {
        var xml = OptXml.Template(
            OptXml.Complex("ELEMENT", "at0001", OptXml.Single("value", string.Empty, lower: 0, upper: 0)),
            OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Withheld"));

        var element = WebTemplateGenerator.Generate(OptFixtures.Parse(xml)).ByPath(OptXml.Cluster + "/items[at0001]");

        element.Id.ShouldBe("withheld");
        element.RmType.ShouldBe("ELEMENT");
        element.Children.ShouldBeEmpty();
        element.Inputs.ShouldBeEmpty();
    }

    [Fact]
    public void GivenIntervalValue_WhenGenerated_ThenLowerAndUpperAreChildrenWithTheirOwnInputs()
    {
        var range = ShapesTemplate.Value.Tree.At("shapes_cluster", "range");

        range.RmType.ShouldBe("DV_INTERVAL<DV_COUNT>");
        range.AqlPath.ShouldBe(Shapes + "/items[at0007]/value");
        range.Inputs.ShouldBeEmpty();
        range.ChildIds().ShouldBe(["lower", "upper"]);

        var lower = range.At("lower");
        lower.RmType.ShouldBe("DV_COUNT");
        lower.Name.ShouldBeNull();
        lower.NodeId.ShouldBe(string.Empty);
        (lower.Min, lower.Max).ShouldBe((0, 1));
        lower.AqlPath.ShouldBe(Shapes + "/items[at0007]/value/lower");
        lower.InputsJson().ShouldBe("[{\"type\":\"INTEGER\",\"validation\":{\"range\":{\"minOp\":\">=\",\"min\":0,\"maxOp\":\"<=\",\"max\":10}}}]");

        var upper = range.At("upper");
        upper.RmType.ShouldBe("DV_COUNT");
        upper.Name.ShouldBe("Upper");
        upper.NodeId.ShouldBeNull();
        (upper.Min, upper.Max).ShouldBe((0, 1));
        upper.AqlPath.ShouldBe(Shapes + "/items[at0007]/value/upper");
        upper.InputsJson().ShouldBe("[{\"type\":\"INTEGER\"}]");
    }

    [Fact]
    public void GivenConstrainedNullFlavour_WhenGenerated_ThenTheElementCollapsesAndTheNullFlavourIsWarned()
    {
        var flavoured = ShapesTemplate.Value.Tree.At("shapes_cluster", "flavoured");

        flavoured.RmType.ShouldBe("DV_TEXT");
        ShapesTemplate.Value.Warnings().ShouldContain("unrepresented-constraint@" + Shapes + "/items[at0006]/null_flavour");
    }

    [Fact]
    public void GivenConstraintReference_WhenGenerated_ThenTheCodeIsFreeTextAndTheReferenceIsWarned()
    {
        var referenced = ShapesTemplate.Value.Tree.At("shapes_cluster", "referenced_codes");

        referenced.InputsJson().ShouldBe("[{\"suffix\":\"code\",\"type\":\"TEXT\"},{\"suffix\":\"value\",\"type\":\"TEXT\"}]");
        ShapesTemplate.Value.Warnings().ShouldContain("unrepresented-constraint@" + Shapes + "/items[at0008]/value/defining_code");
    }
}
