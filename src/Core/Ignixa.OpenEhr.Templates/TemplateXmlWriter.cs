// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// Writes a <see cref="TemplateXmlElement"/> to an <see cref="XmlWriter"/> making the same writer calls, in the same order
/// and with the same arguments, as LINQ to XML's <c>XElement.WriteTo</c> made for a detached copy of the element, so the
/// output is the same to the byte with any writer settings. The writer does the escaping and the well-formedness checks;
/// this class mirrors only the rest of LINQ to XML's element writer:
/// <list type="bullet">
/// <item>An empty-element tag is ended with <c>WriteEndElement</c> (<c>&lt;a /&gt;</c>); any other element is ended with
/// <c>WriteFullEndElement</c>, after an empty <c>WriteString</c> when it has no child nodes (<c>&lt;a&gt;&lt;/a&gt;</c>).</item>
/// <item>Text is written with <c>WriteString</c>, CDATA with <c>WriteCData</c>, comments and processing instructions with
/// their own calls; attributes, appended ones last, in order with <c>WriteAttributeString</c>.</item>
/// <item>Prefixes are not taken from the source, which LINQ to XML did not keep: the prefix of every element and attribute
/// name is chosen again from the namespace declarations in scope, as its namespace resolver chose it. The most recent
/// declaration of the name's namespace whose prefix no later declaration rebinds wins; an element may take the default
/// namespace that way, an attribute only a non-empty prefix. With none, the <c>xml</c> and <c>xmlns</c> namespaces get their
/// reserved prefixes and any other name gets a <see langword="null"/> prefix, left to the writer.</item>
/// </list>
/// </summary>
internal static class TemplateXmlWriter
{
    /// <summary>
    /// Writes <paramref name="element"/> and its subtree, with <paramref name="appended"/> written after the element's own
    /// attributes as if they were its own (the namespace declarations a self-contained copy inherits).
    /// </summary>
    public static void WriteElement(XmlWriter writer, TemplateXmlElement element, IReadOnlyList<TemplateXmlAttribute> appended)
    {
        var scopes = new NamespaceScopes();
        WriteStartElement(writer, scopes, element, appended);
        if (!WriteContentStart(writer, scopes, element))
        {
            return;
        }

        // Elements whose children are being written, innermost last, each with the index of its next child.
        var open = new Stack<(TemplateXmlElement Element, int Next)>();
        open.Push((element, 0));
        while (open.TryPop(out var current))
        {
            if (current.Next == current.Element.Children.Count)
            {
                writer.WriteFullEndElement();
                scopes.Pop();
                continue;
            }

            open.Push((current.Element, current.Next + 1));
            switch (current.Element.Children[current.Next])
            {
                case TemplateXmlElement child:
                    WriteStartElement(writer, scopes, child, []);
                    if (WriteContentStart(writer, scopes, child))
                    {
                        open.Push((child, 0));
                    }

                    break;
                case TemplateXmlText { IsCData: true } cdata:
                    writer.WriteCData(cdata.Value);
                    break;
                case TemplateXmlText text:
                    writer.WriteString(text.Value);
                    break;
                case TemplateXmlComment comment:
                    writer.WriteComment(comment.Value);
                    break;
                case TemplateXmlProcessingInstruction instruction:
                    writer.WriteProcessingInstruction(instruction.Target, instruction.Data);
                    break;
            }
        }
    }

    // Ends an element that has no child nodes, as LINQ to XML ended an element with no content or with empty text, and
    // returns whether its children remain to be written.
    private static bool WriteContentStart(XmlWriter writer, NamespaceScopes scopes, TemplateXmlElement element)
    {
        if (element.IsEmpty)
        {
            writer.WriteEndElement();
            scopes.Pop();
            return false;
        }

        if (element.Children.Count == 0)
        {
            writer.WriteString(string.Empty);
            writer.WriteFullEndElement();
            scopes.Pop();
            return false;
        }

        return true;
    }

    private static void WriteStartElement(XmlWriter writer, NamespaceScopes scopes, TemplateXmlElement element, IReadOnlyList<TemplateXmlAttribute> appended)
    {
        scopes.Push();
        Declare(scopes, element.Attributes);
        Declare(scopes, appended);
        writer.WriteStartElement(scopes.PrefixOf(element.NamespaceUri, allowDefault: true), element.LocalName, element.NamespaceUri);
        WriteAttributes(writer, scopes, element.Attributes);
        WriteAttributes(writer, scopes, appended);
    }

    private static void Declare(NamespaceScopes scopes, IReadOnlyList<TemplateXmlAttribute> attributes)
    {
        foreach (var attribute in attributes)
        {
            if (attribute.IsNamespaceDeclaration)
            {
                scopes.Add(attribute.NamespaceUri.Length == 0 ? string.Empty : attribute.LocalName, attribute.Value);
            }
        }
    }

    private static void WriteAttributes(XmlWriter writer, NamespaceScopes scopes, IReadOnlyList<TemplateXmlAttribute> attributes)
    {
        foreach (var attribute in attributes)
        {
            var namespaceUri = attribute.NamespaceUri.Length == 0 && attribute.LocalName == "xmlns"
                ? TemplateXmlAttribute.XmlnsNamespace
                : attribute.NamespaceUri;
            writer.WriteAttributeString(scopes.PrefixOf(attribute.NamespaceUri, allowDefault: false), attribute.LocalName, namespaceUri, attribute.Value);
        }
    }

    // The namespace declarations of the elements being written, oldest first, each with the nesting level of its element.
    private sealed class NamespaceScopes
    {
        private readonly List<(string Prefix, string NamespaceUri, int Level)> _declarations = [];
        private int _level;

        public void Push() => _level++;

        public void Pop()
        {
            var keep = _declarations.Count;
            while (keep > 0 && _declarations[keep - 1].Level == _level)
            {
                keep--;
            }

            _declarations.RemoveRange(keep, _declarations.Count - keep);
            _level--;
        }

        public void Add(string prefix, string namespaceUri) => _declarations.Add((prefix, namespaceUri, _level));

        public string? PrefixOf(string namespaceUri, bool allowDefault)
        {
            if (namespaceUri.Length == 0)
            {
                return string.Empty;
            }

            for (var i = _declarations.Count - 1; i >= 0; i--)
            {
                var (prefix, declared, _) = _declarations[i];
                if (declared == namespaceUri && !Rebound(prefix, i) && (allowDefault || prefix.Length > 0))
                {
                    return prefix;
                }
            }

            return namespaceUri switch
            {
                TemplateXmlAttribute.XmlNamespace => "xml",
                TemplateXmlAttribute.XmlnsNamespace => "xmlns",
                _ => null,
            };
        }

        // Whether a declaration after the one at index binds the same prefix.
        private bool Rebound(string prefix, int index)
        {
            for (var later = index + 1; later < _declarations.Count; later++)
            {
                if (_declarations[later].Prefix == prefix)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
