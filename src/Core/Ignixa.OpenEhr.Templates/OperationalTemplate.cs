// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// A parsed openEHR operational template (OPT 1.4): the flattened constraint tree with its term
/// definitions. Instances are immutable and safe to share across threads.
/// </summary>
public sealed partial class OperationalTemplate
{
    // The terms of the template's own and component ontologies by archetype id, language and code, built once with the
    // template: in document order (own ontology, then components), the first definition of a key wins, as a scan in that
    // order would find it, even one without text. Read-only once built, so lookups are thread-safe.
    private readonly Dictionary<(string ArchetypeId, string Language, string Code), ArchetypeTerm> _terms;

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
        _terms = IndexTerms(ontology, componentOntologies);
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
    /// attribute matches, in document order. A predicate is a single at-code (<c>at0001</c>, <c>at0001.1</c>)
    /// or archetype id, optionally namespaced (<c>org.openehr::openEHR-EHR-OBSERVATION.blood_pressure.v1</c>),
    /// and matches an archetype root's archetype id or any other node's at-code, ordinally; a namespaced
    /// predicate matches only an archetype id written with the same namespace.
    /// Name predicates and other forms are not supported. <see cref="ArchetypeInternalRef"/> targets are not
    /// followed. The whole path is checked before any node is matched.
    /// </remarks>
    /// <param name="path">The archetype path, such as <c>/content[openEHR-EHR-OBSERVATION.blood_pressure.v1]/data[at0001]</c>.</param>
    /// <returns>The matching nodes in document order; empty when nothing matches.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException">
    /// <paramref name="path"/> does not start with <c>/</c>, has an empty segment (including a trailing
    /// <c>/</c>), an empty name or predicate, or text after a predicate's closing <c>]</c>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="path"/> is well-formed but has a predicate that is not a single at-code or archetype
    /// id, such as a name predicate (<c>[at0001,'Systolic']</c>, <c>[name/value='Systolic']</c>).
    /// </exception>
    public IReadOnlyList<CObject> FindByPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path == "/")
        {
            return [Definition];
        }

        IEnumerable<CObject> current = [Definition];
        foreach (var (name, predicate, _) in Segments(path))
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
    /// component ontologies for the root's archetype id are searched for <paramref name="language"/>, and the first that
    /// defines the code answers. The ontologies are indexed when the template is built, so a lookup costs the same
    /// however many component ontologies there are.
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

        return _terms.TryGetValue((root.ArchetypeId, language, code), out var term) ? term.Text : null;
    }

    private static Dictionary<(string ArchetypeId, string Language, string Code), ArchetypeTerm> IndexTerms(
        ArchetypeOntology? ontology, IReadOnlyList<ArchetypeOntology> componentOntologies)
    {
        var terms = new Dictionary<(string, string, string), ArchetypeTerm>();
        foreach (var source in componentOntologies.Prepend(ontology))
        {
            if (source is null)
            {
                continue;
            }

            foreach (var (language, definitions) in source.TermDefinitions)
            {
                foreach (var (code, term) in definitions)
                {
                    terms.TryAdd((source.ArchetypeId, language, code), term);
                }
            }
        }

        return terms;
    }

    // References use the same restricted grammar, but retain the builder's historical support
    // for whitespace inside brackets and id-codes, and require RM attribute identifiers.
    internal static List<(string Name, string? Predicate, int End)> Segments(string path, bool reference = false)
    {
        if (!path.StartsWith('/', StringComparison.Ordinal))
        {
            throw new FormatException(reference ? null : DiagnosticBudget.Single($"Archetype path '{path}' must start with '/'."));
        }

        var segments = new List<(string, string?, int)>();
        if (path == "/")
        {
            return segments;
        }

        var start = 1;
        var depth = 0;
        for (var i = 1; i <= path.Length; i++)
        {
            if (i == path.Length || (path[i] == '/' && depth == 0))
            {
                var (name, predicate) = Segment(path, path[start..i], reference);
                segments.Add((name, predicate, i));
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

    private static (string Name, string? Predicate) Segment(string path, string segment, bool reference)
    {
        var open = segment.IndexOf('[', StringComparison.Ordinal);
        var name = open < 0 ? segment : segment[..open];
        var valid = name.Length > 0 && !name.Contains(']', StringComparison.Ordinal) && (open < 0
            || (segment.EndsWith(']', StringComparison.Ordinal) && segment.Length - open > 2 && segment.IndexOf(']', StringComparison.Ordinal) == segment.Length - 1));
        if (!valid || (reference && !AttributeIdentifier().IsMatch(name)))
        {
            throw new FormatException(reference ? null : DiagnosticBudget.Single($"Archetype path '{path}' has a malformed segment '{segment}'."));
        }

        var predicate = open < 0 ? null : segment[(open + 1)..^1];
        if (reference)
        {
            predicate = predicate?.Trim();
        }

        return predicate is null || SupportedPredicate().IsMatch(predicate) || (reference && IdCode().IsMatch(predicate))
            ? (name, predicate)
            : throw new ArgumentException(
                reference ? null : DiagnosticBudget.Single($"Archetype path '{path}' has an unsupported predicate '[{predicate}]'; only a single at-code or archetype id is supported."),
                nameof(path));
    }

    // An at-code such as at0001 or at0001.1, or an archetype id such as openEHR-EHR-OBSERVATION.blood_pressure.v1
    // (or .v1.0.2), optionally namespaced as org.openehr::openEHR-EHR-OBSERVATION.blood_pressure.v1. The
    // namespace grammar (dot-separated labels, each a letter then letters, digits, '_', '-' or %xx escapes)
    // follows the ADL 2 lexer and matches Ignixa.OpenEhr.Paths.
    [GeneratedRegex(
        @"^(at[0-9]+(\.[0-9]+)*|(?:[A-Za-z](?:[A-Za-z0-9_-]|%[0-9A-Fa-f]{2})*(?:\.[A-Za-z](?:[A-Za-z0-9_-]|%[0-9A-Fa-f]{2})*)*::)?[A-Za-z][A-Za-z0-9_]*-[A-Za-z0-9_]+-(?<rmClass>[A-Za-z0-9_]+)\.[A-Za-z0-9_]+(-[A-Za-z0-9_]+)*\.v[0-9]+(\.[0-9]+)*)\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex SupportedPredicate();

    internal static bool IsNodeId(string value) => SupportedPredicate().IsMatch(value) || IdCode().IsMatch(value);

    internal static string? ArchetypeClass(string value)
    {
        var group = SupportedPredicate().Match(value).Groups["rmClass"];
        return group.Success ? group.Value : null;
    }

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex AttributeIdentifier();

    [GeneratedRegex(@"^id[0-9]+(\.[0-9]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdCode();
}
