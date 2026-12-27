// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>RM attribute nodes the template does not constrain (design C.7) and the action's ISM transition (C.8).</summary>
public class WebTemplateGeneratorEntryTests
{
    private const string Action = "/content[openEHR-EHR-ACTION.minimal.v1]";
    private const string Instruction = "/content[openEHR-EHR-INSTRUCTION.minimal.v1]";
    private const string InlineActionId = "openEHR-EHR-ACTION.sdt_inline.v1";
    private const string InlineActionPath = "/content[" + InlineActionId + "]";

    [Fact]
    public void GivenCompositionConstrainingNothing_WhenGenerated_ThenCategoryLanguageTerritoryComposerAndContextAreSynthesizedInThatOrder()
    {
        var template = WebTemplateTrees.Generate(OptFixtures.NoLanguageOntology);

        template.Tree.ChildIds().ShouldBe(["category", "language", "territory", "composer", "context"]);
        var category = template.Tree.At("category");
        category.Name.ShouldBe("Category");
        category.RmType.ShouldBe("DV_CODED_TEXT");
        category.InContext.ShouldBeTrue();
        category.InputsJson().ShouldBe("[{\"suffix\":\"code\",\"type\":\"TEXT\"},{\"suffix\":\"value\",\"type\":\"TEXT\"}]");

        var context = template.Tree.At("context");
        context.Name.ShouldBe("Context");
        context.RmType.ShouldBe("EVENT_CONTEXT");
        context.NodeId.ShouldBeNull();
        (context.Min, context.Max).ShouldBe((0, 1));
        context.InContext.ShouldBeFalse();
        context.Kind.ShouldBe(WebTemplateNodeKind.SyntheticAttribute);
        context.ChildIds().ShouldBe(["start_time", "setting"]);
        context.Children.ShouldAllBe(child => child.InContext);
    }

    [Fact]
    public void GivenAction_WhenGenerated_ThenTheIsmTransitionComesFirstAndTheEntryContextAndTimeLast()
    {
        var template = WebTemplateTrees.Generate(OptFixtures.MinimalAction);

        template.Tree.ChildIds().ShouldBe(["category", "minimal", "language", "territory", "composer", "context"]);
        var action = template.Tree.At("minimal");
        action.ChildIds().ShouldBe(["ism_transition", "multimedia", "language", "encoding", "subject", "time"]);
        action.At("time").InContext.ShouldBeTrue();
        action.At("time").AqlPath.ShouldBe(Action + "/time");
    }

    [Fact]
    public void GivenActionWithTwoTransitions_WhenGenerated_ThenTheIsmTransitionUnitesTheirStepsAndStates()
    {
        var ism = WebTemplateTrees.Generate(OptFixtures.MinimalAction).Tree.At("minimal", "ism_transition");

        ism.Name.ShouldBe("Ism_transition");
        ism.RmType.ShouldBe("ISM_TRANSITION");
        ism.NodeId.ShouldBeNull();
        (ism.Min, ism.Max).ShouldBe((1, 1));
        ism.AqlPath.ShouldBe(Action + "/ism_transition");
        ism.InContext.ShouldBeTrue();
        ism.ChildIds().ShouldBe(["careflow_step", "current_state", "transition"]);
        ism.Children.ShouldAllBe(child => child.InContext && child.RmType == "DV_CODED_TEXT");

        var careflowStep = ism.At("careflow_step");
        careflowStep.Name.ShouldBe("Careflow_step");
        (careflowStep.Min, careflowStep.Max).ShouldBe((0, 1));
        careflowStep.AqlPath.ShouldBe(Action + "/ism_transition/careflow_step");
        careflowStep.InputsJson().ShouldBe(
            "[{\"suffix\":\"code\",\"type\":\"CODED_TEXT\",\"list\":["
            + "{\"value\":\"at0003\",\"label\":\"Planned\",\"localizedLabels\":{\"en\":\"Planned\"},\"localizedDescriptions\":{\"en\":\"*\"},\"currentStates\":[\"526\"]},"
            + "{\"value\":\"at0004\",\"label\":\"Completed\",\"localizedLabels\":{\"en\":\"Completed\"},\"localizedDescriptions\":{\"en\":\"*\"},\"currentStates\":[\"532\"]}]}]");

        var currentState = ism.At("current_state");
        (currentState.Min, currentState.Max).ShouldBe((1, 1));
        currentState.InputsJson().ShouldBe(
            "[{\"suffix\":\"code\",\"type\":\"CODED_TEXT\",\"list\":[{\"value\":\"526\"},{\"value\":\"532\"}],\"terminology\":\"openehr\"}]");

        var transition = ism.At("transition");
        (transition.Min, transition.Max).ShouldBe((0, 1));
        transition.InputsJson().ShouldBe("[{\"suffix\":\"code\",\"type\":\"TEXT\"},{\"suffix\":\"value\",\"type\":\"TEXT\"}]");
    }

    [Fact]
    public void GivenInstruction_WhenGenerated_ThenNarrativeAndExpiryTimeAreSynthesizedAndOnlyNarrativeIsInContext()
    {
        var instruction = WebTemplateTrees.Generate(OptFixtures.MinimalInstruction).Tree.At("minimal");

        instruction.ChildIds().ShouldBe(["current_activity", "language", "encoding", "subject", "narrative", "expiry_time"]);
        var narrative = instruction.At("narrative");
        narrative.RmType.ShouldBe("DV_TEXT");
        (narrative.Min, narrative.Max).ShouldBe((1, 1));
        narrative.InContext.ShouldBeTrue();
        var expiry = instruction.At("expiry_time");
        expiry.RmType.ShouldBe("DV_DATE_TIME");
        (expiry.Min, expiry.Max).ShouldBe((0, 1));
        expiry.AqlPath.ShouldBe(Instruction + "/expiry_time");
        expiry.InContext.ShouldBeFalse();
    }

    [Fact]
    public void GivenActivity_WhenGenerated_ThenTheConstrainedActionArchetypeIdAndTheSyntheticTimingAreInContext()
    {
        var activity = WebTemplateTrees.Generate(OptFixtures.MinimalInstruction).Tree.At("minimal", "current_activity");

        activity.RmType.ShouldBe("ACTIVITY");
        activity.AqlPath.ShouldBe(Instruction + "/activities[at0001]");
        activity.ChildIds().ShouldBe(["action_archetype_id", "duration", "timing"]);

        var archetypeId = activity.At("action_archetype_id");
        archetypeId.RmType.ShouldBe("STRING");
        archetypeId.Name.ShouldBeNull();
        archetypeId.NodeId.ShouldBe(string.Empty);
        (archetypeId.Min, archetypeId.Max).ShouldBe((1, 1));
        archetypeId.AqlPath.ShouldBe(Instruction + "/activities[at0001]/action_archetype_id");
        archetypeId.InContext.ShouldBeTrue();
        archetypeId.InputsJson().ShouldBe("[{\"type\":\"TEXT\",\"validation\":{\"pattern\":\"openEHR-EHR-ACTION\\\\.minimal\\\\.v1\"}}]");

        var timing = activity.At("timing");
        timing.Name.ShouldBe("Timing");
        timing.RmType.ShouldBe("DV_PARSABLE");
        (timing.Min, timing.Max).ShouldBe((0, 1));
        timing.InContext.ShouldBeTrue();
        timing.Inputs.Select(input => input.Suffix).ShouldBe(["value", "formalism"]);
    }

    [Fact]
    public void GivenCompositionContextRequiredWithoutObjects_WhenGenerated_ThenTheSyntheticContextTakesTheTemplateExistence()
    {
        var parsed = OptFixtures.Parse(OptXml.Template(string.Empty, compositionAttributes: OptXml.Single("context", string.Empty, lower: 1, upper: 1)));

        var context = WebTemplateGenerator.Generate(parsed).Tree.At("context");

        context.Kind.ShouldBe(WebTemplateNodeKind.SyntheticAttribute);
        (context.Min, context.Max).ShouldBe((1, 1));
        context.Route.ShouldHaveSingleItem().Constraint.ShouldBeSameAs(parsed.Definition.Children.Single(attribute => attribute.RmAttributeName == "context"));
    }

    [Fact]
    public void GivenOptionalEntryAttributeRequiredWithoutObjects_WhenGenerated_ThenASyntheticNodeTakesTheTemplateExistence()
    {
        var parsed = OptFixtures.Parse(OptXml.Composition(InlineAction(OptXml.Single("provider", string.Empty, lower: 1, upper: 1))));

        var template = WebTemplateGenerator.Generate(parsed);

        var provider = template.ByPath(InlineActionPath + "/provider");
        provider.Kind.ShouldBe(WebTemplateNodeKind.SyntheticAttribute);
        provider.RmType.ShouldBe("PARTY_PROXY");
        (provider.Min, provider.Max).ShouldBe((1, 1));
        provider.InContext.ShouldBeTrue();
        provider.Route.ShouldHaveSingleItem().Constraint.ShouldNotBeNull().RmAttributeName.ShouldBe("provider");
        template.Warnings().ShouldBeEmpty();
    }

    [Fact]
    public void GivenOptionalEntryAttributeNamedWithoutObjectsOrRequirement_WhenGenerated_ThenItHasNoNode()
    {
        var parsed = OptFixtures.Parse(OptXml.Composition(InlineAction(OptXml.Single("provider", string.Empty, lower: 0, upper: 1))));

        var template = WebTemplateGenerator.Generate(parsed);

        template.ByPath(InlineActionPath).ChildIds().ShouldNotContain("provider");
        template.Warnings().ShouldBeEmpty();
    }

    // A locatable has no synthetic node (its archetype gives its structure), so a required one without objects is reported.
    [Theory]
    [InlineData("protocol")]
    [InlineData("description")]
    public void GivenLocatableAttributeRequiredWithoutObjects_WhenGenerated_ThenItIsReportedAsUnrepresentedAtItsPath(string attribute)
    {
        var parsed = OptFixtures.Parse(OptXml.Composition(InlineAction(OptXml.Single(attribute, string.Empty, lower: 1, upper: 1))));

        var template = WebTemplateGenerator.Generate(parsed);

        template.ByPath(InlineActionPath).ChildIds().ShouldNotContain(attribute);
        template.Warnings().ShouldBe(["unrepresented-constraint@" + InlineActionPath + "/" + attribute]);
    }

    [Fact]
    public void GivenIntervalBoundsConstrainedWithoutObjects_WhenGenerated_ThenARequiredBoundTakesTheExistenceAndAProhibitedOneIsLeftOut()
    {
        const string interval = "DV_INTERVAL&lt;DV_COUNT&gt;";
        var bounds = OptXml.Single("lower", string.Empty, lower: 1, upper: 1) + OptXml.Single("upper", string.Empty, lower: 0, upper: 0);
        var element = OptXml.Complex("ELEMENT", "at0001", OptXml.Single("value", OptXml.Complex(interval, string.Empty, bounds, lower: 1)));
        var parsed = OptFixtures.Parse(OptXml.Template(element, OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Span")));

        var range = WebTemplateGenerator.Generate(parsed).ByPath(OptXml.Cluster + "/items[at0001]/value");

        range.ChildIds().ShouldBe(["lower"]);
        var lower = range.At("lower");
        (lower.Min, lower.Max).ShouldBe((1, 1));
        lower.Route.ShouldHaveSingleItem().Constraint.ShouldNotBeNull().RmAttributeName.ShouldBe("lower");
    }

    [Fact]
    public void GivenCareflowStepInTransitionsWithOverlappingStates_WhenGenerated_ThenItsCurrentStatesListEachCodeOnce()
    {
        var transitions = Transition("at0002", "at0003", "526", "532") + Transition("at0004", "at0003", "532");
        var parsed = OptFixtures.Parse(OptXml.Composition(InlineAction(OptXml.Single("ism_transition", transitions, lower: 1, upper: 1))));

        var careflowStep = WebTemplateGenerator.Generate(parsed).ByPath(InlineActionPath + "/ism_transition/careflow_step");

        careflowStep.Inputs.ShouldHaveSingleItem().List.ShouldHaveSingleItem().CurrentStates.ShouldBe(["526", "532"]);
    }

    [Fact]
    public void GivenTransitionsConstrainingTheCareflowStep_WhenGenerated_ThenItsRouteNamesTheFirstConstraintAndItsBranchesEveryOne()
    {
        var transitions = Transition("at0002", "at0003", "526") + Transition("at0004", "at0003", "532");
        var parsed = OptFixtures.Parse(OptXml.Composition(InlineAction(OptXml.Single("ism_transition", transitions, lower: 1, upper: 1))));
        var first = CareflowStepAttribute(parsed, "at0002");
        var second = CareflowStepAttribute(parsed, "at0004");

        var careflowStep = WebTemplateGenerator.Generate(parsed).ByPath(InlineActionPath + "/ism_transition/careflow_step");

        var step = careflowStep.Route.ShouldHaveSingleItem();
        step.Attribute.ShouldBe("careflow_step");
        step.Constraint.ShouldBeSameAs(first);
        step.UseSite.ShouldBeSameAs(first.Children.Single());
        step.Effective.ShouldBeSameAs(first.Children.Single());
        careflowStep.ValueBranches.Select(branch => branch.Constraint).ShouldBe([first, second]);
        careflowStep.ValueBranches.Select(branch => branch.UseSite).ShouldBe([first.Children.Single(), second.Children.Single()]);
    }

    // Every careflow step lists every current state of its transition, so the union is careflow steps x states of work;
    // 2,000 x 2,000 is twice the default work limit and is refused before the states are listed.
    [Fact]
    public void GivenCareflowStepsTimesCurrentStatesBeyondTheWorkLimit_WhenGenerated_ThenItIsRefusedAtTheCareflowStep()
    {
        var issue = WebTemplateTrees.Refusal(CareflowUnion(steps: 2000, states: 2000));

        issue.ShouldBe(new WebTemplateIssue(InlineActionPath + "/ism_transition/careflow_step", "work-limit", "The web template work limit was exceeded."));
    }

    [Fact]
    public void GivenCareflowUnion_WhenOneStepAndOneStateAreAdded_ThenTheStepStatePairCostsOneMoreWorkUnit()
    {
        var work = new[] { (40, 40), (40, 41), (41, 40), (41, 41) }
            .Select(size => WebTemplateGenerator.Generate(CareflowUnion(size.Item1, size.Item2)).Usage.WorkUnits)
            .ToArray();

        // Each listed careflow step costs 1, each current state given to a step 1 more, and reading the transition's states
        // 1 for its defining_code attribute, 1 for its code phrase and 1 per code: the step x state term makes the mixed
        // difference exactly one unit.
        work.ShouldBe([1896, 1939, 1939, 1983]);
        (work[3] - work[2] - work[1] + work[0]).ShouldBe(1);
    }

    [Fact]
    public void GivenCareflowUnion_WhenOneStepAndOneStateAreAdded_ThenTheStepStatePairCostsTheStateCodeLengthInText()
    {
        var text = new[] { (40, 40), (40, 41), (41, 40), (41, 41) }
            .Select(size => WebTemplateGenerator.Generate(CareflowUnion(size.Item1, size.Item2)).Usage.TextCharacters)
            .ToArray();

        // A step's currentStates is charged as the length of each state code it lists (all four characters here), with no
        // separator: the step x state term of the mixed difference is one code.
        (text[3] - text[2] - text[1] + text[0]).ShouldBe(4);
    }

    [Fact]
    public void GivenCareflowUnion_WhenWorkLimitIsWhatItNeeds_ThenItGeneratesAndOneLessIsRefused()
    {
        var template = CareflowUnion(40, 40);
        var need = WebTemplateGenerator.Generate(template).Usage.WorkUnits;

        Should.NotThrow(() => WebTemplateGenerator.Generate(template, new WebTemplateOptions { MaxWorkUnits = need }));
        WebTemplateTrees.Refusal(template, new WebTemplateOptions { MaxWorkUnits = need - 1 }).Code.ShouldBe("work-limit");
    }

    [Fact]
    public void GivenActionWithoutTransitionConstraint_WhenGenerated_ThenTheIsmTransitionHasThreeUnconstrainedCodedTextChildren()
    {
        var parsed = OptFixtures.Parse(OptXml.Composition(InlineAction(string.Empty)));

        var ism = WebTemplateGenerator.Generate(parsed).ByPath(InlineActionPath + "/ism_transition");

        ism.ChildIds().ShouldBe(["careflow_step", "current_state", "transition"]);
        ism.Children.Select(child => (child.Min, child.Max)).ShouldBe([(0, 1), (1, 1), (0, 1)]);
        ism.Children.ShouldAllBe(child => child.RmType == "DV_CODED_TEXT" && child.InContext && child.ValueBranches.Count == 0);
        ism.Children.ShouldAllBe(child => child.InputsJson() == "[{\"suffix\":\"code\",\"type\":\"TEXT\"},{\"suffix\":\"value\",\"type\":\"TEXT\"}]");
        ism.Children.ShouldAllBe(child => child.Route.Single().Constraint == null && child.Route.Single().UseSite == null);
    }

    private static string InlineAction(string attributes) =>
        OptXml.Root(
            "ACTION",
            InlineActionId,
            attributes,
            OptXml.Term("at0000", "Inline action") + OptXml.Term("at0002", "First") + OptXml.Term("at0003", "Planned") + OptXml.Term("at0004", "Second"));

    /// <summary>An <c>ISM_TRANSITION</c> in the given current states with the local careflow step <paramref name="step"/>.</summary>
    private static string Transition(string nodeId, string step, params string[] states) =>
        OptXml.Complex(
            "ISM_TRANSITION",
            nodeId,
            OptXml.Single("current_state", OptXml.CodedText("openehr", states), lower: 1, upper: 1) + OptXml.Single("careflow_step", OptXml.CodedText("local", step)));

    private static CAttribute CareflowStepAttribute(OperationalTemplate template, string transition) =>
        template.FindByPath(InlineActionPath + "/ism_transition[" + transition + "]").Single().Children.Single(attribute => attribute.RmAttributeName == "careflow_step");

    /// <summary>An action with one transition whose careflow step lists <paramref name="steps"/> local codes and whose current state lists <paramref name="states"/> codes.</summary>
    private static OperationalTemplate CareflowUnion(int steps, int states)
    {
        static string[] Codes(string prefix, int count) =>
            [.. Enumerable.Range(1000, count).Select(code => prefix + code.ToString(System.Globalization.CultureInfo.InvariantCulture))];

        var transition = OptXml.Complex(
            "ISM_TRANSITION",
            "at0002",
            OptXml.Single("current_state", OptXml.CodedText("openehr", Codes(string.Empty, states)), lower: 1, upper: 1)
            + OptXml.Single("careflow_step", OptXml.CodedText("local", Codes("at", steps))));
        return OptFixtures.Parse(OptXml.Composition(InlineAction(OptXml.Single("ism_transition", transition, lower: 1, upper: 1))));
    }
}
