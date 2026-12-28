// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// One namespace declaration in scope in a <see cref="TemplateXmlNamespaceIndex"/>: a prefix (empty for the default
/// namespace) bound to a namespace by an element at a nesting level, and the declaration of the same prefix it hides.
/// </summary>
internal sealed class TemplateXmlNamespaceDeclaration(string prefix, string namespaceUri, int level, TemplateXmlNamespaceDeclaration? shadowed)
{
    public string Prefix { get; } = prefix;

    public string NamespaceUri { get; } = namespaceUri;

    /// <summary>The nesting level of the element that declares it.</summary>
    public int Level { get; } = level;

    /// <summary>The declaration of the same prefix this one hides while it is in scope, or <see langword="null"/>.</summary>
    public TemplateXmlNamespaceDeclaration? Shadowed { get; } = shadowed;

    /// <summary>
    /// The next newer visible declaration of the same namespace. While the declaration is hidden it keeps the neighbours it
    /// had, so it can be put back in place when the declaration hiding it goes out of scope.
    /// </summary>
    public TemplateXmlNamespaceDeclaration? Newer { get; set; }

    /// <summary>The next older visible declaration of the same namespace; kept while hidden, as <see cref="Newer"/> is.</summary>
    public TemplateXmlNamespaceDeclaration? Older { get; set; }
}
