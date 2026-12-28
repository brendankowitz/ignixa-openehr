// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Text;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// An element of the parse tree <see cref="TemplateXmlBuilder"/> builds: its expanded name, its attributes and its child
/// nodes in document order. There are no parent links, so an element answers for itself only. The element is immutable
/// once built, apart from its <see cref="Scope"/>, which is set once.
/// </summary>
internal sealed class TemplateXmlElement : TemplateXmlNode
{
    private ParseScope? _scope;

    public TemplateXmlElement(
        string namespaceUri,
        string localName,
        ImmutableArray<TemplateXmlAttribute> attributes,
        ImmutableArray<TemplateXmlNode> children,
        bool isEmpty,
        int line,
        int position)
        : base(line, position)
    {
        NamespaceUri = namespaceUri;
        LocalName = localName;
        Attributes = attributes;
        Children = children;
        IsEmpty = isEmpty;
    }

    /// <summary>The namespace the element's name is in; empty for none.</summary>
    public string NamespaceUri { get; }

    public string LocalName { get; }

    /// <summary>The attributes in document order, the element's own namespace declarations included.</summary>
    public ImmutableArray<TemplateXmlAttribute> Attributes { get; }

    /// <summary>The child nodes in document order.</summary>
    public ImmutableArray<TemplateXmlNode> Children { get; }

    /// <summary>
    /// Whether the element was written as an empty-element tag (<c>&lt;a/&gt;</c>), as opposed to a start and an end tag
    /// with nothing between (<c>&lt;a&gt;&lt;/a&gt;</c>); the two are written back as they were read.
    /// </summary>
    public bool IsEmpty { get; }

    /// <summary>
    /// The parse state <see cref="ParseScope.Build"/> attached to the element, set once for the parse. It takes the place of
    /// parent links: the namespace declarations in scope and the parse's diagnostic budget are read from it.
    /// </summary>
    /// <exception cref="InvalidOperationException">Read before, or set after, the element was indexed.</exception>
    public ParseScope Scope
    {
        get => _scope ?? throw new InvalidOperationException("The element has not been indexed.");
        set => _scope = _scope is null ? value : throw new InvalidOperationException("The element is already indexed.");
    }

    /// <summary>
    /// The text of the element as LINQ to XML's <c>XElement.Value</c> gives it: every text and CDATA node below it
    /// concatenated in document order, comments and processing instructions left out.
    /// </summary>
    public string Value
    {
        get
        {
            if (Children is [TemplateXmlText only])
            {
                return only.Value;
            }

            var text = new StringBuilder();
            AppendText(this, text);
            return text.ToString();
        }
    }

    /// <summary>The child elements in document order.</summary>
    public IEnumerable<TemplateXmlElement> Elements()
    {
        foreach (var child in Children)
        {
            if (child is TemplateXmlElement element)
            {
                yield return element;
            }
        }
    }

    /// <summary>The first attribute with this namespace (empty for none) and local name, or <see langword="null"/>.</summary>
    public TemplateXmlAttribute? FindAttribute(string namespaceUri, string localName)
    {
        foreach (var attribute in Attributes)
        {
            if (attribute.Is(namespaceUri, localName))
            {
                return attribute;
            }
        }

        return null;
    }

    private static void AppendText(TemplateXmlElement element, StringBuilder text)
    {
        foreach (var child in element.Children)
        {
            switch (child)
            {
                case TemplateXmlText node:
                    text.Append(node.Value);
                    break;
                case TemplateXmlElement nested:
                    AppendText(nested, text);
                    break;
            }
        }
    }
}
