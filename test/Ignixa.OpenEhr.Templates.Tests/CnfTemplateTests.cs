// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// Model content read from specific CNF fixtures, asserted against values visible in the fixture XML.
/// </summary>
public class CnfTemplateTests
{
    private const string VitalSigns = "valid_templates/all_types/ehrn_vital_signs.v2.opt";
    private const string AllTypes = "valid_templates/all_types/Test_all_types.opt";
    private const string BloodPressure = "/content[openEHR-EHR-SECTION.vital_signs.v1]/items[openEHR-EHR-OBSERVATION.blood_pressure.v2]";
    private const string AllTypesItems = "/content[openEHR-EHR-OBSERVATION.test_all_types.v1]/data[at0001]/events[at0002]/data[at0003]/items";

    [Theory]
    [MemberData(nameof(Fixtures.ValidNames), MemberType = typeof(Fixtures))]
    public void GivenValidCnfTemplate_WhenFindingEveryWalkedPath_ThenTheWalkedNodeIsAmongTheMatches(string name)
    {
        var template = Fixtures.Parse(name);

        foreach (var (path, node) in TemplateWalker.Walk(template))
        {
            template.FindByPath(path).ShouldContain(node, path);
        }
    }

    [Fact]
    public void GivenVitalSigns_WhenParsing_ThenHeaderFieldsAreRead()
    {
        var template = Fixtures.Parse(VitalSigns);

        template.TemplateId.ShouldBe("ehrn_vital_signs.v2");
        template.Concept.ShouldBe("ehrn_vital_signs.v2");
        template.Language.ShouldBe(new CodePhrase("ISO_639-1", "en"));
        template.Definition.ArchetypeId.ShouldBe("openEHR-EHR-COMPOSITION.encounter.v1");
        template.Definition.RmTypeName.ShouldBe("COMPOSITION");
        template.Definition.NodeId.ShouldBe("at0000");
        template.Definition.Occurrences.ShouldBe(new Interval<int>(1, true, 1, true));
    }

    [Fact]
    public void GivenVitalSigns_WhenFindingSystolic_ThenTheQuantityConstraintIsReadWithItsExcludedUpperBound()
    {
        var template = Fixtures.Parse(VitalSigns);

        var systolic = TemplateWalker.Single<CDvQuantity>(
            template, BloodPressure + "/data[at0001]/events[at0006]/data[at0003]/items[at0004]/value");

        systolic.RmTypeName.ShouldBe("DV_QUANTITY");
        systolic.Property.ShouldBeNull();
        systolic.AssumedValue.ShouldBeNull();
        var item = systolic.List.ShouldHaveSingleItem();
        item.Units.ShouldBe("mm[Hg]");
        item.Magnitude.ShouldBe(new Interval<double>(0.0, true, 1000.0, false));
        item.Precision.ShouldBe(new Interval<int>(0, true, 0, true));
    }

    [Fact]
    public void GivenVitalSigns_WhenFindingTheExertionSlot_ThenItsIncludeAssertionTreeIsRead()
    {
        var template = Fixtures.Parse(VitalSigns);

        var slot = TemplateWalker.Single<ArchetypeSlot>(
            template, BloodPressure + "/data[at0001]/events[at0006]/state[at0007]/items[at1030]");

        slot.RmTypeName.ShouldBe("CLUSTER");
        slot.Excludes.ShouldBeEmpty();
        var include = slot.Includes.ShouldHaveSingleItem();
        include.StringExpression.ShouldBe(@"archetype_id/value matches {/openEHR-EHR-CLUSTER\.level_of_exertion(-[a-zA-Z0-9_]+)*\.v1/}");
        var matches = include.Expression.ShouldBeOfType<ExprBinaryOperator>();
        matches.OperatorCode.ShouldBe(2007);
        matches.ResultType.ShouldBe("Boolean");
        var left = matches.LeftOperand.ShouldBeOfType<ExprLeaf>();
        left.ItemText.ShouldBe("archetype_id/value");
        left.ItemConstraint.ShouldBeNull();
        left.ReferenceType.ShouldBe("attribute");
        var right = matches.RightOperand.ShouldBeOfType<ExprLeaf>();
        right.ReferenceType.ShouldBe("constraint");
        right.ItemConstraint.ShouldBeOfType<CString>().Pattern.ShouldBe(@"openEHR-EHR-CLUSTER\.level_of_exertion(-[a-zA-Z0-9_]+)*\.v1");
    }

    [Fact]
    public void GivenVitalSigns_WhenFindingPrimitiveItems_ThenRangesAndAssumedValuesAreRead()
    {
        var template = Fixtures.Parse(VitalSigns);

        var integer = TemplateWalker.Single<CPrimitiveObject>(
            template, "/context/other_context[at0001]/items[openEHR-EHR-CLUSTER.ehrn_metadata.v0]/items[at0001]/value/magnitude");
        var width = TemplateWalker.Single<CPrimitiveObject>(template, BloodPressure + "/data[at0001]/events[at1042]/width/value");
        var numerator = TemplateWalker.Single<CPrimitiveObject>(
            template,
            "/content[openEHR-EHR-SECTION.vital_signs.v1]/items[openEHR-EHR-OBSERVATION.pulse_oximetry.v1]/data[at0001]/events[at0002]/data[at0003]/items[at0006]/value/numerator");

        var range = integer.Item.ShouldBeOfType<CInteger>();
        range.List.ShouldBeEmpty();
        range.Range.ShouldBe(new Interval<int>(0, true, 10, true));
        range.AssumedValue.ShouldBe(0);
        width.Item.ShouldBeOfType<CDuration>().Range.ShouldBe(new Iso8601Interval("PT24H", true, "PT24H", true));
        numerator.Item.ShouldBeOfType<CReal>();
    }

    [Fact]
    public void GivenVitalSigns_WhenReadingTheBloodPressureRoot_ThenTermsAndBindingsAreScopedToThatRoot()
    {
        var template = Fixtures.Parse(VitalSigns);
        var bloodPressure = TemplateWalker.Single<CArchetypeRoot>(template, BloodPressure);

        template.TermText(template.Definition, "at0000", "en").ShouldBe("EHRN Vital signs.v2");
        template.TermText(bloodPressure, "at0000", "en").ShouldBe("Blood pressure");
        template.TermText(bloodPressure, "at0004", "en").ShouldBe("Systolic");
        // The fixture binds with the legacy bracketed form; the parser keeps code_string as written.
        bloodPressure.TermBindings.ShouldContain(
            new TermBinding("SNOMED-CT", "at0000", new CodePhrase("SNOMED-CT", "[SNOMED-CT(2003)::364090009]")));
    }

    [Fact]
    public void GivenAllTypes_WhenFindingCodedConstraints_ThenCodeListsReferenceSetsAndOrdinalsAreRead()
    {
        var template = Fixtures.Parse(AllTypes);

        var category = TemplateWalker.Single<CCodePhrase>(template, "/category/defining_code");
        var reference = TemplateWalker.Single<CCodePhrase>(template, AllTypesItems + "[at0006]/value/defining_code");
        var ordinal = TemplateWalker.Single<CDvOrdinal>(template, AllTypesItems + "[at0013]/value");

        category.TerminologyId.ShouldBe("openehr");
        category.CodeList.ShouldBe(["433"]);
        reference.ReferenceSetUri.ShouldBe("terminology:SNOMED-CT");
        ordinal.List.ShouldBe(
        [
            new Ordinal(0, new CodePhrase("local", "at0014")),
            new Ordinal(1, new CodePhrase("local", "at0015")),
            new Ordinal(2, new CodePhrase("local", "at0016")),
        ]);
    }

    [Fact]
    public void GivenAllTypes_WhenWalkingPrimitives_ThenTemporalPatternsAndBooleansAreRead()
    {
        var template = Fixtures.Parse(AllTypes);
        var items = TemplateWalker.Walk(template).Select(e => e.Node).OfType<CPrimitiveObject>().Select(p => p.Item).ToList();

        items.OfType<CDate>().ShouldContain(d => d.Pattern == "yyyy-??-XX");
        items.OfType<CDateTime>().Select(d => d.Pattern).ShouldContain("yyyy-mm-ddTHH:MM:SS");
        items.OfType<CBoolean>().ShouldContain(new CBoolean(true, true, null));
        var actionId = TemplateWalker.Single<CPrimitiveObject>(
            template,
            "/content[openEHR-EHR-SECTION.test_all_types.v1]/items[at0001]/items[at0002]" +
            "/items[openEHR-EHR-INSTRUCTION.test_all_types.v1]/activities[at0001]/action_archetype_id");
        actionId.Item.ShouldBeOfType<CString>().Pattern.ShouldBe(@"openEHR-EHR-ACTION\.test_all_types\.v1");
    }

    [Fact]
    public void GivenAllTypes_WhenWalking_ThenNodeAndDistinctPathCountsMatchTheFixture()
    {
        var walked = TemplateWalker.Walk(Fixtures.Parse(AllTypes)).ToList();

        walked.Count.ShouldBe(113);
        walked.Select(e => e.Path).Distinct(StringComparer.Ordinal).Count().ShouldBe(112);
    }

    [Fact]
    public void GivenAlternativeTypes_WhenFindingTheValue_ThenAllAlternativesAreReturnedInDocumentOrder()
    {
        var template = Fixtures.Parse("valid_templates/alternative_types/alternative_types.opt");

        var alternatives = template.FindByPath(
            "/content[openEHR-EHR-OBSERVATION.alternative_types.v1]/data[at0001]/events[at0002]/data[at0003]/items[at0004]/value");

        template.TemplateId.ShouldBe("alternative_types.en.v1");
        alternatives.Select(a => a.GetType().Name).ShouldBe(["CDvQuantity", "CComplexObject", "CDvOrdinal"]);
        alternatives[1].RmTypeName.ShouldBe("DV_COUNT");
    }

    [Fact]
    public void GivenSpanishTemplate_WhenReadingTerms_ThenTheTemplateLanguageIsUsed()
    {
        var template = Fixtures.Parse("valid_templates/minimal/minimal_action_2.es.opt");
        var action = TemplateWalker.Single<CArchetypeRoot>(template, "/content[openEHR-EHR-ACTION.minimal_2.v1]");

        template.Language.ShouldBe(new CodePhrase("ISO_639-1", "es"));
        template.TermText(action, "at0001", "es").ShouldBe("Arbol");
        template.TermText(action, "at0001", "en").ShouldBeNull();
        template.TermText(template.Definition, "at0001", "es").ShouldBeNull();
    }

    [Fact]
    public void GivenNestedRoots_WhenReadingTheSameCode_ThenEachRootResolvesItsOwnTerm()
    {
        var template = Fixtures.Parse("valid_templates/nested/nested.opt");
        var roots = TemplateWalker.Walk(template).Select(e => e.Node).OfType<CArchetypeRoot>().ToDictionary(r => r.ArchetypeId);

        var tree = roots["openEHR-EHR-ITEM_TREE.nested.v1"];
        var cluster = roots["openEHR-EHR-CLUSTER.nested.v1"];
        var inner = roots["openEHR-EHR-CLUSTER.nested2.v1"];

        template.TermText(tree, "at0002", "en").ShouldBe("ordinal");
        template.TermText(cluster, "at0002", "en").ShouldBe("date");
        template.TermText(inner, "at0001", "en").ShouldBe("boolean");
        // at0001 is defined by both inner clusters but not by the item tree; it must not leak outward.
        template.TermText(tree, "at0001", "en").ShouldBeNull();
    }
}
