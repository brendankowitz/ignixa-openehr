// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// The in-scope namespace bindings of the element <see cref="RmXmlReader"/> is reading: prefix to the stack of URIs the enclosing
/// declarations bind, innermost last. The reader enters each element before reading it and exits it afterwards, so a prefix
/// resolves with one dictionary probe; walking the ancestors' attributes for every lookup (as LINQ to XML's
/// <c>XElement.GetNamespaceOfPrefix</c> does) would make a document with many declarations and many typed
/// descendants quadratic within every budget.
/// </summary>
/// <remarks>
/// Entering or exiting an element visits that element's own attributes only, never an ancestor's. The counters expose that
/// cost to the tests, which assert it is linear in the document. Not thread-safe; one instance per read.
/// </remarks>
internal sealed class RmXmlNamespaceScope
{
    /// <summary>The namespace the <c>xml</c> prefix is bound to by definition (Namespaces in XML).</summary>
    private const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";

    private readonly Dictionary<string, List<string>> _bindings = new(StringComparer.Ordinal);

    /// <summary>The prefixes currently in scope, each counted once however often it is shadowed; no other prefix is retained.</summary>
    public int LiveBindings => _bindings.Count;

    /// <summary>Dictionary probes made by <see cref="Lookup"/>: one per lookup.</summary>
    public long Probes { get; private set; }

    /// <summary>Attributes visited by <see cref="Enter"/> and <see cref="Exit"/>: each element's own, once on entry and once on exit.</summary>
    public long AttributeVisits { get; private set; }

    /// <summary>The URI <paramref name="prefix"/> is bound to in the current scope; <c>xml</c> is bound implicitly; null when unbound.</summary>
    public string? Lookup(string prefix)
    {
        Probes++;
        return _bindings.TryGetValue(prefix, out var uris) ? uris[^1]
            : prefix == "xml" ? XmlNamespace
            : null;
    }

    /// <summary>Binds the prefixes <paramref name="element"/> declares, shadowing outer bindings of the same prefixes.</summary>
    public void Enter(XmlTreeElement element)
    {
        foreach (var attribute in element.Attributes)
        {
            AttributeVisits++;
            if (attribute.IsPrefixDeclaration)
            {
                if (!_bindings.TryGetValue(attribute.LocalName, out var uris))
                {
                    _bindings.Add(attribute.LocalName, uris = []);
                }

                uris.Add(attribute.Value);
            }
        }
    }

    /// <summary>Unbinds what <see cref="Enter"/> bound for the same element, restoring the outer bindings.</summary>
    public void Exit(XmlTreeElement element)
    {
        foreach (var attribute in element.Attributes)
        {
            AttributeVisits++;
            if (attribute.IsPrefixDeclaration)
            {
                // An emptied stack is removed, so only prefixes in scope stay indexed, not every prefix the document has used.
                var uris = _bindings[attribute.LocalName];
                uris.RemoveAt(uris.Count - 1);
                if (uris.Count == 0)
                {
                    _bindings.Remove(attribute.LocalName);
                }
            }
        }
    }
}
