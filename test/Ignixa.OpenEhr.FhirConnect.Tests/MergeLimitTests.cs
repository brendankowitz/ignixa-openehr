// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.FhirConnect.Tests.MappingFiles;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>
/// Merging extensions cannot grow a model past the limits each file is read under: the effective tree stays within
/// <see cref="FhirConnectLoadOptions.MaxDepth"/> levels of mappings and <see cref="FhirConnectLoadOptions.MaxNodes"/> mappings.
/// </summary>
public class MergeLimitTests
{
    private const string ModelName = "OBSERVATION.m";

    [Fact]
    public void GivenAppendsThatNestOneLevelPastMaxDepth_WhenLoading_ThenFatalAtTheAppendThatCrossesIt()
    {
        var result = LoadAppendChain(appends: 8, maxDepth: 8);

        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.File, issue.Pointer, issue.Line).ShouldBe((FhirConnectIssueCodes.ExtensionMerge, PathOf("E8"), "/mappings/0", 11));
        issue.Message.ShouldContain("8");
        result.Repository.Contexts.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAppendsThatNestExactlyToMaxDepth_WhenLoading_ThenResolved()
    {
        var result = LoadAppendChain(appends: 7, maxDepth: 8);

        result.Issues.ShouldBeEmpty();
        var mapping = result.Repository.Contexts["C"].Models[ModelName].Mappings[0];
        var depth = 1;
        while (mapping.FollowedBy.Count > 0)
        {
            mapping = mapping.FollowedBy[0];
            depth++;
        }

        depth.ShouldBe(8);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void GivenOverwriteOfTheDeepestMapping_WhenLoading_ThenTheReplacementCountsFromTheTargetsLevel(bool replacementHasChild, bool resolves)
    {
        var child = replacementHasChild ? "  followedBy:\n    mappings:\n      - name: deeper\n" : string.Empty;
        var overwrite = ExtensionFile("E8", ModelName, $"- name: m7\n  extension: overwrite\n{child}");

        var result = LoadAppendChain(appends: 7, maxDepth: 8, overwrite);

        result.Repository.Contexts.ContainsKey("C").ShouldBe(resolves);
        result.Fatals().ShouldBe(resolves ? [] : [(FhirConnectIssueCodes.ExtensionMerge, PathOf("E8"), "/mappings/0")]);
    }

    [Fact]
    public void GivenAddsThatPassMaxNodesMappings_WhenLoading_ThenOneFatalAtTheAddThatCrossesItAndMergingStops()
    {
        var result = LoadAdds(extensions: 11, lastExtensionAdds: 6, maxNodes: 60);

        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.File, issue.Pointer).ShouldBe((FhirConnectIssueCodes.ExtensionMerge, PathOf("E10"), "/mappings/5"));
        issue.Message.ShouldContain("60");
        result.Repository.Contexts.ShouldBeEmpty();
    }

    [Fact]
    public void GivenOverwriteWhenTheModelIsAtMaxNodes_WhenLoading_ThenTheReplacedMappingNoLongerCounts()
    {
        var overwrite = ExtensionFile("E11", ModelName, "- name: m0\n  extension: overwrite\n");

        var result = LoadAdds(extensions: 10, lastExtensionAdds: 5, maxNodes: 60, overwrite);

        result.Issues.ShouldBeEmpty();
        result.Repository.Contexts["C"].Models[ModelName].Mappings.Count.ShouldBe(60);
    }

    [Fact]
    public void GivenAddsThatReachExactlyMaxNodesMappings_WhenLoading_ThenResolved()
    {
        var result = LoadAdds(extensions: 10, lastExtensionAdds: 5, maxNodes: 60);

        result.Issues.ShouldBeEmpty();
        result.Repository.Contexts["C"].Models[ModelName].Mappings.Count.ShouldBe(60);
    }

    /// <summary>Extension Ek appends m{k} under m{k-1}, so after k appends the tree is k + 1 mappings deep; <paramref name="last"/> is applied after them.</summary>
    private static FhirConnectLoadResult LoadAppendChain(int appends, int maxDepth, FhirConnectSource? last = null)
    {
        var extensions = Enumerable.Range(1, appends)
            .Select(k => ExtensionFile($"E{k}", ModelName, $"- name: a{k}\n  extension: append\n  appendTo: m{k - 1}\n  followedBy:\n    mappings:\n      - name: m{k}\n"))
            .ToList();
        if (last is not null)
        {
            extensions.Add(last);
        }

        var context = ContextFile("C", ModelName, [ModelName], [.. extensions.Select((_, i) => $"E{i + 1}")]);
        return FhirConnectRepository.Load([ModelFile(ModelName, "- name: m0\n"), .. extensions, context], new FhirConnectLoadOptions { MaxDepth = maxDepth });
    }

    /// <summary>One base mapping; extensions E1.. add six top-level mappings each, the last one <paramref name="lastExtensionAdds"/>; <paramref name="last"/> is applied after them.</summary>
    private static FhirConnectLoadResult LoadAdds(int extensions, int lastExtensionAdds, int maxNodes, FhirConnectSource? last = null)
    {
        var files = Enumerable.Range(1, extensions)
            .Select(k => ExtensionFile(
                $"E{k}",
                ModelName,
                string.Concat(Enumerable.Range(1, k == extensions ? lastExtensionAdds : 6).Select(i => $"- name: e{k}_{i}\n  extension: add\n"))))
            .ToList();
        if (last is not null)
        {
            files.Add(last);
        }
        var context = ContextFile("C", ModelName, [ModelName], [.. files.Select((_, i) => $"E{i + 1}")]);
        return FhirConnectRepository.Load([ModelFile(ModelName, "- name: m0\n"), .. files, context], new FhirConnectLoadOptions { MaxNodes = maxNodes });
    }
}
