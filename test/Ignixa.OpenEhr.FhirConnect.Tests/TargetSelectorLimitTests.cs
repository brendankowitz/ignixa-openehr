// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.FhirConnect.Tests.MappingFiles;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>
/// A target selector (an <c>appendTo</c>, or the name of an <c>overwrite</c>) is capped at 1024 characters and at
/// <see cref="FhirConnectLoadOptions.MaxDepth"/> dot-separated segments, so looking it up is bounded work. An oversize
/// selector rejects its extension file when read; it never reaches target lookup.
/// </summary>
public class TargetSelectorLimitTests
{
    private const string ModelName = "OBSERVATION.m";
    private const int MaxDepth = 64;

    public static TheoryData<string, string> OversizeSelectors() => new()
    {
        { "append", new string('a', 1025) },
        { "append", Segments(MaxDepth + 1) },
        { "overwrite", new string('a', 1025) },
        { "overwrite", Segments(MaxDepth + 1) },
    };

    public static TheoryData<string, string> SelectorsAtTheCaps() => new()
    {
        { "append", new string('a', 1024) },
        { "append", Segments(MaxDepth) },
        { "overwrite", new string('a', 1024) },
        { "overwrite", Segments(MaxDepth) },
    };

    [Theory]
    [MemberData(nameof(OversizeSelectors))]
    public void GivenSelectorOverACap_WhenLoading_ThenTheExtensionIsRejectedAtTheKeyAndNoLookupRuns(string method, string selector)
    {
        var key = method == "append" ? "appendTo" : "name";

        var result = LoadWith(method, selector);

        result.Fatals().ShouldBe([
            (FhirConnectIssueCodes.InvalidValue, PathOf("E"), $"/mappings/0/{key}"),
            (FhirConnectIssueCodes.DependencyRejected, PathOf("C"), "/context/extensions/0"),
        ]);
        var issue = result.Issues[0];
        issue.Line.ShouldBe(method == "append" ? 13 : 11);
        issue.Message.ShouldContain(selector.Length > 1024 ? "1024" : $"{MaxDepth}");
    }

    [Theory]
    [MemberData(nameof(SelectorsAtTheCaps))]
    public void GivenSelectorExactlyAtACap_WhenLoading_ThenItIsLookedUpAndReportedAsAMissingTarget(string method, string selector)
    {
        var key = method == "append" ? "appendTo" : "name";

        LoadWith(method, selector).Fatals().ShouldBe([(FhirConnectIssueCodes.ExtensionMerge, PathOf("E"), $"/mappings/0/{key}")]);
    }

    [Fact]
    public void GivenLongNameOnAnAddMapping_WhenLoading_ThenItIsNotATargetSelectorAndLoads()
    {
        var name = new string('a', 1025);
        var result = Load(
            ModelFile(ModelName, "- name: m0\n"),
            ExtensionFile("E", ModelName, $"- name: {name}\n  extension: add\n"),
            ContextFile("C", ModelName, [ModelName], ["E"]));

        result.Issues.ShouldBeEmpty();
    }

    private static FhirConnectLoadResult LoadWith(string method, string selector)
    {
        var mapping = method == "append"
            ? $"- name: x\n  extension: append\n  appendTo: {selector}\n  followedBy:\n    mappings:\n      - name: c\n"
            : $"- name: {selector}\n  extension: overwrite\n";
        return Load(ModelFile(ModelName, "- name: m0\n"), ExtensionFile("E", ModelName, mapping), ContextFile("C", ModelName, [ModelName], ["E"]));
    }

    private static string Segments(int count) => string.Join('.', Enumerable.Repeat("a", count));
}
