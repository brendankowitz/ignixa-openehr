// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.Sdt.Tests.Compositions.CompositionHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Examples;

/// <summary>
/// Where an example's coded terms come from: the template's own labels (the rubric provider of the web template, for
/// openEHR codes), else the caller's terminology rows for the openEHR groups; never an invented display.
/// </summary>
public class TemplateExampleTermTests
{
    [Fact]
    public void GivenNoTerminologyRowsAndNoRubricProvider_WhenAnEventTemplateIsGenerated_ThenUnresolvedTerm()
    {
        SdtReadResult result = ExampleHarness.Generate(Template(OptFixtures.MinimalObservation), ExampleHarness.Options(rows: []));

        result.Refusal().ShouldBe(new SdtIssue("/", "unresolved-term", "Term cannot be resolved.", SdtIssueSeverity.Error));
    }

    [Fact]
    public void GivenTheRubricProviderOfTheWebTemplate_WhenGeneratedWithoutRows_ThenTheCategoryDisplayIsTheProvidersLabel()
    {
        var rubrics = new FakeRubrics(("433", "en", "event"));
        WebTemplate template = WebTemplateTrees.Generate(OptFixtures.MinimalObservation, new WebTemplateOptions { OpenEhrTermRubrics = rubrics });

        Rm.Composition example = ExampleHarness.Generate(template, ExampleHarness.Options(rows: [])).Example();

        Canonical(example.Category!).ShouldBe("""{"_type":"DV_CODED_TEXT","defining_code":{"_type":"CODE_PHRASE","code_string":"433","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"}},"value":"event"}""");
    }

    [Fact]
    public void GivenAnUnlistedCategoryAndRows_WhenGenerated_ThenTheOrdinallyFirstCodeOfTheGroupWithItsDisplay()
    {
        WebTemplate template = ExampleOpt.Template(ExampleOpt.Entry(ExampleOpt.Item("at0001", OptXml.Complex("DV_TEXT", string.Empty, lower: 1)), OptXml.Term("at0000", "Entry") + OptXml.Term("at0001", "First")));

        Rm.Composition example = ExampleHarness.Generate(template).Example();

        Canonical(example.Category!).ShouldBe("""{"_type":"DV_CODED_TEXT","defining_code":{"_type":"CODE_PHRASE","code_string":"431","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"}},"value":"persistent"}""");
        example.Context.ShouldBeNull();
    }

    [Fact]
    public void GivenAnUnlistedCategoryAndNoRows_WhenGenerated_ThenUnresolvedTerm()
    {
        WebTemplate template = ExampleOpt.Template(ExampleOpt.Entry(ExampleOpt.Item("at0001", OptXml.Complex("DV_TEXT", string.Empty, lower: 1))));

        ExampleHarness.Generate(template, ExampleHarness.Options(rows: [])).Refusal().Code.ShouldBe("unresolved-term");
    }

    [Fact]
    public void GivenCallerRowsWithASettingRow_WhenAnEventTemplateWithAnUnlistedSettingIsGenerated_ThenTheSettingIsThatRowsCodeAndLabel()
    {
        var rows = ExampleHarness.Rows.RemoveAll(row => row.Group == "setting")
            .Add(new SdtTerminologyRow("setting", "en", "232", "secondary medical care"))
            .Add(new SdtTerminologyRow("setting", "en", "234", "secondary nursing care"));

        Rm.Composition example = ExampleHarness.Generate(Template(OptFixtures.MinimalObservation), ExampleHarness.Options(rows: rows)).Example();

        Canonical(example.Context!.Setting!).ShouldBe("""{"_type":"DV_CODED_TEXT","defining_code":{"_type":"CODE_PHRASE","code_string":"232","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"}},"value":"secondary medical care"}""");
    }

    [Fact]
    public void GivenCallerRowsWithoutASettingRow_WhenAnEventTemplateWithAnUnlistedSettingIsGenerated_ThenTheStatedPairIsUsed()
    {
        var rows = ExampleHarness.Rows.RemoveAll(row => row.Group == "setting");

        Rm.Composition example = ExampleHarness.Generate(Template(OptFixtures.MinimalObservation), ExampleHarness.Options(rows: rows)).Example();

        Canonical(example.Context!.Setting!).ShouldBe("""{"_type":"DV_CODED_TEXT","defining_code":{"_type":"CODE_PHRASE","code_string":"238","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"}},"value":"other care"}""");
    }

    [Fact]
    public void GivenATemplateInAnotherLanguage_WhenGenerated_ThenTheRootLanguageAndTheDisplaysAreThatLanguages()
    {
        Rm.Composition example = ExampleHarness.Generate(Template("cnf/valid_templates/minimal/minimal_action_2.es.opt")).Example();

        example.Language!.CodeString.ShouldBe("es");
        example.Category!.Value.ShouldBe("evento");
    }
}
