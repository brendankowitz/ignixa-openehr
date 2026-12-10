// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Xml.Linq;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// The parse state of one element, attached to every element of the parser's document by a single
/// top-down pass (<see cref="Build"/>): the document's diagnostic budget and shared names, and the namespace
/// declarations in scope. Elements that declare no namespaces share their parent's instance, and one that does
/// extends its parent's immutable map, so the map is never copied and no lookup walks the ancestors. Reaching
/// an element's scope, and so the document state, is an O(1) annotation read on the element itself; resolving a
/// prefix is then a lookup in the immutable map, which is logarithmic in the declarations in scope, not constant.
/// The map is keyed by the prefix string (ordinal), so a prefix taken from untrusted content such as
/// <c>xsi:type</c> is never interned into LINQ to XML's global name table.
/// </summary>
internal sealed class ParseScope
{
    /// <summary>
    /// The most distinct namespace declarations that may be in scope at a retained default value. Only the scope of a
    /// default value is checked against it (<see cref="ExceedsDeclarationLimit"/>); other elements of the document may exceed it.
    /// </summary>
    public const int MaxDeclarations = 128;

    // The map key of the default namespace declaration (xmlns="..."). It cannot collide with a prefix, because
    // a declared prefix is a non-empty NCName.
    private const string DefaultKey = "";

    private static readonly ImmutableDictionary<string, Declaration> EmptyDeclarations =
        ImmutableDictionary.Create<string, Declaration>(StringComparer.Ordinal);

    private readonly ImmutableDictionary<string, Declaration> _declarations;
    private readonly int _generation;

    private ParseScope(
        DiagnosticBudget budget,
        Dictionary<string, string> names,
        ImmutableDictionary<string, Declaration> declarations,
        int generation)
    {
        Budget = budget;
        Names = names;
        _declarations = declarations;
        _generation = generation;
    }

    public DiagnosticBudget Budget { get; }

    /// <summary>The strings shared by the parsed template, so that equal names are one instance.</summary>
    public Dictionary<string, string> Names { get; }

    /// <summary>
    /// Whether more than <see cref="MaxDeclarations"/> distinct declarations are in scope. An element that itself
    /// declares more than that puts it, and everything below it, over the limit.
    /// </summary>
    public bool ExceedsDeclarationLimit => _declarations.Count > MaxDeclarations;

    /// <summary>The scope <see cref="Build"/> attached to <paramref name="element"/>.</summary>
    public static ParseScope Of(XElement element) => element.Annotation<ParseScope>()!;

    /// <summary>
    /// Attaches a scope to every element of <paramref name="document"/> in document order with an iterative
    /// pass, so the work is one visit per element plus one per namespace declaration, whatever the depth.
    /// </summary>
    /// <param name="document">The document to index; it must not change afterwards.</param>
    /// <param name="budget">The diagnostic budget that parse errors in the document are charged to.</param>
    /// <param name="visit">Called once per element and once per namespace declaration visited, to measure the work.</param>
    public static void Build(XDocument document, DiagnosticBudget budget, Action? visit = null)
    {
        var start = new ParseScope(budget, new Dictionary<string, string>(StringComparer.Ordinal), EmptyDeclarations, 0);
        foreach (var element in document.Root!.DescendantsAndSelf())
        {
            visit?.Invoke();
            var inherited = element.Parent is { } parent ? Of(parent) : start;
            element.AddAnnotation(inherited.Declare(element, visit));
        }
    }

    /// <summary>
    /// Returns the namespace name <paramref name="prefix"/> is bound to, or <see langword="null"/> when it is
    /// undeclared. A <see langword="null"/> <paramref name="prefix"/> is the default namespace, which is the
    /// empty (no) namespace unless declared; <c>xml</c> and <c>xmlns</c> are always bound, and an empty prefix is
    /// never declared. The lookup is logarithmic in the declarations in scope.
    /// </summary>
    public string? NamespaceName(string? prefix) =>
        prefix switch
        {
            "xml" => XNamespace.Xml.NamespaceName,
            "xmlns" => XNamespace.Xmlns.NamespaceName,
            null => _declarations.TryGetValue(DefaultKey, out var declared) ? declared.Value : string.Empty,
            "" => null,
            _ => _declarations.TryGetValue(prefix, out var declared) ? declared.Value : null,
        };

    /// <summary>
    /// The declarations in scope as <c>xmlns</c> attribute names and values, nearest declaring element first and,
    /// within one element, in attribute order, with a shadowed declaration left out. Sorts every declaration, so
    /// call it only when <see cref="ExceedsDeclarationLimit"/> is <see langword="false"/>.
    /// </summary>
    public IEnumerable<(XName Name, string Value)> DeclarationsNearestFirst() =>
        _declarations
            .OrderByDescending(entry => entry.Value.Generation)
            .ThenBy(entry => entry.Value.Index)
            .Select(entry => (entry.Value.Name, entry.Value.Value));

    private ParseScope Declare(XElement element, Action? visit)
    {
        var declarations = _declarations;
        var generation = _generation + 1;
        var count = 0;
        foreach (var attribute in element.Attributes().Where(a => a.IsNamespaceDeclaration))
        {
            visit?.Invoke();
            var name = attribute.Name;
            var key = name.Namespace == XNamespace.Xmlns ? name.LocalName : DefaultKey;
            declarations = declarations.SetItem(key, new Declaration(name, attribute.Value, generation, count++));
        }

        return count == 0
            ? this
            : new ParseScope(Budget, Names, declarations, generation);
    }

    // Name is the declaration attribute as parsed (xmlns or xmlns:prefix), kept so that reporting it
    // needs no new XName.
    private readonly record struct Declaration(XName Name, string Value, int Generation, int Index);
}
