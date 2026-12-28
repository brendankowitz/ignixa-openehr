// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// The child elements of one OPT element, checked against the names its type allows. Construction
/// rejects, in document order, non-whitespace text, elements the type does not declare, and a repeat
/// of a single-valued element; element order is not enforced. Missing required elements are reported
/// when asked for, at the parent.
/// </summary>
internal sealed class OptElement
{
    private readonly Dictionary<string, List<TemplateXmlElement>> _children = new(StringComparer.Ordinal);

    public OptElement(TemplateXmlElement element, OptShape shape)
    {
        Element = element;
        foreach (var node in element.Children)
        {
            switch (node)
            {
                case TemplateXmlText text when !string.IsNullOrWhiteSpace(text.Value):
                    throw ParserDiagnostics.Error(element, text.Line, text.Position, $"unexpected text in element '{Name(element)}'");
                case TemplateXmlElement child:
                    var name = child.LocalName;
                    if (child.NamespaceUri != element.NamespaceUri || !shape.TryGet(name, out var many))
                    {
                        throw Error(child, $"unexpected element '{child.LocalName}' in '{Name(element)}'");
                    }

                    if (!_children.TryGetValue(name, out var list))
                    {
                        _children[name] = list = [];
                    }
                    else if (!many)
                    {
                        throw Error(child, $"duplicate element '{name}' in '{Name(element)}'");
                    }

                    list.Add(child);
                    break;
            }
        }
    }

    public TemplateXmlElement Element { get; }

    public static OperationalTemplateParseException Error(TemplateXmlElement at, DiagnosticText reason, Exception? inner = null) =>
        ParserDiagnostics.Error(at, reason, inner);

    public static string Name(TemplateXmlElement element) => element.LocalName;

    /// <summary>Returns the text content of a leaf element, rejecting nested elements.</summary>
    public static string Text(TemplateXmlElement element)
    {
        if (element.Elements().FirstOrDefault() is { } nested)
        {
            throw Error(nested, $"unexpected element '{nested.LocalName}' in '{Name(element)}'");
        }

        return element.Value;
    }

    public static int ToInt32(TemplateXmlElement element) =>
        Convert(element, "integer", static s => XmlConvert.ToInt32(s));

    // Every real the parser models is a constraint value (a C_REAL item or a quantity magnitude): an infinite
    // bound duplicates '*_unbounded' and NaN is unordered, so non-finite values, including the infinity that
    // an out-of-range literal such as 1e400 rounds to, are rejected.
    public static double ToDouble(TemplateXmlElement element)
    {
        var text = Text(element);
        var value = Convert(element, "real", static s => XmlConvert.ToDouble(s), text);
        return double.IsFinite(value)
            ? value
            : throw Error(element, $"non-finite real value '{text}' in '{Name(element)}'");
    }

    public static bool ToBoolean(TemplateXmlElement element) =>
        Convert(element, "boolean", static s => XmlConvert.ToBoolean(s));

    public TemplateXmlElement Required(string name) =>
        Optional(name) ?? throw Error(Element, $"missing required element '{name}' in '{Name(Element)}'");

    public TemplateXmlElement? Optional(string name) =>
        _children.TryGetValue(name, out var list) ? list[0] : null;

    public IReadOnlyList<TemplateXmlElement> Many(string name) =>
        _children.TryGetValue(name, out var list) ? list : [];

    public string RequiredText(string name) => Text(Required(name));

    public string? OptionalText(string name) => Optional(name) is { } child ? Text(child) : null;

    public static string RequiredAttribute(TemplateXmlElement element, string name) =>
        element.FindAttribute(string.Empty, name)?.Value
        ?? throw Error(element, $"missing required attribute '{name}' in '{Name(element)}'");

    public string RequiredAttribute(string name) => RequiredAttribute(Element, name);

    private static T Convert<T>(TemplateXmlElement element, string kind, Func<string, T> convert, string? text = null)
    {
        text ??= Text(element);
        try
        {
            return convert(text);
        }
        catch (Exception e) when (e is FormatException or OverflowException)
        {
            throw Error(element, $"invalid {kind} value '{text}' in '{Name(element)}'", text.Length <= DiagnosticField.Limit ? e : null);
        }
    }
}
