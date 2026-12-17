// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml.Schema;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// Guards the hand-written XML layout table (<c>RmXmlLayout</c>) against the vendored ITS-XML schemas: for every
/// registered RM type with an XSD complexType, the table lists the XSD's flattened element particles (base type
/// first) with the same names, order and complex type names, so any drift in either fails here.
/// </summary>
public class RmXmlLayoutGuardTests
{
    private const string ArchetypeNodeId = "archetype_node_id";

    public static TheoryData<string> TypesWithAComplexType =>
        [.. RegisteredBareNames().Intersect(ItsXmlSchemas.ComplexTypeNames()).Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(TypesWithAComplexType))]
    public void GivenAnRmTypeWithAnXsdComplexType_WhenItsLayoutIsCompared_ThenItListsTheXsdElementsInOrder(string rmTypeName)
    {
        var expected = FlattenedParticles(ComplexType(rmTypeName));

        var actual = RmXmlLayout.XsdSequences.GetValueOrDefault(rmTypeName)?.Select(e => $"{e.XmlName}:{e.XsdTypeName}");

        actual.ShouldNotBeNull($"{rmTypeName} has an XSD complexType but no layout entry");
        actual.ShouldBe(expected);
    }

    [Fact]
    public void GivenTheLayoutTable_WhenItsTypesAreListed_ThenEachIsARegisteredRmTypeWithAnXsdComplexType()
    {
        var withComplexType = RegisteredBareNames().Intersect(ItsXmlSchemas.ComplexTypeNames());

        RmXmlLayout.XsdSequences.Keys.Except(withComplexType).ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(TypesWithAComplexType))]
    public void GivenAnRmTypeWithAnXsdComplexType_WhenItsXmlAttributesAreListed_ThenOnlyLocatablesHaveArchetypeNodeId(string rmTypeName)
    {
        var expected = RmTypeRegistry.Get(rmTypeName).Conforms("LOCATABLE") ? new[] { ArchetypeNodeId } : [];

        var attributes = ComplexType(rmTypeName).AttributeUses.Values.Cast<XmlSchemaAttribute>().Select(a => a.QualifiedName.ToString());

        attributes.ShouldBe(expected);
    }

    [Fact]
    public void GivenEveryRegisteredRmType_WhenItsXmlLayoutIsResolved_ThenEveryRmAttributeIsWrittenExactlyOnce()
    {
        foreach (var type in RmTypeRegistry.All.Where(t => !t.IsEnumeration))
        {
            var layout = RmXmlObjectLayout.For(type);

            var written = layout.Members.Select(m => m.Attribute.Name)
                .Concat(layout.ArchetypeNodeId is null ? [] : [layout.ArchetypeNodeId.Name]);
            written.Order(StringComparer.Ordinal).ShouldBe(type.Attributes.Select(a => a.Name).Order(StringComparer.Ordinal), type.RmName);
            (layout.ArchetypeNodeId is not null).ShouldBe(type.Conforms("LOCATABLE"), type.RmName);
        }
    }

    private static IEnumerable<string> RegisteredBareNames() =>
        RmTypeRegistry.All.Where(t => !t.IsEnumeration).Select(t => t.RmGenericName).Distinct();

    private static XmlSchemaComplexType ComplexType(string name) =>
        (XmlSchemaComplexType)ItsXmlSchemas.Set.GlobalTypes[new System.Xml.XmlQualifiedName(name, ItsXmlSchemas.Namespace)]!;

    /// <summary>The compiled content model, which already places the base type's particles first, flattened to <c>name:type</c>.</summary>
    private static List<string> FlattenedParticles(XmlSchemaComplexType type)
    {
        var elements = new List<string>();
        Flatten(type.ContentTypeParticle, elements);
        return elements;
    }

    private static void Flatten(XmlSchemaParticle particle, List<string> elements)
    {
        switch (particle)
        {
            case XmlSchemaElement element:
                elements.Add($"{element.QualifiedName.Name}:{ComplexTypeName(element.ElementSchemaType)}");
                break;
            case XmlSchemaGroupBase group:
                foreach (var item in group.Items.Cast<XmlSchemaParticle>())
                {
                    Flatten(item, elements);
                }

                break;
        }
    }

    /// <summary>An openEHR complex type's name; null for simple types and <c>xs:anyType</c>, as the table records them.</summary>
    private static string? ComplexTypeName(XmlSchemaType? type) =>
        type is XmlSchemaComplexType { QualifiedName.Namespace: ItsXmlSchemas.Namespace } complex ? complex.QualifiedName.Name : null;
}
