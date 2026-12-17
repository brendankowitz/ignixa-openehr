// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Paths;

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>
/// Every generation limit at its boundary (design E): the amount a successful run used passes, one less is refused
/// with the limit's code and no web template.
/// </summary>
public class WebTemplateGeneratorBudgetTests
{
    private const string ShapesClusterId = "openEHR-EHR-CLUSTER.sdt_shapes.v1";

    [Fact]
    public void GivenBloodPressure_WhenDepthLimitIsWhatItNeeds_ThenItGeneratesAndOneLessIsRefused()
    {
        var need = Usage(OptFixtures.BloodPressure).Depth;

        need.ShouldBe(6);
        AssertBoundary(OptFixtures.BloodPressure, need, limit => new WebTemplateOptions { MaxDepth = limit }, "depth-limit");
    }

    [Fact]
    public void GivenBloodPressure_WhenNodeLimitIsWhatItNeeds_ThenItGeneratesAndOneLessIsRefused()
    {
        var need = Usage(OptFixtures.BloodPressure).Nodes;

        need.ShouldBeGreaterThan(WebTemplateTrees.Generate(OptFixtures.BloodPressure).Tree.SelfAndDescendants().Count());
        AssertBoundary(OptFixtures.BloodPressure, need, limit => new WebTemplateOptions { MaxNodes = limit }, "node-limit");
    }

    [Fact]
    public void GivenBloodPressure_WhenWorkLimitIsWhatItNeeds_ThenItGeneratesAndOneLessIsRefused()
    {
        var need = Usage(OptFixtures.BloodPressure).WorkUnits;

        AssertBoundary(OptFixtures.BloodPressure, need, limit => new WebTemplateOptions { MaxWorkUnits = limit }, "work-limit");
    }

    [Fact]
    public void GivenBloodPressure_WhenTextLimitIsWhatItNeeds_ThenItGeneratesAndOneLessIsRefused()
    {
        var need = Usage(OptFixtures.BloodPressure).TextCharacters;
        var template = OptFixtures.Load(OptFixtures.BloodPressure);

        Should.NotThrow(() => WebTemplateGenerator.Generate(template, new WebTemplateOptions { MaxTextCharacters = need }));
        WebTemplateTrees.Refusal(template, new WebTemplateOptions { MaxTextCharacters = need - 1 }).Code.ShouldBe("text-limit");
    }

    [Fact]
    public void GivenChainedReference_WhenReferenceHopLimitIsWhatItNeeds_ThenItGeneratesAndOneLessIsRefused()
    {
        var need = Usage(OptFixtures.InternalReferences).ReferenceHops;

        need.ShouldBe(2);
        AssertBoundary(OptFixtures.InternalReferences, need, limit => new WebTemplateOptions { MaxReferenceHops = limit }, "reference-limit");
    }

    [Fact]
    public void GivenPathsUpToTheArchetypePathLimit_WhenGenerated_ThenTheyPassAndOneCharacterMoreIsRefused()
    {
        var shortest = WebTemplateGenerator.Generate(OptFixtures.Parse(ShapesWithClusterConcept(1)));
        var fits = 1 + ArchetypePath.MaxLength - shortest.Tree.SelfAndDescendants().Max(node => node.AqlPath.Length);

        var longest = WebTemplateGenerator.Generate(OptFixtures.Parse(ShapesWithClusterConcept(fits)));
        longest.Tree.SelfAndDescendants().Max(node => node.AqlPath.Length).ShouldBe(ArchetypePath.MaxLength);

        var issue = WebTemplateTrees.Refusal(OptFixtures.Parse(ShapesWithClusterConcept(fits + 1)));
        issue.Code.ShouldBe("path-limit");
        issue.Message.ShouldBe("A web template path is longer than an archetype path may be.");
        issue.Path.Length.ShouldBe(WebTemplateIssue.MaxPathLength);
    }

    private static WebTemplateUsage Usage(string file) => WebTemplateTrees.Generate(file).Usage;

    private static void AssertBoundary(string file, int need, Func<int, WebTemplateOptions> options, string code)
    {
        var template = OptFixtures.Load(file);

        Should.NotThrow(() => WebTemplateGenerator.Generate(template, options(need)));
        var issue = WebTemplateTrees.Refusal(template, options(need - 1));
        issue.Code.ShouldBe(code);
    }

    private static string ShapesWithClusterConcept(int length) =>
        OptFixtures.Text(OptFixtures.GeneratorShapes).Replace(ShapesClusterId, "openEHR-EHR-CLUSTER." + new string('x', length) + ".v1", StringComparison.Ordinal);
}
