// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// The namespace declarations in scope while <see cref="TemplateXmlWriter"/> writes an element, answering which prefix
/// LINQ to XML's namespace resolver would have chosen for a name: the most recent declaration of the name's namespace that
/// no later declaration of the same prefix hides; an element may take the default namespace that way, an attribute only a
/// non-empty prefix.
/// </summary>
/// <remarks>
/// Every lookup, declaration and scope exit is constant work, whatever the number of declarations in scope or hidden. Each
/// namespace keeps a list of its visible declarations, newest first, and each prefix its visible declaration. A
/// declaration that hides an older one of its prefix takes that one out of its namespace's list; when it goes out of scope
/// the older one is put back where it was. Declarations go out of scope in the reverse of the order they came in, so every
/// list is then exactly as it was when the older one was taken out, and the neighbours it kept are still its neighbours.
/// At most one visible declaration binds the default prefix, so the newest visible declaration with a non-empty prefix is
/// the newest or the one after it.
/// </remarks>
/// <param name="visit">Called once per declaration added, removed or examined, to measure the work.</param>
internal sealed class TemplateXmlNamespaceIndex(Action? visit = null)
{
    // In scope, oldest first; the last ones are those of the innermost element.
    private readonly List<TemplateXmlNamespaceDeclaration> _declarations = [];
    private readonly Dictionary<string, TemplateXmlNamespaceDeclaration> _visibleByPrefix = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TemplateXmlNamespaceDeclaration> _newestByNamespace = new(StringComparer.Ordinal);
    private int _level;

    /// <summary>Starts the scope of an element.</summary>
    public void Push() => _level++;

    /// <summary>Declares <paramref name="prefix"/> (empty for the default namespace) in the current element's scope.</summary>
    public void Add(string prefix, string namespaceUri)
    {
        visit?.Invoke();
        var shadowed = _visibleByPrefix.GetValueOrDefault(prefix);
        if (shadowed is not null)
        {
            Unlink(shadowed);
        }

        var declaration = new TemplateXmlNamespaceDeclaration(prefix, namespaceUri, _level, shadowed);
        LinkAsNewest(declaration);
        _visibleByPrefix[prefix] = declaration;
        _declarations.Add(declaration);
    }

    /// <summary>Ends the scope of the current element, removing its declarations newest first.</summary>
    public void Pop()
    {
        while (_declarations.Count > 0 && _declarations[^1].Level == _level)
        {
            visit?.Invoke();
            var declaration = _declarations[^1];
            _declarations.RemoveAt(_declarations.Count - 1);
            Unlink(declaration);
            if (declaration.Shadowed is { } shadowed)
            {
                Relink(shadowed);
                _visibleByPrefix[declaration.Prefix] = shadowed;
            }
            else
            {
                _visibleByPrefix.Remove(declaration.Prefix);
            }
        }

        _level--;
    }

    /// <summary>
    /// The prefix for a name in <paramref name="namespaceUri"/>: empty for no namespace, else the most recent visible
    /// declaration's (a non-empty one unless <paramref name="allowDefault"/>), else the reserved <c>xml</c> or <c>xmlns</c>
    /// prefix of their namespaces, else <see langword="null"/>.
    /// </summary>
    public string? PrefixOf(string namespaceUri, bool allowDefault)
    {
        if (namespaceUri.Length == 0)
        {
            return string.Empty;
        }

        if (_newestByNamespace.TryGetValue(namespaceUri, out var newest))
        {
            visit?.Invoke();
            if (allowDefault || newest.Prefix.Length > 0)
            {
                return newest.Prefix;
            }

            if (newest.Older is { } older)
            {
                visit?.Invoke();
                return older.Prefix;
            }
        }

        return namespaceUri switch
        {
            TemplateXmlAttribute.XmlNamespace => "xml",
            TemplateXmlAttribute.XmlnsNamespace => "xmlns",
            _ => null,
        };
    }

    private void LinkAsNewest(TemplateXmlNamespaceDeclaration declaration)
    {
        var newest = _newestByNamespace.GetValueOrDefault(declaration.NamespaceUri);
        declaration.Newer = null;
        declaration.Older = newest;
        if (newest is not null)
        {
            newest.Newer = declaration;
        }

        _newestByNamespace[declaration.NamespaceUri] = declaration;
    }

    // Takes the declaration out of its namespace's list; it keeps its own neighbours for Relink.
    private void Unlink(TemplateXmlNamespaceDeclaration declaration)
    {
        if (declaration.Newer is { } newer)
        {
            newer.Older = declaration.Older;
        }
        else if (declaration.Older is { } next)
        {
            _newestByNamespace[declaration.NamespaceUri] = next;
        }
        else
        {
            _newestByNamespace.Remove(declaration.NamespaceUri);
        }

        if (declaration.Older is { } older)
        {
            older.Newer = declaration.Newer;
        }
    }

    // Puts a declaration back between the neighbours it kept, undoing the Unlink that hid it.
    private void Relink(TemplateXmlNamespaceDeclaration declaration)
    {
        if (declaration.Newer is { } newer)
        {
            newer.Older = declaration;
        }
        else
        {
            _newestByNamespace[declaration.NamespaceUri] = declaration;
        }

        if (declaration.Older is { } older)
        {
            older.Newer = declaration;
        }
    }
}
