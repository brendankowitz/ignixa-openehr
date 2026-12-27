// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using static Ignixa.OpenEhr.Templates.Tests.SyntheticOpt;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// R40e C006: <see cref="OperationalTemplate.TermText"/> answers from an index of the template and component ontologies
/// built once with the template: a lookup reads no ontology, however many components there are. The answer is the one a
/// scan gives: the root's own terms first, only for the template's declared language; then the first ontology, in
/// document order (the template's own, then the components), whose archetype id is the root's and that defines the code
/// in the language, even when that term has no text.
/// </summary>
public class TermTextTests
{
    private const string Other = "openEHR-EHR-COMPOSITION.other.v1";

    [Theory]
    [InlineData(1)]
    [InlineData(64)]
    public void GivenAnyNumberOfComponentOntologies_WhenTermsAreLookedUp_ThenNoOntologyIsReadAfterTheTemplateIsBuilt(int components)
    {
        var counter = new Counter();
        OperationalTemplate template = WithOntologies(
            counter,
            Ontology(RootArchetypeId, "en", ("at0000", "Own ontology")),
            [.. Enumerable.Range(0, components).Select(index => Ontology(index % 2 == 0 ? Other : RootArchetypeId, "de", ("at" + (5000 + index), "Late " + index)))]);
        counter.Reads = 0;

        template.TermText(template.Definition, "at0000", "en").ShouldBe("Own ontology");
        template.TermText(template.Definition, "at" + (5000 + components - 1), "de").ShouldBe(components % 2 == 0 ? "Late " + (components - 1) : null);
        template.TermText(template.Definition, "at9999", "fr").ShouldBeNull();

        counter.Reads.ShouldBe(0);
    }

    [Fact]
    public void GivenATermOnlyInTheLastComponent_WhenLookedUp_ThenItIsFound()
    {
        var template = Parse(ontology: Ontology("ontology", RootArchetypeId, "de", ("at0001", "Erste")), components:
            Ontology("component_ontologies", Other, "de", ("at0002", "Fremd")) + Ontology("component_ontologies", RootArchetypeId, "de", ("at0002", "Spät")));

        template.TermText(template.Definition, "at0002", "de").ShouldBe("Spät");
        template.TermText(template.Definition, "at0003", "de").ShouldBeNull();
        template.TermText(template.Definition, "at0001", "fr").ShouldBeNull();
    }

    [Fact]
    public void GivenOneCodeInSeveralOntologies_WhenLookedUp_ThenTheFirstInDocumentOrderWins()
    {
        var template = Parse(ontology: Ontology("ontology", RootArchetypeId, "de", ("at0001", "Eigene")), components:
            Ontology("component_ontologies", RootArchetypeId, "de", ("at0001", "Erste Komponente"), ("at0002", "Komponente A"))
            + Ontology("component_ontologies", RootArchetypeId, "de", ("at0002", "Komponente B")));

        template.TermText(template.Definition, "at0001", "de").ShouldBe("Eigene");
        template.TermText(template.Definition, "at0002", "de").ShouldBe("Komponente A");
    }

    [Fact]
    public void GivenTheFirstTermOfACodeLacksText_WhenLookedUp_ThenItWinsWithoutText()
    {
        var template = Parse(components:
            Ontology("component_ontologies", RootArchetypeId, "de", ("at0001", null))
            + Ontology("component_ontologies", RootArchetypeId, "de", ("at0001", "Später")));

        template.TermText(template.Definition, "at0001", "de").ShouldBeNull();
    }

    [Fact]
    public void GivenOwnTermDefinitions_WhenLookedUpInTheDeclaredLanguageOrAnother_ThenTheyServeOnlyTheDeclaredOne()
    {
        var template = Parse(ontology: Ontology("ontology", RootArchetypeId, "en", ("at0000", "From the ontology")), components:
            Ontology("component_ontologies", RootArchetypeId, "de", ("at0000", "Aus der Komponente")));

        template.TermText(template.Definition, "at0000", "en").ShouldBe("Own");
        template.TermText(template.Definition, "at0000", "de").ShouldBe("Aus der Komponente");
    }

    [Fact]
    public void GivenNoDeclaredLanguage_WhenLookedUp_ThenOwnTermDefinitionsAreNotUsed()
    {
        string xml = Template(
            termDefinitions: """<term_definitions code="at0000"><items id="text">Own</items></term_definitions>""",
            afterDefinition: Ontology("ontology", RootArchetypeId, "en", ("at0000", "From the ontology")))
            .Replace("<language><terminology_id><value>ISO_639-1</value></terminology_id><code_string>en</code_string></language>", string.Empty, StringComparison.Ordinal);

        var template = Fixtures.ParseXml(xml);

        template.Language.ShouldBeNull();
        template.TermText(template.Definition, "at0000", "en").ShouldBe("From the ontology");
    }

    private static OperationalTemplate Parse(string ontology = "", string components = "") =>
        Fixtures.ParseXml(Template(
            termDefinitions: """<term_definitions code="at0000"><items id="text">Own</items></term_definitions>""",
            afterDefinition: ontology + components));

    private static string Ontology(string element, string archetypeId, string language, params (string Code, string? Text)[] terms) =>
        $"<{element} archetype_id=\"{archetypeId}\"><term_definitions language=\"{language}\">"
        + string.Concat(terms.Select(term => $"<items code=\"{term.Code}\">" + (term.Text is null ? "<items id=\"description\">no text</items>" : $"<items id=\"text\">{term.Text}</items>") + "</items>"))
        + $"</term_definitions></{element}>";

    private static ArchetypeOntology Ontology(string archetypeId, string language, params (string Code, string Text)[] terms) =>
        new(archetypeId, new Dictionary<string, IReadOnlyDictionary<string, ArchetypeTerm>>
        {
            [language] = terms.ToDictionary(term => term.Code, term => new ArchetypeTerm(term.Code, new Dictionary<string, string> { ["text"] = term.Text })),
        });

    /// <summary>The synthetic template's definition with <paramref name="ontology"/> and <paramref name="components"/>, each ontology's languages counted on lookup.</summary>
    private static OperationalTemplate WithOntologies(Counter counter, ArchetypeOntology ontology, ArchetypeOntology[] components)
    {
        var parsed = Fixtures.ParseXml(Template());
        return new OperationalTemplate(
            parsed.TemplateId,
            parsed.Concept,
            parsed.Language,
            parsed.Definition,
            Counted(ontology, counter),
            [.. components.Select(component => Counted(component, counter))],
            [],
            []);
    }

    private static ArchetypeOntology Counted(ArchetypeOntology ontology, Counter counter) =>
        ontology with { TermDefinitions = new CountingLanguages(ontology.TermDefinitions, counter) };

    private sealed class Counter
    {
        public int Reads { get; set; }
    }

    /// <summary>An ontology's languages that count every keyed read; enumerating them (as an index is built) is not counted.</summary>
    private sealed class CountingLanguages(IReadOnlyDictionary<string, IReadOnlyDictionary<string, ArchetypeTerm>> inner, Counter counter)
        : IReadOnlyDictionary<string, IReadOnlyDictionary<string, ArchetypeTerm>>
    {
        public IEnumerable<string> Keys => inner.Keys;

        public IEnumerable<IReadOnlyDictionary<string, ArchetypeTerm>> Values => inner.Values;

        public int Count => inner.Count;

        public IReadOnlyDictionary<string, ArchetypeTerm> this[string key]
        {
            get
            {
                counter.Reads++;
                return inner[key];
            }
        }

        public bool ContainsKey(string key)
        {
            counter.Reads++;
            return inner.ContainsKey(key);
        }

        public bool TryGetValue(string key, [MaybeNullWhen(false)] out IReadOnlyDictionary<string, ArchetypeTerm> value)
        {
            counter.Reads++;
            return inner.TryGetValue(key, out value);
        }

        public IEnumerator<KeyValuePair<string, IReadOnlyDictionary<string, ArchetypeTerm>>> GetEnumerator() => inner.GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
