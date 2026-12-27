// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Context;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Sdt.Formats.Values;

namespace Ignixa.OpenEhr.Sdt.Tests.Context;

/// <summary>
/// What context resolution and its default fan-out cost: explicit locatables shadowing many context fields, and context
/// links copied to many targets, each charged per copy for its nodes and its text, at the measured need and one less.
/// </summary>
public class SdtContextBudgetTests
{
    private const string Short = "ehr://p";

    /// <summary>Stages <paramref name="flat"/>, resolves its context and creates every default once, as the materializer does.</summary>
    private static (SdtLedger? Ledger, SdtIssue? Issue) Run(string flat, SdtFormatOptions? options = null)
    {
        options = (options ?? new SdtFormatOptions()) with { Clock = new CountingClock(ContextHarness.Now) };
        using JsonDocument document = JsonDocument.Parse(flat);
        SdtStagingResult staged = SdtStaging.Flat(document.RootElement, ContextTemplates.Action, options);
        if (!staged.IsSuccess)
        {
            return (staged.Ledger, staged.Issue);
        }

        try
        {
            Materialize(SdtContextResolver.Resolve(staged.Document, staged.Ledger), staged.Ledger);
            return (staged.Ledger, null);
        }
        catch (SdtRefusalException refusal)
        {
            return (staged.Ledger, refusal.Issue);
        }
    }

    private static void Materialize(SdtContextPlan plan, SdtLedger ledger)
    {
        foreach (SdtContextTarget target in plan.Targets)
        {
            foreach (SdtContextDefault value in target.Defaults)
            {
                value.Create(ledger);
            }
        }
    }

    /// <summary>
    /// A document of <paramref name="actions"/> actions and <paramref name="links"/> context links to
    /// <paramref name="target"/>; with <paramref name="explicitLinks"/> each action assigns its own link, shadowing them.
    /// </summary>
    private static string Document(int actions, int links, bool explicitLinks, string target = Short)
    {
        var flat = new StringBuilder($$"""{ "ctx/language": "en", "ctx/territory": "US", "ctx/composer_name": "A", "ctx/time": "{{SdtContextCompositionTests.Time}}" """);
        for (int index = 0; index < links; index++)
        {
            string link = "ctx/link:" + index.ToString(CultureInfo.InvariantCulture);
            flat.Append(CultureInfo.InvariantCulture, $$""", "{{link}}|type": "problem", "{{link}}|meaning": "related", "{{link}}|target": "{{target}}" """);
        }

        for (int index = 0; index < actions; index++)
        {
            string action = "minimal_action.en.v1/minimal:" + index.ToString(CultureInfo.InvariantCulture);
            flat.Append(CultureInfo.InvariantCulture, $$""", "{{action}}/ism_transition/current_state|code": "532" """);
            if (explicitLinks)
            {
                flat.Append(CultureInfo.InvariantCulture, $$""", "{{action}}/_link:0|type": "t", "{{action}}/_link:0|meaning": "m", "{{action}}/_link:0|target": "ehr://q" """);
            }
        }

        return flat.Append('}').ToString();
    }

    /// <summary>
    /// Stages <paramref name="flat"/> against <paramref name="template"/> and resolves its context only, without creating
    /// any default, under <paramref name="maxWorkUnits"/> when given.
    /// </summary>
    private static (SdtLedger Ledger, SdtIssue? Issue) Resolved(WebTemplate template, string flat, int? maxWorkUnits = null)
    {
        var options = new SdtFormatOptions { Clock = new CountingClock(ContextHarness.Now) };
        options = maxWorkUnits is { } limit ? options with { MaxWorkUnits = limit } : options;
        using JsonDocument document = JsonDocument.Parse(flat);
        SdtStagingResult staged = SdtStaging.Flat(document.RootElement, template, options);
        staged.Issue.ShouldBeNull();
        try
        {
            SdtContextResolver.Resolve(staged.Document!, staged.Ledger);
            return (staged.Ledger, null);
        }
        catch (SdtRefusalException refusal)
        {
            return (staged.Ledger, refusal.Issue);
        }
    }

    /// <summary>
    /// A composition whose context's setting lists <paramref name="count"/> openEHR codes (<c>c0</c>, <c>c1</c>, ...), each
    /// labelled in English only (<c>sc0</c>, <c>sc1</c>, ...).
    /// </summary>
    private static WebTemplate Settings(int count)
    {
        string[] codes = [.. Enumerable.Range(0, count).Select(index => "c" + index.ToString(CultureInfo.InvariantCulture))];
        var rubrics = new FakeRubrics([("433", "en", "event"), .. codes.Select(code => (code, "en", "s" + code))]);
        string context = OptXml.Single("context", OptXml.Complex("EVENT_CONTEXT", string.Empty, OptXml.Single("setting", OptXml.CodedText("openehr", codes), 1, 1)), 0, 1);
        string category = OptXml.Single("category", OptXml.CodedText("openehr", "433"), 1, 1);
        return WebTemplateGenerator.Generate(
            OptFixtures.Parse(OptXml.Template(OptXml.Element("at0001"), OptXml.Term("at0000", "Box") + OptXml.Term("at0001", "One"), category + context)),
            new WebTemplateOptions { OpenEhrTermRubrics = rubrics });
    }

    /// <summary>A document in <paramref name="language"/> whose <c>ctx/setting</c> is neither a listed code nor a label.</summary>
    private static string SettingDocument(string language) =>
        $$"""{ "ctx/language": "{{language}}", "ctx/territory": "US", "ctx/composer_name": "A", "ctx/setting": "none", "sdt_inline.v1/box/one": "a" }""";

    /// <summary>A document of <paramref name="actions"/> actions, none with its own current state, and <c>ctx/action_ism_transition_current_state</c> <paramref name="state"/>.</summary>
    private static string StateDocument(int actions, string state)
    {
        var flat = new StringBuilder($$"""{ "ctx/language": "en", "ctx/territory": "US", "ctx/composer_name": "A", "ctx/time": "{{SdtContextCompositionTests.Time}}", "ctx/action_ism_transition_current_state": "{{state}}" """);
        for (int index = 0; index < actions; index++)
        {
            string action = "minimal_action.en.v1/minimal:" + index.ToString(CultureInfo.InvariantCulture);
            flat.Append(CultureInfo.InvariantCulture, $$""", "{{action}}/multimedia": "u", "{{action}}/multimedia|mediatype": "text/plain", "{{action}}/multimedia|size": 1 """);
        }

        return flat.Append('}').ToString();
    }

    /// <summary>The bytes this thread allocates resolving <paramref name="flat"/>'s context, staged beforehand and outside the measurement.</summary>
    private static long ResolveAllocation(string flat)
    {
        var options = new SdtFormatOptions { Clock = new CountingClock(ContextHarness.Now) };
        using JsonDocument document = JsonDocument.Parse(flat);
        SdtStagingResult staged = SdtStaging.Flat(document.RootElement, ContextTemplates.Action, options);
        staged.IsSuccess.ShouldBeTrue();
        long before = GC.GetAllocatedBytesForCurrentThread();
        SdtContextResolver.Resolve(staged.Document, staged.Ledger);
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    /// <summary>A document whose one context participation carries <paramref name="rows"/> compact identifier rows.</summary>
    private static string Identifiers(int rows)
    {
        string list = string.Join(';', Enumerable.Repeat("i::a::x::t", rows));
        return $$"""
            { "ctx/language": "en", "ctx/territory": "US", "ctx/composer_name": "A", "ctx/time": "{{SdtContextCompositionTests.Time}}",
              "ctx/participation_function:0": "f", "ctx/participation_name:0": "A", "ctx/participation_identifiers:0": "{{list}}",
              {{SdtContextCompositionTests.ActionField}} }
            """;
    }

    /// <summary>
    /// The refusal of resolving <paramref name="flat"/>'s context and creating its defaults under <paramref name="maxWorkUnits"/>,
    /// and the bytes this thread allocates doing so; staging is done beforehand, outside the measurement.
    /// </summary>
    private static (SdtIssue Issue, long Allocated) ResolveRefusal(string flat, int maxWorkUnits)
    {
        var options = new SdtFormatOptions { MaxWorkUnits = maxWorkUnits, Clock = new CountingClock(ContextHarness.Now) };
        using JsonDocument document = JsonDocument.Parse(flat);
        SdtStagingResult staged = SdtStaging.Flat(document.RootElement, ContextTemplates.Action, options);
        staged.IsSuccess.ShouldBeTrue();
        long before = GC.GetAllocatedBytesForCurrentThread();
        SdtIssue issue = Should.Throw<SdtRefusalException>(() => Materialize(SdtContextResolver.Resolve(staged.Document, staged.Ledger), staged.Ledger)).Issue;
        return (issue, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void GivenExplicitLinksOnManyActionsAndManyContextLinks_WhenResolved_ThenAllocationGrowsWithTheirSumNotTheirProduct()
    {
        ResolveAllocation(Document(4, 4, explicitLinks: true));
        long single = ResolveAllocation(Document(150, 150, explicitLinks: true));
        long doubled = ResolveAllocation(Document(300, 300, explicitLinks: true));

        // Linear growth doubles the allocation; rescanning every shadowed family per locatable would quadruple its product term.
        doubled.ShouldBeLessThan(single * 5 / 2);
    }

    [Fact]
    public void GivenExplicitLinksOnNActionsAndMContextLinks_WhenResolved_ThenWorkGrowsLinearlyWithBothAndIsExactlyBounded()
    {
        long[] work = [.. Enumerable.Range(1, 3).Select(step => Run(Document(step * 15, step * 15, explicitLinks: true)).Ledger!.Work)];

        (work[2] - work[1]).ShouldBe(work[1] - work[0]);
        string flat = Document(45, 45, explicitLinks: true);
        Run(flat, new SdtFormatOptions { MaxWorkUnits = (int)work[2] }).Issue.ShouldBeNull();
        Run(flat, new SdtFormatOptions { MaxWorkUnits = (int)work[2] - 1 }).Issue.ShouldNotBeNull().Code.ShouldBe("work-limit");
    }

    [Fact]
    public void GivenContextLinksFannedOutToManyActions_WhenEveryDefaultIsCreated_ThenEachCopyIsChargedItsNodesAndText()
    {
        string target = Short + new string('x', 500);
        long Text(int actions, string linkTarget) => Run(Document(actions, 1, explicitLinks: false, linkTarget)).Ledger!.Text;

        long longer = (Text(20, target) - Text(20, Short)) - (Text(10, target) - Text(10, Short));

        longer.ShouldBe(10L * (target.Length - Short.Length));
    }

    [Fact]
    public void GivenContextLinksFannedOutToManyActions_WhenMaterializedAtTheMeasuredNodesAndTextAndOneLess_ThenOnlyTheSmallerIsRefused()
    {
        string flat = Document(20, 2, explicitLinks: false);
        SdtLedger ledger = Run(flat).Ledger!;

        Run(flat, new SdtFormatOptions { MaxNodes = ledger.Nodes }).Issue.ShouldBeNull();
        Run(flat, new SdtFormatOptions { MaxNodes = ledger.Nodes - 1 }).Issue.ShouldNotBeNull().Code.ShouldBe("node-limit");
        Run(flat, new SdtFormatOptions { MaxTextCharacters = ledger.Text }).Issue.ShouldBeNull();
        Run(flat, new SdtFormatOptions { MaxTextCharacters = ledger.Text - 1 }).Issue.ShouldNotBeNull().Code.ShouldBe("text-limit");
    }

    [Fact]
    public void GivenALargeContextLinkFannedOutToManyActions_WhenMaterializedUnderASmallTextLimit_ThenTextLimitWithoutCopyingTheText()
    {
        string target = Short + new string('x', 64 * 1024);
        string flat = Document(100, 1, explicitLinks: false, target);
        var options = new SdtFormatOptions { MaxTextCharacters = 1024 * 1024, Clock = new CountingClock(ContextHarness.Now) };
        using JsonDocument document = JsonDocument.Parse(flat);
        SdtStagingResult staged = SdtStaging.Flat(document.RootElement, ContextTemplates.Action, options);
        SdtContextPlan plan = SdtContextResolver.Resolve(staged.Document!, staged.Ledger);

        long before = GC.GetAllocatedBytesForCurrentThread();
        SdtIssue refusal = Should.Throw<SdtRefusalException>(() => Materialize(plan, staged.Ledger)).Issue;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        refusal.Code.ShouldBe("text-limit");
        staged.Ledger.Text.ShouldBeLessThanOrEqualTo(options.MaxTextCharacters);
        allocated.ShouldBeLessThan(target.Length * sizeof(char));
    }

    [Fact]
    public void GivenCompactIdentifiers_WhenResolvedAtTheMeasuredWorkAndOneLess_ThenOnlyTheSmallerIsRefused()
    {
        string flat = Identifiers(100);
        long need = Run(flat).Ledger!.Work;

        Run(flat, new SdtFormatOptions { MaxWorkUnits = (int)need }).Issue.ShouldBeNull();
        Run(flat, new SdtFormatOptions { MaxWorkUnits = (int)need - 1 }).Issue.ShouldNotBeNull().Code.ShouldBe("work-limit");
    }

    /// <summary>
    /// The compact identifier grammar is paid for as it reads: under a work limit just past what a one-row list needs,
    /// a long list is refused while it is tokenized, so doubling its rows grows the refusal's allocation only by the
    /// decoded value itself (two bytes per UTF-16 unit), never by its tokens or rows.
    /// </summary>
    [Fact]
    public void GivenCompactIdentifiersUnderATinyWorkLimit_WhenResolved_ThenWorkLimitBeforeTheRowsAreMaterialized()
    {
        int limit = (int)Run(Identifiers(1)).Ledger!.Work + 1000;
        (SdtIssue warm, _) = ResolveRefusal(Identifiers(2000), limit);
        (SdtIssue single, long singleBytes) = ResolveRefusal(Identifiers(2000), limit);
        (SdtIssue doubled, long doubledBytes) = ResolveRefusal(Identifiers(4000), limit);

        (warm.Code, single.Code, doubled.Code).ShouldBe(("work-limit", "work-limit", "work-limit"));
        long decoded = (Identifiers(4000).Length - Identifiers(2000).Length) * sizeof(char);
        (doubledBytes - singleBytes).ShouldBeLessThan(2 * decoded, $"n: {singleBytes} B, 2n: {doubledBytes} B, decoded growth {decoded} B");
    }

    [Fact]
    public void GivenALanguageAtTheIdentifierLimitAndASettingOfManyLabelledCodes_WhenTheSettingIsLookedUpByDisplay_ThenHashingTheLanguageForEveryCodeCostsWhatAShortOnesDoes()
    {
        // A setting that is no listed code is looked up among the codes' labels in the composition's language: building that
        // index looks the language up in every code's localized labels, which hashes it once per code even when no code has
        // a label in it, charged one unit per whole KiB of it. ctx/language is an identifier of at most 256 characters, so
        // that charge is nothing, and a longer one is refused before any lookup.
        string language = new('x', 256);
        long Work(int codes, string text) => Resolved(Settings(codes), SettingDocument(text)).Ledger.Work;

        long extra = (Work(16, language) - Work(8, language)) - (Work(16, "xy") - Work(8, "xy"));

        extra.ShouldBe(0);
        (SdtLedger ledger, SdtIssue? issue) = Resolved(Settings(16), SettingDocument(language));
        issue.ShouldNotBeNull().Code.ShouldBe("unresolved-term");
        Resolved(Settings(16), SettingDocument(language), (int)ledger.Work).Issue.ShouldNotBeNull().Code.ShouldBe("unresolved-term");
        Resolved(Settings(16), SettingDocument(language), (int)ledger.Work - 1).Issue.ShouldNotBeNull().Code.ShouldBe("work-limit");
        Resolved(Settings(16), SettingDocument(new string('x', 257))).Issue.ShouldNotBeNull().Code.ShouldBe("value-limit");
    }

    [Fact]
    public void GivenALongCurrentStateDisplayAndManyActions_WhenEachActionResolvesIt_ThenHashingItPerActionIsCharged()
    {
        // ctx/action_ism_transition_current_state is resolved against the state list of each action that takes it: each
        // resolution looks the text up among the listed codes, then among their labels, hashing it twice per action.
        const int Length = 64 * 1024;
        string display = "completed " + new string('x', Length);
        WebTemplate action = WebTemplateTrees.Generate(OptFixtures.MinimalAction, new WebTemplateOptions { OpenEhrTermRubrics = new FakeRubrics(("433", "en", "event"), ("532", "en", display)) });
        WebTemplate shortAction = WebTemplateTrees.Generate(OptFixtures.MinimalAction, new WebTemplateOptions { OpenEhrTermRubrics = new FakeRubrics(("433", "en", "event"), ("532", "en", "completed")) });
        long Work(WebTemplate template, int actions, string state) => Resolved(template, StateDocument(actions, state)).Ledger.Work;

        long extra = (Work(action, 16, display) - Work(action, 8, display)) - (Work(shortAction, 16, "completed") - Work(shortAction, 8, "completed"));

        extra.ShouldBeGreaterThanOrEqualTo(8 * 2 * (Length / 1024));
        (SdtLedger ledger, SdtIssue? issue) = Resolved(action, StateDocument(16, display));
        issue.ShouldBeNull();
        Resolved(action, StateDocument(16, display), (int)ledger.Work).Issue.ShouldBeNull();
        Resolved(action, StateDocument(16, display), (int)ledger.Work - 1).Issue.ShouldNotBeNull().Code.ShouldBe("work-limit");
    }

    [Fact]
    public void GivenTerminologyRows_WhenLookedUpRepeatedly_ThenTheRowsAreIndexedOnceAndEveryLookupIsCharged()
    {
        var ledger = new SdtLedger(new SdtFormatOptions { TerminologyRows = [new("setting", "en", "225", "home"), new("setting", "en", "227", "emergency care")] });
        var index = new SdtTerminologyIndex(ledger);
        ledger.Work.ShouldBe(0);

        index.ByCode("setting", "en", "225").ShouldNotBeNull().Display.ShouldBe("home");
        long built = ledger.Work;
        index.ByDisplay("setting", "en", "emergency care").ShouldNotBeNull().Code.ShouldBe("227");
        index.ByCode("setting", "en", "999").ShouldBeNull();

        // Two rows and a scan unit each, built once; then one unit and one started KiB of key per lookup.
        built.ShouldBe(2 + 2 + 2);
        ledger.Work.ShouldBe(built + 2 + 2);
    }

    [Fact]
    public void GivenAResolvedPlan_WhenALaterScopeSharesItsTerminology_ThenTheRowsAreNotIndexedAgain()
    {
        System.Collections.Immutable.ImmutableArray<SdtTerminologyRow> rows = [.. Enumerable.Range(0, 1000).Select(code => new SdtTerminologyRow("setting", "en", code.ToString(CultureInfo.InvariantCulture), "s" + code.ToString(CultureInfo.InvariantCulture)))];
        var options = new SdtFormatOptions { TerminologyRows = rows, Clock = new CountingClock(ContextHarness.Now) };
        using JsonDocument document = JsonDocument.Parse("""{ "ctx/language": "en", "ctx/territory": "US", "ctx/composer_name": "A", "ctx/setting": "s7", "minimal_action.en.v1/minimal:0/ism_transition/current_state|code": "532" }""");
        SdtStagingResult staged = SdtStaging.Flat(document.RootElement, ContextTemplates.Action, options);
        SdtContextPlan plan = SdtContextResolver.Resolve(staged.Document!, staged.Ledger);

        long before = staged.Ledger.Work;
        var later = new SdtValueScope(staged.Ledger, plan.Language) { References = plan.References, Terminology = plan.Terminology };
        later.Terminology.ByDisplay("setting", "en", "s9").ShouldNotBeNull().Code.ShouldBe("9");

        (staged.Ledger.Work - before).ShouldBe(2);
    }
}