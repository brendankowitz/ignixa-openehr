// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// The vendored openEHR CNF corpus: every valid OPT parses, and every invalid OPT is classified as
/// either rejected by the parser (syntactic) or accepted for later validation (semantic).
/// </summary>
public class CorpusTests
{
    /// <summary>
    /// Invalid fixture → the fragment the parse error's reason must contain, <c>""</c> when the XML
    /// reader's own message is reported, or <see langword="null"/> when the fixture is syntactically
    /// valid and only semantically invalid (deferred to template validation).
    /// </summary>
    private static readonly Dictionary<string, string?> InvalidClassification = new(StringComparer.Ordinal)
    {
        ["invalid_templates/alien_tags/minimal_action.opt"] = "unexpected element 'bullfrog'",
        ["invalid_templates/empty_file/empty_file.opt"] = string.Empty,
        ["invalid_templates/empty_file/empty_xml.opt"] = string.Empty,
        ["invalid_templates/empty_file/empty_xml_template.opt"] = "missing required element 'template_id'",
        ["invalid_templates/multiple_elements/minimal_action_concept_twice_1.opt"] = "duplicate element 'concept'",
        ["invalid_templates/multiple_elements/minimal_action_concept_twice_2.opt"] = "duplicate element 'concept'",
        ["invalid_templates/multiple_elements/minimal_action_definition_twice.opt"] = "duplicate element 'concept'",
        ["invalid_templates/multiple_elements/minimal_action_template-id_twice_1.opt"] = "duplicate element 'template_id'",
        ["invalid_templates/multiple_elements/minimal_action_template-id_twice_2.opt"] = "duplicate element 'template_id'",
        ["invalid_templates/multiple_elements/minimal_action_template-id_twice_3.opt"] = "duplicate element 'template_id'",
        ["invalid_templates/removed_mandatory_elements/minimal_action_removed_concept.opt"] = "missing required element 'concept'",
        ["invalid_templates/removed_mandatory_elements/minimal_action_removed_concept_value.opt"] = null,
        ["invalid_templates/removed_mandatory_elements/minimal_action_removed_definition.opt"] = "missing required element 'definition'",
        ["invalid_templates/removed_mandatory_elements/minimal_action_removed_description_and_concept.opt"] = "missing required element 'concept'",
        ["invalid_templates/removed_template_id/minimal_admin_invalid_1.opt"] = "'template_id' value must not be empty",
        ["invalid_templates/removed_template_id/minimal_admin_invalid_2.opt"] = "missing required element 'value'",
        ["invalid_templates/removed_template_id/minimal_admin_invalid_3.opt"] = "unexpected text in element 'template_id'",
        ["invalid_templates/removed_template_id/minimal_admin_invalid_4.opt"] = "missing required element 'template_id'",
    };

    public static TheoryData<string> InvalidNames => new(InvalidClassification.Keys.Order(StringComparer.Ordinal));

    [Fact]
    public void GivenTestOutput_WhenEnumeratingValidFixtures_ThenExactlyTheVendoredCountIsPresent()
    {
        Fixtures.Valid.Count.ShouldBe(Fixtures.ExpectedValidCount, $"valid OPTs under {Fixtures.Root}");
    }

    [Fact]
    public void GivenTestOutput_WhenEnumeratingInvalidFixtures_ThenExactlyTheVendoredCountIsPresent()
    {
        Fixtures.Invalid.Count.ShouldBe(Fixtures.ExpectedInvalidCount, $"invalid OPTs under {Fixtures.Root}");
    }

    [Fact]
    public void GivenInvalidFixtures_WhenComparedWithTheClassification_ThenEveryFixtureIsClassifiedExactlyOnce()
    {
        Fixtures.Invalid.ShouldBe(InvalidClassification.Keys.Order(StringComparer.Ordinal).ToArray());
    }

    [Theory]
    [MemberData(nameof(Fixtures.ValidNames), MemberType = typeof(Fixtures))]
    public void GivenValidCnfTemplate_WhenParsing_ThenTheDefinitionIsAnArchetypeRootWithATemplateId(string name)
    {
        var template = Fixtures.Parse(name);

        template.TemplateId.ShouldNotBeNullOrWhiteSpace();
        template.Definition.ArchetypeId.ShouldStartWith("openEHR-EHR-");
        template.Definition.Children.ShouldNotBeEmpty();
    }

    [Theory]
    [MemberData(nameof(InvalidNames))]
    public void GivenInvalidCnfTemplate_WhenParsing_ThenItIsRejectedOrAcceptedPerItsClassification(string name)
    {
        var fragment = InvalidClassification[name];

        if (fragment is null)
        {
            Should.NotThrow(() => Fixtures.Parse(name));
            return;
        }

        var error = Should.Throw<OperationalTemplateParseException>(() => Fixtures.Parse(name));
        error.Reason.ShouldContain(fragment, Case.Sensitive);
        if (fragment.Length > 0)
        {
            error.LineNumber.ShouldBeGreaterThan(0);
            error.LinePosition.ShouldBeGreaterThan(0);
        }
    }

    [Fact]
    public void GivenEmptyConcept_WhenParsing_ThenTheEmptyConceptIsKeptForTemplateValidation()
    {
        var template = Fixtures.Parse("invalid_templates/removed_mandatory_elements/minimal_action_removed_concept_value.opt");

        template.Concept.ShouldBe(string.Empty);
    }

    [Fact]
    public void GivenConceptDeclaredTwice_WhenParsing_ThenTheErrorPointsAtTheSecondDeclaration()
    {
        // concept_twice_2 declares <concept> on line 38 and again on line 42.
        var error = Should.Throw<OperationalTemplateParseException>(
            () => Fixtures.Parse("invalid_templates/multiple_elements/minimal_action_concept_twice_2.opt"));

        error.Reason.ShouldContain("duplicate element 'concept'");
        error.LineNumber.ShouldBe(42);
        error.LinePosition.ShouldBe(4);
    }

    [Fact]
    public void GivenTemplateIdRepeatedAfterTheDefinition_WhenParsing_ThenTheRepeatIsRejectedRatherThanIgnored()
    {
        var error = Should.Throw<OperationalTemplateParseException>(
            () => Fixtures.Parse("invalid_templates/multiple_elements/minimal_action_template-id_twice_3.opt"));

        // twice_3 repeats <template_id> at line 515, after </definition>; the one on line 504 belongs to the definition.
        error.Reason.ShouldContain("duplicate element 'template_id'");
        error.LineNumber.ShouldBe(515);
    }

    [Fact]
    public void GivenComplexObjectWithChildrenOutsideAnAttribute_WhenParsing_ThenTheStrayChildrenAreSkipped()
    {
        // clinical_content_validation (a valid fixture) nests an ELEMENT (at0005, line 382) directly in an
        // ITEM_SINGLE, with no C_ATTRIBUTE naming the RM attribute it constrains; it is not addressable by path.
        var template = Fixtures.Parse("valid_templates/validation/clinical_content_validation.opt");

        var single = template
            .FindByPath("/content[openEHR-EHR-EVALUATION.validation_evaliation_test.v0]/data[at0001]")
            .ShouldHaveSingleItem();

        single.RmTypeName.ShouldBe("ITEM_SINGLE");
        single.Children.ShouldBeEmpty();
    }

    [Fact]
    public void GivenComplexObjectWithChildrenOutsideAnAttribute_WhenParsing_ThenAPositionedWarningReportsTheDroppedChildren()
    {
        var template = Fixtures.Parse("valid_templates/validation/clinical_content_validation.opt");

        var issue = template.Issues.ShouldHaveSingleItem();

        issue.Severity.ShouldBe(OperationalTemplateIssueSeverity.Warning);
        issue.Code.ShouldBe("unaddressable-children");
        issue.LineNumber.ShouldBe(382);
        issue.LinePosition.ShouldBe(5); // three tabs, then '<'; the position is the element name's.
        issue.NodeId.ShouldBe("at0001");
        issue.Message.ShouldContain("children");
        issue.Message.ShouldContain("ELEMENT at0005");
    }

    [Theory]
    [MemberData(nameof(Fixtures.ValidNames), MemberType = typeof(Fixtures))]
    public void GivenValidCnfTemplateWithoutStrayChildren_WhenParsing_ThenThereAreNoIssues(string name)
    {
        if (name == "valid_templates/validation/clinical_content_validation.opt")
        {
            return;
        }

        Fixtures.Parse(name).Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenDefinitionDeclaredTwice_WhenParsing_ThenTheFirstDuplicateInDocumentOrderIsReported()
    {
        // definition_twice also repeats <concept> (line 42) before its second <definition> (line 516).
        var error = Should.Throw<OperationalTemplateParseException>(
            () => Fixtures.Parse("invalid_templates/multiple_elements/minimal_action_definition_twice.opt"));

        error.LineNumber.ShouldBe(42);
    }
}
