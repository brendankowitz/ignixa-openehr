// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml.Linq;
using static Ignixa.OpenEhr.Templates.Tests.SyntheticOpt;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// The namespace semantics of the parser as callers observe them: how a prefixed <c>xsi:type</c> resolves
/// and which declarations a retained default value carries. They pin behaviour across the change from an
/// ancestor walk per lookup to one namespace index per element.
/// </summary>
public class ParserNamespaceScopeTests
{
    private const string Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    private const int DeclarationLimit = 128;

    [Fact]
    public void GivenNestedDeclarations_WhenRetainingADefault_ThenInheritedOnesFollowItsOwnNearestFirstInAttributeOrder()
    {
        var xml = Template(afterDefinition:
            "<constraints xmlns:a=\"urn:a\" xmlns:b=\"urn:b\">" +
            "<attributes xmlns:c=\"urn:c\"><rm_attribute_name>value</rm_attribute_name>" +
            "<children xmlns:a=\"urn:a2\" xmlns:e=\"urn:e\">" +
            "<default_value xsi:type=\"DV_TEXT\" xmlns:b=\"urn:b2\"><value>x</value></default_value></children>" +
            "<differential_path>/a</differential_path></attributes></constraints>");

        var value = Fixtures.ParseXml(xml).DefaultValues.ShouldHaveSingleItem();

        XElement.Parse(value.Xml).Attributes().Where(a => a.IsNamespaceDeclaration)
            .Select(a => (a.Name.LocalName, a.Value))
            .ShouldBe([("b", "urn:b2"), ("a", "urn:a2"), ("e", "urn:e"), ("c", "urn:c"), ("xmlns", V1), ("xsi", Xsi)]);
    }

    [Fact]
    public void GivenPrefixDeclaredInASiblingSubtree_WhenResolvingXsiType_ThenItIsUndeclaredOutsideThatSubtree()
    {
        var declared = DefaultChildren("xmlns:oe=\"" + V1 + "\"", "oe:DV_TEXT");
        var undeclared = DefaultChildren(string.Empty, "oe:DV_TEXT");
        var xml = Template(afterDefinition: $"<constraints>{Attributes(declared)}{Attributes(undeclared)}</constraints>");

        var error = Fixtures.ParseXmlFails(xml);

        error.Reason.ShouldContain("xsi:type 'oe:DV_TEXT'");
        error.Reason.ShouldContain("is not an openEHR type");
        (error.LineNumber, error.LinePosition).ShouldBe(ElementPosition(xml, NthIndexOf(xml, "<default_value", 2)));
    }

    [Fact]
    public void GivenPrefixRedeclaredInASubtree_WhenResolvingXsiType_ThenOnlyThatSubtreeSeesTheNewNamespace()
    {
        var outer = DefaultChildren(string.Empty, "oe:DV_TEXT");
        var shadowing = DefaultChildren("xmlns:oe=\"urn:other\"", "oe:DV_TEXT");
        var declaration = "xmlns:oe=\"" + V1 + "\"";

        var passing = Template(afterDefinition: $"<constraints {declaration}>{Attributes(outer)}{Attributes(outer)}</constraints>");
        var failing = Template(afterDefinition: $"<constraints {declaration}>{Attributes(outer)}{Attributes(shadowing)}{Attributes(outer)}</constraints>");

        Fixtures.ParseXml(passing).DefaultValues.Count.ShouldBe(2);
        var error = Fixtures.ParseXmlFails(failing);
        error.Reason.ShouldContain("is not an openEHR type");
        (error.LineNumber, error.LinePosition).ShouldBe(ElementPosition(failing, NthIndexOf(failing, "<default_value", 2)));
    }

    [Fact]
    public void GivenAncestorsAtTheNamespaceLimit_WhenRetainingADefault_ThenSharedAndShadowedPrefixesCountOnce()
    {
        // 2 root + 63 + 63 = 128 in scope; the 20 redeclarations on the inner element shadow, not add.
        var outer = Declarations("n", 63);
        var inner = Declarations("m", 63) + Declarations("n", 20);
        var xml = ConstraintsXml(outer, inner);

        Fixtures.ParseXml(xml).DefaultValues.ShouldHaveSingleItem();
    }

    [Fact]
    public void GivenAncestorsOneOverTheNamespaceLimit_WhenRetainingADefault_ThenItFailsAtTheDefaultValue()
    {
        var xml = ConstraintsXml(Declarations("n", 63), Declarations("m", 64));

        var error = Fixtures.ParseXmlFails(xml);

        error.Reason.ShouldBe("A template default value exceeds the in-scope namespace limit.");
        (error.LineNumber, error.LinePosition).ShouldBe(ElementPosition(xml, xml.IndexOf("<default_value", StringComparison.Ordinal)));
    }

    [Fact]
    public void GivenOneAncestorWithTooManyDeclarationsAllShadowed_WhenRetainingADefault_ThenItStillFails()
    {
        // Both elements declare the same 129 prefixes, so the inner one shadows the outer and the distinct count
        // stays 129 (plus the root's), and the inner element alone is over the limit.
        var xml = ConstraintsXml(Declarations("n", 129), Declarations("n", 129));

        Fixtures.ParseXmlFails(xml).Reason.ShouldBe("A template default value exceeds the in-scope namespace limit.");
    }

    [Fact]
    public void GivenAnOverLimitElementOutsideTheDefaultsAncestors_WhenRetainingADefault_ThenItDoesNotCount()
    {
        var sibling = $"<description{Declarations("n", DeclarationLimit + 1)} />";
        var attribute = Attributes(DefaultChildren(string.Empty, "DV_TEXT"));
        var xml = Template(afterDefinition: $"{sibling}<constraints{Declarations("m", 20)}>{attribute}</constraints>");

        Fixtures.ParseXml(xml).DefaultValues.ShouldHaveSingleItem();
    }

    [Fact]
    public void GivenOverLimitAncestorAndAMalformedXsiTypeFirst_WhenParsing_ThenTheMalformedTypeIsReported()
    {
        var attribute = Attributes(DefaultChildren(string.Empty, ":DV_TEXT"));
        var xml = Template(afterDefinition: $"<constraints{Declarations("n", DeclarationLimit + 1)}>{attribute}</constraints>");

        Fixtures.ParseXmlFails(xml).Reason.ShouldContain("malformed xsi:type ':DV_TEXT'");
    }

    private static string Declarations(string prefix, int count) =>
        string.Concat(Enumerable.Range(0, count).Select(i => $" xmlns:{prefix}{i}=\"urn:test:{prefix}{i}\""));

    private static string ConstraintsXml(string outerDeclarations, string innerDeclarations) =>
        Template(afterDefinition:
            $"<constraints{outerDeclarations}>{Attributes(DefaultChildren(innerDeclarations, "DV_TEXT"))}</constraints>");

    private static string Attributes(string children) =>
        $"<attributes><rm_attribute_name>value</rm_attribute_name>{children}<differential_path>/a</differential_path></attributes>";

    private static string DefaultChildren(string childrenDeclarations, string type) =>
        $"<children {childrenDeclarations}><default_value xsi:type=\"{type}\"><value>x</value></default_value></children>";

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
