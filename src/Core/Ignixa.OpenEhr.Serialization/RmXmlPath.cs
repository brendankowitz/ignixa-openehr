// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// An immutable location in a canonical XML document, linked to its parent so descending costs one small allocation
/// and the XPath-like text (<c>/composition/content[0]/data</c>, <c>/composition/@archetype_node_id</c>) is built only
/// when an error is reported. Segments are element names from the XML layout and 0-based indices, never values or keys.
/// </summary>
internal sealed class RmXmlPath
{
    private readonly RmXmlPath? _parent;
    private readonly string _name;
    private readonly int _index;
    private readonly bool _isAttribute;

    private RmXmlPath(RmXmlPath? parent, string name, int index, bool isAttribute)
    {
        _parent = parent;
        _name = name;
        _index = index;
        _isAttribute = isAttribute;
    }

    /// <summary>The document itself, for errors that precede or lie outside the RM tree (malformed text, budgets): <c>/</c>.</summary>
    public static RmXmlPath Document { get; } = new(null, string.Empty, -1, false);

    /// <summary>The root element: <c>/composition</c>.</summary>
    public static RmXmlPath Root(string elementName) => new(null, elementName, -1, false);

    /// <summary>A single child element: <c>/name</c>.</summary>
    public RmXmlPath Element(string name) => new(this, name, -1, false);

    /// <summary>One of a repeated child element (a container item or <c>Hash</c> entry): <c>/content[0]</c>.</summary>
    public RmXmlPath Element(string name, int index) => new(this, name, index, false);

    /// <summary>An XML attribute of this element: <c>/@archetype_node_id</c>.</summary>
    public RmXmlPath Attribute(string name) => new(this, name, -1, true);

    public override string ToString()
    {
        var segments = new Stack<RmXmlPath>();
        for (var node = this; node is not null; node = node._parent)
        {
            segments.Push(node);
        }

        var text = new StringBuilder();
        foreach (var segment in segments)
        {
            text.Append('/');
            if (segment._isAttribute)
            {
                text.Append('@');
            }

            text.Append(segment._name);
            if (segment._index >= 0)
            {
                text.Append('[').Append(segment._index.ToString(CultureInfo.InvariantCulture)).Append(']');
            }
        }

        return text.ToString();
    }
}
