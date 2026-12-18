// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Sdt.Tests.Compositions.CompositionHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Compositions;

/// <summary>
/// A structure the template collapses (a hidden level: an item tree, a history, an event without a node of its own)
/// that holds nothing the routes below it reach has no field to recreate it, so under the loss policy of design
/// section 6 its nearest addressable owner is written as one fragment, never dropped and never written so that the
/// reader refuses it.
/// </summary>
public partial class CompositionEmptyLevelTests
{
    private const string Case = "cnf/valid_templates/cache/case.opt";
    private const string Base = "\"ctx/language\": \"en\", \"ctx/territory\": \"US\", \"ctx/composer_name\": \"Silvia Blake\", \"ctx/time\": \"2021-01-01T10:00:00Z\"";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAnObservationProtocolWithNoItems_WhenRoundTripped_ThenTheObservationIsItsFragmentInBothShapes(bool nullItems)
    {
        WebTemplate template = Template(Case);
        Rm.Composition composition = ReadFlat(template, $$"""
            { {{Base}}, "case/category|code": "433", "case/category|value": "event", "case/category|terminology": "openehr",
              "case/imaging_examination_result:0/any_event:0/test_name": "CT head",
              "case/imaging_examination_result:0/imaging_quality": "Good" }
            """).Accepted();
        var protocol = (ItemTree)((Observation)composition.Content![0]).Protocol!;
        protocol.Items = nullItems ? null : [];

        string flat = WriteFlat(template, composition);

        Raw(flat).ShouldBe(["case/imaging_examination_result:0|raw"]);
        Canonical(ReadFlat(template, flat).Accepted()).ShouldBe(Canonical(composition));
        Canonical(ReadStructured(template, WriteStructured(template, composition)).Accepted()).ShouldBe(Canonical(composition));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAnEventWhoseDataHasNoItems_WhenRoundTripped_ThenTheObservationIsItsFragmentInBothShapes(bool nullItems)
    {
        const string composition = "query/minimal_observation_1.composition.json";
        WebTemplate template = Template("cnf/valid_templates/" + CnfRoundTripTests.Manifest.Single(entry => entry.Composition == composition).Opt);
        Rm.Composition source = Parse(Text("cnf-compositions/" + composition));
        var data = (ItemTree)((Observation)source.Content![0]).Data!.Events![0].Data!;
        data.Items = nullItems ? null : [];

        string flat = WriteFlat(template, source);

        Raw(flat).ShouldBe(
        [
            "minimal_observation.en.v1/_archetype_details|raw",
            "minimal_observation.en.v1/minimal:0|raw",
            "minimal_observation.en.v1/context/_participation:0|raw",
        ]);
        Canonical(ReadFlat(template, flat).Accepted()).ShouldBe(Canonical(source));
        Canonical(ReadStructured(template, WriteStructured(template, source)).Accepted()).ShouldBe(Canonical(source));
    }

    /// <summary>
    /// For every CNF candidate the writer accepts, each list of each hidden level (an object on the way to a template
    /// node that is not one itself) is emptied in turn: in either shape the write is refused, or it is read back with
    /// canonical equality. A successful write that loses the level, or that its own reader refuses, fails.
    /// </summary>
    [Theory]
    [MemberData(nameof(Candidates))]
    public void GivenACnfCompositionWithAHiddenLevelEmptied_WhenWritten_ThenTheWriteIsRefusedOrReadBackEqual(string composition)
    {
        WebTemplate template = Template("cnf/valid_templates/" + CnfRoundTripTests.Manifest.Single(entry => entry.Composition == composition).Opt);
        string canonical = Text("cnf-compositions/" + composition);
        if (!Writes(template, Parse(canonical)))
        {
            return;
        }

        int count = HiddenLists(template, Parse(canonical)).Count;
        var losses = new List<string>();
        for (int index = 0; index < count; index++)
        {
            foreach (bool structured in new[] { false, true })
            {
                Rm.Composition mutant = Parse(canonical);
                (string path, IList list) = HiddenLists(template, mutant)[index];
                list.Clear();
                if (Outcome(template, mutant, structured) is { } loss)
                {
                    losses.Add($"{path} {(structured ? "STRUCTURED" : "FLAT")}: {loss}");
                }
            }
        }

        string.Join(" | ", losses).ShouldBe(string.Empty);
    }

    /// <summary>
    /// The same guard over root spellings: every CNF candidate the writer accepts is written under its template re-rooted
    /// so that the root id, and separately the EHRbase root spelling, is the reserved <c>ctx</c>. Each re-rooted template
    /// is first shown to be one its reader refuses; in either shape the write is then refused, or read back with
    /// canonical equality. A successful write that its own reader refuses fails.
    /// </summary>
    [Theory]
    [MemberData(nameof(Candidates))]
    public void GivenACnfCompositionUnderAReservedRootSpelling_WhenWritten_ThenTheWriteIsRefusedOrReadBackEqual(string composition)
    {
        string opt = "cnf/valid_templates/" + CnfRoundTripTests.Manifest.Single(entry => entry.Composition == composition).Opt;
        WebTemplate template = Template(opt);
        string canonical = Text("cnf-compositions/" + composition);
        if (!Writes(template, Parse(canonical)))
        {
            return;
        }

        var losses = new List<string>();
        foreach ((string spelling, string templateId, string xml) in Rerooted(Text(opt), template.TemplateId))
        {
            WebTemplate rerooted = WebTemplateGenerator.Generate(OptFixtures.Parse(xml));
            ReadFlat(rerooted, "{}").Refused().Code.ShouldBe("unsupported-template", spelling);
            foreach (bool structured in new[] { false, true })
            {
                // Archetyped nodes below the root may repeat the template id (EHRbase's canonical does): all carry the new one.
                Rm.Composition source = Parse(canonical.Replace($"\"{template.TemplateId}\"", $"\"{templateId}\"", StringComparison.Ordinal));
                if (Outcome(rerooted, source, structured) is { } loss)
                {
                    losses.Add($"{spelling} {(structured ? "STRUCTURED" : "FLAT")}: {loss}");
                }
            }
        }

        string.Join(" | ", losses).ShouldBe(string.Empty);
    }

    /// <summary>The emptying guard's coverage: the hidden lists it empties across the candidates the writer accepts.</summary>
    [Fact]
    public void GivenTheCnfCandidatesTheWriterAccepts_WhenTheirHiddenListsAreCounted_ThenThereAre42()
    {
        int total = 0;
        foreach ((string composition, string opt) in CnfRoundTripTests.Manifest)
        {
            WebTemplate template = Template("cnf/valid_templates/" + opt);
            Rm.Composition source = Parse(Text("cnf-compositions/" + composition));
            total += Writes(template, source) ? HiddenLists(template, source).Count : 0;
        }

        total.ShouldBe(42);
    }

    public static TheoryData<string> Candidates => [.. CnfRoundTripTests.Manifest.Select(entry => entry.Composition)];

    private static string[] Raw(string flat) => [.. CompositionWriteTests.Keys(flat).Where(key => key.EndsWith("|raw", StringComparison.Ordinal))];

    /// <summary>
    /// The OPT text <paramref name="xml"/> of template <paramref name="templateId"/> re-rooted on <c>ctx</c> twice, each
    /// with the template id its compositions then carry: every element naming the template id renamed (the root id), and
    /// the text of the root archetype's own term, the definition's last term definition of its node id, replaced (the
    /// EHRbase spelling; the template id unchanged).
    /// </summary>
    private static IEnumerable<(string Spelling, string TemplateId, string Xml)> Rerooted(string xml, string templateId)
    {
        yield return ("root id", "ctx", Regex.Replace(xml, @"(<template_id>\s*<value>)" + Regex.Escape(templateId) + "(</value>)", "${1}ctx${2}"));

        string nodeId = OptFixtures.Parse(xml).Definition.NodeId!;
        int term = xml.LastIndexOf($"<term_definitions code=\"{nodeId}\">", xml.LastIndexOf("</definition>", StringComparison.Ordinal), StringComparison.Ordinal);
        yield return ("root term", templateId, xml[..term] + RootTermText().Replace(xml[term..], "${1}ctx${2}", 1));
    }

    private static bool Writes(WebTemplate template, Rm.Composition composition)
    {
        try
        {
            WriteFlat(template, composition);
            return true;
        }
        catch (SdtWriteException)
        {
            return false;
        }
    }

    /// <summary>Null when the write is refused or reads back equal; otherwise what went wrong.</summary>
    private static string? Outcome(WebTemplate template, Rm.Composition composition, bool structured)
    {
        string written;
        try
        {
            written = structured ? WriteStructured(template, composition) : WriteFlat(template, composition);
        }
        catch (SdtWriteException)
        {
            return null;
        }

        SdtReadResult read = structured ? ReadStructured(template, written) : ReadFlat(template, written);
        if (!read.IsSuccess)
        {
            return $"read refused {read.Issues[0].Code} {read.Issues[0].Path}";
        }

        return Canonical(read.Composition) == Canonical(composition) ? null : "read back unequal";
    }

    /// <summary>
    /// The populated lists of every hidden level of <paramref name="composition"/>, in a deterministic walk order, each
    /// with its AQL-like path: a hidden level is an object whose path no template node has but some node's path extends.
    /// </summary>
    private static List<(string Path, IList List)> HiddenLists(WebTemplate template, Rm.Composition composition)
    {
        HashSet<string> nodes = [.. template.Tree.SelfAndDescendants().Select(node => NamePredicate().Replace(node.AqlPath, "[$1]")).Where(path => path.Length > 0)];
        var found = new List<(string Path, IList List)>();
        Visit(composition, string.Empty);
        return found;

        void Visit(object value, string path)
        {
            if (!RmTypeRegistry.TryGetByClrType(value.GetType(), out RmTypeInfo? info))
            {
                return;
            }

            bool hidden = path.Length > 0 && !nodes.Contains(path) && nodes.Any(node => node.StartsWith(path + "/", StringComparison.Ordinal));
            foreach (RmAttributeInfo attribute in info.Attributes)
            {
                switch (attribute.Get(value))
                {
                    case null or string:
                        break;
                    case IList list:
                        if (hidden && list.Count > 0)
                        {
                            found.Add((path + "/" + attribute.Name, list));
                        }

                        foreach (object? item in list)
                        {
                            if (item is not null)
                            {
                                Visit(item, Step(path, attribute.Name, item));
                            }
                        }

                        break;
                    case var member when !member.GetType().IsValueType:
                        Visit(member, Step(path, attribute.Name, member));
                        break;
                }
            }
        }

        static string Step(string path, string attribute, object member) =>
            path + "/" + attribute + (member is Locatable { ArchetypeNodeId: { } id } ? "[" + id + "]" : string.Empty);
    }

    [GeneratedRegex(@"\[([^\],]+),[^\]]*\]")]
    private static partial Regex NamePredicate();

    [GeneratedRegex("""(<items id="text">)[^<]*(</items>)""")]
    private static partial Regex RootTermText();
}
