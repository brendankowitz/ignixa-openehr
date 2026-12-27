// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>
/// Every generation limit at its boundary (design E): the amount a successful run used passes, one less is refused
/// with the limit's code and no web template.
/// </summary>
public class WebTemplateGeneratorBudgetTests
{
    /// <summary>The longest identifier the OPT parser accepts, in UTF-16 code units.</summary>
    private const int IdentifierLimit = 256;

    private const string ShapesClusterId = "openEHR-EHR-CLUSTER.sdt_shapes.v1";

    [Fact]
    public void GivenBloodPressure_WhenDepthLimitIsWhatItNeeds_ThenItGeneratesAndOneLessIsRefused()
    {
        var need = Usage(OptFixtures.BloodPressure).Depth;

        need.ShouldBe(6);
        AssertBoundary(OptFixtures.BloodPressure, need, limit => new WebTemplateOptions { MaxDepth = limit }, "depth-limit");
    }

    [Fact]
    public void GivenBloodPressure_WhenNodeLimitIsWhatItNeeds_ThenItGeneratesAndOneLessIsRefused()
    {
        var need = Usage(OptFixtures.BloodPressure).Nodes;

        need.ShouldBeGreaterThan(WebTemplateTrees.Generate(OptFixtures.BloodPressure).Tree.SelfAndDescendants().Count());
        AssertBoundary(OptFixtures.BloodPressure, need, limit => new WebTemplateOptions { MaxNodes = limit }, "node-limit");
    }

    [Fact]
    public void GivenBloodPressure_WhenWorkLimitIsWhatItNeeds_ThenItGeneratesAndOneLessIsRefused()
    {
        var need = Usage(OptFixtures.BloodPressure).WorkUnits;

        AssertBoundary(OptFixtures.BloodPressure, need, limit => new WebTemplateOptions { MaxWorkUnits = limit }, "work-limit");
    }

    [Fact]
    public void GivenBloodPressure_WhenTextLimitIsWhatItNeeds_ThenItGeneratesAndOneLessIsRefused()
    {
        var need = Usage(OptFixtures.BloodPressure).TextCharacters;
        var template = OptFixtures.Load(OptFixtures.BloodPressure);

        Should.NotThrow(() => WebTemplateGenerator.Generate(template, new WebTemplateOptions { MaxTextCharacters = need }));
        WebTemplateTrees.Refusal(template, new WebTemplateOptions { MaxTextCharacters = need - 1 }).Code.ShouldBe("text-limit");
    }

    [Fact]
    public void GivenReferenceChains_WhenTheLongestFollowsAsManyReferencesAsTheResolverAllows_ThenItGeneratesAndOneMoreIsRefused()
    {
        const int need = WebTemplateReferences.MaxReferenceHops;

        var template = WebTemplateGenerator.Generate(ReferenceChain(need));
        var issue = WebTemplateTrees.Refusal(ReferenceChain(need + 1));

        template.ByPath(OptXml.Cluster + $"/items[at1{need:D3}]/value").RmType.ShouldBe("DV_TEXT");
        issue.ShouldBe(new WebTemplateIssue(OptXml.Cluster + "/items", "reference-limit", "An internal reference follows more references than the limit allows."));
    }

    [Fact]
    public void GivenAClusterArchetypeIdUpToTheIdentifierLimit_WhenGenerated_ThenItsPathsCarryItAndOneCharacterMoreIsRefusedAtParse()
    {
        // An archetype id is an identifier of at most 256 characters, so it no longer reaches the archetype path limit on
        // its own: that limit's boundary is pinned by a name predicate (below) and by nested node ids (WebTemplateStagingTests).
        var concept = IdentifierLimit - "openEHR-EHR-CLUSTER.".Length - ".v1".Length;
        var archetypeId = "openEHR-EHR-CLUSTER." + new string('x', concept) + ".v1";

        var longest = WebTemplateGenerator.Generate(OptFixtures.Parse(ShapesWithClusterConcept(concept)));

        longest.Tree.SelfAndDescendants().ShouldContain(node => node.AqlPath.Contains(archetypeId, StringComparison.Ordinal));
        Should.Throw<OperationalTemplateParseException>(() => OptFixtures.Parse(ShapesWithClusterConcept(concept + 1)))
            .Reason.ShouldBe("'archetype_id' exceeds the maximum length of 256 characters");
    }

    [Fact]
    public void GivenComponentOntologiesThatRepeatAnArchetypeId_WhenGenerated_ThenIndexingTheirTermsIsChargedBeforeAnyNode()
    {
        const int terms = 500;
        const string unused = "openEHR-EHR-CLUSTER.sdt_unused.v1";
        var merged = InlineCluster(OptXml.Ontology(unused, "en", Terms("1", terms)) + OptXml.Ontology(unused, "en", Terms("2", terms)));

        var need = Work(merged);

        // One unit per ontology and per language of each; merging the second into the first copies the first's terms once and adds each of its own.
        (need - Work(InlineCluster())).ShouldBe(2 + 2 + terms + terms);
        AssertWorkBoundary(merged, need);
        var refusal = WebTemplateTrees.Refusal(merged, new WebTemplateOptions { MaxWorkUnits = 2 + 2 + terms + terms - 1 });
        refusal.ShouldBe(new WebTemplateIssue("/", "work-limit", "The web template work limit was exceeded."));
    }

    [Fact]
    public void GivenManyTemplateDefaultsThatMatchNoNode_WhenGenerated_ThenIndexingThemByPathIsChargedBeforeAnyNode()
    {
        const int defaults = 300;
        var constraints = string.Concat(Enumerable.Range(0, defaults).Select(index =>
            "<attributes><rm_attribute_name>value</rm_attribute_name>"
            + "<children><default_value xsi:type=\"DV_COUNT\"><magnitude>7</magnitude></default_value></children>"
            + $"<differential_path>[openEHR-EHR-COMPOSITION.sdt_inline.v1]/content[{OptXml.ClusterId}]/items[at9{index:D3}]</differential_path></attributes>"));
        var template = InlineCluster(constraints: constraints);
        var indexing = template.DefaultValues.Sum(value => 1 + value.DifferentialPath.Length + value.RmAttributeName.Length);

        var need = Work(template);

        // One unit per default plus one per character its canonical path is built from.
        template.DefaultValues.Count.ShouldBe(defaults);
        (need - Work(InlineCluster())).ShouldBe(indexing);
        AssertWorkBoundary(template, need);
        WebTemplateTrees.Refusal(template, new WebTemplateOptions { MaxWorkUnits = indexing - 1 })
            .ShouldBe(new WebTemplateIssue("/", "work-limit", "The web template work limit was exceeded."));
    }

    [Fact]
    public void GivenReferenceWhoseTargetPathPassesManySiblings_WhenGenerated_ThenTheResolverWorkIsCharged()
    {
        const int siblings = 200;
        var single = ReferenceWork(siblings);
        var doubled = ReferenceWork(2 * siblings);

        // Per sibling on the target path, the resolver passes it once resolving the reference.
        (doubled - single).ShouldBe(siblings);
        var template = ReferenceThroughSiblings(siblings, withReference: true);
        AssertWorkBoundary(template, Work(template));
    }

    [Fact]
    public void GivenANamePredicateWhoseEscapedNameReachesThePathLimit_WhenGenerated_ThenItPassesAndOneCharacterMoreIsRefused()
    {
        // Each quote is written escaped as two characters, so the limit is reached by the escaped length of the name.
        var shortest = WebTemplateGenerator.Generate(NamedTwice("'")).Tree.SelfAndDescendants().Max(node => node.AqlPath.Length);
        var extra = ArchetypePath.MaxLength - shortest;
        var quotes = new string('\'', extra / 2);
        var name = quotes + new string('x', extra - (2 * quotes.Length));

        var longest = WebTemplateGenerator.Generate(NamedTwice("'" + name));
        longest.Tree.SelfAndDescendants().Max(node => node.AqlPath.Length).ShouldBe(ArchetypePath.MaxLength);

        var issue = WebTemplateTrees.Refusal(NamedTwice("'" + name + "x"));
        issue.Code.ShouldBe("path-limit");
        issue.Path.Length.ShouldBe(WebTemplateIssue.MaxPathLength);
        issue.Path.ShouldStartWith(OptXml.Cluster + "/items[at0001,'\\'\\'");
    }

    [Fact]
    public void GivenANamePredicateFarPastThePathLimit_WhenGenerated_ThenItIsRefusedWithoutBuildingThePath()
    {
        const int length = 4 * 1024 * 1024;
        var template = NamedTwice(new string('x', length));
        WebTemplateGenerator.Generate(NamedTwice("warm-up"));

        var before = GC.GetAllocatedBytesForCurrentThread();
        var refusal = Should.Throw<WebTemplateGenerationException>(() => WebTemplateGenerator.Generate(template));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        refusal.Issue.Code.ShouldBe("path-limit");

        // The path would hold the 4 Mi character name (8 MiB of UTF-16); the refusal allocates less than half of that.
        allocated.ShouldBeLessThan(length);
    }

    [Fact]
    public void GivenTermBindingKeysAtTheIdentifierLimit_WhenGenerated_ThenHashingThemCostsWhatShortKeysDoAndOneCharacterMoreIsRefusedAtParse()
    {
        const int limit = IdentifierLimit;
        var shortKeys = Bound("SNOMED-CT", "at9999");
        var longKeys = Bound(new string('S', limit), new string('a', limit));

        var need = Work(longKeys);

        // Hashing a key is charged one unit per whole KiB of it; an identifier of at most 256 characters has none.
        need.ShouldBe(Work(shortKeys));
        AssertWorkBoundary(longKeys, need);
        Should.Throw<OperationalTemplateParseException>(() => Bound(new string('S', limit + 1), "at9999"))
            .Reason.ShouldBe("'terminology' exceeds the maximum length of 256 characters");
        Should.Throw<OperationalTemplateParseException>(() => Bound("SNOMED-CT", new string('a', limit + 1)))
            .Reason.ShouldBe("'code' exceeds the maximum length of 256 characters");
    }

    [Fact]
    public void GivenAnOwnersUnmatchedTermBindings_WhenItsBindingsAreIndexed_ThenEachIsPaidOneUnitFromTheirCount()
    {
        static OperationalTemplate WithUnmatched(int count) =>
            OptFixtures.Parse(OptXml.Composition(OptXml.Root(
                "CLUSTER",
                OptXml.ClusterId,
                OptXml.Multiple("items", OptXml.Element("at0001")),
                OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Text")
                    + OptXml.TermBindings("SNOMED-CT", [("at0001", "1"), .. Enumerable.Range(0, count).Select(i => ($"at9{i:000}", "2"))]))));

        // The lookup of the owner's bindings by code is built once; it is paid one unit per binding, from their count,
        // before any binding is read (each code is at most 256 characters, so no KiB unit applies).
        (Work(WithUnmatched(17)) - Work(WithUnmatched(1))).ShouldBe(16);
        AssertWorkBoundary(WithUnmatched(17), Work(WithUnmatched(17)));
    }

    [Fact]
    public void GivenManyReferencesToOneTransitionWithUnreadAttributes_WhenGenerated_ThenEachAttributeIsVisitedOnceForAllOfThem()
    {
        var state = OptXml.CodePhrase("openehr", "532");
        int PerEightReferences(int unread) => Work(SharedTransition(16, state, unread)) - Work(SharedTransition(8, state, unread));

        // The references share one constraint, whose attributes the web template does not represent: each is reported once
        // per name, and visited once whatever the number of references, so its unread attributes add no work per reference.
        (PerEightReferences(32) - PerEightReferences(0)).ShouldBe(0);
        AssertWorkBoundary(SharedTransition(16, state, 32), Work(SharedTransition(16, state, 32)));
    }

    [Fact]
    public void GivenACurrentStateOfManyCodePhrasesWithoutCodes_WhenTheStatesOfManyReferencesToItsTransitionAreCollected_ThenEachObjectIsChargedOnce()
    {
        static string Empty(int count) => string.Concat(Enumerable.Repeat(OptXml.CodePhrase("openehr"), count));

        // The careflow step's own work: the template with the step, less the template without it.
        int Careflow(int references, int phrases) => Work(SharedTransition(references, Empty(phrases))) - Work(SharedTransition(references, Empty(phrases), careflow: false));

        // Collecting the step's current states visits every object of the state's defining_code, though none lists a code,
        // one unit each; and once for the transition's constraint, which the references share.
        (Careflow(8, 64) - Careflow(8, 1)).ShouldBe(63);
        ((Careflow(16, 64) - Careflow(8, 64)) - (Careflow(16, 1) - Careflow(8, 1))).ShouldBe(0);
        AssertWorkBoundary(SharedTransition(16, Empty(64)), Work(SharedTransition(16, Empty(64))));
    }

    [Fact]
    public void GivenAStateCodeAtTheIdentifierLimitInATransitionManyReferencesShare_WhenItIsGivenToTheCareflowStep_ThenEachHashCostsWhatAShortCodesDoes()
    {
        const int limit = IdentifierLimit;
        static string Code(int length) => OptXml.CodePhrase("openehr", new string('5', length));

        // The careflow step's own work: the template with the step, less the template without it.
        int Careflow(int references, int length) => Work(SharedTransition(references, Code(length))) - Work(SharedTransition(references, Code(length), careflow: false));

        // Every transition that lists the step gives it its states, each code hashed to keep it once, charged one more unit
        // per whole KiB of it: a code of at most 256 characters, the parser's limit, has none.
        ((Careflow(16, limit) - Careflow(8, limit)) - (Careflow(16, 4) - Careflow(8, 4))).ShouldBe(0);
        AssertWorkBoundary(SharedTransition(16, Code(limit)), Work(SharedTransition(16, Code(limit))));
        Should.Throw<OperationalTemplateParseException>(() => SharedTransition(8, Code(limit + 1)))
            .Reason.ShouldBe("'code_list' exceeds the maximum length of 256 characters");
    }

    [Fact]
    public void GivenADurationPatternOfManyKiB_WhenGenerated_ThenNormalizingItIsChargedOneUnitPerKiB()
    {
        const int kib = 8;
        var shortPattern = DurationPattern("PYMWDTHMS");
        var longPattern = DurationPattern("PT" + new string('s', (kib * 1024) - 2));

        var need = Work(longPattern);

        // The pattern is upper-cased and split into its date and time designators, then scanned once per field.
        (need - Work(shortPattern)).ShouldBe(kib);
        AssertWorkBoundary(longPattern, need);
    }

    private static WebTemplateUsage Usage(string file) => WebTemplateTrees.Generate(file).Usage;

    /// <summary>
    /// An action whose <c>ism_transition</c> holds the transition <c>at0002</c>, then <paramref name="references"/> internal
    /// references to it, which share its constraint. Its current state's <c>defining_code</c> holds <paramref name="states"/>
    /// (code phrases); with <paramref name="careflow"/> it has the local careflow step <c>at0003</c>, and it constrains
    /// <paramref name="unread"/> further attributes the web template does not represent.
    /// </summary>
    private static OperationalTemplate SharedTransition(int references, string states, int unread = 0, bool careflow = true)
    {
        var others = string.Concat(Enumerable.Range(0, unread).Select(index => OptXml.Single("unread" + index.ToString(System.Globalization.CultureInfo.InvariantCulture), string.Empty)));
        var transition = OptXml.Complex(
            "ISM_TRANSITION",
            "at0002",
            OptXml.Single("current_state", OptXml.Complex("DV_CODED_TEXT", string.Empty, OptXml.Single("defining_code", states, 1, 1), lower: 1), lower: 1, upper: 1)
            + (careflow ? OptXml.Single("careflow_step", OptXml.CodedText("local", "at0003")) : string.Empty)
            + others);
        var copies = string.Concat(Enumerable.Range(0, references).Select(index => OptXml.Reference("ISM_TRANSITION", $"at1{index:D3}", "/ism_transition[at0002]")));
        return OptFixtures.Parse(OptXml.Composition(OptXml.Root(
            "ACTION",
            "openEHR-EHR-ACTION.sdt_inline.v1",
            OptXml.Single("ism_transition", transition + copies, lower: 1, upper: 1),
            OptXml.Term("at0000", "Inline action") + OptXml.Term("at0002", "First") + OptXml.Term("at0003", "Planned"))));
    }

    /// <summary>The inline cluster with one element whose duration value has the pattern <paramref name="pattern"/>.</summary>
    private static OperationalTemplate DurationPattern(string pattern) =>
        OptFixtures.Parse(OptXml.Template(
            OptXml.Complex(
                "ELEMENT",
                "at0001",
                OptXml.Single("value", OptXml.Complex(
                    "DV_DURATION",
                    string.Empty,
                    OptXml.Single("value", $"""<children xsi:type="C_PRIMITIVE_OBJECT"><rm_type_name>DURATION</rm_type_name>{OptXml.Occurrences(1, 1)}<node_id /><item xsi:type="C_DURATION"><pattern>{pattern}</pattern></item></children>""", 1, 1),
                    lower: 1))),
            OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Duration")));

    /// <summary>The inline cluster with one element, whose code and the unmatched code <paramref name="unmatched"/> are bound in <paramref name="terminology"/>.</summary>
    private static OperationalTemplate Bound(string terminology, string unmatched) =>
        OptFixtures.Parse(OptXml.Composition(OptXml.Root(
            "CLUSTER",
            OptXml.ClusterId,
            OptXml.Multiple("items", OptXml.Element("at0001")),
            OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Text") + OptXml.TermBindings(terminology, ("at0001", "1"), (unmatched, "2")))));

    /// <summary>An element of the inline cluster whose name is constrained to <paramref name="name"/> or <c>o</c>, so its path carries the name.</summary>
    private static OperationalTemplate NamedTwice(string name) =>
        OptFixtures.Parse(OptXml.Template(
            OptXml.Element("at0001", attributes: OptXml.NameList(false, name, "o")),
            OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Named")));

    /// <summary>The work a reference whose target path passes <paramref name="siblings"/> elements adds to a template without it.</summary>
    private static int ReferenceWork(int siblings) =>
        Work(ReferenceThroughSiblings(siblings, withReference: true)) - Work(ReferenceThroughSiblings(siblings, withReference: false));

    /// <summary>
    /// An element followed by <paramref name="references"/> named references, each to the one before it (the first to the
    /// element), so resolving the last follows all of them.
    /// </summary>
    private static OperationalTemplate ReferenceChain(int references)
    {
        var chain = Enumerable.Range(1, references).Select(index => OptXml.Reference("ELEMENT", $"at1{index:D3}", index == 1 ? "/items[at0001]" : $"/items[at1{index - 1:D3}]"));
        var terms = OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Leaf")
            + string.Concat(Enumerable.Range(1, references).Select(index => OptXml.Term($"at1{index:D3}", "Copy " + index)));
        return OptFixtures.Parse(OptXml.Template(OptXml.Element("at0001") + string.Concat(chain), terms));
    }

    private static OperationalTemplate ReferenceThroughSiblings(int siblings, bool withReference)
    {
        var fillers = string.Concat(Enumerable.Range(0, siblings).Select(index => OptXml.Element($"at1{index:D3}")));
        var items = fillers
            + OptXml.Complex("CLUSTER", "at0001", OptXml.Multiple("items", OptXml.Element("at0002")))
            + (withReference ? OptXml.Reference("ELEMENT", "at0003", "/items[at0001]/items[at0002]") : string.Empty);
        var terms = OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Holder") + OptXml.Term("at0002", "Leaf") + OptXml.Term("at0003", "Leaf copy")
            + string.Concat(Enumerable.Range(0, siblings).Select(index => OptXml.Term($"at1{index:D3}", "Filler " + index)));
        return OptFixtures.Parse(OptXml.Template(items, terms));
    }

    private static int Work(OperationalTemplate template) => WebTemplateGenerator.Generate(template).Usage.WorkUnits;

    /// <summary>Generates within a work limit of exactly <paramref name="need"/>, and refuses one unit less with <c>work-limit</c>.</summary>
    private static void AssertWorkBoundary(OperationalTemplate template, int need)
    {
        Should.NotThrow(() => WebTemplateGenerator.Generate(template, new WebTemplateOptions { MaxWorkUnits = need }));
        WebTemplateTrees.Refusal(template, new WebTemplateOptions { MaxWorkUnits = need - 1 }).Code.ShouldBe("work-limit");
    }

    /// <summary>A composition holding the inline cluster with one element, plus <paramref name="ontologies"/> and <paramref name="constraints"/>.</summary>
    private static OperationalTemplate InlineCluster(string ontologies = "", string constraints = "") =>
        OptFixtures.Parse(OptXml.Composition(
            OptXml.Root("CLUSTER", OptXml.ClusterId, OptXml.Multiple("items", OptXml.Element("at0001")), OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Text")),
            ontologies: ontologies,
            constraints: constraints));

    private static IEnumerable<(string Code, string Text)> Terms(string prefix, int count) =>
        Enumerable.Range(0, count).Select(index => ($"at{prefix}{index:D4}", "Term " + index));

    private static void AssertBoundary(string file, int need, Func<int, WebTemplateOptions> options, string code)
    {
        var template = OptFixtures.Load(file);

        Should.NotThrow(() => WebTemplateGenerator.Generate(template, options(need)));
        var issue = WebTemplateTrees.Refusal(template, options(need - 1));
        issue.Code.ShouldBe(code);
    }

    private static string ShapesWithClusterConcept(int length) =>
        OptFixtures.Text(OptFixtures.GeneratorShapes).Replace(ShapesClusterId, "openEHR-EHR-CLUSTER." + new string('x', length) + ".v1", StringComparison.Ordinal);
}
