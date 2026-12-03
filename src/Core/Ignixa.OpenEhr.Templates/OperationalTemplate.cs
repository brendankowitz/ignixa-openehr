// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// A parsed openEHR operational template (OPT 1.4): the flattened constraint tree with its term
/// definitions. Instances are immutable and safe to share across threads.
/// </summary>
public sealed class OperationalTemplate
{
    internal OperationalTemplate(
        string templateId,
        string concept,
        CodePhrase? language,
        CArchetypeRoot definition,
        ArchetypeOntology? ontology,
        IReadOnlyList<ArchetypeOntology> componentOntologies,
        IReadOnlyList<OperationalTemplateIssue> issues,
        IReadOnlyList<TemplateDefaultValue> defaultValues)
    {
        TemplateId = templateId;
        Concept = concept;
        Language = language;
        Definition = definition;
        Ontology = ontology;
        ComponentOntologies = componentOntologies;
        Issues = issues;
        DefaultValues = defaultValues;
    }

    /// <summary>Gets the template id (<c>template_id/value</c>).</summary>
    public string TemplateId { get; }

    /// <summary>Gets the concept as written; may be empty (emptiness is a semantic matter, not a parse error).</summary>
    public string Concept { get; }

    /// <summary>Gets the original language, or <see langword="null"/> when the template omits it.</summary>
    public CodePhrase? Language { get; }

    /// <summary>Gets the root of the constraint tree.</summary>
    public CArchetypeRoot Definition { get; }

    /// <summary>Gets the template's own ontology, or <see langword="null"/> when absent.</summary>
    public ArchetypeOntology? Ontology { get; }

    /// <summary>Gets the ontologies of the component archetypes, in document order.</summary>
    public IReadOnlyList<ArchetypeOntology> ComponentOntologies { get; }

    /// <summary>
    /// Gets the non-fatal issues found while parsing, in document order; empty when there are none.
    /// A warning means part of the XML is not represented in <see cref="Definition"/>, so the tree is
    /// incomplete; callers that need a complete tree must check this.
    /// </summary>
    public IReadOnlyList<OperationalTemplateIssue> Issues { get; }

    /// <summary>
    /// Gets the default values of the OPT-level <c>constraints</c> section, in document order; empty when
    /// the template has none. They are not applied to <see cref="Definition"/>.
    /// </summary>
    public IReadOnlyList<TemplateDefaultValue> DefaultValues { get; }

    /// <summary>
    /// Finds the constraint nodes an archetype path selects, starting at <see cref="Definition"/>.
    /// </summary>
    /// <remarks>
    /// A path is <c>/</c> (the definition itself) or a sequence of <c>/name</c> or <c>/name[predicate]</c>
    /// segments. <c>name</c> selects the RM attribute; without a predicate every child object of that
    /// attribute matches, in document order. A predicate matches an archetype root's archetype id or any
    /// other node's at-code, ordinally. <see cref="ArchetypeInternalRef"/> targets are not followed.
    /// </remarks>
    /// <param name="path">The archetype path, such as <c>/content[openEHR-EHR-OBSERVATION.blood_pressure.v1]/data[at0001]</c>.</param>
    /// <returns>The matching nodes in document order; empty when nothing matches.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException">
    /// <paramref name="path"/> does not start with <c>/</c>, has an empty segment (including a trailing
    /// <c>/</c>), an empty name or predicate, or text after a predicate's closing <c>]</c>.
    /// </exception>
    public IReadOnlyList<CObject> FindByPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path == "/")
        {
            return [Definition];
        }

        IEnumerable<CObject> current = [Definition];
        foreach (var (name, predicate) in Segments(path))
        {
            current = current
                .SelectMany(node => node.Children)
                .Where(attribute => attribute.RmAttributeName == name)
                .SelectMany(attribute => attribute.Children)
                .Where(child => predicate is null || predicate == (child is CArchetypeRoot root ? root.ArchetypeId : child.NodeId))
                .ToArray();
        }

        return current.ToArray();
    }

    /// <summary>
    /// Returns the text of a term defined by the archetype at <paramref name="root"/>. The root's own term
    /// definitions are used for the template language; otherwise the template ontology and then the
    /// component ontologies for the root's archetype id are searched for <paramref name="language"/>.
    /// </summary>
    /// <param name="root">The archetype root whose terms to search.</param>
    /// <param name="code">The at-code, such as <c>at0004</c>.</param>
    /// <param name="language">The language code, such as <c>en</c>, compared ordinally.</param>
    /// <returns>The term's <c>text</c> item, or <see langword="null"/> when no such term is defined.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public string? TermText(CArchetypeRoot root, string code, string language)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(language);
        if (Language?.CodeString == language && root.TermDefinitions.TryGetValue(code, out var own))
        {
            return own.Text;
        }

        return new[] { Ontology }.Concat(ComponentOntologies)
            .Where(ontology => ontology?.ArchetypeId == root.ArchetypeId)
            .Select(ontology => ontology!.TermDefinitions.GetValueOrDefault(language)?.GetValueOrDefault(code))
            .FirstOrDefault(term => term is not null)?.Text;
    }

    private static List<(string Name, string? Predicate)> Segments(string path)
    {
        if (!path.StartsWith('/'))
        {
            throw new FormatException($"Archetype path '{path}' must start with '/'.");
        }

        var segments = new List<(string, string?)>();
        var start = 1;
        var depth = 0;
        for (var i = 1; i <= path.Length; i++)
        {
            if (i == path.Length || (path[i] == '/' && depth == 0))
            {
                segments.Add(Segment(path, path[start..i]));
                start = i + 1;
            }
            else if (path[i] == '[')
            {
                depth++;
            }
            else if (path[i] == ']')
            {
                depth--;
            }
        }

        return segments;
    }

    private static (string Name, string? Predicate) Segment(string path, string segment)
    {
        var open = segment.IndexOf('[', StringComparison.Ordinal);
        var name = open < 0 ? segment : segment[..open];
        var valid = name.Length > 0 && !name.Contains(']', StringComparison.Ordinal) && (open < 0
            || (segment.EndsWith(']') && segment.Length - open > 2 && segment.IndexOf(']', StringComparison.Ordinal) == segment.Length - 1));
        return valid
            ? (name, open < 0 ? null : segment[(open + 1)..^1])
            : throw new FormatException($"Archetype path '{path}' has a malformed segment '{segment}'.");
    }
}
