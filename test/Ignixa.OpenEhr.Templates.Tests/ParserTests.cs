// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Xml;
using static Ignixa.OpenEhr.Templates.Tests.SyntheticOpt;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// Parser behaviour for document shapes absent from the CNF corpus, using small synthesized OPTs.
/// </summary>
public class ParserTests
{
    [Fact]
    public void GivenMinimalSyntheticTemplate_WhenParsing_ThenItParses()
    {
        var template = Fixtures.ParseXml(Template());

        template.TemplateId.ShouldBe("synthetic.en.v1");
        template.Concept.ShouldBe("Synthetic");
        template.Definition.ArchetypeId.ShouldBe(RootArchetypeId);
        template.Definition.Children.ShouldBeEmpty();
        template.Ontology.ShouldBeNull();
        template.ComponentOntologies.ShouldBeEmpty();
    }

    [Fact]
    public void GivenPaddedTopLevelTemplateId_WhenParsing_ThenItIsRejectedAtTheValue()
    {
        const string value = "<value> synthetic.en.v1</value>";
        var xml = Template().Replace("<value>synthetic.en.v1</value>", value, StringComparison.Ordinal);

        var error = Fixtures.ParseXmlFails(xml);

        error.Reason.ShouldBe("'template_id' value must not have surrounding whitespace");
        (error.LineNumber, error.LinePosition).ShouldBe(ElementPosition(xml, xml.IndexOf(value, StringComparison.Ordinal)));
    }

    [Fact]
    public void GivenPaddedNestedTemplateId_WhenParsing_ThenItIsRejectedAtTheValue()
    {
        const string value = "<value>nested.en.v1&#x9;</value>";
        var child = "<children xsi:type=\"C_ARCHETYPE_ROOT\"><rm_type_name>OBSERVATION</rm_type_name>" +
            Occurrences("0", "1") + "<node_id>at0001</node_id>" +
            "<archetype_id><value>openEHR-EHR-OBSERVATION.nested.v1</value></archetype_id>" +
            $"<template_id>{value}</template_id></children>";
        var xml = Template(definitionContent: Attribute("content", child));

        var error = Fixtures.ParseXmlFails(xml);

        error.Reason.ShouldBe("'template_id' value must not have surrounding whitespace");
        (error.LineNumber, error.LinePosition).ShouldBe(ElementPosition(xml, xml.IndexOf(value, StringComparison.Ordinal)));
    }

    [Fact]
    public void GivenOtherPaddedObjectIds_WhenParsing_ThenTheyAreStillTrimmed()
    {
        var xml = Template()
            .Replace($"<value>{RootArchetypeId}</value>", $"<value> {RootArchetypeId} </value>", StringComparison.Ordinal)
            .Replace("<value>ISO_639-1</value>", "<value> ISO_639-1 </value>", StringComparison.Ordinal);

        var template = Fixtures.ParseXml(xml);

        template.Definition.ArchetypeId.ShouldBe(RootArchetypeId);
        template.Language.ShouldNotBeNull().TerminologyId.ShouldBe("ISO_639-1");
    }

    [Fact]
    public void GivenNullStream_WhenParsing_ThenArgumentNullExceptionIsThrown()
    {
        Should.Throw<ArgumentNullException>(() => OperationalTemplateParser.Parse(null!));
    }

    [Fact]
    public void GivenMalformedXml_WhenParsing_ThenThePositionedXmlErrorIsWrapped()
    {
        var error = Fixtures.ParseXmlFails("<template xmlns=\"http://schemas.openehr.org/v1\">\n  <concept>x</conce>\n</template>");

        error.LineNumber.ShouldBe(2);
        error.LinePosition.ShouldBeGreaterThan(0);
        error.InnerException.ShouldBeOfType<XmlException>();
    }

    [Fact]
    public void GivenDocumentTypeDeclaration_WhenParsing_ThenItIsRejectedBeforeAnyEntityIsExpanded()
    {
        var xml = Template().Replace(
            "<template ",
            "<!DOCTYPE template [<!ENTITY e \"x\">]>\n<template ",
            StringComparison.Ordinal);

        var error = Fixtures.ParseXmlFails(xml);

        error.InnerException.ShouldBeOfType<XmlException>();
    }

    [Fact]
    public void GivenCallerOwnedStream_WhenParsing_ThenTheStreamIsLeftOpen()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(Template()));

        OperationalTemplateParser.Parse(stream);

        stream.CanRead.ShouldBeTrue();
    }

    [Fact]
    public void GivenDefaultCharacterCap_WhenReadingIt_ThenItIsFiftyMebiCharacters()
    {
        OperationalTemplateParser.DefaultMaxCharactersInDocument.ShouldBe(50L * 1024 * 1024);
    }

    [Fact]
    public void GivenTemplateWithinTheConfiguredCharacterCap_WhenParsing_ThenItParsesAndTheStreamIsLeftOpen()
    {
        var xml = Template();
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));

        var template = OperationalTemplateParser.Parse(stream, maxCharactersInDocument: xml.Length * 2L);

        template.TemplateId.ShouldBe("synthetic.en.v1");
        stream.CanRead.ShouldBeTrue();
    }

    [Fact]
    public void GivenTemplateLongerThanTheConfiguredCharacterCap_WhenParsing_ThenTheXmlErrorIsWrapped()
    {
        var xml = Template();
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));

        var error = Should.Throw<OperationalTemplateParseException>(() => OperationalTemplateParser.Parse(stream, maxCharactersInDocument: xml.Length / 2));

        error.InnerException.ShouldBeOfType<XmlException>();
        error.Reason.ShouldBe(error.InnerException.Message);
        stream.CanRead.ShouldBeTrue();
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void GivenNonPositiveCharacterCap_WhenParsing_ThenArgumentOutOfRangeExceptionIsThrown(long cap)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(Template()));

        Should.Throw<ArgumentOutOfRangeException>(() => OperationalTemplateParser.Parse(stream, cap))
            .ParamName.ShouldBe("maxCharactersInDocument");
    }

    [Fact]
    public void GivenNullStreamWithACharacterCap_WhenParsing_ThenArgumentNullExceptionIsThrown()
    {
        Should.Throw<ArgumentNullException>(() => OperationalTemplateParser.Parse(null!, 1024));
    }

    [Fact]
    public void GivenRootOutsideTheOpenEhrNamespace_WhenParsing_ThenItIsRejectedAtTheRoot()
    {
        var error = Fixtures.ParseXmlFails(Template(ns: "urn:other"));

        error.Reason.ShouldContain("template");
        error.LineNumber.ShouldBe(2);
    }

    [Fact]
    public void GivenV2Namespace_WhenParsing_ThenItParses()
    {
        Fixtures.ParseXml(Template(ns: V2)).TemplateId.ShouldBe("synthetic.en.v1");
    }

    [Fact]
    public void GivenV2Namespace_WhenParsingTypedChildren_ThenTheirXsiTypesResolveInIt()
    {
        var xml = Template(
            ns: V2,
            definitionContent: Attribute("content", ComplexObject("SECTION", "at0001", Attribute("name", Primitive("STRING", "C_STRING", "<pattern>x.*</pattern>")))));

        var template = Fixtures.ParseXml(xml);

        TemplateWalker.Single<CComplexObject>(template, "/content[at0001]").RmTypeName.ShouldBe("SECTION");
        TemplateWalker.Single<CPrimitiveObject>(template, "/content[at0001]/name").Item.ShouldBeOfType<CString>().Pattern.ShouldBe("x.*");
    }

    [Fact]
    public void GivenPrefixedElementsAndPrefixedXsiType_WhenParsing_ThenTypesResolveThroughTheirNamespace()
    {
        var xml = Template(
            rootPrefix: "o",
            definitionContent:
                "<o:attributes xsi:type=\"o:C_SINGLE_ATTRIBUTE\"><o:rm_attribute_name>context</o:rm_attribute_name>" +
                Existence("0", "1").Replace("<", "<o:", StringComparison.Ordinal).Replace("<o:/", "</o:", StringComparison.Ordinal) +
                "</o:attributes>");

        var template = Fixtures.ParseXml(xml);

        template.Definition.Children.ShouldHaveSingleItem().RmAttributeName.ShouldBe("context");
    }

    [Fact]
    public void GivenUnknownElement_WhenParsing_ThenItIsRejectedAtItsPosition()
    {
        var xml = Template(definitionContent: "\n<surprise />");

        var error = Fixtures.ParseXmlFails(xml);

        error.Reason.ShouldContain("unexpected element 'surprise'");
        error.LineNumber.ShouldBeGreaterThan(5);
    }

    [Fact]
    public void GivenDuplicateNodeId_WhenParsing_ThenTheDuplicateIsRejected()
    {
        var error = Fixtures.ParseXmlFails(Template(definitionContent: "<node_id>at0001</node_id>"));

        error.Reason.ShouldContain("duplicate element 'node_id'");
    }

    [Fact]
    public void GivenUnsupportedDomainType_WhenParsing_ThenItIsRejectedByName()
    {
        var xml = Template(definitionContent: Attribute(
            "value",
            $"<children xsi:type=\"C_DV_SCALE\"><rm_type_name>DV_SCALE</rm_type_name>{Occurrences("1", "1")}<node_id /></children>"));

        var error = Fixtures.ParseXmlFails(xml);

        error.Reason.ShouldContain("C_DV_SCALE");
    }

    [Fact]
    public void GivenTimeConstraint_WhenParsing_ThenPatternTimezoneRangeAndAssumedValueAreRead()
    {
        var item =
            "<pattern>HH:MM:??</pattern><timezone_validity>prohibited</timezone_validity>" +
            "<range><lower_included>true</lower_included><upper_included>false</upper_included>" +
            "<lower_unbounded>false</lower_unbounded><upper_unbounded>false</upper_unbounded>" +
            "<lower>08:00:00</lower><upper>17:30:00</upper></range><assumed_value>09:00:00</assumed_value>";
        var xml = Template(definitionContent: Attribute("time", Primitive("TIME", "C_TIME", item)));

        var time = Fixtures.ParseXml(xml).FindByPath("/time").ShouldHaveSingleItem().ShouldBeOfType<CPrimitiveObject>();

        time.Item.ShouldBe(new CTime("HH:MM:??", TimezoneValidity.Prohibited, new Iso8601Interval("08:00:00", true, "17:30:00", false), "09:00:00"));
    }

    [Fact]
    public void GivenInvalidIsoTime_WhenParsing_ThenItIsRejected()
    {
        var xml = Template(definitionContent: Attribute("time", Primitive("TIME", "C_TIME", "<assumed_value>9 o'clock</assumed_value>")));

        Fixtures.ParseXmlFails(xml).Reason.ShouldContain("9 o'clock");
    }

    [Fact]
    public void GivenInternalReference_WhenParsing_ThenTheTargetPathIsKeptAndNotFollowed()
    {
        var reference =
            $"<children xsi:type=\"ARCHETYPE_INTERNAL_REF\"><rm_type_name>ITEM_TREE</rm_type_name>{Occurrences("0", "1")}" +
            "<node_id /><target_path>/data[at0001]</target_path></children>";
        var template = Fixtures.ParseXml(Template(definitionContent: Attribute("protocol", reference)));

        var node = template.FindByPath("/protocol").ShouldHaveSingleItem().ShouldBeOfType<ArchetypeInternalRef>();

        node.TargetPath.ShouldBe("/data[at0001]");
        node.NodeId.ShouldBeNull();
        template.FindByPath("/protocol/items").ShouldBeEmpty();
    }

    [Fact]
    public void GivenConstraintReference_WhenParsing_ThenTheReferenceIsKept()
    {
        var reference =
            $"<children xsi:type=\"CONSTRAINT_REF\"><rm_type_name>CODE_PHRASE</rm_type_name>{Occurrences("1", "1")}" +
            "<node_id /><reference>ac0001</reference></children>";

        var node = Fixtures.ParseXml(Template(definitionContent: Attribute("code", reference)))
            .FindByPath("/code").ShouldHaveSingleItem().ShouldBeOfType<ConstraintRef>();

        node.Reference.ShouldBe("ac0001");
    }

    [Fact]
    public void GivenMultipleAttribute_WhenParsing_ThenCardinalityAndLegacyMatchNegatedAreRead()
    {
        var attribute =
            "<attributes xsi:type=\"C_MULTIPLE_ATTRIBUTE\"><match_negated>false</match_negated>" +
            $"<rm_attribute_name>content</rm_attribute_name>{Existence("0", "1")}" +
            "<cardinality><is_ordered>true</is_ordered><is_unique>false</is_unique><interval>" +
            "<lower_included>true</lower_included><lower_unbounded>false</lower_unbounded>" +
            "<upper_unbounded>true</upper_unbounded><lower>0</lower></interval></cardinality></attributes>";

        var content = Fixtures.ParseXml(Template(definitionContent: attribute)).Definition.Children.ShouldHaveSingleItem();

        content.MatchNegated.ShouldBe(false);
        content.IsMultiple.ShouldBeTrue();
        content.Cardinality.ShouldBe(new Cardinality(true, false, new Interval<int>(0, true, null, false)));
    }

    [Theory]
    [InlineData("<lower_unbounded>false</lower_unbounded><upper_unbounded>false</upper_unbounded><upper>1</upper>", "lower")]
    [InlineData("<lower_unbounded>true</lower_unbounded><upper_unbounded>false</upper_unbounded><lower>0</lower><upper>1</upper>", "lower")]
    [InlineData("<lower_unbounded>false</lower_unbounded><upper_unbounded>false</upper_unbounded><lower>zero</lower><upper>1</upper>", "zero")]
    public void GivenInconsistentInterval_WhenParsing_ThenItIsRejected(string interval, string fragment)
    {
        var xml = Template(definitionContent: $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>x</rm_attribute_name><existence>{interval}</existence></attributes>");

        Fixtures.ParseXmlFails(xml).Reason.ShouldContain(fragment);
    }

    [Theory]
    [InlineData("lower", true, false)]
    [InlineData("upper", true, false)]
    [InlineData("lower", false, false)]
    [InlineData("upper", false, false)]
    [InlineData("lower", true, true)]
    [InlineData("upper", true, true)]
    public void GivenIntervalIncludedFlagThatIsNotAnXmlBoolean_WhenParsing_ThenItIsRejectedAtTheFlagEvenWhenThatSideIsUnbounded(
        string side, bool unbounded, bool isoRange)
    {
        var (bound, other) = isoRange ? ("2020-01-01", "2030-01-01") : ("0", "1");
        var otherSide = side == "lower" ? "upper" : "lower";
        var interval =
            $"\n<{side}_included>yes</{side}_included><{otherSide}_included>true</{otherSide}_included>" +
            $"<{side}_unbounded>{(unbounded ? "true" : "false")}</{side}_unbounded><{otherSide}_unbounded>false</{otherSide}_unbounded>" +
            (unbounded ? string.Empty : $"<{side}>{bound}</{side}>") + $"<{otherSide}>{other}</{otherSide}>";
        var xml = Template(definitionContent: isoRange
            ? Attribute("date", Primitive("DATE", "C_DATE", $"<range>{interval}</range>"))
            : $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>x</rm_attribute_name><existence>{interval}</existence></attributes>");

        var error = Fixtures.ParseXmlFails(xml);

        error.Reason.ShouldContain($"invalid boolean value 'yes' in '{side}_included'");
        (error.LineNumber, error.LinePosition).ShouldBe(ElementPosition(xml, xml.IndexOf($"<{side}_included>yes", StringComparison.Ordinal)));
    }

    [Fact]
    public void GivenComponentOntology_WhenReadingATermInAnotherLanguage_ThenTheOntologyForThatArchetypeIsUsed()
    {
        var ontology = $"""
            <component_ontologies archetype_id="{RootArchetypeId}">
              <term_definitions language="de"><items code="at0000"><items id="text">Synthetisch</items></items></term_definitions>
            </component_ontologies>
            <component_ontologies archetype_id="openEHR-EHR-CLUSTER.other.v1">
              <term_definitions language="de"><items code="at0000"><items id="text">Andere</items></items></term_definitions>
            </component_ontologies>
            """;
        var terms = "<term_definitions code=\"at0000\"><items id=\"text\">Synthetic</items><items id=\"description\">d</items></term_definitions>";

        var template = Fixtures.ParseXml(Template(afterDefinition: ontology, termDefinitions: terms));

        template.TermText(template.Definition, "at0000", "en").ShouldBe("Synthetic");
        template.TermText(template.Definition, "at0000", "de").ShouldBe("Synthetisch");
        template.TermText(template.Definition, "at0000", "fr").ShouldBeNull();
        template.Definition.TermDefinitions["at0000"].Items["description"].ShouldBe("d");
        template.ComponentOntologies.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData("termDefinitions", "duplicate term definition 'at0000'")]
    [InlineData("ontology", "duplicate term definitions for language 'de'")]
    [InlineData("timezone", "invalid timezone validity 'sometimes'")]
    public void GivenAmbiguousOrUnknownValue_WhenParsing_ThenItIsRejectedRatherThanOverwritten(string scenario, string fragment)
    {
        const string Term = "<term_definitions code=\"at0000\"><items id=\"text\">T</items></term_definitions>";
        const string German = "<term_definitions language=\"de\"><items code=\"at0000\"><items id=\"text\">T</items></items></term_definitions>";
        var xml = scenario switch
        {
            "termDefinitions" => Template(termDefinitions: Term + Term),
            "ontology" => Template(afterDefinition: $"<component_ontologies archetype_id=\"{RootArchetypeId}\">{German}{German}</component_ontologies>"),
            _ => Template(definitionContent: Attribute("time", Primitive("TIME", "C_TIME", "<timezone_validity>sometimes</timezone_validity>"))),
        };

        Fixtures.ParseXmlFails(xml).Reason.ShouldContain(fragment);
    }

    [Fact]
    public void GivenNullArguments_WhenReadingTerms_ThenArgumentNullExceptionIsThrown()
    {
        var template = Fixtures.ParseXml(Template());

        Should.Throw<ArgumentNullException>(() => template.TermText(null!, "at0000", "en"));
        Should.Throw<ArgumentNullException>(() => template.TermText(template.Definition, null!, "en"));
        Should.Throw<ArgumentNullException>(() => template.TermText(template.Definition, "at0000", null!));
    }

    [Fact]
    public void GivenArchetypeRootWithChildrenOutsideAnAttribute_WhenParsing_ThenEachDroppedChildIsAWarning()
    {
        var template = Fixtures.ParseXml(Template(definitionContent: StrayElement("at0009") + StrayElement("at0010")));

        template.Definition.Children.ShouldBeEmpty();
        template.Issues.Select(i => i.NodeId).ShouldBe(["at0009", "at0010"]);
        template.Issues.ShouldAllBe(i => i.Severity == OperationalTemplateIssueSeverity.Warning && i.Message.Contains("at0000"));
        template.Issues[0].LinePosition.ShouldBeLessThan(template.Issues[1].LinePosition);
    }

    [Fact]
    public void GivenItemSingleWithItsOneElementOutsideAnAttribute_WhenParsing_ThenItIsTheMandatoryItemWithoutAWarning()
    {
        var template = Fixtures.ParseXml(Template(definitionContent: Attribute("content", ComplexObject("ITEM_SINGLE", "at0001", StrayElement("at0009")))));

        template.Issues.ShouldBeEmpty();
        var item = template.FindByPath("/content[at0001]").ShouldHaveSingleItem().Children.ShouldHaveSingleItem();
        item.RmAttributeName.ShouldBe("item");
        item.Existence.ShouldBe(new Interval<int>(1, true, 1, true));
        item.IsMultiple.ShouldBeFalse();
        item.Children.ShouldHaveSingleItem().NodeId.ShouldBe("at0009");
    }

    // Anything but the lone ELEMENT of an ITEM_SINGLE without attributes could constrain more than one thing.
    [Theory]
    [InlineData("two elements", "at0009", "at0010")]
    [InlineData("beside an item attribute", "at0009")]
    [InlineData("beside another attribute", "at0009")]
    [InlineData("not an element", "at0009")]
    [InlineData("in an item tree", "at0009")]
    public void GivenAChildOutsideAnAttributeThatIsNotCertainlyAnItem_WhenParsing_ThenItIsStillDroppedWithAWarning(string shape, params string[] dropped)
    {
        var owner = shape switch
        {
            "two elements" => ComplexObject("ITEM_SINGLE", "at0001", StrayElement("at0009") + StrayElement("at0010")),
            "beside an item attribute" => ComplexObject("ITEM_SINGLE", "at0001", StrayElement("at0009") + Attribute("item", ComplexObject("ELEMENT", "at0002"))),
            "beside another attribute" => ComplexObject("ITEM_SINGLE", "at0001", StrayElement("at0009") + Attribute("name", ComplexObject("DV_TEXT", ""))),
            "not an element" => ComplexObject("ITEM_SINGLE", "at0001", ComplexObject("CLUSTER", "at0009")),
            _ => ComplexObject("ITEM_TREE", "at0001", StrayElement("at0009")),
        };

        var template = Fixtures.ParseXml(Template(definitionContent: Attribute("content", owner)));

        template.Issues.Select(i => (i.Code, i.NodeId)).ShouldBe(dropped.Select(id => ("unaddressable-children", (string?)id)));
        template.FindByPath("/content[at0001]/item[at0009]").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("<rm_type_name>ELEMENT</rm_type_name><node_id>at0009</node_id>", "missing required element 'occurrences'")]
    [InlineData("<rm_type_name>ELEMENT</rm_type_name><occurrences><lower>x</lower></occurrences><node_id>at0009</node_id>", "missing required element 'lower_unbounded'")]
    [InlineData("<rm_type_name>ELEMENT</rm_type_name><node_id>at0009</node_id><surprise />", "unexpected element 'surprise'")]
    public void GivenMalformedChildrenOutsideAnAttribute_WhenParsing_ThenTheSyntaxErrorIsNotHiddenByDroppingIt(string content, string fragment)
    {
        var xml = Template(definitionContent: $"<children xsi:type=\"C_COMPLEX_OBJECT\">{content}</children>");

        Fixtures.ParseXmlFails(xml).Reason.ShouldContain(fragment);
    }

    [Fact]
    public void GivenTemplateWithoutStrayChildren_WhenParsing_ThenThereAreNoIssues()
    {
        Fixtures.ParseXml(Template()).Issues.ShouldBeEmpty();
    }
}
