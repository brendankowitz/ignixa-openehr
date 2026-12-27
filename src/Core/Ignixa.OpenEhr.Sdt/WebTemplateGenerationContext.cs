// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// The state shared by one web template generation: the effective languages, term lookup, the warnings and the
/// node, work and text budgets. Every charge happens before the work or text it pays for, and a charge that would
/// pass a limit throws <see cref="WebTemplateGenerationException"/> instead, so no partial result escapes. Every charge
/// also checks <see cref="WebTemplateOptions.CancellationToken"/> and, on the first and every 64th call (1, 64, 128, …), the elapsed time
/// since the context was created (<see cref="WorkDeadline"/>).
/// Not thread-safe: one generation owns one context.
/// </summary>
internal sealed class WebTemplateGenerationContext
{
    private const string FallbackLanguage = "en";
    private const string DescriptionItem = "description";
    private const string CommentItem = "comment";

    // Terms of the template and component ontologies by (archetype id, language). Ontologies that repeat an
    // archetype id are merged, first definition winning, so a lookup costs one probe however the OPT is shaped.
    private readonly Dictionary<(string ArchetypeId, string Language), IReadOnlyDictionary<string, ArchetypeTerm>> _ontologyTerms = [];

    private readonly WorkDeadline _deadline;

    /// <summary>
    /// Creates the context and records <c>no-template-language</c> when the template declares no language. The
    /// elapsed-time budget starts first; indexing the ontologies is charged as work before it runs (see
    /// <see cref="AddOntologyTerms"/>), so an OPT with more ontology entries than the work limit allows is refused here, at <c>/</c>.
    /// </summary>
    public WebTemplateGenerationContext(OperationalTemplate template, WebTemplateOptions options)
    {
        _deadline = new WorkDeadline(options.WorkClock, options.MaxElapsedTime, options.CancellationToken);
        Template = template;
        Options = options;

        var ontologyLanguages = new SortedSet<string>(StringComparer.Ordinal);
        var merged = new HashSet<(string, string)>();
        foreach (var ontology in new[] { template.Ontology }.Concat(template.ComponentOntologies).OfType<ArchetypeOntology>())
        {
            ChargeWork(1, string.Empty);
            foreach (var (language, terms) in ontology.TermDefinitions)
            {
                ChargeWork(1, string.Empty);
                ontologyLanguages.Add(language);
                AddOntologyTerms((ontology.ArchetypeId, language), terms, merged);
            }
        }

        DefaultLanguage = template.Language?.CodeString ?? options.DefaultLanguage ?? ontologyLanguages.FirstOrDefault() ?? FallbackLanguage;
        Languages = [DefaultLanguage, .. ontologyLanguages.Where(language => language != DefaultLanguage)];
        if (template.Language is null)
        {
            Warn("/", WebTemplateIssueCodes.NoTemplateLanguage, WebTemplateIssueCodes.NoTemplateLanguageMessage);
        }
    }

    public OperationalTemplate Template { get; }

    public WebTemplateOptions Options { get; }

    /// <summary>
    /// Gets the language labels default to: the template's language, else <see cref="WebTemplateOptions.DefaultLanguage"/>,
    /// else the ordinally first ontology language, else <c>en</c>. The archetype roots' own term definitions are in it.
    /// </summary>
    public string DefaultLanguage { get; }

    /// <summary>Gets the default language, then every other ontology language in ordinal order.</summary>
    public IReadOnlyList<string> Languages { get; }

    public WebTemplateDiagnostics Diagnostics { get; } = new();

    public int NodesUsed { get; private set; }

    public int WorkUsed { get; private set; }

    public long TextUsed { get; private set; }

    /// <summary>Gets the deepest nesting level entered so far.</summary>
    public int DepthReached { get; private set; }

    /// <summary>
    /// Gets the code units of the codes <see cref="FindTerm"/> has hashed into a term dictionary so far, which its one
    /// work unit per lookup must bound; read by the tests.
    /// </summary>
    internal long TermCodeUnitsHashed { get; private set; }

    /// <summary>Gets what the generation has used of each limit so far.</summary>
    public WebTemplateUsage Usage => new(NodesUsed, WorkUsed, TextUsed, DepthReached);

    /// <summary>Creates the refusal of a generation at <paramref name="path"/> (the root's empty path is reported as <c>/</c>).</summary>
    public static WebTemplateGenerationException Refusal(string path, string code, string message) =>
        new(new WebTemplateIssue(IssuePath(path), code, message));

    /// <summary>Records entering nesting level <paramref name="depth"/> (the root is 1); a level past <see cref="WebTemplateOptions.MaxDepth"/> is refused.</summary>
    public void EnterDepth(int depth, string path)
    {
        Tick();
        if (depth > Options.MaxDepth)
        {
            throw Refusal(path, WebTemplateIssueCodes.DepthLimit, WebTemplateIssueCodes.DepthLimitMessage);
        }

        DepthReached = Math.Max(DepthReached, depth);
    }

    /// <summary>Counts <paramref name="count"/> created nodes (web template nodes or input list items) against <see cref="WebTemplateOptions.MaxNodes"/>.</summary>
    public void ChargeNodes(int count, string path)
    {
        Tick();
        if (count > Options.MaxNodes - NodesUsed)
        {
            throw Refusal(path, WebTemplateIssueCodes.NodeLimit, WebTemplateIssueCodes.NodeLimitMessage);
        }

        NodesUsed += count;
    }

    /// <summary>
    /// Counts <paramref name="units"/> of work against <see cref="WebTemplateOptions.MaxWorkUnits"/>; call before doing the
    /// work. Zero units still count as a charge, so a loop can poll the elapsed time and the token with them.
    /// </summary>
    public void ChargeWork(int units, string path)
    {
        Tick();
        if (units > Options.MaxWorkUnits - WorkUsed)
        {
            throw Refusal(path, WebTemplateIssueCodes.WorkLimit, WebTemplateIssueCodes.WorkLimitMessage);
        }

        WorkUsed += units;
    }

    /// <summary>Counts the length of generated <paramref name="text"/> against <see cref="WebTemplateOptions.MaxTextCharacters"/> and returns it.</summary>
    public string ChargeText(string text, string path)
    {
        ChargeTextLength(text.Length, path);
        return text;
    }

    /// <summary>Counts <paramref name="length"/> UTF-16 code units of text about to be built against <see cref="WebTemplateOptions.MaxTextCharacters"/>.</summary>
    public void ChargeTextLength(long length, string path)
    {
        if (!TryChargeTextLength(length))
        {
            throw Refusal(path, WebTemplateIssueCodes.TextLimit, WebTemplateIssueCodes.TextLimitMessage);
        }
    }

    /// <summary>
    /// Counts <paramref name="length"/> code units of text about to be built when they fit; <see langword="false"/>, with
    /// nothing counted, when they do not, for a caller that builds its refusal's location only then.
    /// </summary>
    public bool TryChargeTextLength(long length)
    {
        Tick();
        if (length > Options.MaxTextCharacters - TextUsed)
        {
            return false;
        }

        TextUsed += length;
        return true;
    }

    /// <summary>
    /// Checks the token and the elapsed time whatever the number of charges: before generation succeeds, and before a
    /// batch whose own steps are not charged.
    /// </summary>
    /// <exception cref="OperationCanceledException">The token is canceled.</exception>
    /// <exception cref="WebTemplateGenerationException">The elapsed time reached <see cref="WebTemplateOptions.MaxElapsedTime"/> (<c>work-limit</c>).</exception>
    public void Poll()
    {
        if (_deadline.Poll())
        {
            throw Expired();
        }
    }

    /// <summary>Records a warning at <paramref name="path"/> (the root's empty path is reported as <c>/</c>).</summary>
    public void Warn(string path, string code, string message) => Diagnostics.Warn(IssuePath(path), code, message);

    /// <summary>
    /// Looks up <paramref name="code"/> in the terms of <paramref name="owner"/> for <paramref name="language"/>, for one
    /// work unit: the root's own term definitions serve the default language, then the template and component
    /// ontologies whose archetype id is the owner's. Text is never borrowed from another language or archetype. Every
    /// term code is an identifier the OPT parser caps at <see cref="ConstraintReader.MaxIdentifierLength"/>, so a longer
    /// code (a quantity's units are lexical text, not capped) matches none and is a miss without being hashed: the one
    /// work unit a lookup costs does not pay for hashing a code of any length.
    /// </summary>
    public ArchetypeTerm? FindTerm(CArchetypeRoot owner, string code, string language, string path)
    {
        ChargeWork(1, path);
        if (code.Length > ConstraintReader.MaxIdentifierLength)
        {
            return null;
        }

        if (language == DefaultLanguage)
        {
            TermCodeUnitsHashed += code.Length;
            if (owner.TermDefinitions.TryGetValue(code, out var own))
            {
                return own;
            }
        }

        if (!_ontologyTerms.TryGetValue((owner.ArchetypeId, language), out var terms))
        {
            return null;
        }

        TermCodeUnitsHashed += code.Length;
        return terms.GetValueOrDefault(code);
    }

    /// <summary>Looks <paramref name="code"/> up in every language and charges the localized maps as generated text.</summary>
    public WebTemplateLocalizedTerm Localize(CArchetypeRoot owner, string code, string path)
    {
        string? defaultText = null;
        string? comment = null;
        var texts = new List<KeyValuePair<string, string>>();
        var descriptions = new List<KeyValuePair<string, string>>();
        foreach (var language in Languages)
        {
            var term = FindTerm(owner, code, language, path);
            if (term?.Text is { } text)
            {
                texts.Add(Entry(language, text, path));
                if (language == DefaultLanguage)
                {
                    defaultText = text;
                }
            }

            if (term?.Items.GetValueOrDefault(DescriptionItem) is { } description)
            {
                descriptions.Add(Entry(language, description, path));
            }

            if (language == DefaultLanguage)
            {
                comment = term?.Items.GetValueOrDefault(CommentItem);
            }
        }

        return new WebTemplateLocalizedTerm(defaultText, texts.ToReadOnlyMap(), descriptions.ToReadOnlyMap(), comment);
    }

    /// <summary>Looks <paramref name="code"/> up in every language and charges the texts found as a localized map.</summary>
    public WebTemplateOrderedMap<string> LocalizedTexts(CArchetypeRoot owner, string code, string path)
    {
        var texts = new List<KeyValuePair<string, string>>();
        foreach (var language in Languages)
        {
            if (FindTerm(owner, code, language, path)?.Text is { } text)
            {
                texts.Add(Entry(language, text, path));
            }
        }

        return texts.ToReadOnlyMap();
    }

    /// <summary>
    /// Returns the openEHR terminology rubric from <see cref="WebTemplateOptions.OpenEhrTermRubrics"/>, charged as a
    /// term lookup (like <see cref="FindTerm"/>, the text is charged where it is used), or <see langword="null"/> when
    /// there is no rubric source or it has no rubric.
    /// </summary>
    public string? Rubric(string code, string language, string path)
    {
        if (Options.OpenEhrTermRubrics is not { } rubrics)
        {
            return null;
        }

        ChargeWork(1, path);

        // The source is the host's code, whose duration is not charged by size: it is polled immediately before it is
        // asked, so an operation already expired or canceled never calls it, and as soon as it returns.
        Poll();
        var rubric = rubrics.Rubric(code, language);
        Poll();
        return rubric;
    }

    /// <summary>Charges a localized map entry (its language key and its value) as generated text.</summary>
    public KeyValuePair<string, string> Entry(string language, string value, string path) =>
        new(ChargeText(language, path), ChargeText(value, path));

    private static string IssuePath(string path) => path.Length == 0 ? "/" : path;

    // Expiry is the generation's, reported at the root whatever node was being generated.
    private static WebTemplateGenerationException Expired() =>
        Refusal(string.Empty, WebTemplateIssueCodes.WorkLimit, WebTemplateIssueCodes.WorkLimitMessage);

    private void Tick()
    {
        if (_deadline.Charge())
        {
            throw Expired();
        }
    }

    /// <summary>
    /// Indexes <paramref name="terms"/> under <paramref name="key"/>. The first terms for a key are kept as they are, at
    /// no further cost; terms for a key already indexed are merged into a copy, charged one unit per term copied (once,
    /// on the key's first merge) and one per term merged, before the copy is made.
    /// </summary>
    private void AddOntologyTerms(
        (string ArchetypeId, string Language) key,
        IReadOnlyDictionary<string, ArchetypeTerm> terms,
        HashSet<(string, string)> merged)
    {
        if (!_ontologyTerms.TryGetValue(key, out var existing))
        {
            _ontologyTerms[key] = terms;
            return;
        }

        var copy = !merged.Contains(key);
        ChargeWork(copy ? existing.Count + terms.Count : terms.Count, string.Empty);
        var combined = copy
            ? new Dictionary<string, ArchetypeTerm>(existing, StringComparer.Ordinal)
            : (Dictionary<string, ArchetypeTerm>)existing;
        merged.Add(key);
        foreach (var (code, term) in terms)
        {
            combined.TryAdd(code, term);
        }

        _ontologyTerms[key] = combined;
    }
}
