// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Serialization;

/// <summary>One element particle of an RM type's ITS-XML complexType, in XSD sequence order.</summary>
/// <param name="RmName">
/// The RM attribute the element carries; null for an element the XSD declares but the RM 1.1.0 class lacks
/// (<c>DV_PARSABLE.size</c>, <c>VERSIONED_OBJECT.versions</c>), which is never written.
/// </param>
/// <param name="XmlName">The element's local name; the RM attribute name except for the few XSD renames (<c>includes_data</c>).</param>
/// <param name="XsdTypeName">
/// The element's openEHR complexType (<c>DV_TEXT</c>, <c>DV_ORDERED</c>, <c>ITEM_STRUCTURE</c>); null for simple types and for
/// <c>xs:anyType</c> (<c>ORIGINAL_VERSION.data</c>). For an RM object it is the type an absent <c>xsi:type</c> stands for.
/// </param>
internal sealed record RmXmlElement(string? RmName, string XmlName, string? XsdTypeName);
