// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml.Linq;
using static Ignixa.OpenEhr.Templates.Tests.SyntheticOpt;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// The schema shape of OPT-level <c>constraints</c> children (<c>T_COMPLEX_OBJECT</c>: a
/// <c>C_COMPLEX_OBJECT</c> with an optional <c>default_value</c>), alongside the corpus's legacy
/// default-only form covered in <see cref="ParserBoundaryTests"/>.
/// </summary>
public class TemplateConstraintsTests
{
    private const int MaxNestingDepth = 64;

    private const string DifferentialPath = "[openEHR-EHR-COMPOSITION.synthetic.v1]/content[at0001]/items[at0002]";

    private const string DefaultText = "<default_value xsi:type=\"DV_TEXT\"><value>none</value></default_value>";

    [Fact]
    public void GivenMoreThan1024OverrideWarnings_WhenParsing_ThenTheDiagnosticCeilingIsPositioned()
    {
        var xml = Constraints(string.Concat(Enumerable.Repeat(Override(Header("DV_TEXT", "at0003")), 1025)));

        var issue = Fixtures.ParseXmlFails(xml);

        issue.Reason.ShouldBe("The template exceeds the parser warning limit.");
        (issue.LineNumber, issue.LinePosition).ShouldBe(
            ElementPosition(xml, xml.LastIndexOf("<children", StringComparison.Ordinal)));
    }

    [Fact]
    public void GivenDefinitionWarningsAtTheLimit_WhenParsingAnOverrideWarning_ThenTheSameCeilingApplies()
    {
        var definition = string.Concat(Enumerable.Repeat(ComplexObject("ELEMENT", "at0005"), 1024));
        Fixtures.ParseXml(Template(definitionContent: definition)).Issues.Count.ShouldBe(1024);
        var xml = Template(definitionContent: definition,
            afterDefinition: "<constraints><attributes><rm_attribute_name>value</rm_attribute_name>" +
                Override(Header("DV_TEXT", "at0003")) + "<differential_path>/value</differential_path></attributes></constraints>");

        var issue = Fixtures.ParseXmlFails(xml);

        issue.Reason.ShouldBe("The template exceeds the parser warning limit.");
        (issue.LineNumber, issue.LinePosition).ShouldBe(
            ElementPosition(xml, xml.LastIndexOf("<children", StringComparison.Ordinal)));
    }

    [Fact]
    public void GivenSchemaShapedOverrideWithDefault_WhenParsing_ThenTheDefaultIsKeptWithoutIssues()
    {
        var template = Fixtures.ParseXml(Constraints(Override(Header("DV_TEXT", "at0003") + DefaultText)));

        var value = template.DefaultValues.ShouldHaveSingleItem();
        (value.DifferentialPath, value.RmAttributeName, value.RmTypeName).ShouldBe((DifferentialPath, "value", "DV_TEXT"));
        XElement.Parse(value.Xml).Value.ShouldBe("none");
        template.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenHeaderOnlyOverride_WhenParsing_ThenThereIsNoDefaultAndItIsWarnedAtItsPositionAsUnapplied()
    {
        var xml = Constraints("\n" + Override(Header("DV_TEXT", "at0003")));

        var template = Fixtures.ParseXml(xml);

        template.DefaultValues.ShouldBeEmpty();
        var issue = template.Issues.ShouldHaveSingleItem();
        (issue.Severity, issue.Code, issue.NodeId, (issue.LineNumber, issue.LinePosition)).ShouldBe((
            OperationalTemplateIssueSeverity.Warning,
            "unapplied-template-constraint",
            "at0003",
            ElementPosition(xml, xml.IndexOf("<children", StringComparison.Ordinal))));
        issue.Message.ShouldContain("DV_TEXT at0003");
        issue.Message.ShouldContain(DifferentialPath);
    }

    [Fact]
    public void GivenHeaderOnlyOverrideWithoutNodeId_WhenParsing_ThenItIsWarnedWithoutNodeId()
    {
        var issue = Fixtures.ParseXml(Constraints(Override(Header("DV_TEXT", string.Empty)))).Issues.ShouldHaveSingleItem();

        (issue.Code, issue.NodeId).ShouldBe(("unapplied-template-constraint", null));
        issue.Message.ShouldContain("DV_TEXT without node id");
    }

    [Fact]
    public void GivenOverrideWithNestedAttributes_WhenParsing_ThenEachTopLevelAttributeIsWarnedAtItsPositionAndNotApplied()
    {
        var nested = ComplexObject("CODE_PHRASE", string.Empty, Attribute("terminology_id", ComplexObject("TERMINOLOGY_ID", string.Empty)));
        var xml = Constraints(Override(
            Header("DV_CODED_TEXT", "at0004") +
            Attribute("defining_code", nested) +
            Attribute("mappings", ComplexObject("TERM_MAPPING", string.Empty)) +
            DefaultText));

        var template = Fixtures.ParseXml(xml);

        template.DefaultValues.ShouldHaveSingleItem().RmTypeName.ShouldBe("DV_TEXT");
        TemplateWalker.Walk(template).ShouldHaveSingleItem();
        var first = xml.IndexOf("<attributes xsi:type", StringComparison.Ordinal);
        var second = xml.LastIndexOf("<attributes xsi:type", xml.IndexOf(">mappings<", StringComparison.Ordinal), StringComparison.Ordinal);
        template.Issues.Select(i => (i.Severity, i.Code, i.NodeId, (i.LineNumber, i.LinePosition))).ShouldBe(
        [
            (OperationalTemplateIssueSeverity.Warning, "unapplied-template-constraint", "at0004", ElementPosition(xml, first)),
            (OperationalTemplateIssueSeverity.Warning, "unapplied-template-constraint", "at0004", ElementPosition(xml, second)),
        ]);
        template.Issues[0].Message.ShouldContain("'defining_code'");
        template.Issues[0].Message.ShouldContain(DifferentialPath);
        template.Issues[1].Message.ShouldContain("'mappings'");
    }

    [Theory]
    [InlineData("<rm_type_name>DV_TEXT</rm_type_name><occurrences><lower_included>true</lower_included><upper_included>true</upper_included><lower_unbounded>false</lower_unbounded><upper_unbounded>false</upper_unbounded><lower>x</lower><upper>1</upper></occurrences><node_id />", "invalid integer value 'x'")]
    [InlineData("<rm_type_name>DV_TEXT</rm_type_name><occurrences><lower_included>true</lower_included><upper_included>true</upper_included><lower_unbounded>false</lower_unbounded><upper_unbounded>false</upper_unbounded><lower>0</lower><upper>1</upper></occurrences>", "missing required element 'node_id' in 'children'")]
    [InlineData("<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\" />", "missing required element 'node_id' in 'children'")]
    [InlineData("<rm_type_name>DV_TEXT</rm_type_name><rm_type_name>DV_TEXT</rm_type_name>", "duplicate element 'rm_type_name'")]
    [InlineData(DefaultText + DefaultText, "duplicate element 'default_value'")]
    [InlineData("<surprise />", "unexpected element 'surprise' in 'children'")]
    public void GivenOverrideWithInvalidKnownField_WhenParsing_ThenItIsASyntaxError(string content, string fragment)
    {
        Fixtures.ParseXmlFails(Constraints(Override(content))).Reason.ShouldContain(fragment);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData(" xsi:type=\"T_COMPLEX_OBJECT\"", false)]
    [InlineData(" xsi:type=\"oe:T_COMPLEX_OBJECT\" xmlns:oe=\"http://schemas.openehr.org/v1\"", false)]
    [InlineData("", true)]
    [InlineData(" xsi:type=\"T_COMPLEX_OBJECT\"", true)]
    public void GivenOverrideTypedAsTheSchemaDeclaresOrUntyped_WhenParsing_ThenItsDefaultIsKept(string typeAttributes, bool legacy)
    {
        var content = legacy ? DefaultText : Header("DV_TEXT", "at0003") + DefaultText;

        var template = Fixtures.ParseXml(Constraints($"<children{typeAttributes}>{content}</children>"));

        template.DefaultValues.ShouldHaveSingleItem().RmTypeName.ShouldBe("DV_TEXT");
    }

    [Theory]
    [InlineData("C_COMPLEX_OBJECT", false, "must be a T_COMPLEX_OBJECT, not 'C_COMPLEX_OBJECT'")]
    [InlineData("C_COMPLEX_OBJECT", true, "must be a T_COMPLEX_OBJECT, not 'C_COMPLEX_OBJECT'")]
    [InlineData("C_ARCHETYPE_ROOT", false, "must be a T_COMPLEX_OBJECT, not 'C_ARCHETYPE_ROOT'")]
    [InlineData("T_OBJECT", true, "must be a T_COMPLEX_OBJECT, not 'T_OBJECT'")]
    [InlineData("xsi:string", false, "xsi:type 'xsi:string' on 'children' is not an openEHR type")]
    [InlineData(":T_COMPLEX_OBJECT", true, "malformed xsi:type ':T_COMPLEX_OBJECT'")]
    public void GivenOverrideWithAnotherXsiType_WhenParsing_ThenItIsASyntaxErrorAtTheOverride(string type, bool legacy, string fragment)
    {
        var content = legacy ? DefaultText : Header("DV_TEXT", "at0003") + DefaultText;
        var xml = Constraints($"\n<children xsi:type=\"{type}\">{content}</children>");

        var error = Fixtures.ParseXmlFails(xml);

        error.Reason.ShouldContain(fragment);
        (error.LineNumber, error.LinePosition).ShouldBe(ElementPosition(xml, xml.IndexOf("<children", StringComparison.Ordinal)));
    }

    [Fact]
    public void GivenOverrideAttributeOfUnsupportedType_WhenParsing_ThenItIsASyntaxError()
    {
        var attribute = Attribute("defining_code", string.Empty).Replace("C_SINGLE_ATTRIBUTE", "C_ATTRIBUTE", StringComparison.Ordinal);

        Fixtures.ParseXmlFails(Constraints(Override(Header("DV_CODED_TEXT", "at0004") + attribute)))
            .Reason.ShouldContain("unsupported attribute type 'C_ATTRIBUTE'");
    }

    [Fact]
    public void GivenMalformedObjectNestedInsideAnOverride_WhenParsing_ThenItIsASyntaxErrorAtThatObject()
    {
        var xml = Constraints(Override(
            Header("DV_CODED_TEXT", "at0004") +
            Attribute("defining_code", ComplexObject("CODE_PHRASE", string.Empty, Attribute("terminology_id", "<children xsi:type=\"C_COMPLEX_OBJECT\"><surprise /></children>")))));

        var error = Fixtures.ParseXmlFails(xml);

        error.Reason.ShouldContain("unexpected element 'surprise'");
        (error.LineNumber, error.LinePosition).ShouldBe(ElementPosition(xml, xml.IndexOf("<surprise", StringComparison.Ordinal)));
    }

    [Fact]
    public void GivenDefaultValueNestedToTheBound_WhenParsing_ThenItIsKept()
    {
        var template = Fixtures.ParseXml(Constraints(Override(NestedDefault(MaxNestingDepth - 1))));

        XElement.Parse(template.DefaultValues.ShouldHaveSingleItem().Xml).DescendantsAndSelf().Count().ShouldBe(MaxNestingDepth);
    }

    [Fact]
    public void GivenDefaultValueNestedPastTheBound_WhenParsing_ThenTheFirstElementPastItIsRejectedAtItsPosition()
    {
        var xml = Constraints(Override(NestedDefault(MaxNestingDepth)));

        var error = Fixtures.ParseXmlFails(xml);

        error.Reason.ShouldContain($"maximum nesting depth of {MaxNestingDepth}");
        (error.LineNumber, error.LinePosition).ShouldBe(ElementPosition(xml, xml.LastIndexOf("<n>", StringComparison.Ordinal)));
    }

    private static string Constraints(string children) =>
        Template(afterDefinition:
            $"<constraints><attributes><rm_attribute_name>value</rm_attribute_name>{children}" +
            $"<differential_path>{DifferentialPath}</differential_path></attributes></constraints>");

    private static string Override(string content) => $"<children>{content}</children>";

    private static string Header(string rmType, string nodeId) =>
        $"<rm_type_name>{rmType}</rm_type_name>{Occurrences("0", "1")}<node_id>{nodeId}</node_id>";

    // default_value is at depth 1; each <n> nests one level deeper.
    private static string NestedDefault(int nestedElements) =>
        $"<default_value xsi:type=\"DV_TEXT\">{string.Concat(Enumerable.Repeat("<n>", nestedElements))}" +
        $"{string.Concat(Enumerable.Repeat("</n>", nestedElements))}</default_value>";
}
