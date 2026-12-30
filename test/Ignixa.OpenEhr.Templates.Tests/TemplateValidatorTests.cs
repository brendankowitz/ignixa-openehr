// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using static Ignixa.OpenEhr.Templates.Tests.SyntheticOpt;

namespace Ignixa.OpenEhr.Templates.Tests;

public class TemplateValidatorTests
{
    [Theory]
    [InlineData("nested/nested.opt", "nested.en.v1__full")]
    [InlineData("nested/nested.opt", "nested.en.v1__full_without_links")]
    [InlineData("minimal_persistent/persistent_minimal.opt", "persistent_minimal.en.v1__full")]
    [InlineData("minimal_persistent/persistent_minimal.opt", "persistent_minimal.en.v1__full_without_links")]
    [InlineData("validation/composition_evaluation_test.opt", "composition_evaluation_test__full")]
    public void GivenMatchingCnfPair_WhenValidating_ThenTheOriginalPassesAndWrongCategoryFails(string opt, string fixture)
    {
        var template = Fixtures.Parse("valid_templates/" + opt);
        var composition = CnfComposition(fixture);

        Validate(composition, template).ShouldBeEmpty();

        composition.Category!.DefiningCode!.CodeString = "not-an-allowed-category";
        Validate(composition, template).ShouldContain(("/category/defining_code", "code-phrase"));
    }

    [Theory]
    [InlineData("nested/nested.opt", "nested.en.v1__full", true)]
    [InlineData("validation/composition_evaluation_test.opt", "composition_evaluation_test__full", true)]
    [InlineData("validation/clinical_content_validation.opt", "clinical_content_validation__full", false)]
    public void GivenAParsedCnfOpt_WhenValidatingForTheFirstTime_ThenNoOptTextIsReprocessed(
        string opt, string fixture, bool valid)
    {
        var template = Fixtures.Parse("valid_templates/" + opt);
        var composition = CnfComposition(fixture);
        var reads = new List<string>();

        var findings = TemplateValidator.ValidateCore(composition, template, new(), null, CancellationToken.None,
            observeOptText: reads.Add);

        findings.All(issue => issue.LimitReason == TemplateValidationLimitReason.None).ShouldBeTrue();
        (findings.Count == 0).ShouldBe(valid);
        reads.ShouldBeEmpty();
    }

    [Fact]
    public void GivenCnfCompositionForUnknownTemplate_WhenValidating_ThenTemplateIdentityIsReported()
    {
        var template = Fixtures.Parse("valid_templates/nested/nested.opt");

        Validate(CnfComposition("nested.en.v1__invalid_opt_doesnt_exist"), template)
            .ShouldContain(("/archetype_details/template_id", "template-id"));
    }

    [Fact]
    public void GivenCnfCardinalityFixtureWithTenSections_WhenValidating_ThenTheContentLimitIsReported()
    {
        var template = Fixtures.Parse("valid_templates/validation/cardinality_of_section.opt");
        var composition = CnfComposition("cardinality_of_section__full");

        composition.Content!.Count.ShouldBe(10);
        Validate(composition, template).ShouldBe([("/content", "cardinality")]);
    }

    [Fact]
    public void GivenClinicalContentCnfPair_WhenValidating_ThenItsNineMismatchesAreReported()
    {
        var template = Fixtures.Parse("valid_templates/validation/clinical_content_validation.opt");

        Validate(CnfComposition("clinical_content_validation__full"), template).ShouldBe([
            ("/content[openEHR-EHR-EVALUATION.validation_evaliation_test.v0]/data[at0001]/item[at0002]/archetype_node_id", "node-id"),
            ("/content[openEHR-EHR-EVALUATION.validation_evaliation_test.v0]/name/value", "primitive"),
            ("/content[openEHR-EHR-EVALUATION.validation_evaliation_test.v2]/name/value", "primitive"),
            ("/content[openEHR-EHR-EVALUATION.validation_evaliation_test.v1]/name/value", "primitive"),
            ("/content[openEHR-EHR-EVALUATION.validation_evaliation_test.v3]/data[at0001]/rotated", "unknown-attribute"),
            ("/content[openEHR-EHR-EVALUATION.validation_evaliation_test.v3]/name/value", "primitive"),
            ("/content[openEHR-EHR-INSTRUCTION.instruction_test.v0]/archetype_node_id", "node-id"),
            ("/content[openEHR-EHR-ACTION.action_test.v0]/archetype_node_id", "node-id"),
            ("/content[openEHR-EHR-OBSERVATION.observation_test.v0]/archetype_node_id", "node-id"),
        ]);
    }

    [Theory]
    [InlineData("both", "first", null)]
    [InlineData("first", "first", "occurrences")]
    [InlineData("first", "neither", "primitive")]
    public void GivenOverlappingAlternatives_WhenValidating_ThenOnlyFeasibleAssignmentsPass(string first, string second, string? issue)
    {
        var template = Fixtures.ParseXml(Template(Content(Branch("both|first"), Branch("both"))));
        var composition = Root();
        composition.Content = [NamedSection(first), NamedSection(second)];

        var issues = Validate(composition, template);

        switch (issue)
        {
            case null:
                issues.ShouldBeEmpty();
                break;
            case "occurrences":
                issues.ShouldBe([("/content", "occurrences")]);
                break;
            default:
                issues.ShouldContain(("/content[at0001][2]/name/value", issue));
                break;
        }
    }

    [Fact]
    public void GivenAnExplicitlyClosedAttribute_WhenPopulated_ThenOnlyThatAttributeIsRejected()
    {
        var template = Fixtures.ParseXml(Template(
            Attribute("content", "").Replace(Existence("0", "1"), Existence("0", "0"), StringComparison.Ordinal)));
        var composition = Root();
        composition.Context = new EventContext();

        Validate(composition, template).ShouldBeEmpty();
        composition.Content = [NamedSection("extra")];
        Validate(composition, template).ShouldBe([("/content", "existence")]);
    }

    [Fact]
    public void GivenValidOverlappingAlternatives_WhenTheSharedMatchBudgetIsExhausted_ThenValidationStops()
    {
        var template = Fixtures.ParseXml(Template(Content(Branch("both|first"), Branch("both"))));
        var composition = Root();
        composition.Content = [NamedSection("both"), NamedSection("first")];
        TemplateValidator.Validate(composition, template).ShouldBeEmpty();

        var issue = TemplateValidator.Validate(composition, template, new() { MaxWorkUnits = 43 }).ShouldHaveSingleItem();

        issue.Path.ShouldBe("/content[at0001][1]/name/value");
        issue.Code.ShouldBe("unsupported-constraint");
        issue.Message.ShouldBe("The template validation work budget was exceeded.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenANestedRejection_WhenAnotherCandidateMatches_ThenNoDiagnosticTextIsNeeded(bool validFirst)
    {
        var rejected = ComplexObject("SECTION", "at0001", Attribute("name",
            ComplexObject("DV_TEXT", "", Attribute("unknown", ""))));
        var valid = ComplexObject("SECTION", "at0001");
        var template = Fixtures.ParseXml(Template(validFirst ? Content(valid, rejected) : Content(rejected, valid)));
        var composition = Root();
        composition.Content = [NamedSection("one")];

        var findings = TemplateValidator.ValidateCore(composition, template, new(), null, CancellationToken.None,
            new DiagnosticBudget(DiagnosticBudget.Reserve));

        findings.ShouldBeEmpty();
    }

    [Fact]
    public void GivenFailedCandidates_WhenOnlyTheClosestFits_ThenItsFindingIsReported()
    {
        var first = ComplexObject("SECTION", "at0001", Attribute("first", "") + Attribute("second", ""));
        var second = ComplexObject("SECTION", "at0001", Attribute("third", ""));
        var template = Fixtures.ParseXml(Template(Content(first, second)));
        var composition = Root();
        composition.Content = [NamedSection("one")];
        var expected = new TemplateValidationIssue("/content[at0001]/third", "unknown-attribute", "No such RM attribute exists on SECTION.");
        int cost = expected.Path.Length + expected.Code.Length + expected.Message.Length;

        var findings = TemplateValidator.ValidateCore(composition, template, new(), null, CancellationToken.None,
            new DiagnosticBudget(DiagnosticBudget.Reserve + cost));

        findings.ShouldBe([expected]);
    }

    [Fact]
    public void GivenAPriorWarning_WhenWorkRunsOut_ThenOnlyThePositionedWorkFindingIsReported()
    {
        var template = Fixtures.ParseXml(Template(StrayElement("at0001") + Attribute("content", "")));
        var warning = template.Issues.Single();
        int cost = 1 + warning.Code.Length + $"OPT {warning.LineNumber}:{warning.LinePosition}: {warning.Message}".Length;

        var findings = TemplateValidator.ValidateCore(Root(), template, new() { MaxWorkUnits = 1 }, null, CancellationToken.None,
            new DiagnosticBudget(DiagnosticBudget.Reserve + cost));

        var expected = new TemplateValidationIssue("/content", "unsupported-constraint", "The template validation work budget was exceeded.");
        var issue = findings.ShouldHaveSingleItem();
        issue.LimitReason.ShouldBe(TemplateValidationLimitReason.WorkBudgetExceeded);
        issue.ShouldBe(expected);
        issue.GetHashCode().ShouldBe(expected.GetHashCode());
    }

    [Theory]
    [InlineData(88, true)]
    [InlineData(89, false)]
    public void GivenOnlyTheTerminalReserve_WhenTheWorkFindingIsAtItsBoundary_ThenTheWorkCodeIsPreserved(int nameLength, bool positioned)
    {
        string name = new('a', nameLength);
        var template = Fixtures.ParseXml(Template(Attribute(name, "")));

        var findings = TemplateValidator.ValidateCore(Root(), template, new() { MaxWorkUnits = 1 }, null, CancellationToken.None,
            new DiagnosticBudget(DiagnosticBudget.Reserve));

        findings.ShouldHaveSingleItem().LimitReason.ShouldBe(TemplateValidationLimitReason.WorkBudgetExceeded);
        findings.ShouldBe([new TemplateValidationIssue(positioned ? "/" + name : "/", "unsupported-constraint",
            "The template validation work budget was exceeded.")]);
    }

    [Fact]
    public void GivenMatchingCollectionMembers_WhenOccurrenceAssignmentExhaustsTheBudget_ThenValidationStops()
    {
        var template = Fixtures.ParseXml(Template(Content(Branch("both|first"), Branch("both"))));
        var composition = Root();
        composition.Content = [NamedSection("both"), NamedSection("first")];
        TemplateValidator.Validate(composition, template).ShouldBeEmpty();

        int need = WorkProbe.SmallestSufficientBudget(composition, template);
        var issue = TemplateValidator.Validate(composition, template, new() { MaxWorkUnits = need - 1 }).ShouldHaveSingleItem();

        issue.Path.ShouldBe("/content");
        issue.Code.ShouldBe("unsupported-constraint");
    }

    [Fact]
    public void GivenAttributesWithoutAlternatives_WhenTheirVisitsExceedTheBudget_ThenValidationStops()
    {
        var template = Fixtures.ParseXml(Template(Attribute("name", "") + Attribute("content", "")));

        int need = WorkProbe.SmallestSufficientBudget(Root(), template);
        var issue = TemplateValidator.Validate(Root(), template, new() { MaxWorkUnits = need - 1 }).ShouldHaveSingleItem();

        issue.Path.ShouldBe("/content");
        issue.Code.ShouldBe("unsupported-constraint");
    }

    [Fact]
    public void GivenACollectionWithoutAlternatives_WhenItsSetupExceedsTheBudget_ThenValidationStops()
    {
        var template = Fixtures.ParseXml(Template(Attribute("content", "")));
        var composition = Root();
        composition.Content = [NamedSection("one"), NamedSection("two")];

        int need = WorkProbe.SmallestSufficientBudget(composition, template);
        var issue = TemplateValidator.Validate(composition, template, new() { MaxWorkUnits = need - 1 }).ShouldHaveSingleItem();

        issue.Path.ShouldBe("/content");
        issue.Code.ShouldBe("unsupported-constraint");
    }

    [Fact]
    public void GivenCanceledValidation_WhenValidating_ThenTheCancellationPropagates()
    {
        var template = Fixtures.ParseXml(Template());
        using var source = new CancellationTokenSource();
        source.Cancel();

        Should.Throw<OperationCanceledException>(() => TemplateValidator.Validate(Root(), template, new(), source.Token))
            .CancellationToken.ShouldBe(source.Token);
    }

    [Fact]
    public void GivenTwoPatternMatches_WhenTheirCombinedTimeExhaustsTheAllowance_ThenOnlyTheTypedRefusalIsReported()
    {
        var template = Fixtures.ParseXml(Template(Content(Branch("batch-apple|batch-pear"))
            .Replace(Occurrences("1", "1"), Occurrences("1", "2"), StringComparison.Ordinal)));
        var composition = Root();
        composition.Content = [NamedSection("batch-apple"), NamedSection("batch-pear")];
        var options = new TemplateValidationOptions { PatternClock = new SteppingPatternClock() };

        var issue = TemplateValidator.Validate(composition, template, options).ShouldHaveSingleItem();

        issue.LimitReason.ShouldBe(TemplateValidationLimitReason.WorkBudgetExceeded);
        issue.Path.ShouldBe("/content[at0001][2]/name/value");
        issue.Message.ShouldBe("The template validation work budget was exceeded.");
    }

    [Fact]
    public void GivenABatchAllowance_WhenValidatingTwice_ThenOnlyCallsWithTheSharedBudgetAccumulatePatternTime()
    {
        var template = Fixtures.ParseXml(Template(Content(Branch("single-pattern-budget"))));
        var composition = Root();
        composition.Content = [NamedSection("single-pattern-budget")];
        var clock = new SteppingPatternClock();
        var options = new TemplateValidationOptions { PatternClock = clock };
        var sharedBudget = new TemplateValidationWorkBudget(100_000, clock);

        TemplateValidator.Validate(composition, template, options).ShouldBeEmpty();
        TemplateValidator.Validate(composition, template, options).ShouldBeEmpty();
        TemplateValidator.Validate(sharedBudget, composition, template, options).ShouldBeEmpty();
        TemplateValidator.Validate(sharedBudget, composition, template, options).ShouldHaveSingleItem()
            .LimitReason.ShouldBe(TemplateValidationLimitReason.WorkBudgetExceeded);
    }

    [Fact]
    public void GivenAnOversizedPatternOnOptionalContent_WhenTheValueIsAbsent_ThenValidationDoesNotReachThePattern()
    {
        var pattern = "(?#" + new string('x', 4092) + ")a";
        var template = Fixtures.ParseXml(Template(Content(Branch(pattern))));
        var reads = new List<string>();

        template.Issues.ShouldBeEmpty();
        TemplateValidator.ValidateCore(Root(), template, new(), null, CancellationToken.None, observeOptText: reads.Add)
            .ShouldBeEmpty();
        reads.ShouldBeEmpty();
    }

    [Fact]
    public void GivenCancellationInTheColdReadHook_WhenCheckingAPattern_ThenTheCallerTokenPropagates()
    {
        const string pattern = "cancel-during-cold-pattern-read";
        var template = Fixtures.ParseXml(Template(Content(Branch(pattern))));
        var composition = Root();
        composition.Content = [NamedSection(pattern)];
        using var source = new CancellationTokenSource();

        Should.Throw<OperationCanceledException>(() => TemplateValidator.ValidateCore(
            composition, template, new(), null, source.Token, observeOptText: text =>
            {
                if (text == pattern)
                {
                    source.Cancel();
                }
            })).CancellationToken.ShouldBe(source.Token);
    }

    [Fact]
    public void GivenAWorkBudgetSharedByTwoValidations_WhenTheirCombinedWorkExceedsIt_ThenTheSecondStops()
    {
        var template = Fixtures.ParseXml(Template(Attribute("name", "") + Attribute("content", "")));
        int need = WorkProbe.SmallestSufficientBudget(Root(), template);
        var options = new TemplateValidationOptions { MaxWorkUnits = need };
        var sharedBudget = new TemplateValidationWorkBudget(2 * need - 1);

        TemplateValidator.Validate(sharedBudget, Root(), template, options).ShouldBeEmpty();
        var issue = TemplateValidator.Validate(sharedBudget, Root(), template, options).ShouldHaveSingleItem();

        issue.Path.ShouldBe("/content");
        issue.Code.ShouldBe("unsupported-constraint");
        issue.LimitReason.ShouldBe(TemplateValidationLimitReason.WorkBudgetExceeded);
        TemplateValidator.Validate(Root(), template, options).ShouldBeEmpty();
    }

    [Fact]
    public void GivenPresentEmptyCollection_WhenBelowCardinality_ThenItIsNotTreatedAsAbsent()
    {
        var template = Fixtures.ParseXml(Template(Content(Branch("first"))));
        var composition = Root();

        Validate(composition, template).ShouldBeEmpty();
        composition.Content = [];
        Validate(composition, template).ShouldContain(("/content", "cardinality"));
    }

    [Fact]
    public void GivenCollectionWithNullMember_WhenValidating_ThenTheMemberIsReported()
    {
        var template = Fixtures.ParseXml(Template(Content(Branch("first"))));
        var composition = Root();
        composition.Content = [NamedSection("first"), null!];

        Validate(composition, template).ShouldContain(("/content[2]", "null-member"));
    }

    [Fact]
    public void GivenWrongRmTypeAtAMatchingNodeId_WhenValidating_ThenTypeMismatchIsReported()
    {
        var template = Fixtures.ParseXml(Template(Content(Branch("first"))));
        var composition = Root();
        composition.Content = [new Evaluation { ArchetypeNodeId = "at0001" }];

        Validate(composition, template).ShouldBe([("/content[at0001]", "rm-type")]);
    }

    [Theory]
    [InlineData(@"openEHR-EHR-SECTION\.(allowed|excluded)\.v1", @"openEHR-EHR-SECTION\.excluded\.v1", "openEHR-EHR-SECTION.allowed.v1", null)]
    [InlineData(@"openEHR-EHR-SECTION\.(allowed|excluded)\.v1", @"openEHR-EHR-SECTION\.excluded\.v1", "openEHR-EHR-SECTION.excluded.v1", "slot")]
    [InlineData(@"openEHR-EHR-SECTION\.(allowed|excluded)\.v1", @"openEHR-EHR-SECTION\.excluded\.v1", "openEHR-EHR-SECTION.other.v1", "slot")]
    [InlineData(@"openEHR-EHR-SECTION\.(allowed|excluded)\.v1", @"openEHR-EHR-SECTION\.excluded\.v1", "at0001", "slot")]
    [InlineData(@"openEHR-EHR-SECTION\.allowed\.v1", ".*", "openEHR-EHR-SECTION.allowed.v1", null)]
    [InlineData(@"openEHR-EHR-SECTION\.allowed\.v1", ".*", "openEHR-EHR-SECTION.other.v1", "slot")]
    [InlineData(".*", @"openEHR-EHR-SECTION\.excluded\.v1", "openEHR-EHR-SECTION.allowed.v1", null)]
    [InlineData(".*", @"openEHR-EHR-SECTION\.excluded\.v1", "openEHR-EHR-SECTION.excluded.v1", "slot")]
    [InlineData(null, ".*", "openEHR-EHR-SECTION.allowed.v1", "slot")]
    public void GivenARestrictedArchetypeSlot_WhenValidating_ThenCatchAllAndSpecificAssertionsHaveTheCorrectPrecedence(
        string? include, string exclude, string id, string? issue)
    {
        var slot = $"""
            <children xsi:type="ARCHETYPE_SLOT"><rm_type_name>SECTION</rm_type_name>{Occurrences("1", "1")}<node_id>at0001</node_id>
              {(include is null ? "" : SlotAssertion("includes", include))}
              {SlotAssertion("excludes", exclude)}
            </children>
            """;
        var template = Fixtures.ParseXml(Template(Content(slot)));
        var composition = Root();
        composition.Content = [new Section
        {
            ArchetypeNodeId = id,
            ArchetypeDetails = new Archetyped { ArchetypeId = new ArchetypeId { Value = id }, RmVersion = "1.1.0" },
        }];

        var reads = new List<string>();
        var issues = TemplateValidator.ValidateCore(composition, template, new(), null, CancellationToken.None,
            observeOptText: reads.Add).Select(finding => (finding.Path, finding.Code));
        // Only cold slot regexes may be read; which ones are cold depends on the process cache.
        reads.ShouldAllBe(text => text == include || text == exclude);
        if (issue is null)
        {
            issues.ShouldBeEmpty();
        }
        else
        {
            issues.ShouldBe([($"/content[{id}]", issue)]);
        }
    }

    [Fact]
    public void GivenSlotIdentity_WhenValidating_ThenEncodedClassMustMatchTheRuntimeType()
    {
        var slot = $"""
            <children xsi:type="ARCHETYPE_SLOT"><rm_type_name>SECTION</rm_type_name>
            {Occurrences("1", "1")}<node_id>at0001</node_id></children>
            """;
        var template = Fixtures.ParseXml(Template(Content(slot)));
        var composition = Root();
        const string spoof = "example.org::openEHR-EHR-OBSERVATION.allowed.v1.2";
        var section = new Section
        {
            ArchetypeNodeId = spoof,
            ArchetypeDetails = new Archetyped { ArchetypeId = new ArchetypeId { Value = spoof }, RmVersion = "1.1.0" },
        };
        composition.Content = [section];
        Validate(composition, template).ShouldBe([($"/content[{spoof}]", "slot")]);

        const string correct = "example.org::openEHR-EHR-SECTION.allowed.v1.2";
        section.ArchetypeNodeId = correct;
        section.ArchetypeDetails.ArchetypeId.Value = correct;
        Validate(composition, template).ShouldBeEmpty();
    }

    [Fact]
    public void GivenInternalReferenceWithOwnNodeId_WhenValidating_ThenItsTargetConstraintsApplyAtTheUseSite()
    {
        var text = Attribute("value", Primitive("STRING", "C_STRING", "<list>allowed</list>"));
        var reference = $"""
            <children xsi:type="ARCHETYPE_INTERNAL_REF"><rm_type_name>SECTION</rm_type_name>
            {Occurrences("1", "1")}<node_id>at0002</node_id><target_path>/content[at0001]</target_path></children>
            """;
        var target = ComplexObject("SECTION", "at0001", Attribute("name", ComplexObject("DV_TEXT", "", text)));
        var template = Fixtures.ParseXml(Template(Content(target, reference)));
        var composition = Root();
        var useSite = new Section { ArchetypeNodeId = "at0002", Name = new DvText { Value = "allowed" } };
        composition.Content = [useSite];

        ValidateWithoutOptText(composition, template).ShouldBeEmpty();
        useSite.Name.Value = "not allowed";
        ValidateWithoutOptText(composition, template).ShouldBe([("/content[at0002]/name/value", "primitive")]);
    }

    [Theory]
    [InlineData("UNKNOWN_SECTION", null)]
    [InlineData("UNKNOWN_SECTIOM", "internal-reference")]
    public void GivenAnUnregisteredReferenceType_WhenCheckingItsTarget_ThenOnlyTheExactTypeNameMatches(
        string referenceType, string? issueCode)
    {
        var reference = $"""
            <children xsi:type="ARCHETYPE_INTERNAL_REF"><rm_type_name>{referenceType}</rm_type_name>
            {Occurrences("0", "1")}<node_id>at0002</node_id><target_path>/content[ at0001 ]</target_path></children>
            """;
        var template = Fixtures.ParseXml(Template(Content(ComplexObject("UNKNOWN_SECTION", "at0001"), reference)));
        var composition = Root();
        composition.Content = null;

        var findings = TemplateValidator.Validate(composition, template);

        if (issueCode is null)
        {
            findings.ShouldBeEmpty();
        }
        else
        {
            findings.ShouldHaveSingleItem().Code.ShouldBe(issueCode);
        }
    }

    [Fact]
    public void GivenBrokenReference_WhenOptionalContentIsAbsentOrPresent_ThenReportTheDeclaredReferenceOnce()
    {
        var reference = $"""
            <children xsi:type="ARCHETYPE_INTERNAL_REF"><rm_type_name>SECTION</rm_type_name>
            {Occurrences("0", "1")}<node_id>at0002</node_id><target_path>/content[at9999]</target_path></children>
            """;
        var template = Fixtures.ParseXml(Template(Content(reference)));
        var composition = Root();
        composition.Content = null;
        Validate(composition, template).ShouldBe([("/content[at0002]", "internal-reference")]);

        composition.Content = [NamedSection("one")];
        Validate(composition, template).ShouldBe([("/content[at0002]", "internal-reference")]);
    }

    [Fact]
    public void GivenAReferenceInAbsentContent_WhenLookupExceedsTheSharedBudget_ThenPreflightStops()
    {
        var reference = $"""
            <children xsi:type="ARCHETYPE_INTERNAL_REF"><rm_type_name>SECTION</rm_type_name>
            {Occurrences("0", "1")}<node_id>at0002</node_id><target_path>/content[at0001]</target_path></children>
            """;
        var template = Fixtures.ParseXml(Template(Content(ComplexObject("SECTION", "at0001"), reference)));
        var composition = Root();
        TemplateValidator.Validate(composition, template).ShouldBeEmpty();

        var issue = TemplateValidator.Validate(new TemplateValidationWorkBudget(6), composition, template, new()).ShouldHaveSingleItem();

        (issue.Path, issue.Code).ShouldBe(("/content[at0002]", "unsupported-constraint"));
    }

    [Fact]
    public void GivenSelectedAttributeWithReference_WhenDescending_ThenTargetLookupUsesTheCallerBudget()
    {
        var reference = $"""
            <children xsi:type="ARCHETYPE_INTERNAL_REF"><rm_type_name>SECTION</rm_type_name>
            {Occurrences("0", "1")}<node_id>at0002</node_id><target_path>/content[at0001]</target_path></children>
            """;
        var template = Fixtures.ParseXml(Template(Content(ComplexObject("SECTION", "at0001"), reference)));
        var debits = new List<long>();
        var reads = new List<string>();

        var descent = TemplateConstraintResolver.Children(
            TemplateNode.Root(template), template.Definition.Children.Single(), debits.Add, reads.Add);

        descent.Issue.ShouldBeNull();
        descent.Nodes.Count.ShouldBe(2);
        debits.ShouldContain(16L);
        reads.ShouldBeEmpty();
    }

    [Fact]
    public void GivenASelectedAttribute_WhenUnrelatedDeclarationsAreAdded_ThenDescentHasTheSameCost()
    {
        var selected = Content(ComplexObject("SECTION", "at0001"));
        var unrelated = string.Concat(Enumerable.Repeat(Attribute("context", ""), 8));

        var narrow = Descend(selected);
        var wide = Descend(unrelated + selected);

        narrow.ShouldBeGreaterThan(0);
        wide.ShouldBe(narrow);

        static long Descend(string definition)
        {
            var template = Fixtures.ParseXml(Template(definition));
            var attribute = template.Definition.Children.Single(a => a.RmAttributeName == "content");
            long work = 0;
            var descent = TemplateConstraintResolver.Children(TemplateNode.Root(template), attribute, units => work += units);
            descent.Nodes.ShouldHaveSingleItem().NodeId.ShouldBe("at0001");
            return work;
        }
    }

    [Fact]
    public void GivenOverlongReferenceChainInAbsentContent_WhenValidating_ThenOnlyFailingStartsAreReported()
    {
        static string Chain(int length)
        {
            var references = Enumerable.Range(1, length).Select(i => FormattableString.Invariant($"""
                <children xsi:type="ARCHETYPE_INTERNAL_REF"><rm_type_name>SECTION</rm_type_name>
                {Occurrences("0", "1")}<node_id>at{i:0000}</node_id><target_path>/content[at{i + 1:0000}]</target_path></children>
                """));
            return Template(Content([.. references, ComplexObject("SECTION", FormattableString.Invariant($"at{length + 1:0000}"))]));
        }

        var composition = Root();
        composition.Content = null;
        Validate(composition, Fixtures.ParseXml(Chain(32))).ShouldBeEmpty();

        var issue = TemplateValidator.Validate(composition, Fixtures.ParseXml(Chain(33))).ShouldHaveSingleItem();
        (issue.Path, issue.Code).ShouldBe(("/content[at0001]", "internal-reference"));
        issue.Message.ShouldContain("/content[at0033]");

        Validate(composition, Fixtures.ParseXml(Chain(34))).ShouldBe([
            ("/content[at0001]", "internal-reference"),
            ("/content[at0002]", "internal-reference"),
        ]);
    }

    [Fact]
    public void GivenUniqueContent_WhenValidating_ThenSeparatelyAllocatedMembersAreComparedByRmValues()
    {
        var template = UniqueContent();
        var composition = Root();
        var first = NamedSection("same");
        first.Items = [NamedSection("one"), NamedSection("two")];
        var second = NamedSection("same");
        second.Items = [NamedSection("two"), NamedSection("one")];
        composition.Content = [first, second];

        Validate(composition, template).ShouldBeEmpty();

        second.Items.Reverse();
        Validate(composition, template).ShouldBe([("/content[at0001][2]", "cardinality")]);
    }

    [Fact]
    public void GivenUniqueContentWithSeparateCycles_WhenValidating_ThenUnprovenUniquenessIsReported()
    {
        var composition = Root();
        var first = NamedSection("loop");
        first.Items = [first];
        var second = NamedSection("loop");
        second.Items = [second];
        composition.Content = [first, second];

        Validate(composition, UniqueContent()).ShouldBe([("/content", "unsupported-constraint")]);
    }

    [Fact]
    public void GivenUniqueContentWithQuantities_WhenValidating_ThenComparisonUsesExactNumericValues()
    {
        static Evaluation Entry(double magnitude) => new()
        {
            Data = new ItemSingle { Item = new Element { Value = new DvQuantity { Magnitude = magnitude, Units = "kg" } } },
        };

        var composition = Root();
        composition.Content = [Entry(0), Entry(double.Epsilon)];
        Validate(composition, UniqueContent()).ShouldBeEmpty();

        composition.Content = [Entry(0), Entry(-0d)];
        Validate(composition, UniqueContent()).ShouldBe([("/content[2]", "cardinality")]);
    }

    [Fact]
    public void GivenUniqueContentWithEquivalentIntervalClosures_WhenValidating_ThenBothStorageFormsAreDuplicates()
    {
        var broad = new DvInterval<DvOrdered> { Lower = new DvCount { Magnitude = 1 }, Upper = new DvCount { Magnitude = 2 } };
        var narrow = new DvInterval<DvCount> { Lower = new DvCount { Magnitude = 1 }, Upper = new DvCount { Magnitude = 2 } };
        OpenEhrJson.Serialize(broad).ShouldBe(OpenEhrJson.Serialize(narrow));

        var template = UniqueContent();
        var composition = Root();
        composition.Content = [IntervalEntry(narrow), IntervalEntry(new DvInterval<DvCount>
        {
            Lower = new DvCount { Magnitude = 1 },
            Upper = new DvCount { Magnitude = 2 },
        })];
        Validate(composition, template).ShouldBe([("/content[at0001][2]", "cardinality")]);

        composition.Content = [IntervalEntry(broad), IntervalEntry(narrow)];
        Validate(composition, template).ShouldBe([("/content[at0001][2]", "cardinality")]);
        composition.Content.Reverse();
        Validate(composition, template).ShouldBe([("/content[at0001][2]", "cardinality")]);
    }

    [Fact]
    public void GivenUniqueContentWithDifferentIntervalBounds_WhenValidating_ThenMembersRemainDistinct()
    {
        var broad = new DvInterval<DvOrdered> { Lower = new DvCount { Magnitude = 1 }, Upper = new DvCount { Magnitude = 3 } };
        var narrow = new DvInterval<DvCount> { Lower = new DvCount { Magnitude = 1 }, Upper = new DvCount { Magnitude = 2 } };
        var composition = Root();
        composition.Content = [IntervalEntry(broad), IntervalEntry(narrow)];
        var template = UniqueContent();
        Validate(composition, template).ShouldBeEmpty();

        broad.Upper = new DvQuantity { Magnitude = 2, Units = "kg" };
        Validate(composition, template).ShouldBeEmpty();

        broad.Upper = new DvCount { Magnitude = 2 };
        broad.UpperIncluded = true;
        Validate(composition, template).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("POINT_EVENT", true)]
    [InlineData("INTERVAL_EVENT", false)]
    [InlineData("EVENT", false)]
    public void GivenClosedGenericEvent_WhenFillingSlot_ThenTheIdMustNameItsConcreteRmClass(string rmClass, bool valid)
    {
        var slot = $"""
            <children xsi:type="ARCHETYPE_SLOT"><rm_type_name>EVENT</rm_type_name>
              {Occurrences("1", "1")}<node_id>at0001</node_id>
            </children>
            """;
        var history = ComplexObject("HISTORY", "at0002", Attribute("events", slot));
        var template = Fixtures.ParseXml(Template(Content(ComplexObject("OBSERVATION", "at0003", Attribute("data", history)))));
        var id = $"openEHR-EHR-{rmClass}.synthetic.v1";
        var composition = Root();
        composition.Content = [new Observation
        {
            ArchetypeNodeId = "at0003",
            Data = new History<ItemStructure>
            {
                ArchetypeNodeId = "at0002",
                Events = [new PointEvent<ItemStructure>
                {
                    ArchetypeNodeId = id,
                    ArchetypeDetails = new Archetyped { ArchetypeId = new ArchetypeId { Value = id }, RmVersion = "1.1.0" },
                }],
            },
        }];

        Validate(composition, template).ShouldBe(valid ? [] : [($"/content[at0003]/data[at0002]/events[{id}]", "slot")]);
    }

    private static Evaluation IntervalEntry(DataValue interval) => new()
    {
        ArchetypeNodeId = "at0001",
        Data = new ItemSingle { Item = new Element { Value = interval } },
    };

    [Fact]
    public void GivenDeepUniqueContent_WhenValidating_ThenComparisonStopsWithAnExplicitFinding()
    {
        static Section DeepSection()
        {
            var root = NamedSection("root");
            var location = root;
            for (var i = 0; i < 256; i++)
            {
                var next = NamedSection("nested");
                location.Items = [next];
                location = next;
            }

            return root;
        }

        var composition = Root();
        composition.Content = [DeepSection(), DeepSection()];
        Validate(composition, UniqueContent()).ShouldBe([("/content", "unsupported-constraint")]);
    }

    private static OperationalTemplate UniqueContent() =>
        Fixtures.ParseXml(Template(Content().Replace("<is_unique>false</is_unique>", "<is_unique>true</is_unique>", StringComparison.Ordinal)));

    [Fact]
    public void GivenUniqueContentWithMultidimensionalAccuracy_WhenValidating_ThenUniquenessIsReportedAsUnsupported()
    {
        static Evaluation Entry() => IntervalEntry(new DvQuantity { Accuracy = Array.CreateInstance(typeof(int), 1, 1) });
        var composition = Root();
        composition.Content = [Entry(), Entry()];

        Validate(composition, UniqueContent()).ShouldBe([("/content", "unsupported-constraint")]);
    }

    [Fact]
    public void GivenCycleInConstrainedGraph_WhenValidating_ThenTheBackEdgeIsReported()
    {
        var items = Attribute("items", ComplexObject("SECTION", "at0001"));
        var template = Fixtures.ParseXml(Template(Content(ComplexObject("SECTION", "at0001", items))));
        var composition = Root();
        var section = NamedSection("loop");
        section.Items = [section];
        composition.Content = [section];

        Validate(composition, template).ShouldBe([("/content[at0001]/items[at0001]", "cycle")]);
    }

    private static string SlotAssertion(string tag, string pattern) =>
        $"""
        <{tag}><expression xsi:type="EXPR_BINARY_OPERATOR"><type>Boolean</type><operator>2007</operator>
          <precedence_overridden>false</precedence_overridden>
          <left_operand xsi:type="EXPR_LEAF"><type>String</type><item xsi:type="xs:string" xmlns:xs="http://www.w3.org/2001/XMLSchema">archetype_id/value</item>
            <reference_type>attribute</reference_type></left_operand>
          <right_operand xsi:type="EXPR_LEAF"><type>String</type><item xsi:type="C_STRING"><pattern>{pattern}</pattern></item>
            <reference_type>constraint</reference_type></right_operand>
        </expression></{tag}>
        """;

    private static string Content(params string[] children) =>
        $"""
        <attributes xsi:type="C_MULTIPLE_ATTRIBUTE"><rm_attribute_name>content</rm_attribute_name>
          {Existence("0", "1")}
          <cardinality><is_ordered>true</is_ordered><is_unique>false</is_unique>
            {Occurrences("1", "2").Replace("occurrences>", "interval>", StringComparison.Ordinal)}
          </cardinality>{string.Concat(children)}
        </attributes>
        """;

    private static string Branch(string pattern) =>
        ComplexObject("SECTION", "at0001", Attribute("name", ComplexObject("DV_TEXT", "", Attribute("value",
            Primitive("STRING", "C_STRING", $"<pattern>{pattern}</pattern>")))))
        .Replace(Occurrences("0", "1"), Occurrences("1", "1"), StringComparison.Ordinal);

    private static Composition Root() => new()
    {
        ArchetypeNodeId = RootArchetypeId,
        ArchetypeDetails = new Archetyped
        {
            ArchetypeId = new ArchetypeId { Value = RootArchetypeId },
            TemplateId = new TemplateId { Value = "synthetic.en.v1" },
            RmVersion = "1.1.0",
        },
    };

    private static Section NamedSection(string name) => new() { ArchetypeNodeId = "at0001", Name = new DvText { Value = name } };

    private sealed class SteppingPatternClock : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks += TimeSpan.FromSeconds(3).Ticks;
    }

    private static Composition CnfComposition(string fixture) =>
        OpenEhrJson.Deserialize<Composition>(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "cnf-json", fixture + ".json")));

    private static IEnumerable<(string Path, string Code)> Validate(Composition composition, OperationalTemplate template) =>
        TemplateValidator.Validate(composition, template).Select(issue => (issue.Path, issue.Code));

    private static IEnumerable<(string Path, string Code)> ValidateWithoutOptText(Composition composition, OperationalTemplate template)
    {
        var reads = new List<string>();
        var findings = TemplateValidator.ValidateCore(composition, template, new(), null, CancellationToken.None,
            observeOptText: reads.Add);
        reads.ShouldBeEmpty();
        return findings.Select(issue => (issue.Path, issue.Code));
    }
}
