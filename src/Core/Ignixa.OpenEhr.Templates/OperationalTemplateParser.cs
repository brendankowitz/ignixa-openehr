// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Ignixa.OpenEhr.Templates;

/// <summary>Parses OPT 1.4 XML (ITS-XML <c>Template.xsd</c>) into an <see cref="OperationalTemplate"/>.</summary>
/// <remarks>
/// The parser checks syntax only: well-formedness, the openEHR root element, the child elements each
/// type allows, single-valued elements occurring at most once, required elements, well-formed
/// <c>xsi:type</c> QNames, constraint and expression nesting of at most 64 levels (and template
/// <c>default_value</c> data at most 64 elements deep), and the lexical form of numbers, booleans,
/// intervals and ISO 8601 values. Semantic rules (for example a non-empty
/// concept, or occurrences within cardinality) are left to template validation. Template metadata
/// (<c>description</c>, <c>annotations</c>, <c>view</c> and similar) is skipped. Template-level overrides
/// (<c>constraints</c>, schema-shaped or legacy default-only) are syntax-checked; only their default values
/// are kept, unapplied, in <see cref="OperationalTemplate.DefaultValues"/>, and each override attribute, or
/// header-only override, is reported as an unapplied warning.
/// DTDs are prohibited and no external resources are resolved. Errors are thrown; content the parser
/// accepts but cannot represent (constraint objects outside any <c>C_ATTRIBUTE</c>, override attributes) is
/// type-checked, not applied, and reported as a warning in <see cref="OperationalTemplate.Issues"/>. Every
/// returned collection is read-only all the way down, so a parsed template can be shared across threads.
/// </remarks>
public static class OperationalTemplateParser
{
    private const int MaxRetainedDefaultCharacters = 4 * 1024 * 1024;
    private const int MaxDefaultNamespaces = 128;

    private static readonly HashSet<string> OpenEhrNamespaces = new(StringComparer.Ordinal)
    {
        "http://schemas.openehr.org/v1",
        "http://schemas.openehr.org/v2",
    };

    private static readonly OptShape TemplateShape = new(
        ["language", "template_id", "concept", "definition", "ontology", "constraints"],
        repeated: ["component_ontologies"],
        skipped: ["is_controlled", "description", "revision_history", "uid", "annotations", "view"]);

    // ITS-XML T_CONSTRAINT / T_ATTRIBUTE. Their T_COMPLEX_OBJECT children are read by ConstraintReader.ReadTemplateObject.
    private static readonly OptShape ConstraintsShape = new([], repeated: ["attributes"]);

    private static readonly OptShape ConstraintAttributeShape = new(["rm_attribute_name", "differential_path"], repeated: ["children"]);

    private static readonly OptShape OntologyShape = new(
        [],
        repeated: ["term_definitions"],
        skipped: ["constraint_definitions", "term_bindings", "constraint_bindings"]);

    private static readonly OptShape TermDefinitionsShape = new([], repeated: ["items"]);

    /// <summary>
    /// The default limit, in characters, on the XML document <see cref="Parse(Stream)"/> reads: 50 Mi
    /// characters, far above any real OPT (the CNF corpus is under 1 Mi) but finite.
    /// </summary>
    public const long DefaultMaxCharactersInDocument = 50L * 1024 * 1024;

    /// <summary>
    /// Parses an OPT from <paramref name="stream"/>, which is read but not closed, reading at most
    /// <see cref="DefaultMaxCharactersInDocument"/> characters.
    /// </summary>
    /// <param name="stream">The OPT XML.</param>
    /// <returns>The parsed template, with any non-fatal findings in <see cref="OperationalTemplate.Issues"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is <see langword="null"/>.</exception>
    /// <exception cref="OperationalTemplateParseException">
    /// The XML is malformed, longer than the limit, or not a syntactically valid OPT; the exception carries
    /// the reason and the 1-based line and position of the offending node (the XML parser's position for
    /// malformed XML, and 0 for XML over the limit).
    /// </exception>
    public static OperationalTemplate Parse(Stream stream) => Parse(stream, DefaultMaxCharactersInDocument);

    /// <summary>Parses an OPT from <paramref name="stream"/>, which is read but not closed.</summary>
    /// <param name="stream">The OPT XML.</param>
    /// <param name="maxCharactersInDocument">
    /// The most characters of XML to read, entity-expanded text and markup included
    /// (<see cref="XmlReaderSettings.MaxCharactersInDocument"/>). Reading stops with an error once it is
    /// exceeded, so memory use is bounded for untrusted input. Must be positive; there is no unlimited value.
    /// </param>
    /// <returns>The parsed template, with any non-fatal findings in <see cref="OperationalTemplate.Issues"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxCharactersInDocument"/> is zero or negative.</exception>
    /// <exception cref="OperationalTemplateParseException">
    /// The XML is malformed, longer than <paramref name="maxCharactersInDocument"/>, or not a syntactically
    /// valid OPT, or the retained default XML exceeds its limits; the exception carries the reason and the
    /// 1-based line and position of the offending node
    /// (the XML parser's position for malformed XML, and 0 for XML over the limit).
    /// </exception>
    public static OperationalTemplate Parse(Stream stream, long maxCharactersInDocument) =>
        Parse(stream, maxCharactersInDocument, new DiagnosticBudget());

    internal static OperationalTemplate Parse(Stream stream, long maxCharactersInDocument, DiagnosticBudget budget)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCharactersInDocument);
        var document = Load(stream, maxCharactersInDocument, budget);
        document.AddAnnotation(budget);
        document.AddAnnotation(new Dictionary<string, string>(StringComparer.Ordinal));
        var root = document.Root!;
        if (!OpenEhrNamespaces.Contains(root.Name.NamespaceName) || root.Name.LocalName != "template")
        {
            throw OptElement.Error(root, $"root element must be 'template' in an openEHR namespace, not '{{{root.Name.NamespaceName}}}{root.Name.LocalName}'");
        }

        var template = new OptElement(root, TemplateShape);
        var language = template.Optional("language") is { } lang ? ConstraintReader.ReadCodePhrase(lang) : null;
        var templateId = ConstraintReader.ReadObjectId(template.Required("template_id"));
        var concept = template.RequiredText("concept");
        var issues = new List<OperationalTemplateIssue>();
        var definition = ConstraintReader.ReadDefinition(template.Required("definition"), issues);
        var ontology = template.Optional("ontology") is { } own ? ReadOntology(own) : null;
        var components = template.Many("component_ontologies").Select(ReadOntology).ToReadOnlyList();
        var defaultValues = template.Optional("constraints") is { } constraints
            ? ReadDefaultValues(constraints, issues, (int)Math.Min(maxCharactersInDocument, MaxRetainedDefaultCharacters))
            : [];
        var ordered = issues.OrderBy(i => i.LineNumber).ThenBy(i => i.LinePosition).ToReadOnlyList();
        return new OperationalTemplate(templateId, concept, language, definition, ontology, components, ordered, defaultValues);
    }

    private static IReadOnlyList<TemplateDefaultValue> ReadDefaultValues(
        XElement element, List<OperationalTemplateIssue> issues, int remainingCharacters)
    {
        var values = new List<TemplateDefaultValue>();
        var inheritedDeclarations = new Dictionary<XElement, XAttribute[]>();
        foreach (var attribute in new OptElement(element, ConstraintsShape).Many("attributes").Select(a => new OptElement(a, ConstraintAttributeShape)))
        {
            var rmAttributeName = attribute.RequiredText("rm_attribute_name").Trim();
            var differentialPath = attribute.RequiredText("differential_path").Trim();
            foreach (var child in attribute.Many("children"))
            {
                if (ConstraintReader.ReadTemplateObject(child, rmAttributeName, differentialPath, issues) is { } value)
                {
                    var type = XsiType.Resolve(value);
                    var xml = SelfContainedXml(value, remainingCharacters, inheritedDeclarations);
                    remainingCharacters -= xml.Length;
                    values.Add(new TemplateDefaultValue(differentialPath, rmAttributeName, type, xml));
                }
            }
        }

        return values.ToReadOnlyList();
    }

    // Namespace declarations in scope from ancestors are copied onto the element so QName values such as a
    // prefixed xsi:type still resolve when the XML is read on its own. The nearest declaration of a prefix wins.
    // Line breaks are entitized so that a carriage return the source wrote as a character reference survives
    // a reparse instead of being normalized to a line feed.
    private static string SelfContainedXml(
        XElement element, int remainingCharacters, Dictionary<XElement, XAttribute[]> inheritedDeclarations)
    {
        var copy = new XElement(element);
        var prefixes = copy.Attributes().Where(a => a.IsNamespaceDeclaration).Select(a => a.Name).ToHashSet();
        CheckNamespaceCount(prefixes.Count);
        foreach (var ancestor in element.Ancestors())
        {
            if (!inheritedDeclarations.TryGetValue(ancestor, out var declarations))
            {
                declarations = ancestor.Attributes().Where(a => a.IsNamespaceDeclaration).Take(MaxDefaultNamespaces + 1).ToArray();
                CheckNamespaceCount(declarations.Length);
                inheritedDeclarations.Add(ancestor, declarations);
            }

            foreach (var declaration in declarations)
            {
                if (prefixes.Add(declaration.Name))
                {
                    CheckNamespaceCount(prefixes.Count);
                    copy.Add(new XAttribute(declaration.Name, declaration.Value));
                }
            }
        }

        var settings = new XmlWriterSettings { OmitXmlDeclaration = true, NewLineHandling = NewLineHandling.Entitize };
        using var text = new DefaultXmlWriter(element, remainingCharacters);
        using (var writer = XmlWriter.Create(text, settings))
        {
            copy.WriteTo(writer);
        }

        return text.ToString();

        void CheckNamespaceCount(int count)
        {
            if (count > MaxDefaultNamespaces)
            {
                throw OptElement.Error(element, "A template default value exceeds the in-scope namespace limit.");
            }
        }
    }

    private sealed class DefaultXmlWriter(XElement element, int limit) : StringWriter(CultureInfo.InvariantCulture)
    {
        public override void Write(char value)
        {
            CheckLength(1);
            base.Write(value);
        }

        public override void Write(char[] buffer, int index, int count)
        {
            CheckLength(count);
            base.Write(buffer, index, count);
        }

        public override void Write(ReadOnlySpan<char> buffer)
        {
            CheckLength(buffer.Length);
            base.Write(buffer);
        }

        public override void Write(string? value)
        {
            CheckLength(value?.Length ?? 0);
            base.Write(value);
        }

        private void CheckLength(int count)
        {
            if (count > limit - GetStringBuilder().Length)
            {
                throw OptElement.Error(element, "Template default values exceed the retained XML character limit.");
            }
        }
    }

    private static XDocument Load(Stream stream, long maxCharactersInDocument, DiagnosticBudget budget)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            CloseInput = false,
            MaxCharactersInDocument = maxCharactersInDocument,
        };
        try
        {
            using var reader = XmlReader.Create(stream, settings);
            return XDocument.Load(reader, LoadOptions.SetLineInfo);
        }
        catch (XmlException e)
        {
            DiagnosticText reason = $"{e.Message}";
            var inner = e.Message.Length <= DiagnosticField.Limit ? e : new XmlException("Malformed XML.", null, e.LineNumber, e.LinePosition);
            throw ParserDiagnostics.Error(budget, reason, e.LineNumber, e.LinePosition, inner);
        }
    }

    private static ArchetypeOntology ReadOntology(XElement element)
    {
        var ontology = new OptElement(element, OntologyShape);
        var languages = new Dictionary<string, IReadOnlyDictionary<string, ArchetypeTerm>>(StringComparer.Ordinal);
        foreach (var definitions in ontology.Many("term_definitions"))
        {
            var terms = new OptElement(definitions, TermDefinitionsShape);
            var language = terms.RequiredAttribute("language");
            if (!languages.TryAdd(language, ConstraintReader.ReadTerms(terms.Many("items"))))
            {
                throw OptElement.Error(definitions, $"duplicate term definitions for language '{language}'");
            }
        }

        return new ArchetypeOntology(ontology.RequiredAttribute("archetype_id"), languages.ToReadOnlyDictionary());
    }
}
