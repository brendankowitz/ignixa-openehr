// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.Sdt.Formats.Construction;

namespace Ignixa.OpenEhr.Sdt.Tests.Limits;

/// <summary>
/// R40e C008: the materializer groups a staged object's children by RM attribute before it checks that each attribute
/// exists, and a linear search per child made distinct attributes quadratic. The groups come from an ordinal index now:
/// one probe per child, the groups in first-seen order and each group's children in staged order, so the first
/// unknown attribute reported is the same one.
/// </summary>
public class SdtAttributeGroupingTests
{
    [Theory]
    [InlineData(1_000)]
    [InlineData(4_000)]
    public void GivenDistinctShortAttributesWithInterleavedRepeats_WhenGrouped_ThenEachChildIsOneProbeOfTheIndex(int distinct)
    {
        // Each name twice, the repeats interleaved after all first occurrences: 2 x distinct children.
        string[] children = [.. Enumerable.Range(0, distinct).Select(Name), .. Enumerable.Range(0, distinct).Select(Name)];
        var comparer = new CountingComparer();

        var groups = SdtOrderedGroups.Group(children, child => child, comparer);

        groups.Count.ShouldBe(distinct);
        comparer.Comparisons.ShouldBeLessThanOrEqualTo(children.Length);
        comparer.Hashes.ShouldBe(children.Length);
    }

    [Fact]
    public void GivenInterleavedChildren_WhenGrouped_ThenGroupsAreInFirstSeenOrderAndEachGroupInStagedOrder()
    {
        (string Attribute, int Order)[] children = [("b", 0), ("a", 1), ("b", 2), ("c", 3), ("a", 4), ("b", 5)];

        var groups = SdtOrderedGroups.Group(children, child => child.Attribute, StringComparer.Ordinal);

        groups.Select(group => (group.Name, string.Join(",", group.Items.Select(item => item.Order))))
            .ShouldBe([("b", "0,2,5"), ("a", "1,4"), ("c", "3")]);
    }

    [Fact]
    public void GivenAttributesDifferingOnlyInCase_WhenGrouped_ThenTheyAreSeparateGroups() =>
        SdtOrderedGroups.Group(["items", "Items", "items"], child => child, StringComparer.Ordinal).Select(group => group.Items.Count).ShouldBe([2, 1]);

    private static string Name(int index) => "a" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private sealed class CountingComparer : IEqualityComparer<string>
    {
        public int Hashes { get; private set; }

        public int Comparisons { get; private set; }

        public bool Equals(string? x, string? y)
        {
            Comparisons++;
            return string.Equals(x, y, StringComparison.Ordinal);
        }

        public int GetHashCode([DisallowNull] string obj)
        {
            Hashes++;
            return StringComparer.Ordinal.GetHashCode(obj);
        }
    }
}
