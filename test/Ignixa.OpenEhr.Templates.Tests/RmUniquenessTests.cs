// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates.Tests;

public class RmUniquenessTests
{
    [Fact]
    public void GivenDistinctStrings_WhenAdding_ThenEachPriorMemberCostsOneUnit()
    {
        long spent = 0;
        var uniqueness = new RmUniqueness(units => spent += units);

        uniqueness.Add("a").ShouldBe(true);
        spent.ShouldBe(0);
        uniqueness.Add("b").ShouldBe(true);
        spent.ShouldBe(1);
        uniqueness.Add("c").ShouldBe(true);
        spent.ShouldBe(3);
    }

    [Fact]
    public void GivenListsDifferingInTheirSecondElement_WhenAdding_ThenEachElementComparisonCostsOneUnit()
    {
        long spent = 0;
        var uniqueness = new RmUniqueness(units => spent += units);
        uniqueness.Add(new List<string> { "a", "b" });

        uniqueness.Add(new List<string> { "a", "c" }).ShouldBe(true);

        // The list pair, then both elements.
        spent.ShouldBe(3);
    }

    [Fact]
    public void GivenEqualMaps_WhenAdding_ThenTheDuplicateIsFoundAndEntriesAreDebited()
    {
        long spent = 0;
        var uniqueness = new RmUniqueness(units => spent += units);
        uniqueness.Add(new Dictionary<string, string> { ["x"] = "1", ["y"] = "2" });

        uniqueness.Add(new Dictionary<string, string> { ["y"] = "2", ["x"] = "1" }).ShouldBe(false);

        // The map pair, its two entries, then one comparison per value.
        spent.ShouldBe(5);
    }

    [Fact]
    public void GivenADebitThatThrows_WhenAdding_ThenTheExceptionPropagatesFromTheComparison()
    {
        var uniqueness = new RmUniqueness(_ => throw new OperationCanceledException());
        uniqueness.Add("a").ShouldBe(true);

        Should.Throw<OperationCanceledException>(() => uniqueness.Add("b"));
    }
}
