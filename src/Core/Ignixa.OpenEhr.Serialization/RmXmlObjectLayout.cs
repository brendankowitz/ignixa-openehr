// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// How one registered RM closure is laid out in canonical XML: <c>archetype_node_id</c> as an XML attribute (LOCATABLEs
/// only) and every other attribute as a child element, in <see cref="RmXmlLayout"/> order followed by any attribute the
/// XSD sequence lacks, in RM order. No attribute is dropped.
/// </summary>
/// <remarks>
/// Resolved once for every registered type when first used, so a table entry naming an attribute the RM type does not
/// have fails at once (a programmer error in the table), never mid-document. Immutable and shared.
/// </remarks>
internal sealed class RmXmlObjectLayout
{
    private static readonly FrozenDictionary<RmTypeInfo, RmXmlObjectLayout> Layouts = RmTypeRegistry.All
        .Where(type => !type.IsEnumeration)
        .ToFrozenDictionary(type => type, Resolve);

    private readonly FrozenDictionary<string, RmXmlMember> _membersByXmlName;

    private RmXmlObjectLayout(RmAttributeInfo? archetypeNodeId, RmXmlMember[] members)
    {
        ArchetypeNodeId = archetypeNodeId;
        Members = Array.AsReadOnly(members);
        _membersByXmlName = members.ToFrozenDictionary(m => m.XmlName, StringComparer.Ordinal);
    }

    /// <summary><c>LOCATABLE.archetype_node_id</c>, written as an XML attribute; null for every type that is not a LOCATABLE.</summary>
    public RmAttributeInfo? ArchetypeNodeId { get; }

    /// <summary>The attributes written as child elements, in document order.</summary>
    public IReadOnlyList<RmXmlMember> Members { get; }

    /// <summary>The layout of a registered, non-enumeration RM type.</summary>
    public static RmXmlObjectLayout For(RmTypeInfo type) => Layouts[type];

    /// <summary>The member a child element carries, by the element's local name; null for an element the RM type does not have.</summary>
    public RmXmlMember? FindMember(string xmlName) => _membersByXmlName.GetValueOrDefault(xmlName);

    private static RmXmlObjectLayout Resolve(RmTypeInfo type)
    {
        var archetypeNodeId = type.Conforms("LOCATABLE") ? type.FindAttribute(RmXml.ArchetypeNodeIdAttribute) : null;
        var members = new List<RmXmlMember>();
        foreach (var element in RmXmlLayout.XsdSequences.GetValueOrDefault(type.RmGenericName) ?? [])
        {
            if (element.RmName is null)
            {
                continue;
            }

            var attribute = type.FindAttribute(element.RmName)
                ?? throw new InvalidOperationException($"The XML layout of {type.RmGenericName} names '{element.RmName}', which RM type {type.RmName} does not have.");
            if (members.Exists(m => ReferenceEquals(m.Attribute, attribute)))
            {
                throw new InvalidOperationException($"The XML layout of {type.RmGenericName} names '{element.RmName}' twice.");
            }

            members.Add(new RmXmlMember(attribute, element));
        }

        members.AddRange(type.Attributes
            .Where(a => !ReferenceEquals(a, archetypeNodeId) && !members.Exists(m => ReferenceEquals(m.Attribute, a)))
            .Select(a => new RmXmlMember(a, null)));
        return new RmXmlObjectLayout(archetypeNodeId, [.. members]);
    }
}
