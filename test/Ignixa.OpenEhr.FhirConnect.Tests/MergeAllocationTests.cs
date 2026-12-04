// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.FhirConnect.Tests.MappingFiles;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>
/// Merging many extension changes into one model allocates in proportion to the changes, not to their square: each
/// add or append must not copy the lists it grows, and finding a target must not walk and copy the whole tree.
/// </summary>
public class MergeAllocationTests
{
    private const string ModelName = "OBSERVATION.m";
    private const int Changes = 4_000;

    // A linear merge measures about 1.5 KB per change (index entries, nodes, frozen records, provenance). Copying the
    // growing lists alone would need Changes / 2 * 8 bytes (16 KB) per change on average; the copying merge measured
    // 17 KB (add) and 113 KB (append) per change here.
    private const long BytesPerChange = 4_096;

    [Theory]
    [InlineData("add")]
    [InlineData("append")]
    public void GivenThousandsOfChangesToOneModel_WhenMerging_ThenAllocationGrowsLinearly(string method)
    {
        var change = method == "add"
            ? (Func<int, string>)(i => $"- name: a{i}\n  extension: add\n")
            : i => $"- name: a{i}\n  extension: append\n  appendTo: m0\n  followedBy:\n    mappings:\n      - name: c{i}\n";
        var model = ModelFile(ModelName, "- name: m0\n");
        var extension = ExtensionFile("E", ModelName, string.Concat(Enumerable.Range(1, Changes).Select(change)));
        var context = ContextFile("C", ModelName, [ModelName], ["E"]);
        FhirConnectRepository.Load([model, extension, context]).Issues.ShouldBeEmpty();

        var readOnly = AllocatedBy(() => FhirConnectRepository.Load([model, extension]));
        var readAndMerge = AllocatedBy(() => FhirConnectRepository.Load([model, extension, context]));

        (readAndMerge - readOnly).ShouldBeLessThan(Changes * BytesPerChange);
    }

    [Fact]
    public void GivenLongUnmatchedDottedSelector_WhenMerging_ThenTheLookupAllocatesLinearlyAndReportsTheMissingTarget()
    {
        // 10,000 dots: materializing the suffix at every dot would allocate about 200 MB.
        var selector = string.Join('.', Enumerable.Repeat("a", 10_001));
        var model = ModelFile(ModelName, "- name: m0\n");
        var extension = ExtensionFile("E", ModelName, $"- name: x\n  extension: append\n  appendTo: {selector}\n  followedBy:\n    mappings:\n      - name: c\n");
        var context = ContextFile("C", ModelName, [ModelName], ["E"]);
        FhirConnectRepository.Load([model, extension, context]).Fatals().ShouldBe([(FhirConnectIssueCodes.ExtensionMerge, PathOf("E"), "/mappings/0/appendTo")]);

        var readOnly = AllocatedBy(() => FhirConnectRepository.Load([model, extension]));
        var readAndMerge = AllocatedBy(() => FhirConnectRepository.Load([model, extension, context]));

        (readAndMerge - readOnly).ShouldBeLessThan(1_048_576);
    }

    private static long AllocatedBy(Action action)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }
}
