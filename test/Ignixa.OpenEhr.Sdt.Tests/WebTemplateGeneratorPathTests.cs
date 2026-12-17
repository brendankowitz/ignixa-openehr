// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>aqlPath predicates (design C.4): only ids a path can carry are written; name predicates are escaped.</summary>
public class WebTemplateGeneratorPathTests
{
    [Theory]
    [InlineData("at0009]/x[")]
    [InlineData("at0001,'x")]
    [InlineData("at[0001")]
    [InlineData("at0001'")]
    [InlineData("not a node id")]
    public void GivenNodeIdThatCannotBeAPathPredicate_WhenGenerated_ThenGenerationIsRefusedAsAnInvalidNodeId(string nodeId)
    {
        var template = OptFixtures.Parse(OptXml.Template(OptXml.Element(nodeId), OptXml.Term("at0000", "Inline cluster")));

        var issue = WebTemplateTrees.Refusal(template);

        issue.Code.ShouldBe("invalid-node-id");
        issue.Path.ShouldBe(OptXml.Cluster + "/items");
        issue.Message.ShouldBe("A node id or archetype id of the template cannot be written as a path predicate.");
    }

    [Fact]
    public void GivenDefaultOnANodeWhoseNamePredicateHoldsCommaAndQuote_WhenGenerated_ThenEveryNamedNodeTakesTheDefault()
    {
        const string defaultValue =
            """
            <attributes><rm_attribute_name>value</rm_attribute_name>
            <children><default_value xsi:type="DV_COUNT"><magnitude>7</magnitude></default_value></children>
            <differential_path>[openEHR-EHR-COMPOSITION.sdt_inline.v1]/content[openEHR-EHR-CLUSTER.sdt_inline.v1]/items[at0001]</differential_path></attributes>
            """;
        var xml = OptXml.Template(
            OptXml.Element("at0001", "DV_COUNT", OptXml.NameList(false, "it,'s", "other")),
            OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Counted"),
            constraints: defaultValue);

        var template = WebTemplateGenerator.Generate(OptFixtures.Parse(xml));

        template.ByPath(OptXml.Cluster + "/items[at0001,'it,\\'s']/value").InputsJson().ShouldBe("[{\"type\":\"INTEGER\",\"defaultValue\":7}]");
        template.ByPath(OptXml.Cluster + "/items[at0001,'other']/value").InputsJson().ShouldBe("[{\"type\":\"INTEGER\",\"defaultValue\":7}]");
        template.Warnings().ShouldBeEmpty();
    }
}
