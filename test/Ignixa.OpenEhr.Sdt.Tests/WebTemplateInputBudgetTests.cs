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
