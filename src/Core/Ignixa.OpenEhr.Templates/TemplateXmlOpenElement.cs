// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// The start tag of an element <see cref="TemplateXmlBuilder"/> is reading, whose end tag it has not reached, with the
/// child nodes read so far. One instance per nesting level is reused for every element at that level.
/// </summary>
internal sealed class TemplateXmlOpenElement
{
    private string _namespaceUri = string.Empty;
    private string _localName = string.Empty;
    private ImmutableArray<TemplateXmlAttribute> _attributes = [];
    private int _line;
    private int _position;

    public List<TemplateXmlNode> Children { get; } = [];

    public void Start(string namespaceUri, string localName, ImmutableArray<TemplateXmlAttribute> attributes, int line, int position)
    {
        (_namespaceUri, _localName, _attributes, _line, _position) = (namespaceUri, localName, attributes, line, position);
        Children.Clear();
    }

    /// <summary>The completed element, holding the children read since <see cref="Start"/>.</summary>
    public TemplateXmlElement Close()
    {
        // The array is created here and handed over, so the element takes it without a copy.
        var children = ImmutableCollectionsMarshal.AsImmutableArray(Children.ToArray());
        Children.Clear();
        return new TemplateXmlElement(_namespaceUri, _localName, _attributes, children, isEmpty: false, _line, _position);
    }
}
