// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates.Tests;

public class RmUniquenessTests
{
    [Fact]
    public void GivenLongEquivalentMapKeys_WhenComparingMaps_ThenBothHashesAndEqualityAreDebited()
    {
        long spent = 0;
        var uniqueness = new RmUniqueness(units => spent += units);
        uniqueness.Add(new Dictionary<string, int> { [new string('a', 4096)] = 1 }).ShouldBe(true);

        uniqueness.Add(new Dictionary<string, int> { [new string('a', 4096)] = 1 }).ShouldBe(false);

        spent.ShouldBe(195); // Pair, entry and value comparison, plus 64 units for each of two hashes and equality.
    }

    [Fact]
    public void GivenDistinctStrings_WhenAdding_ThenEachPriorMemberCostsOneComparisonPlusTextWork()
    {
        long spent = 0;
        var uniqueness = new RmUniqueness(units => spent += units);

        uniqueness.Add("a").ShouldBe(true);
        spent.ShouldBe(0);
        uniqueness.Add("b").ShouldBe(true);
        spent.ShouldBe(2);
        uniqueness.Add("c").ShouldBe(true);
        spent.ShouldBe(6);
    }

    [Fact]
    public void GivenListsDifferingInTheirSecondElement_WhenAdding_ThenEachElementComparisonCostsOneUnit()
    {
        long spent = 0;
        var uniqueness = new RmUniqueness(units => spent += units);
        uniqueness.Add(new List<string> { "a", "b" });

        uniqueness.Add(new List<string> { "a", "c" }).ShouldBe(true);

        // The list pair and both elements, plus text work for the differing element.
        spent.ShouldBe(4);
    }

    [Fact]
    public void GivenEqualMaps_WhenAdding_ThenTheDuplicateIsFoundAndEntriesAreDebited()
    {
        long spent = 0;
        var uniqueness = new RmUniqueness(units => spent += units);
        uniqueness.Add(new Dictionary<string, string> { ["x"] = "1", ["y"] = "2" });

        uniqueness.Add(new Dictionary<string, string> { ["y"] = "2", ["x"] = "1" }).ShouldBe(false);

        // The map pair, its two entries, four key hashes, two key comparisons, and a comparison per value.
        spent.ShouldBe(11);
    }

    [Fact]
    public void GivenAMapWhoseEntriesExceedTheLocalLimit_WhenAdding_ThenTheLocalLimitIsReportedBeforeTheSharedDebit()
    {
        var debits = new List<long>();
        var uniqueness = new RmUniqueness(debits.Add, localLimit: 3);
        uniqueness.Add(Map(5));

        uniqueness.Add(Map(5)).ShouldBeNull();

        // Only the pair comparison was debited; the five entries were refused locally and spent nothing.
        debits.ShouldBe([1L]);
    }

    [Fact]
    public void GivenAMapWhoseEntriesExceedTheLocalLimitAndATinySharedBudget_WhenAdding_ThenTheLocalOutcomeWinsOverTheSharedFinding()
    {
        var uniqueness = new RmUniqueness(units => { if (units > 1) { throw new InvalidOperationException("shared budget"); } }, localLimit: 3);
        uniqueness.Add(Map(5));

        uniqueness.Add(Map(5)).ShouldBeNull();
    }

    [Fact]
    public void GivenAMapWithinTheLocalLimit_WhenAdding_ThenItsEntriesAreStillDebitedAfterAdmission()
    {
        var debits = new List<long>();
        var uniqueness = new RmUniqueness(debits.Add, localLimit: 100);
        uniqueness.Add(Map(5));

        uniqueness.Add(Map(5)).ShouldBe(false);

        // The map pair, its five entries, then key insertions and lookups and value (including text) comparisons.
        debits.ShouldBe([1L, 5L, .. Enumerable.Repeat(1L, 25)]);
    }

    [Fact]
    public void GivenADebitThatThrows_WhenAdding_ThenTheExceptionPropagatesFromTheComparison()
    {
        var uniqueness = new RmUniqueness(_ => throw new OperationCanceledException());
        uniqueness.Add("a").ShouldBe(true);

        Should.Throw<OperationCanceledException>(() => uniqueness.Add("b"));
    }

    private static Dictionary<string, string> Map(int entries) =>
        Enumerable.Range(0, entries).ToDictionary(i => "k" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), i => "v" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
