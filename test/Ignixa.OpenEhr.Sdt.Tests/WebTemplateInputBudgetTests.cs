// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>
/// Input building refuses at exactly its budgets: the need is measured from a successful run, then that limit passes and
/// one less is refused at the value node's path.
/// </summary>
public class WebTemplateInputBudgetTests
{
    private const string BpRoot = "/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]";
    private const string BpPosition = "/data[at0001]/events[at0006]/state[at0007]/items[at0008]/value";
    private const string Cluster = "/content[openEHR-EHR-CLUSTER.sdt_inputs.v1]";

    public static TheoryData<string, string, string> Values => new()
    {
        { OptFixtures.BloodPressure, BpRoot, BpPosition },
        { OptFixtures.AllTypes, "/content[openEHR-EHR-OBSERVATION.test_all_types.v1]", "/data[at0001]/events[at0002]/data[at0003]/items[at0013]/value" },
        { OptFixtures.InputConstraints, Cluster, "/items[at0004]/value" },
        { OptFixtures.InputConstraints, Cluster, "/items[at0016]/value" },
        { OptFixtures.InputConstraints, Cluster, "/items[at0008]/value" },
    };

    [Fact]
    public void GivenCodeList_WhenInputsBuilt_ThenEachItemIsOneNode()
    {
        InputProbe.Of(OptFixtures.BloodPressure, BpRoot, BpPosition).Context.NodesUsed.ShouldBe(5);
        InputProbe.Of(OptFixtures.InputConstraints, Cluster, "/items[at0016]/value").Context.NodesUsed.ShouldBe(2);
    }

    [Fact]
    public void GivenBloodPressurePosition_WhenInputsBuilt_ThenWorkAndTextAreTheItemizedCharges()
    {
        var context = InputProbe.Of(OptFixtures.BloodPressure, BpRoot, BpPosition).Context;

        // Work: defining_code and value read (2), one constrained attribute checked (1), then per code one item and one
        // term lookup in the one language (5 x 2).
        context.WorkUsed.ShouldBe(13);

        // Text per code: the code (6), its label and localized label (2 x text, plus "en"), its localized description
        // (plus "en"): Standing 6+16+2+51+2, Sitting 6+14+2+80+2, Reclining 6+18+2+52+2, Lying 6+10+2+53+2,
        // Lying with tilt to left 6+46+2+162+2.
        context.TextUsed.ShouldBe(552);
    }

    [Fact]
    public void GivenBloodPressureSystolic_WhenInputsBuilt_ThenWorkAndTextAreTheItemizedCharges()
    {
        var context = InputProbe.Of(OptFixtures.BloodPressure, BpRoot, "/data[at0001]/events[at0006]/data[at0003]/items[at0004]/value").Context;

        // Work: the one unit row and its term lookup. Text: "mm[Hg]" as value and label, then "en" and "mmHg".
        (context.WorkUsed, context.TextUsed).ShouldBe((2, 18L));
    }

    [Fact]
    public void GivenCountList_WhenInputsBuilt_ThenItsValuesAreTheOnlyGeneratedText() =>
        InputProbe.Of(OptFixtures.InputConstraints, Cluster, "/items[at0008]/value").Context.TextUsed.ShouldBe(3);

    [Theory]
    [MemberData(nameof(Values))]
    public void GivenNodeLimitAtTheMeasuredNeed_WhenInputsBuilt_ThenTheyAreBuiltAndOneLessIsRefused(string file, string root, string value)
    {
        var need = InputProbe.Of(file, root, value).Context.NodesUsed;

        InputProbe.Of(file, root, value, new WebTemplateOptions { MaxNodes = need }).Context.NodesUsed.ShouldBe(need);
        var refusal = Should.Throw<WebTemplateGenerationException>(() => InputProbe.Of(file, root, value, new WebTemplateOptions { MaxNodes = need - 1 }));
        refusal.Issue.ShouldBe(new WebTemplateIssue(root + value, "node-limit", "The web template node limit was exceeded."));
    }

    [Theory]
    [MemberData(nameof(Values))]
    public void GivenWorkLimitAtTheMeasuredNeed_WhenInputsBuilt_ThenTheyAreBuiltAndOneLessIsRefused(string file, string root, string value)
    {
        var need = InputProbe.Of(file, root, value).Context.WorkUsed;

        InputProbe.Of(file, root, value, new WebTemplateOptions { MaxWorkUnits = need }).Context.WorkUsed.ShouldBe(need);
        var refusal = Should.Throw<WebTemplateGenerationException>(() => InputProbe.Of(file, root, value, new WebTemplateOptions { MaxWorkUnits = need - 1 }));
        refusal.Issue.ShouldBe(new WebTemplateIssue(root + value, "work-limit", "The web template work limit was exceeded."));
    }

    [Theory]
    [MemberData(nameof(Values))]
    public void GivenTextLimitAtTheMeasuredNeed_WhenInputsBuilt_ThenTheyAreBuiltAndOneLessIsRefused(string file, string root, string value)
    {
        var need = InputProbe.Of(file, root, value).Context.TextUsed;

        InputProbe.Of(file, root, value, new WebTemplateOptions { MaxTextCharacters = need }).Context.TextUsed.ShouldBe(need);
        var refusal = Should.Throw<WebTemplateGenerationException>(() => InputProbe.Of(file, root, value, new WebTemplateOptions { MaxTextCharacters = need - 1 }));
        refusal.Issue.ShouldBe(new WebTemplateIssue(root + value, "text-limit", "The web template text limit was exceeded."));
    }

    [Fact]
    public void GivenRubricLookups_WhenWorkRunsOut_ThenTheRubricSourceIsNotCalledAgain()
    {
        var rubrics = new FakeRubrics(("433", "en", "event"));
        var need = InputProbe.Of(OptFixtures.KdsLaborbericht, "/", "/category", new WebTemplateOptions { OpenEhrTermRubrics = rubrics }).Context.WorkUsed;
        rubrics.Calls.ShouldBe(3);

        Should.Throw<WebTemplateGenerationException>(
            () => InputProbe.Of(OptFixtures.KdsLaborbericht, "/", "/category", new WebTemplateOptions { OpenEhrTermRubrics = rubrics, MaxWorkUnits = need - 1 }));

        // The last of the three lookups is refused before the source is asked.
        rubrics.Calls.ShouldBe(5);
    }
}
