// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// Path sweep over <c>TestData/lab_report.opt</c>, an original lab-report shaped OPT: a
/// laboratory_test_result OBSERVATION whose analyte slot is filled by a repeating
/// laboratory_test_analyte CLUSTER.
/// </summary>
public class LabReportTests
{
    private const string Observation = "/content[openEHR-EHR-OBSERVATION.laboratory_test_result.v1]";

    private const string Tree = Observation + "/data[at0001]/events[at0002]/data[at0003]";

    private const string Analyte = Tree + "/items[openEHR-EHR-CLUSTER.laboratory_test_analyte.v1]";

    private static readonly OperationalTemplate Lab = Fixtures.ParseFile(Fixtures.TestDataPath("lab_report.opt"));

    [Fact]
    public void GivenTheLabReport_WhenParsing_ThenItHasNineteenConstraintObjectsAndNoIssuesOrDefaults()
    {
        Lab.TemplateId.ShouldBe("Ignixa Lab Report.en.v1");
        TemplateWalker.Walk(Lab).Count().ShouldBe(19);
        Lab.Issues.ShouldBeEmpty();
        Lab.DefaultValues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenTheLabReport_WhenSweepingItsPaths_ThenEveryPathNamesTheExpectedNode()
    {
        TemplateWalker.Walk(Lab).Select(entry => (entry.Path, entry.Node.RmTypeName)).ShouldBe(
        [
            ("/", "COMPOSITION"),
            ("/category", "DV_CODED_TEXT"),
            ("/category/defining_code", "CODE_PHRASE"),
            (Observation, "OBSERVATION"),
            (Observation + "/data[at0001]", "HISTORY"),
            (Observation + "/data[at0001]/events[at0002]", "POINT_EVENT"),
            (Tree, "ITEM_TREE"),
            (Tree + "/items[at0005]", "ELEMENT"),
            (Tree + "/items[at0005]/value", "DV_TEXT"),
            (Analyte, "CLUSTER"),
            (Analyte + "/items[at0001]", "ELEMENT"),
            (Analyte + "/items[at0001]/value", "DV_TEXT"),
            (Analyte + "/items[at0024]", "ELEMENT"),
            (Analyte + "/items[at0024]/value", "DV_QUANTITY"),
            (Analyte + "/items[at0005]", "ELEMENT"),
            (Analyte + "/items[at0005]/value", "DV_CODED_TEXT"),
            (Analyte + "/items[at0005]/value/defining_code", "CODE_PHRASE"),
            (Tree + "/items[at0057]", "ELEMENT"),
            (Tree + "/items[at0057]/value", "DV_TEXT"),
        ]);
    }

    [Fact]
    public void GivenTheLabReport_WhenFindingEveryWalkedPath_ThenFindByPathReturnsExactlyThatNode()
    {
        foreach (var (path, node) in TemplateWalker.Walk(Lab))
        {
            Lab.FindByPath(path).ShouldHaveSingleItem(path).ShouldBeSameAs(node, path);
        }
    }

    [Fact]
    public void GivenTheFilledAnalyteSlot_WhenParsing_ThenItIsARepeatingArchetypeRootWithItsOwnTerms()
    {
        var analyte = TemplateWalker.Single<CArchetypeRoot>(Lab, Analyte);

        analyte.ArchetypeId.ShouldBe("openEHR-EHR-CLUSTER.laboratory_test_analyte.v1");
        analyte.Occurrences.ShouldBe(new Interval<int>(0, true, null, false));
        Lab.TermText(analyte, "at0024", "en").ShouldBe("Analyte result");
        Lab.TermText(analyte, "at0005", "en").ShouldBe("Result status");
    }

    [Fact]
    public void GivenAtCodeReusedAcrossArchetypes_WhenFindingByPath_ThenEachArchetypeScopesItsOwnNode()
    {
        var testName = TemplateWalker.Single<CComplexObject>(Lab, Tree + "/items[at0005]");
        var resultStatus = TemplateWalker.Single<CComplexObject>(Lab, Analyte + "/items[at0005]");

        testName.ShouldNotBeSameAs(resultStatus);
        Lab.TermText(TemplateWalker.Single<CArchetypeRoot>(Lab, Observation), "at0005", "en").ShouldBe("Test name");
    }

    [Fact]
    public void GivenTheAnalyteResult_WhenParsing_ThenItsQuantityUnitsAndPropertyAreRead()
    {
        var result = TemplateWalker.Single<CDvQuantity>(Lab, Analyte + "/items[at0024]/value");

        result.Property.ShouldBe(new CodePhrase("openehr", "380"));
        result.List.Select(item => item.Units).ShouldBe(["mmol/l", "mg/dl"]);
        result.List.ShouldAllBe(item => item.Magnitude == new Interval<double>(0, true, null, false));
    }

    [Fact]
    public void GivenTheResultStatus_WhenParsing_ThenItsLocalCodesAreRead()
    {
        var status = TemplateWalker.Single<CCodePhrase>(Lab, Analyte + "/items[at0005]/value/defining_code");

        status.TerminologyId.ShouldBe("local");
        status.CodeList.ShouldBe(["at0006", "at0007"]);
    }
}
