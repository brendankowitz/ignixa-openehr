// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Xml.Linq;
using static Ignixa.OpenEhr.Templates.Tests.SyntheticOpt;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// Boundary policies of the parser: the nesting depth bound, malformed <c>xsi:type</c> names, and the
/// OPT-level <c>constraints</c> default values.
/// </summary>
public class ParserBoundaryTests
{
    // The documented bound: the definition is at depth 1 and the top expression of an assertion at depth 1.
    private const int MaxNestingDepth = 64;

    // The XML element depth bound, with the template element at depth 1.
    private const int MaxElementDepth = 512;

    // A skipped metadata element (depth 2) whose innermost nested element is at the given depth.
    private static string SkippedSubtree(int innermostDepth)
    {
        var nested = innermostDepth - 2;
        return "<description>" + string.Concat(Enumerable.Repeat("<deep>", nested)) +
            string.Concat(Enumerable.Repeat("</deep>", nested)) + "</description>";
    }

    [Fact]
    public void GivenObjectsNestedToTheBound_WhenParsing_ThenItParses()
    {
        var template = Fixtures.ParseXml(Template(definitionContent: NestedObjects(MaxNestingDepth - 1)));

        TemplateWalker.Walk(template).Count().ShouldBe(MaxNestingDepth);
    }

    [Fact]
    public void GivenObjectsNestedPastTheBound_WhenParsing_ThenTheFirstObjectPastItIsRejectedAtItsPosition()
    {
        var xml = Template(definitionContent: NestedObjects(MaxNestingDepth));

        var error = Fixtures.ParseXmlFails(xml);

        error.Reason.ShouldContain($"maximum nesting depth of {MaxNestingDepth}");
        (error.LineNumber, error.LinePosition).ShouldBe(ElementPosition(xml, NthIndexOf(xml, "<children", MaxNestingDepth)));
    }

    [Fact]
    public void GivenUnaddressableChildrenPastTheBound_WhenParsing_ThenTheyCountTowardsIt()
    {
        var xml = Template(definitionContent: NestedObjects(MaxNestingDepth - 1, innermost: StrayElement("at9999")));

        var error = Fixtures.ParseXmlFails(xml);

        error.Reason.ShouldContain($"maximum nesting depth of {MaxNestingDepth}");
        (error.LineNumber, error.LinePosition).ShouldBe(ElementPosition(xml, NthIndexOf(xml, "<children", MaxNestingDepth)));
    }

    [Fact]
    public void GivenExpressionsNestedToTheBound_WhenParsing_ThenItParses()
    {
        var template = Fixtures.ParseXml(Template(definitionContent: Slot(NestedExpression("expression", MaxNestingDepth - 1))));

        var slot = template.FindByPath("/content").ShouldHaveSingleItem().ShouldBeOfType<ArchetypeSlot>();
        slot.Includes.ShouldHaveSingleItem().Expression.ShouldBeOfType<ExprUnaryOperator>();
    }

    [Fact]
    public void GivenExpressionsNestedPastTheBound_WhenParsing_ThenTheFirstOperandPastItIsRejectedAtItsPosition()
    {
        var xml = Template(definitionContent: Slot(NestedExpression("expression", MaxNestingDepth)));

        var error = Fixtures.ParseXmlFails(xml);

        error.Reason.ShouldContain($"maximum nesting depth of {MaxNestingDepth}");
        (error.LineNumber, error.LinePosition).ShouldBe(ElementPosition(xml, NthIndexOf(xml, "<operand", MaxNestingDepth)));
    }

    [Fact]
    public void GivenElementsNestedToTheXmlDepthBound_WhenParsing_ThenItParses()
    {
        var template = Fixtures.ParseXml(Template(afterDefinition: SkippedSubtree(MaxElementDepth)));

        template.Concept.ShouldBe("Synthetic");
    }

    [Fact]
    public void GivenElementsNestedPastTheXmlDepthBound_WhenParsing_ThenTheFirstElementPastItIsRejectedAtItsPosition()
    {
        var xml = Template(afterDefinition: SkippedSubtree(MaxElementDepth + 1));

        var error = Fixtures.ParseXmlFails(xml);

        error.Reason.ShouldContain($"'deep' exceeds the maximum XML element depth of {MaxElementDepth}");
        (error.LineNumber, error.LinePosition).ShouldBe(ElementPosition(xml, NthIndexOf(xml, "<deep>", MaxElementDepth - 1)));
    }

    [Fact]
    public void GivenElementsPastTheXmlDepthBound_WhenParsingAStream_ThenTheRemainingXmlIsNotRead()
    {
        var xml = Template(afterDefinition: SkippedSubtree(MaxElementDepth + 1) + new string(' ', 64 * 1024));
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));

        var error = Should.Throw<OperationalTemplateParseException>(() => OperationalTemplateParser.Parse(stream));

        error.Reason.ShouldContain("maximum XML element depth");
        stream.Position.ShouldBeLessThan(stream.Length);
    }

    [Fact]
    public void GivenASyntaxErrorBeforeAnOverDeepSubtree_WhenParsing_ThenTheDepthIsReportedFirst()
    {
        var xml = Template(afterDefinition: "<bogus />" + SkippedSubtree(MaxElementDepth + 1));

        Fixtures.ParseXmlFails(xml).Reason.ShouldContain("maximum XML element depth");
    }

    [Theory]
    [InlineData(":C_COMPLEX_OBJECT")]
    [InlineData("C_COMPLEX_OBJECT:")]
    [InlineData("a:b:c")]
    [InlineData("")]
    public void GivenMalformedXsiTypeOnAnObject_WhenParsing_ThenItIsASyntaxErrorAtTheElement(string type)
    {
        var xml = Template(definitionContent: Attribute("content", $"\n<children xsi:type=\"{type}\" />"));

        var error = Fixtures.ParseXmlFails(xml);

        error.Reason.ShouldContain($"malformed xsi:type '{type}'");
        (error.LineNumber, error.LinePosition).ShouldBe(ElementPosition(xml, xml.IndexOf("<children", StringComparison.Ordinal)));
    }

    [Fact]
    public void GivenMalformedXsiTypeOnAnExpressionLeafItem_WhenParsing_ThenItIsASyntaxErrorAtTheItem()
    {
        var leaf = "<expression xsi:type=\"EXPR_LEAF\"><type>String</type>\n<item xsi:type=\":string\">x</item><reference_type>constant</reference_type></expression>";
        var xml = Template(definitionContent: Slot(leaf));

        var error = Fixtures.ParseXmlFails(xml);

        error.Reason.ShouldContain("malformed xsi:type ':string'");
        (error.LineNumber, error.LinePosition).ShouldBe(ElementPosition(xml, xml.IndexOf("<item", StringComparison.Ordinal)));
    }

    [Fact]
    public void GivenExpressionLeafItemWithTheCnfSpaceForColonXsiType_WhenParsing_ThenItIsReadAsThePrefixedName()
    {
        // valid_templates/cache/case.opt writes xsi:type="xs string" with xmlns:xs="http //www.w3.org/2001/XMLSchema":
        // the same ':'-to-space export corruption as the tolerated xsi namespace. The item stays opaque text.
        var leaf = "<expression xsi:type=\"EXPR_LEAF\"><type>String</type>" +
            "<item xsi:type=\"xs string\" xmlns:xs=\"http //www.w3.org/2001/XMLSchema\">archetype_id/value</item>" +
            "<reference_type>attribute</reference_type></expression>";

        var template = Fixtures.ParseXml(Template(definitionContent: Slot(leaf)));

        var slot = template.FindByPath("/content").ShouldHaveSingleItem().ShouldBeOfType<ArchetypeSlot>();
        var item = slot.Includes.ShouldHaveSingleItem().Expression.ShouldBeOfType<ExprLeaf>();
        item.ItemTypeName.ShouldBe("xs string");
        item.ItemText.ShouldBe("archetype_id/value");
        item.ItemConstraint.ShouldBeNull();
    }

    [Theory]
    [InlineData("C COMPLEX_OBJECT")]
    [InlineData("C_COMPLEX_OBJECT C_COMPLEX_OBJECT")]
    public void GivenSpaceInXsiTypeOutsideAnExpressionLeafItem_WhenParsing_ThenItIsMalformed(string type)
    {
        var xml = Template(definitionContent: Attribute("content", $"<children xsi:type=\"{type}\" />"));

        Fixtures.ParseXmlFails(xml).Reason.ShouldContain($"malformed xsi:type '{type}'");
    }

    [Fact]
    public void GivenTemplateConstraintsSection_WhenParsing_ThenItsDefaultValueIsPreserved()
    {
        var template = Fixtures.Parse("valid_templates/all_types/ehrn_vital_signs.v2.opt");

        var value = template.DefaultValues.ShouldHaveSingleItem();
        value.DifferentialPath.ShouldBe(
            "[openEHR-EHR-COMPOSITION.encounter.v1]/content[openEHR-EHR-SECTION.vital_signs.v1]/items[openEHR-EHR-OBSERVATION.pulse_oximetry.v1]" +
            "/data[at0001]/events[at0002]/data[at0003]/items[at0006]");
        value.RmAttributeName.ShouldBe("value");
        value.RmTypeName.ShouldBe("DV_PROPORTION");
        var xml = XElement.Parse(value.Xml);
        xml.Name.LocalName.ShouldBe("default_value");
        xml.Elements().Select(e => (e.Name.LocalName, e.Value)).ShouldBe([("numerator", "0.0"), ("denominator", "0.0")]);
    }

    [Fact]
    public void GivenTemplateWithoutConstraints_WhenParsing_ThenThereAreNoDefaultValues()
    {
        Fixtures.ParseXml(Template()).DefaultValues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenIndividuallyPermittedDefaults_WhenCombinedSizeExceedsTheBudget_ThenParsingFails()
    {
        var text = new string('a', 2 * 1024 * 1024);
        var value = DefaultValue("DV_TEXT", $"<value>{text}</value>");
        var oneDefault = ConstraintAttribute("value", "/a", value);
        Fixtures.ParseXml(Template(afterDefinition: $"<constraints>{oneDefault}</constraints>"))
            .DefaultValues.ShouldHaveSingleItem();

        var twoDefaults = oneDefault + ConstraintAttribute("value", "/b", value);
        var issue = Fixtures.ParseXmlFails(Template(afterDefinition: $"<constraints>{twoDefaults}</constraints>"));

        issue.Reason.ShouldBe("Template default values exceed the retained XML character limit.");
        issue.LineNumber.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void GivenTooManyNamespacesInScope_WhenRetainingADefault_ThenParsingFails()
    {
        var declarations = string.Concat(Enumerable.Range(0, 129).Select(i => $" xmlns:n{i}=\"urn:test:{i}\""));
        var attribute = ConstraintAttribute("value", "/a", DefaultValue("DV_TEXT", "<value>example</value>"));
        var xml = Template(afterDefinition: $"<constraints{declarations}>{attribute}</constraints>");

        Fixtures.ParseXmlFails(xml).Reason.ShouldBe("A template default value exceeds the in-scope namespace limit.");
    }

    [Fact]
    public void GivenSeveralDefaultValues_WhenParsing_ThenTheyAreSelfContainedAndInDocumentOrder()
    {
        var xml = Template(afterDefinition:
            "<constraints xmlns:oe=\"http://schemas.openehr.org/v1\">" +
            ConstraintAttribute("value", "/a", DefaultValue("oe:DV_TEXT", "<value>first</value>") + DefaultValue("DV_COUNT", "<magnitude>2</magnitude>")) +
            ConstraintAttribute("null_flavour", "/b", DefaultValue("DV_BOOLEAN", "<value>true</value>")) +
            "</constraints>");

        var values = Fixtures.ParseXml(xml).DefaultValues;

        values.Select(v => (v.DifferentialPath, v.RmAttributeName, v.RmTypeName))
            .ShouldBe([("/a", "value", "DV_TEXT"), ("/a", "value", "DV_COUNT"), ("/b", "null_flavour", "DV_BOOLEAN")]);

        // The prefix of a QName attribute value is declared on an ancestor; the copy must still resolve it.
        var first = XElement.Parse(values[0].Xml);
        first.GetNamespaceOfPrefix("oe").ShouldNotBeNull().NamespaceName.ShouldBe(V1);
        first.Value.ShouldBe("first");
    }

    [Fact]
    public void GivenDefaultsInDifferentNamespaceScopes_WhenParsing_ThenEachUsesItsNearestDeclaration()
    {
        var shared = DefaultValue("DV_TEXT", "<value>shared</value>");
        var shadowed = DefaultValue("DV_TEXT", "<value>shadowed</value>")
            .Replace("<children>", "<children xmlns:local=\"urn:inner\">", StringComparison.Ordinal);
        var attribute = ConstraintAttribute("value", "/a", shared + shadowed + shared);
        var xml = Template(afterDefinition: $"<constraints xmlns:local=\"urn:outer\">{attribute}</constraints>");

        Fixtures.ParseXml(xml).DefaultValues
            .Select(value => XElement.Parse(value.Xml).GetNamespaceOfPrefix("local")?.NamespaceName)
            .ShouldBe(["urn:outer", "urn:inner", "urn:outer"]);
    }

    [Fact]
    public void GivenDefaultValueTextWithCarriageReturnReferences_WhenParsing_ThenTheXmlRoundTripsThemExactly()
    {
        var xml = Template(afterDefinition:
            "<constraints>" + ConstraintAttribute("value", "/a", DefaultValue("DV_TEXT", "<value>line 1&#xD;line 2&#xD;&#xA;line 3</value>")) + "</constraints>");

        var value = Fixtures.ParseXml(xml).DefaultValues.ShouldHaveSingleItem();

        value.Xml.ShouldStartWith("<default_value ");
        value.Xml.ShouldContain("line 1&#xD;line 2&#xD;");
        XElement.Parse(value.Xml).Value.ShouldBe("line 1\rline 2\r\nline 3");
    }

    [Theory]
    [InlineData("<attributes><rm_attribute_name>value</rm_attribute_name></attributes>", "missing required element 'differential_path'")]
    [InlineData("<attributes><differential_path>/a</differential_path></attributes>", "missing required element 'rm_attribute_name'")]
    [InlineData("<attributes><rm_attribute_name>value</rm_attribute_name><children /><differential_path>/a</differential_path></attributes>", "missing required element 'default_value'")]
    [InlineData("<attributes><rm_attribute_name>value</rm_attribute_name><children><default_value /></children><differential_path>/a</differential_path></attributes>", "missing xsi:type")]
    [InlineData("<attributes><rm_attribute_name>a</rm_attribute_name><rm_attribute_name>b</rm_attribute_name><differential_path>/a</differential_path></attributes>", "duplicate element 'rm_attribute_name'")]
    [InlineData("<surprise />", "unexpected element 'surprise'")]
    public void GivenMalformedConstraintsSection_WhenParsing_ThenItIsASyntaxError(string content, string fragment)
    {
        Fixtures.ParseXmlFails(Template(afterDefinition: $"<constraints>{content}</constraints>")).Reason.ShouldContain(fragment);
    }

    private static string NestedObjects(int count, string innermost = "")
    {
        var content = innermost;
        for (var i = count; i >= 1; i--)
        {
            content = Attribute("items", ComplexObject("CLUSTER", $"at{i:D4}", content));
        }

        return content;
    }

    private static string NestedExpression(string elementName, int unaryOperators)
    {
        if (unaryOperators == 0)
        {
            return $"<{elementName} xsi:type=\"EXPR_LEAF\"><type>C_STRING</type><item xsi:type=\"C_STRING\"><pattern>x</pattern></item>" +
                $"<reference_type>constraint</reference_type></{elementName}>";
        }

        return $"<{elementName} xsi:type=\"EXPR_UNARY_OPERATOR\"><type>Boolean</type><operator>2010</operator>" +
            $"<precedence_overridden>false</precedence_overridden>\n{NestedExpression("operand", unaryOperators - 1)}</{elementName}>";
    }

    private static string Slot(string expression) =>
        Attribute(
            "content",
            $"<children xsi:type=\"ARCHETYPE_SLOT\"><rm_type_name>SECTION</rm_type_name>{Occurrences("0", "1")}<node_id>at0001</node_id>" +
            $"<includes>{expression}</includes></children>");

    private static string ConstraintAttribute(string name, string path, string children) =>
        $"<attributes><rm_attribute_name>{name}</rm_attribute_name>{children}<differential_path>{path}</differential_path></attributes>";

    private static string DefaultValue(string type, string content) =>
        $"<children><default_value xsi:type=\"{type}\">{content}</default_value></children>";

    private static int NthIndexOf(string text, string value, int n)
    {
        var index = -1;
        for (var i = 0; i < n; i++)
        {
            index = text.IndexOf(value, index + 1, StringComparison.Ordinal);
            index.ShouldBeGreaterThanOrEqualTo(0);
        }

        return index;
    }
}
