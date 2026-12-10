// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Templates.Tests;

public class KdsLaborberichtTests
{
    private const string Observation = "/content[openEHR-EHR-OBSERVATION.laboratory_test_result.v1]";
    private const string Event = Observation + "/data[at0001]/events[at0002]";
    private const string Tree = Event + "/data[at0003]";
    private const string Analyte = Tree + "/items[openEHR-EHR-CLUSTER.laboratory_test_analyte.v1]";
    private const string Specimen = Tree + "/items[openEHR-EHR-CLUSTER.specimen.v1]";
    private const string OtherContext = "/context/other_context[at0001]";
    private const string CaseIdentification = OtherContext + "/items[openEHR-EHR-CLUSTER.case_identification.v0]";
    private const string ReportStatusCode = OtherContext + "/items[at0005]/value/defining_code";

    private static readonly string FixtureDirectory = Path.Combine(AppContext.BaseDirectory, "kds-laborbericht");

    private static readonly OperationalTemplate Lab = Load();
    private static readonly TemplateValidationOptions LexicalOptions = new() { ValueSetMembershipPolicy = ValueSetMembershipPolicy.LexicalOnly };

    [Fact]
    public void GivenTheVendoredLabReport_WhenFindingEveryNodePath_ThenItReturnsAllDeclaredAlternativesInOrder()
    {
        var paths = TemplateWalker.Walk(Lab).ToLookup(entry => entry.Path, entry => entry.Node, StringComparer.Ordinal);

        Lab.TemplateId.ShouldBe("KDS_Laborbericht");
        paths.Count.ShouldBe(144);
        paths.Sum(group => group.Count()).ShouldBe(155);
        foreach (var group in paths)
        {
            Lab.FindByPath(group.Key).SequenceEqual(group, ReferenceEqualityComparer.Instance).ShouldBeTrue(group.Key);
        }
    }

    // Absolute anchors from the ported KDS context, extensions and models. Reference operations
    // and relative datatype/condition suffixes are not independent constraint anchors.
    [Theory]
    [InlineData("/", "COMPOSITION")]
    [InlineData("/context", "EVENT_CONTEXT")]
    [InlineData(Observation, "OBSERVATION")]
    [InlineData(Event, "EVENT")]
    [InlineData(OtherContext + "/items[at0002]", "ELEMENT")]
    [InlineData(OtherContext + "/items[at0005]", "ELEMENT")]
    [InlineData(CaseIdentification, "CLUSTER")]
    [InlineData(CaseIdentification + "/items[at0001]", "ELEMENT")]
    [InlineData(Observation + "/protocol[at0004]/items[at0094]/items[at0063]", "ELEMENT")]
    [InlineData(Tree + "/items[at0005]", "ELEMENT")]
    [InlineData(Tree + "/items[at0057]", "ELEMENT")]
    [InlineData(Analyte, "CLUSTER")]
    [InlineData(Analyte + "/items[at0001]", "ELEMENT")]
    [InlineData(Analyte + "/items[at0003]", "ELEMENT")]
    [InlineData(Analyte + "/items[at0004]", "ELEMENT")]
    [InlineData(Analyte + "/items[at0005]", "ELEMENT")]
    [InlineData(Analyte + "/items[at0006]", "ELEMENT")]
    [InlineData(Analyte + "/items[at0024]", "ELEMENT")]
    [InlineData(Analyte + "/items[at0026]", "ELEMENT")]
    [InlineData(Analyte + "/items[at0028]", "ELEMENT")]
    [InlineData(Specimen, "CLUSTER")]
    [InlineData(Specimen + "/items[at0001]", "ELEMENT")]
    [InlineData(Specimen + "/items[at0003]", "ELEMENT")]
    [InlineData(Specimen + "/items[at0007]", "ELEMENT")]
    [InlineData(Specimen + "/items[at0008]", "ELEMENT")]
    [InlineData(Specimen + "/items[at0015]", "ELEMENT")]
    [InlineData(Specimen + "/items[at0029]", "ELEMENT")]
    [InlineData(Specimen + "/items[at0034]", "ELEMENT")]
    [InlineData(Specimen + "/items[at0041]", "ELEMENT", 2)]
    [InlineData(Specimen + "/items[at0045]", "ELEMENT")]
    [InlineData(Specimen + "/items[at0070]", "ELEMENT")]
    [InlineData(Specimen + "/items[at0087]", "ELEMENT")]
    [InlineData(Specimen + "/items[at0088]", "ELEMENT")]
    [InlineData(Specimen + "/items[at0097]", "ELEMENT")]
    public void GivenAMappingConstraintAnchor_WhenFindingIt_ThenTheExpectedNodesResolve(string path, string rmType, int count = 1)
    {
        var matches = Lab.FindByPath(path);

        matches.Count.ShouldBe(count);
        matches.ShouldAllBe(node => node.RmTypeName == rmType);
    }

    // Mapping instance paths can extend past the declared constraint tree, or name absent nodes.
    [Theory]
    [InlineData("/composer")]
    [InlineData("/context/start_time")]
    [InlineData("/context/end_time")]
    [InlineData("/context/participations")]
    [InlineData("/context/health_care_facility")]
    [InlineData("/perfomer")] // Spelling in the source mapping.
    [InlineData(Observation + "/other_participations")]
    [InlineData(Event + "/time")]
    [InlineData(Analyte + "/links")]
    [InlineData(Analyte + "/items[at0005]/defining_code/code_string")]
    [InlineData(Specimen + "/links")]
    [InlineData(Specimen + "/items[at0041]/defining_code/code_string")]
    [InlineData(Tree + "/items[at0073]")]
    [InlineData(Tree + "/items[at0073]/null_flavour/defining_code/code_string")]
    public void GivenAMappingPathNotDeclaredInTheOpt_WhenFindingIt_ThenNoConstraintIsInvented(string path)
    {
        Lab.FindByPath(path).ShouldBeEmpty();
    }

    [Fact]
    public void GivenTheVendoredLabCompositions_WhenValidating_ThenTheBudgetIsNotExhausted()
    {
        var paths = Directory.GetFiles(FixtureDirectory, "Composition-mii-*.json");
        paths.Length.ShouldBe(10);
        foreach (var path in paths)
        {
            var composition = OpenEhrJson.Deserialize<Composition>(File.ReadAllBytes(path));
            var findings = TemplateValidator.Validate(composition, Lab);
            findings.ShouldAllBe(issue => issue.LimitReason == TemplateValidationLimitReason.None, Path.GetFileName(path));
        }
    }

    [Fact]
    public void GivenTheVendoredLabGoldens_WhenValidatingLexically_ThenTheCodeReferencePolicyAcceptsThem()
    {
        var paths = Directory.GetFiles(FixtureDirectory, "Composition-mii-*.json");
        paths.Length.ShouldBe(10);
        foreach (var path in paths.Append(Path.Combine(FixtureDirectory, "Composition_Laborbericht_bundle.json")))
        {
            var composition = OpenEhrJson.Deserialize<Composition>(File.ReadAllBytes(path));
            TemplateValidator.Validate(composition, Lab, LexicalOptions).ShouldBeEmpty(Path.GetFileName(path));
        }
    }

    [Fact]
    public void GivenALabGoldenWithAnotherValueSetTerminology_WhenValidating_ThenTheReferenceMismatchIsReported()
    {
        const string StatusValueSet = "ValueSet/$expand?url=http://hl7.org/fhir/ValueSet/diagnostic-report-status";
        var json = File.ReadAllText(Path.Combine(FixtureDirectory, "Composition-mii-exa-test-data-patient-1-labreport-1.json"));
        json.ShouldContain(StatusValueSet);
        var composition = OpenEhrJson.Deserialize<Composition>(
            System.Text.Encoding.UTF8.GetBytes(json.Replace(StatusValueSet, "http://hl7.org/fhir/ValueSet/observation-status", StringComparison.Ordinal)));

        var issue = TemplateValidator.Validate(composition, Lab, LexicalOptions).ShouldHaveSingleItem();
        (issue.Path, issue.Code).ShouldBe((ReportStatusCode, "code-phrase"));
    }

    private static OperationalTemplate Load()
    {
        using var stream = File.OpenRead(Path.Combine(FixtureDirectory, "KDS_Laborbericht.opt"));
        return OperationalTemplateParser.Parse(stream, maxCharactersInDocument: 400_000);
    }
}
