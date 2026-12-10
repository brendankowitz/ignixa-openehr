// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml.Linq;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// The parse state of one element, attached to every element of the parser's document by a single
/// top-down pass (<see cref="Build"/>): the document's diagnostic budget and shared names, and the namespace
/// declarations in scope. A scope stores only the declarations its own element makes (an ordinal dictionary,
/// or none) and a pointer to the scope of the nearest ancestor that declares any; an element that declares
/// nothing shares that scope's instance. Retained memory is therefore proportional to the elements plus the
/// declarations, never to the declarations inherited, and nothing is copied. Reaching an element's scope, and
/// so the document state, is an O(1) annotation read on the element itself; resolving a prefix probes one
/// dictionary per declaring ancestor, so it is O(declaring depth), not constant. The dictionaries are keyed by
/// the prefix string (ordinal), so a prefix taken from untrusted content such as <c>xsi:type</c> is never
/// interned into LINQ to XML's global name table.
/// </summary>
internal sealed class ParseScope
{
    /// <summary>
    /// The most distinct namespace declarations that may be in scope at a retained default value. Only the scope of a
    /// default value is checked against it (<see cref="DeclarationsNearestFirst"/>); other elements of the document may exceed it.
    /// </summary>
    public const int MaxDeclarations = 128;

    /// <summary>The deepest XML element nesting a document may have; the root element is at depth 1.</summary>
    public const int MaxElementDepth = 512;

    // The key of the default namespace declaration (xmlns="..."). It cannot collide with a prefix, because
    // a declared prefix is a non-empty NCName.
    private const string DefaultKey = "";

    // Null for the scope above the root and for none other.
    private readonly Dictionary<string, Declaration>? _own;
    private readonly ParseScope? _parent;

    private ParseScope(
        DiagnosticBudget budget,
        Dictionary<string, string> names,
        Dictionary<string, Declaration>? own,
        ParseScope? parent)
    {
        Budget = budget;
        Names = names;
        _own = own;
        _parent = parent;
    }

    public DiagnosticBudget Budget { get; }

    /// <summary>The strings shared by the parsed template, so that equal names are one instance.</summary>
    public Dictionary<string, string> Names { get; }

    /// <summary>The scope <see cref="Build"/> attached to <paramref name="element"/>.</summary>
    public static ParseScope Of(XElement element) => element.Annotation<ParseScope>()!;

    /// <summary>
    /// Attaches a scope to every element of <paramref name="document"/> in document order with an iterative
    /// pass, so the work is one visit per element plus one per namespace declaration, whatever the depth, and
    /// rejects a document nested deeper than <see cref="MaxElementDepth"/> at its first element past the bound,
    /// before anything reads the document.
    /// </summary>
    /// <param name="document">The document to index; it must not change afterwards.</param>
    /// <param name="budget">The diagnostic budget that parse errors in the document are charged to.</param>
    /// <param name="visit">Called once per element and once per namespace declaration visited, to measure the work.</param>
    /// <exception cref="OperationalTemplateParseException">An element is deeper than <see cref="MaxElementDepth"/>.</exception>
    public static void Build(XDocument document, DiagnosticBudget budget, Action? visit = null)
    {
        var start = new ParseScope(budget, new Dictionary<string, string>(StringComparer.Ordinal), null, null);
        var element = document.Root!;
        var depth = 1;
        while (true)
        {
            visit?.Invoke();
            var inherited = element.Parent is { } parent ? Of(parent) : start;
            element.AddAnnotation(inherited.Declare(element, visit));
            if (depth > MaxElementDepth)
            {
                throw OptElement.Error(element, $"'{OptElement.Name(element)}' exceeds the maximum XML element depth of {MaxElementDepth}");
            }

            if (NextElement(element.FirstNode) is { } child)
            {
                element = child;
                depth++;
                continue;
            }

            // Climb until an element has a following sibling; the root has none and ends the pass.
            XElement? next;
            while ((next = NextElement(element.NextNode)) is null)
            {
                if (element.Parent is not { } up)
                {
                    return;
                }

                element = up;
                depth--;
            }

            element = next;
        }
    }

    /// <summary>
    /// Returns the namespace name <paramref name="prefix"/> is bound to, or <see langword="null"/> when it is
    /// undeclared. A <see langword="null"/> <paramref name="prefix"/> is the default namespace, which is the
    /// empty (no) namespace unless declared; <c>xml</c> and <c>xmlns</c> are always bound, and an empty prefix is
    /// never declared. The lookup probes one dictionary per declaring ancestor, nearest first, and never scans a
    /// scope's declarations.
    /// </summary>
    /// <param name="prefix">The prefix to resolve, or <see langword="null"/> for the default namespace.</param>
    /// <param name="visit">Called once per scope probed, to measure the work.</param>
    public string? NamespaceName(string? prefix, Action? visit = null)
    {
        switch (prefix)
        {
            case "xml":
                return XNamespace.Xml.NamespaceName;
            case "xmlns":
                return XNamespace.Xmlns.NamespaceName;
            case "":
                return null;
        }

        var key = prefix ?? DefaultKey;
        for (var scope = this; scope is not null; scope = scope._parent)
        {
            if (scope._own is null)
            {
                continue;
            }

            visit?.Invoke();
            if (scope._own.TryGetValue(key, out var declared))
            {
                return declared.Value;
            }
        }

        return prefix is null ? string.Empty : null;
    }

    /// <summary>
    /// The declarations in scope as <c>xmlns</c> attribute names and values, nearest declaring element first and,
    /// within one element, in attribute order, with a shadowed declaration left out. Reads the scope chain only
    /// and stops as soon as more than <see cref="MaxDeclarations"/> distinct declarations are in scope.
    /// </summary>
    /// <returns>The declarations, or <see langword="null"/> when more than <see cref="MaxDeclarations"/> distinct ones are in scope.</returns>
    public List<(XName Name, string Value)>? DeclarationsNearestFirst()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<(XName Name, string Value)>();
        for (var scope = this; scope is not null; scope = scope._parent)
        {
            if (scope._own is null)
            {
                continue;
            }

            if (scope._own.Count > MaxDeclarations)
            {
                return null;
            }

            // A dictionary's enumeration order is unspecified, so place each declaration at its index.
            var inOrder = new Declaration[scope._own.Count];
            foreach (var declaration in scope._own.Values)
            {
                inOrder[declaration.Index] = declaration;
            }

            foreach (var declaration in inOrder)
            {
                if (!seen.Add(declaration.Key))
                {
                    continue;
                }

                if (seen.Count > MaxDeclarations)
                {
                    return null;
                }

                result.Add((declaration.Name, declaration.Value));
            }
        }

        return result;
    }

    private static XElement? NextElement(XNode? node)
    {
        for (; node is not null; node = node.NextNode)
        {
            if (node is XElement element)
            {
                return element;
            }
        }

        return null;
    }

    private ParseScope Declare(XElement element, Action? visit)
    {
        Dictionary<string, Declaration>? own = null;
        foreach (var attribute in element.Attributes())
        {
            if (!attribute.IsNamespaceDeclaration)
            {
                continue;
            }

            visit?.Invoke();
            var name = attribute.Name;
            var key = name.Namespace == XNamespace.Xmlns ? name.LocalName : DefaultKey;
            own ??= new Dictionary<string, Declaration>(StringComparer.Ordinal);
            own.Add(key, new Declaration(key, name, attribute.Value, own.Count));
        }

        return own is null ? this : new ParseScope(Budget, Names, own, this);
    }

    // Name is the declaration attribute as parsed (xmlns or xmlns:prefix), kept so that reporting it
    // needs no new XName. Index is its position among its element's declarations.
    private readonly record struct Declaration(string Key, XName Name, string Value, int Index);
}
