// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>Names, localisation, name predicates and term bindings (design C.4, C.5).</summary>
public class WebTemplateGeneratorNameTests
{
    private const string Shapes = "/content[openEHR-EHR-CLUSTER.sdt_shapes.v1]";
    private const string Section = "openEHR-EHR-SECTION.validation_section_test.v0";

    private static readonly Lazy<WebTemplate> ShapesTemplate = new(() => WebTemplateTrees.Generate(OptFixtures.GeneratorShapes));

    [Fact]
    public void GivenElementWithTwoAllowedNames_WhenGenerated_ThenThereIsOneNodePerNameWithANamePredicate()
    {
        var cluster = ShapesTemplate.Value.Tree.At("shapes_cluster");

        cluster.ChildIds().Take(4).ShouldBe(["first_name", "o_brien_co", "coded_one", "coded_two"]);
        var first = cluster.At("first_name");
        first.Name.ShouldBe("First name");
        first.LocalizedName.ShouldBe("First name");
        first.LocalizedNames.ShouldBe(new Dictionary<string, string> { ["en"] = "First name" });
        first.LocalizedDescriptions.ShouldBe(new Dictionary<string, string> { ["en"] = "An element with two allowed names." });
        first.NodeId.ShouldBe("at0001");
        (first.Min, first.Max).ShouldBe((0, -1));
        first.RmType.ShouldBe("DV_TEXT");
        first.AqlPath.ShouldBe(Shapes + "/items[at0001,'First name']/value");

        var second = cluster.At("o_brien_co");
        second.Name.ShouldBe("O'Brien \\ Co");
        second.AqlPath.ShouldBe(Shapes + "/items[at0001,'O\\'Brien \\\\ Co']/value");
    }

    [Fact]
    public void GivenCodedNameWithLocalCodes_WhenGenerated_ThenEachCodeIsANodeNamedByItsTermsInEveryLanguage()
    {
        var cluster = ShapesTemplate.Value.Tree.At("shapes_cluster");

        var one = cluster.At("coded_one");
        one.Name.ShouldBe("Coded one");
        one.LocalizedNames.ShouldBe(new Dictionary<string, string> { ["en"] = "Coded one", ["de"] = "Kodiert eins" });
        one.AqlPath.ShouldBe(Shapes + "/items[at0002,'Coded one']/value");
        one.RmType.ShouldBe("DV_COUNT");

        var two = cluster.At("coded_two");
        two.LocalizedNames.ShouldBe(new Dictionary<string, string> { ["en"] = "Coded two" });
        two.AqlPath.ShouldBe(Shapes + "/items[at0002,'Coded two']/value");
    }

    [Fact]
    public void GivenTermWithACommentItem_WhenGenerated_ThenEveryNodeNamedFromItsCodeHasTheDefaultLanguageCommentAsItsOnlyAnnotation()
    {
        var cluster = ShapesTemplate.Value.Tree.At("shapes_cluster");
        var annotations = new Dictionary<string, string> { ["comment"] = "Either name may be chosen." };

        cluster.At("first_name").Annotations.ShouldBe(annotations);
        cluster.At("o_brien_co").Annotations.ShouldBe(annotations);
        cluster.Annotations.ShouldBeEmpty();
        cluster.At("coded_one").Annotations.ShouldBeEmpty();
    }

    [Fact]
    public void GivenTermWithACommentItem_WhenGenerated_ThenTheAnnotationKeyAndCommentAreChargedAsTextOnce()
    {
        const string comment = "<items id=\"comment\">Either name may be chosen.</items>";
        var withComment = WebTemplateTrees.Generate(OptFixtures.GeneratorShapes).Usage.TextCharacters;
        var withoutComment = WebTemplateGenerator.Generate(
            OptFixtures.Parse(OptFixtures.Text(OptFixtures.GeneratorShapes).Replace(comment, string.Empty, StringComparison.Ordinal))).Usage.TextCharacters;

        (withComment - withoutComment).ShouldBe("comment".Length + "Either name may be chosen.".Length);
    }

    [Fact]
    public void GivenNodeWithoutNameConstraint_WhenGenerated_ThenItIsNamedByItsTermInEveryLanguage()
    {
        ShapesTemplate.Value.Languages.ShouldBe(["en", "de"]);

        var cluster = ShapesTemplate.Value.Tree.At("shapes_cluster");
        cluster.Name.ShouldBe("Shapes cluster");
        cluster.LocalizedNames.ShouldBe(new Dictionary<string, string> { ["en"] = "Shapes cluster" });
        cluster.LocalizedDescriptions.ShouldBe(new Dictionary<string, string> { ["en"] = "Shapes for the generator." });
        cluster.AqlPath.ShouldBe(Shapes);
    }

    [Fact]
    public void GivenNodeIdWithoutTerm_WhenGenerated_ThenTheNodeIsNamedByItsCodeAndTheMissingTermIsWarned()
    {
        var untermed = ShapesTemplate.Value.Tree.At("shapes_cluster", "at0009");

        untermed.Name.ShouldBe("at0009");
        untermed.LocalizedNames.ShouldBeEmpty();
        untermed.RmType.ShouldBe("DV_BOOLEAN");
        ShapesTemplate.Value.Warnings().ShouldContain("missing-term@" + Shapes + "/items[at0009]");
    }

    [Fact]
    public void GivenSiblingsSharingAnArchetypeId_WhenGenerated_ThenEachGetsItsNameInThePathPredicate()
    {
        var template = WebTemplateTrees.Generate(OptFixtures.CardinalityOfSection);

        template.Tree.ChildIds().ShouldBe(
        [
            "category", "validation_section_test_0", "validation_section_test_1", "validation_section_test_2",
            "validation_section_test_3", "validation_section_test_4", "validation_section_test_5", "language", "territory", "composer", "context",
        ]);
        template.Tree.At("validation_section_test_4").AqlPath.ShouldBe("/content[" + Section + ",'Validation section test #4']");
        var bounds = template.Tree.Children.Skip(1).Take(6).Select(section => (section.Min, section.Max));
        bounds.ShouldBe([(0, -1), (0, 1), (1, -1), (1, 1), (3, -1), (3, 5)]);
    }

    [Fact]
    public void GivenTermBindings_WhenGenerated_ThenTheFirstPerTerminologyIsKeptInDocumentOrderAndALegacyCodeKeepsItsBrackets()
    {
        var first = ShapesTemplate.Value.Tree.At("shapes_cluster", "first_name");

        first.TermBindings.Keys.ShouldBe(["SNOMED-CT", "LOINC"]);
        first.TermBindings["SNOMED-CT"].ShouldBe(new WebTemplateTermBinding("[SNOMED-CT::12345]", "SNOMED-CT"));
        first.TermBindings["LOINC"].ShouldBe(new WebTemplateTermBinding("[LOINC(2.70)::1234-5]", "LOINC"));
        ShapesTemplate.Value.Tree.At("shapes_cluster", "o_brien_co").TermBindings.Count.ShouldBe(2);
        ShapesTemplate.Value.Warnings().Count(warning => warning.StartsWith("duplicate-term-binding@", StringComparison.Ordinal)).ShouldBe(1);
        ShapesTemplate.Value.Warnings().ShouldContain("duplicate-term-binding@" + Shapes + "/items[at0001]");
    }

    [Fact]
    public void GivenOpenListOfAllowedNames_WhenGenerated_ThenTheNodeKeepsItsTermNameAndTheOpenListIsWarned()
    {
        var xml = OptXml.Template(
            OptXml.Element("at0001", attributes: OptXml.NameList(true, "Morning", "Evening")),
            OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Reading"));

        var template = WebTemplateGenerator.Generate(OptFixtures.Parse(xml));

        var reading = template.ByPath(OptXml.Cluster + "/items[at0001]/value");
        reading.Id.ShouldBe("reading");
        reading.Name.ShouldBe("Reading");
        template.Tree.SelfAndDescendants().Count(node => node.NodeId == "at0001").ShouldBe(1);
        template.Warnings().ShouldBe(["unrepresented-constraint@" + OptXml.Cluster + "/items[at0001]/name"]);
    }

    [Fact]
    public void GivenTermBindings_WhenSerialized_ThenEachIsAValueAndTerminologyObjectKeyedByTerminology()
    {
        var json = WebTemplateJson.Serialize(WebTemplateTrees.Generate(OptFixtures.BloodPressure));

        json.ShouldContain("\"termBindings\":{\"SNOMED-CT\":{\"value\":\"[SNOMED-CT(2003)::271649006]\",\"terminologyId\":\"SNOMED-CT\"}}");
    }

    [Fact]
    public void GivenTemplateWithoutLanguage_WhenGenerated_ThenNamesComeFromTheEmbeddedTermsAndTheAssumedLanguageIsWarned()
    {
        var template = WebTemplateTrees.Generate(OptFixtures.RemovedLanguage);

        template.DefaultLanguage.ShouldBe("en");
        template.Warnings().ShouldContain("no-template-language@/");
        var action = template.Tree.At("minimal");
        action.Name.ShouldBe("Minimal");
        action.LocalizedNames.ShouldBe(new Dictionary<string, string> { ["en"] = "Minimal" });
        action.At("multimedia").Name.ShouldBe("Multimedia");
    }
}
