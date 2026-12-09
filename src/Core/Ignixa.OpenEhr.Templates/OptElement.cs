// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml;
using System.Xml.Linq;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// The child elements of one OPT element, checked against the names its type allows. Construction
/// rejects, in document order, non-whitespace text, elements the type does not declare, and a repeat
/// of a single-valued element; element order is not enforced. Missing required elements are reported
/// when asked for, at the parent.
/// </summary>
internal sealed class OptElement
{
    private readonly Dictionary<string, List<XElement>> _children = new(StringComparer.Ordinal);

    public OptElement(XElement element, OptShape shape)
    {
        Element = element;
        foreach (var node in element.Nodes())
        {
            switch (node)
            {
                case XText text when !string.IsNullOrWhiteSpace(text.Value):
                    throw Error(text, $"unexpected text in element '{Name(element)}'");
                case XElement child:
                    var name = child.Name.LocalName;
                    if (child.Name.Namespace != element.Name.Namespace || !shape.TryGet(name, out var many))
                    {
                        throw Error(child, $"unexpected element '{child.Name.LocalName}' in '{Name(element)}'");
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

    public XElement Element { get; }

    public static OperationalTemplateParseException Error(XObject at, DiagnosticText reason, Exception? inner = null) =>
        ParserDiagnostics.Error(at, reason, inner);

    public static string Name(XElement element) => element.Name.LocalName;

    /// <summary>Returns the text content of a leaf element, rejecting nested elements.</summary>
    public static string Text(XElement element)
    {
        if (element.Elements().FirstOrDefault() is { } nested)
        {
            throw Error(nested, $"unexpected element '{nested.Name.LocalName}' in '{Name(element)}'");
        }

        return element.Value;
    }

    public static int ToInt32(XElement element) =>
        Convert(element, "integer", static s => XmlConvert.ToInt32(s));

    // Every real the parser models is a constraint value (a C_REAL item or a quantity magnitude): an infinite
    // bound duplicates '*_unbounded' and NaN is unordered, so non-finite values, including the infinity that
    // an out-of-range literal such as 1e400 rounds to, are rejected.
    public static double ToDouble(XElement element)
    {
        var text = Text(element);
        var value = Convert(element, "real", static s => XmlConvert.ToDouble(s), text);
        return double.IsFinite(value)
            ? value
            : throw Error(element, $"non-finite real value '{text}' in '{Name(element)}'");
    }

    public static bool ToBoolean(XElement element) =>
        Convert(element, "boolean", static s => XmlConvert.ToBoolean(s));

    public XElement Required(string name) =>
        Optional(name) ?? throw Error(Element, $"missing required element '{name}' in '{Name(Element)}'");

    public XElement? Optional(string name) =>
        _children.TryGetValue(name, out var list) ? list[0] : null;

    public IReadOnlyList<XElement> Many(string name) =>
        _children.TryGetValue(name, out var list) ? list : [];

    public string RequiredText(string name) => Text(Required(name));

    public string? OptionalText(string name) => Optional(name) is { } child ? Text(child) : null;

    public static string RequiredAttribute(XElement element, string name) =>
        element.Attribute(name)?.Value
        ?? throw Error(element, $"missing required attribute '{name}' in '{Name(element)}'");

    public string RequiredAttribute(string name) => RequiredAttribute(Element, name);

    private static T Convert<T>(XElement element, string kind, Func<string, T> convert, string? text = null)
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
