// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Examples;
using Ignixa.OpenEhr.Templates;
using static Ignixa.OpenEhr.Sdt.Tests.Compositions.CompositionHarness;
using static Ignixa.OpenEhr.Sdt.Tests.Examples.ExampleOpt;
using static Ignixa.OpenEhr.Sdt.Tests.OptXml;

namespace Ignixa.OpenEhr.Sdt.Tests.Examples;

/// <summary>
/// What an example holds: only what the template and the RM require, with minima met by dense repeats in template order,
/// aggregate cardinalities met by the first members with room, collapsed levels the RM requires filled with their first
/// feasible descendant, one feasible alternative per choice, no uid and no patient data; and what it refuses.
/// </summary>
public class TemplateExampleStructureTests
{
    private static readonly string Terms = Term("at0000", "Entry") + Term("at0001", "First") + Term("at0002", "Second") + Term("at0003", "Third");

    [Fact]
    public void GivenATemplateWhoseContentIsOptional_WhenGenerated_ThenTheExampleIsTheRequiredCompositionAtTheFrozenClock()
    {
        SdtReadResult result = ExampleHarness.Generate(Template(OptFixtures.MinimalObservation));

        Canonical(result.Example()).ShouldBe(Normalize("""
            {"_type":"COMPOSITION","archetype_details":{"_type":"ARCHETYPED","archetype_id":{"_type":"ARCHETYPE_ID","value":"openEHR-EHR-COMPOSITION.minimal.v1"},"rm_version":"1.1.0","template_id":{"_type":"TEMPLATE_ID","value":"minimal_observation.en.v1"}},
             "archetype_node_id":"openEHR-EHR-COMPOSITION.minimal.v1",
             "category":{"_type":"DV_CODED_TEXT","defining_code":{"_type":"CODE_PHRASE","code_string":"433","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"}},"value":"event"},
             "composer":{"_type":"PARTY_IDENTIFIED","name":"Example composer"},
             "context":{"_type":"EVENT_CONTEXT","setting":{"_type":"DV_CODED_TEXT","defining_code":{"_type":"CODE_PHRASE","code_string":"238","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"}},"value":"other care"},"start_time":{"_type":"DV_DATE_TIME","value":"2026-12-19T02:43:17.5230000Z"}},
             "language":{"_type":"CODE_PHRASE","code_string":"en","terminology_id":{"_type":"TERMINOLOGY_ID","value":"ISO_639-1"}},
             "name":{"_type":"DV_TEXT","value":"Minimal"},
             "territory":{"_type":"CODE_PHRASE","code_string":"US","terminology_id":{"_type":"TERMINOLOGY_ID","value":"ISO_3166-1"}}}
            """));
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAnyCorpusTemplate_WhenGenerated_ThenTheExampleHasNoUidAndNoPartyIdentifier()
    {
        foreach (string file in new[] { OptFixtures.VitalSigns, OptFixtures.AllTypes, OptFixtures.MinimalAction, OptFixtures.CompositionEvaluation })
        {
            Rm.Composition example = ExampleHarness.Generate(Template(file)).Example();

            string canonical = Canonical(example);
            canonical.ShouldNotContain("\"uid\"");
            canonical.ShouldNotContain("external_ref");
            canonical.ShouldNotContain("PARTY_REF");
        }
    }

    [Fact]
    public void GivenAnElementThatMustOccurThreeTimes_WhenGenerated_ThenThreeDenseRepeatsAreWritten()
    {
        Rm.Composition example = Generate(Item("at0001", Complex("DV_TEXT", string.Empty, lower: 1), lower: 3, upper: null));

        Items(example).ShouldBe(["First:Example text", "First:Example text", "First:Example text"]);
    }

    [Fact]
    public void GivenACardinalityOverOptionalElements_WhenGenerated_ThenTheFirstElementRepeatsToItsMaximumBeforeTheNext()
    {
        string first = Item("at0001", Complex("DV_TEXT", string.Empty, lower: 1), lower: 0, upper: 2);
        string second = Item("at0002", Complex("DV_BOOLEAN", string.Empty, lower: 1), lower: 0, upper: null);

        Rm.Composition example = Generate(first + second, lower: 4);

        Items(example).ShouldBe(["First:Example text", "First:Example text", "Second:true", "Second:true"]);
    }

    [Fact]
    public void GivenMinimaThatExceedTheCardinality_WhenGenerated_ThenUnsatisfiableConstraint()
    {
        string first = Item("at0001", Complex("DV_TEXT", string.Empty, lower: 1), lower: 1, upper: 1);
        string second = Item("at0002", Complex("DV_TEXT", string.Empty, lower: 1), lower: 1, upper: 1);

        SdtReadResult result = ExampleHarness.Generate(ExampleOpt.Template(Entry(first + second, Terms, lower: 0, upper: 1)));

        result.Refusal().ShouldBe(new SdtIssue("/", "unsatisfiable-constraint", "The template constraint cannot be satisfied.", SdtIssueSeverity.Error));
    }

    [Fact]
    public void GivenARequiredFillerWhoseFirstCandidateHasNoExample_WhenGenerated_ThenTheNextCandidateFillsIt()
    {
        string unitless = Item("at0001", UnitlessQuantity(), lower: 0);
        string text = Item("at0002", Complex("DV_TEXT", string.Empty, lower: 1), lower: 0);

        Rm.Composition example = Generate(unitless + text, lower: 1);

        Items(example).ShouldBe(["Second:Example text"]);
    }

    [Fact]
    public void GivenAnElementWhoseFirstValueChoiceHasNoExample_WhenGenerated_ThenItsNextChoiceIsTaken()
    {
        string choices = Complex("ELEMENT", "at0001", Single("value", UnitlessQuantity() + Complex("DV_COUNT", string.Empty, lower: 1)), 1, 1);

        Rm.Composition example = Generate(choices);

        Items(example).ShouldBe(["First:0"]);
    }

    [Fact]
    public void GivenARequiredEntryWithOnlyOptionalItems_WhenGenerated_ThenItsRequiredHiddenTreeHoldsTheFirstItem()
    {
        string optional = Item("at0001", Complex("DV_TEXT", string.Empty, lower: 1), lower: 0) + Item("at0002", Complex("DV_COUNT", string.Empty, lower: 1), lower: 0);

        Rm.Composition example = Generate(optional);

        Items(example).ShouldBe(["First:Example text"]);
    }

    [Fact]
    public void GivenAnOptionalHiddenLevelWhoseRequiredDescendantHasNoExample_WhenGenerated_ThenTheLevelIsOmitted()
    {
        // The protocol tree collapses into the entry and is optional; its element is required only within it, and its
        // unitless quantity has no example. Its minimum does not make the optional tree occur.
        string evaluation = Required(Root(
            "EVALUATION",
            "openEHR-EHR-EVALUATION.sdt_example.v1",
            Single("data", Complex("ITEM_TREE", "at0001", Multiple("items", Item("at0002", Complex("DV_TEXT", string.Empty, lower: 1))), lower: 1), 1, 1)
            + Single("protocol", Complex("ITEM_TREE", "at0003", Multiple("items", Item("at0004", UnitlessQuantity())), lower: 0), 0, 1),
            Term("at0000", "Evaluation") + Term("at0001", "Tree") + Term("at0002", "Detail") + Term("at0003", "Protocol") + Term("at0004", "Unknowable")));

        Rm.Composition example = ExampleHarness.Generate(ExampleOpt.Template(evaluation)).Example();

        var entry = (Evaluation)example.Content!.ShouldHaveSingleItem();
        entry.Protocol.ShouldBeNull();
        ((ItemTree)entry.Data!).Items!.Cast<Element>().Select(element => element.Name!.Value).ShouldBe(["Detail"]);
    }

    [Fact]
    public void GivenARequiredHiddenLevelWhoseRequiredDescendantHasNoExample_WhenGenerated_ThenItsRefusalIsTheExamples()
    {
        // The same element in the required data tree: the tree must occur, so its element's minimum applies.
        string evaluation = Required(Root(
            "EVALUATION",
            "openEHR-EHR-EVALUATION.sdt_example.v1",
            Single("data", Complex("ITEM_TREE", "at0001", Multiple("items", Item("at0002", Complex("DV_TEXT", string.Empty, lower: 1), lower: 0) + Item("at0004", UnitlessQuantity())), lower: 1), 1, 1),
            Term("at0000", "Evaluation") + Term("at0001", "Tree") + Term("at0002", "Detail") + Term("at0004", "Unknowable")));

        ExampleHarness.Generate(ExampleOpt.Template(evaluation)).Refusal().Code.ShouldBe("missing-evidence");
    }

    [Fact]
    public void GivenARequiredProtocolThatReferencesTheDataTreeOfTwoRequiredElements_WhenGenerated_ThenTheCollapsedReferenceHoldsBothAndIsTemplateValid()
    {
        // The protocol is an internal reference to the data tree: one collapsed object whose two required elements are
        // reached through the reference, each with the reference as its use site and the data tree as its effective object.
        string evaluation = Required(Root(
            "EVALUATION",
            "openEHR-EHR-EVALUATION.sdt_example.v1",
            Single("data", Complex("ITEM_TREE", "at0001", Multiple("items", Item("at0002", Complex("DV_TEXT", string.Empty, lower: 1)) + Item("at0003", Complex("DV_COUNT", string.Empty, lower: 1))), lower: 1), 1, 1)
            + Single("protocol", Reference("ITEM_TREE", "at0001", "/data[at0001]", lower: 1, upper: 1), 1, 1),
            Term("at0000", "Evaluation") + Term("at0001", "Tree") + Term("at0002", "Detail") + Term("at0003", "Count")));
        WebTemplate template = ExampleOpt.Template(evaluation);

        Rm.Composition example = ExampleHarness.Generate(template).Example();

        var entry = (Evaluation)example.Content!.ShouldHaveSingleItem();
        ((ItemTree)entry.Data!).Items!.Cast<Element>().Select(element => element.Name!.Value).ShouldBe(["Detail", "Count"]);
        ((ItemTree)entry.Protocol.ShouldNotBeNull()).Items!.Cast<Element>().Select(element => element.Name!.Value).ShouldBe(["Detail", "Count"]);
        RmValidator.Validate(example).ShouldBeEmpty();
        TemplateValidator.Validate(example, template.Source!).Select(issue => $"{issue.Path}: {issue.Code}").ShouldBeEmpty();
    }

    [Fact]
    public void GivenAnArchetypeSlotThatMustOccur_WhenGenerated_ThenUnsupportedBranchAndNoFillerIsInvented()
    {
        string slot = Required(Slot("CLUSTER", "at0003"));

        SdtReadResult result = ExampleHarness.Generate(ExampleOpt.Template(Entry(Item("at0001", Complex("DV_TEXT", string.Empty, lower: 1)) + slot, Terms)));

        result.Refusal().ShouldBe(new SdtIssue("/", "unsupported-branch", "A required template branch has no example form.", SdtIssueSeverity.Error));
    }

    [Fact]
    public void GivenARequiredActionWithAnUnconstrainedTransition_WhenGenerated_ThenItsStateIsTheOrdinallyFirstRowOfTheGroup()
    {
        string action = Required(Root(
            "ACTION",
            "openEHR-EHR-ACTION.sdt_example.v1",
            Single("description", Complex("ITEM_TREE", "at0001", Multiple("items", Item("at0002", Complex("DV_TEXT", string.Empty, lower: 1))), lower: 1), 1, 1),
            Term("at0000", "Action") + Term("at0001", "Tree") + Term("at0002", "Detail")));

        Rm.Composition example = ExampleHarness.Generate(ExampleOpt.Template(action)).Example();

        Canonical(((Rm.Action)example.Content![0]).IsmTransition!.CurrentState!).ShouldBe(
            """{"_type":"DV_CODED_TEXT","defining_code":{"_type":"CODE_PHRASE","code_string":"245","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"}},"value":"active"}""");
        Canonical(((Rm.Action)example.Content![0]).Time!).ShouldBe("""{"_type":"DV_DATE_TIME","value":"2026-12-19T02:43:17.5230000Z"}""");
    }

    [Fact]
    public void GivenARefusalOfTheReadingPipelineBelowAnArchetypeRoot_WhenGenerated_ThenItIsAtTheRootAndQuotesNoTemplateText()
    {
        // The entry root has no term, so no planning step fails: reading derives its name and refuses there, at a path that
        // would name the archetype and its node ids.
        string entry = Required(Root(
            "ADMIN_ENTRY",
            "openEHR-EHR-ADMIN_ENTRY.sentinel_zq9.v1",
            Single("data", Complex("ITEM_TREE", "at0900", Multiple("items", Item("at0042", Complex("DV_TEXT", string.Empty, lower: 1))), lower: 1), 1, 1),
            Term("at0900", "SENTINEL-TREE-Q9") + Term("at0042", "SENTINEL-TEXT-Q9")));

        SdtIssue refusal = ExampleHarness.Generate(ExampleOpt.Template(entry)).Refusal();

        refusal.Path.ShouldBe("/");
        string reported = refusal.ToString();
        foreach (string sentinel in new[] { "sentinel_zq9", "at0042", "at0900", "at0000", "SENTINEL" })
        {
            reported.ShouldNotContain(sentinel, Case.Insensitive);
        }
    }

    [Fact]
    public void GivenARequiredObservationWhoseEventHasAMinimumOffset_WhenGenerated_ThenTheOriginIsTheClockAndTheEventTimeIsTheOriginPlusTheOffset()
    {
        string observation = Required(Root(
            "OBSERVATION",
            "openEHR-EHR-OBSERVATION.sdt_example.v1",
            Single("data", Complex("HISTORY", "at0001", Multiple("events", Complex(
                "POINT_EVENT",
                "at0002",
                Context.ContextTemplates.Offset("PT1H30M") + Single("data", Complex("ITEM_TREE", "at0003", Multiple("items", Element("at0004")), lower: 1), 1, 1),
                lower: 0,
                upper: null)), lower: 1), 1, 1),
            Term("at0000", "Obs") + Term("at0001", "History") + Term("at0002", "Event") + Term("at0003", "Tree") + Term("at0004", "Value")));

        Rm.Composition example = ExampleHarness.Generate(ExampleOpt.Template(observation)).Example();

        History<ItemStructure> history = ((Observation)example.Content!.ShouldHaveSingleItem()).Data!;
        Event<ItemStructure> point = history.Events!.ShouldHaveSingleItem();
        history.Origin!.Value.ShouldBe("2026-12-19T02:43:17.5230000Z");
        point.Time!.Value.ShouldBe("2026-12-19T04:13:17.5230000Z");
        (DateTimeOffset.Parse(point.Time.Value!, System.Globalization.CultureInfo.InvariantCulture) - DateTimeOffset.Parse(history.Origin.Value!, System.Globalization.CultureInfo.InvariantCulture))
            .ShouldBe(TimeSpan.FromMinutes(90));
    }

    [Fact]
    public void GivenARequiredHistoryWhoseOptionalSummaryPrecedesItsRequiredEvents_WhenGenerated_ThenTheEventMakesItPresentAndTheSummaryIsOmitted()
    {
        // The history collapses into the observation, which the RM requires; its summary tree also collapses, is optional
        // and listed first, and requires an element with no example. The events attribute is required, so an event alone
        // makes the history present: the summary is not entered for it.
        string events = Multiple("events", Complex(
            "POINT_EVENT",
            "at0002",
            Single("data", Complex("ITEM_TREE", "at0003", Multiple("items", Item("at0004", Complex("DV_TEXT", string.Empty, lower: 1))), lower: 1), 1, 1),
            lower: 0,
            upper: null), lower: 1).Replace(Interval("existence", 0, 1), Interval("existence", 1, 1), StringComparison.Ordinal);
        string summary = Single("summary", Complex("ITEM_TREE", "at0005", Multiple("items", Item("at0006", UnitlessQuantity())), lower: 0), 0, 1);
        string observation = Required(Root(
            "OBSERVATION",
            "openEHR-EHR-OBSERVATION.sdt_example.v1",
            Single("data", Complex("HISTORY", "at0001", summary + events, lower: 1), 1, 1),
            Term("at0000", "Obs") + Term("at0001", "History") + Term("at0002", "Event") + Term("at0003", "Tree") + Term("at0004", "Detail")
            + Term("at0005", "Summary") + Term("at0006", "Unknowable")));

        Rm.Composition example = ExampleHarness.Generate(ExampleOpt.Template(observation)).Example();

        History<ItemStructure> history = ((Observation)example.Content!.ShouldHaveSingleItem()).Data!;
        history.Summary.ShouldBeNull();
        Event<ItemStructure> point = history.Events!.ShouldHaveSingleItem();
        ((ItemTree)point.Data!).Items!.Cast<Element>().Select(element => element.Name!.Value).ShouldBe(["Detail"]);
    }

    [Fact]
    public void GivenATemplateWithoutItsSource_WhenGenerated_ThenUnsupportedTemplate()
    {
        var detached = new WebTemplate("t", "en", ["en"], Template(OptFixtures.MinimalObservation).Tree);

        ExampleHarness.Generate(detached).Refusal().Code.ShouldBe("unsupported-template");
    }

    [Fact]
    public void GivenNullArguments_WhenGenerated_ThenArgumentNullException()
    {
        Should.Throw<ArgumentNullException>(() => TemplateExampleGenerator.Generate(null!, new SdtFormatOptions(), CancellationToken.None));
        Should.Throw<ArgumentNullException>(() => TemplateExampleGenerator.Generate(Template(OptFixtures.MinimalObservation), null!, CancellationToken.None));
    }

    [Fact]
    public void GivenACanceledToken_WhenGenerated_ThenOperationCanceledException()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Should.Throw<OperationCanceledException>(() => TemplateExampleGenerator.Generate(Template(OptFixtures.VitalSigns), ExampleHarness.Options(), cancellation.Token));
    }

    [Fact]
    public void GivenTheRequestCanceledAsTheClockIsReadAndARefusalBeforeTheNextOccurrence_WhenGenerated_ThenOperationCanceledExceptionRatherThanTheRefusal()
    {
        // The clock is read once, before the plan; the unlisted category is refused without rows before the first
        // occurrence observes the token: a refusal is not answered to a canceled request.
        WebTemplate template = ExampleOpt.Template(Entry(Item("at0001", Complex("DV_TEXT", string.Empty, lower: 1)), Terms));
        using var cancellation = new CancellationTokenSource();
        var clock = new CancelingClock(cancellation, ExampleHarness.Now);
        ExampleHarness.Generate(template, ExampleHarness.Options(rows: [])).Refusal().Code.ShouldBe("unresolved-term");

        Should.Throw<OperationCanceledException>(() => TemplateExampleGenerator.Generate(template, ExampleHarness.Options(rows: []) with { Clock = clock }, cancellation.Token));

        clock.Reads.ShouldBe(1);
    }

    private static Rm.Composition Generate(string items, int lower = 0) =>
        ExampleHarness.Generate(ExampleOpt.Template(Entry(items, Terms, lower))).Example();

    /// <summary>The items of the entry's tree as <c>name:value</c>.</summary>
    private static string[] Items(Rm.Composition example) =>
        [.. ((ItemTree)((AdminEntry)example.Content![0]).Data!).Items!.Cast<Element>().Select(element => element.Name!.Value + ":" + element.Value switch
        {
            DvText text => text.Value,
            DvBoolean boolean => boolean.Value ? "true" : "false",
            DvCount count => count.Magnitude.ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => "?",
        })];

    /// <summary>A clock that cancels the request when it is read, as a client abandoning the request at that moment could.</summary>
    private sealed class CancelingClock(CancellationTokenSource cancellation, DateTimeOffset now) : TimeProvider
    {
        public int Reads { get; private set; }

        public override DateTimeOffset GetUtcNow()
        {
            Reads++;
            cancellation.Cancel();
            return now;
        }
    }
}
