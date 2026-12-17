// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization;

/// <summary>One RM attribute written as a child element, in the position the XML layout gives it.</summary>
/// <param name="Attribute">The attribute of the closure whose layout this is.</param>
/// <param name="Xsd">The XSD particle that carries it; null for an attribute the type's XSD sequence lacks (or a type with no complexType).</param>
internal sealed record RmXmlMember(RmAttributeInfo Attribute, RmXmlElement? Xsd)
{
    public string XmlName => Xsd?.XmlName ?? Attribute.Name;

    /// <summary>
    /// The bare RM type an absent <c>xsi:type</c> stands for in this element: the XSD's declared type when the XSD carries the
    /// attribute (null for <c>xs:anyType</c>, which always needs <c>xsi:type</c>), else the generic name of the RM type the logical
    /// <paramref name="slot"/> declares.
    /// </summary>
    public string? DeclaredTypeName(RmAttributeInfo slot) => Xsd is null ? GenericName(slot.RmTypeName) : Xsd.XsdTypeName;

    private static string GenericName(string rmTypeName)
    {
        var argumentsStart = rmTypeName.IndexOf('<', StringComparison.Ordinal);
        return argumentsStart < 0 ? rmTypeName : rmTypeName[..argumentsStart];
    }
}
