// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Xml;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// The namespace scope the XML reader resolves <c>xsi:type</c> prefixes with: bindings are scoped and shadowed like XML's,
/// retained only while in scope, and resolving costs one probe with no ancestor visits.
/// </summary>
public class RmXmlNamespaceScopeTests
{
    private const string Namespaces = "xmlns=\"http://schemas.openehr.org/v2\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"";

    [Fact]
    public void GivenSiblingScopes_WhenTheyExit_ThenLiveBindingsReturnToTheEnclosingScopesCount()
    {
        var root = Parse("<a xmlns:p=\"urn:1\"><b xmlns:q=\"urn:2\" xmlns:p=\"urn:3\"/><c xmlns:r=\"urn:4\"/></a>");
        var (b, c) = ((XmlTreeElement)root.Children[0], (XmlTreeElement)root.Children[1]);
        var scope = new RmXmlNamespaceScope();

        scope.Enter(root);
        var inRoot = scope.LiveBindings;
        scope.Enter(b);
        var inB = scope.LiveBindings;
        var shadowed = scope.Lookup("p");
        scope.Exit(b);
        var afterB = scope.LiveBindings;
        var restored = scope.Lookup("p");
        var qAfterB = scope.Lookup("q");
        scope.Enter(c);
        var inC = scope.LiveBindings;
        scope.Exit(c);
        var afterC = scope.LiveBindings;
        scope.Exit(root);

        (inRoot, inB, afterB, inC, afterC, scope.LiveBindings).ShouldBe((1, 2, 1, 2, 1, 0));
        (shadowed, restored, qAfterB).ShouldBe(("urn:3", "urn:1", (string?)null));
    }

    [Fact]
    public void GivenManyDeclarationsInScopeOfManyPrefixedXsiTypes_WhenRead_ThenEachResolutionIsOneProbeAndNoAncestorIsVisited()
    {
        // 50 nested clusters each declare 60 unused prefixes (3,000 in scope at the bottom) above 1,000 elements typed oe:ELEMENT,
        // with oe declared on the root. Each resolution must be one probe, and entering and exiting elements must visit only each
        // element's own attributes, twice: an ancestor walk per resolution would visit about 3,000 attributes per typed element.
        const int TypedElements = 1_000;
        var root = Parse(PrefixedTypesUnderDeclarations(ancestors: 50, declarationsPerAncestor: 60, TypedElements));
        var scope = new RmXmlNamespaceScope();

        var cluster = RmXmlReader.Read(root, RmTypeRegistry.Get("CLUSTER"), scope);

        cluster.ShouldBeOfType<Cluster>();
        scope.Probes.ShouldBe(TypedElements);
        scope.AttributeVisits.ShouldBe(2L * AttributeCount(root));
        scope.LiveBindings.ShouldBe(0);
    }

    /// <summary>The tree the reader reads, built as <c>OpenEhrXml</c> builds it, with the production parser settings.</summary>
    private static XmlTreeElement Parse(string xml)
    {
        using var reader = XmlReader.Create(new StringReader(xml), OpenEhrXml.CreateReaderSettings(OpenEhrXmlReaderOptions.Default));
        return XmlTreeBuilder.Load(reader);
    }

    private static long AttributeCount(XmlTreeElement element) =>
        element.Attributes.Count + element.Children.OfType<XmlTreeElement>().Sum(AttributeCount);

    /// <summary>
    /// A CLUSTER document: <paramref name="ancestors"/> nested clusters, each declaring <paramref name="declarationsPerAncestor"/>
    /// unused prefixes, around <paramref name="typedElements"/> elements typed <c>oe:ELEMENT</c> with <c>oe</c> declared on the root.
    /// </summary>
    private static string PrefixedTypesUnderDeclarations(int ancestors, int declarationsPerAncestor, int typedElements)
    {
        var xml = new StringBuilder($"<cluster {Namespaces} xmlns:oe=\"http://schemas.openehr.org/v2\" archetype_node_id=\"at0\">");
        for (var level = 0; level < ancestors; level++)
        {
            xml.Append("<items xsi:type=\"CLUSTER\" archetype_node_id=\"at1\"");
            for (var i = 0; i < declarationsPerAncestor; i++)
            {
                xml.Append(System.Globalization.CultureInfo.InvariantCulture, $" xmlns:p{i}=\"urn:p{level}.{i}\"");
            }

            xml.Append('>');
        }

        for (var i = 0; i < typedElements; i++)
        {
            xml.Append("<items xsi:type=\"oe:ELEMENT\" archetype_node_id=\"at2\"/>");
        }

        return xml.Append(string.Concat(Enumerable.Repeat("</items>", ancestors))).Append("</cluster>").ToString();
    }
}
