// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>The web template (<c>application/openehr.wt+json</c>) of an operational template: the tree of nodes a client fills in.</summary>
public sealed class WebTemplate
{
    /// <summary>The web template format version written to JSON.</summary>
    public const string FormatVersion = "2.3";

    internal WebTemplate(string templateId, string defaultLanguage, IEnumerable<string> languages, WebTemplateNode tree)
    {
        TemplateId = templateId;
        DefaultLanguage = defaultLanguage;
        Languages = languages.ToReadOnlyList();
        Tree = tree;
    }

    /// <summary>Gets the template id.</summary>
    public string TemplateId { get; }

    /// <summary>Gets the web template format version.</summary>
    public string Version => FormatVersion;

    /// <summary>Gets the default language.</summary>
    public string DefaultLanguage { get; }

    /// <summary>Gets the languages of the template: the default language first, then the others in ordinal order.</summary>
    public IReadOnlyList<string> Languages { get; }

    /// <summary>Gets the root node.</summary>
    public WebTemplateNode Tree { get; }

    /// <summary>Gets the non-fatal warnings raised while generating the web template. They are not part of the JSON.</summary>
    public IReadOnlyList<WebTemplateIssue> Issues
    {
        get;
        internal init => field = value.ToReadOnlyList();
    } = WebTemplateCollections.EmptyList<WebTemplateIssue>();

    /// <summary>The operational template this web template was generated from.</summary>
    internal OperationalTemplate? Source { get; init; }

    /// <summary>What the generation used of each limit.</summary>
    internal WebTemplateUsage Usage { get; init; } = new(0, 0, 0, 0, 0);
}
