// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Xunit.Abstractions;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

/// <summary>
/// The work a read does inside the FHIRPath evaluator, where no expression node is evaluated, is still charged to the
/// call's work budget (design §3): every child the evaluator visits is charged before it gets it, so a comparison of
/// complex operands is metered like navigation. The source view indexes each element's children once.
/// </summary>
public class SourceWorkTests(ITestOutputHelper output)
{
    [Fact]
    public void GivenAnEqualityOfLargeComplexOperands_WhenEvaluatedRepeatedly_ThenTheComparisonIsChargedToTheWorkBudget()
    {
        // Each comparison visits the Patient, its name and the 60,000 given names on both sides: about 120,000 steps.
        var source = SourceFixture.Read(GivenNames(60_000));
        const string Expression = "entry.where(resource = resource)";

        var first = source.TrySelect(Expression, source.Root);
        _ = source.TrySelect(Expression, source.Root);
        var third = source.TrySelect(Expression, source.Root);

        first.ShouldNotBeNull().ShouldHaveSingleItem();
        third.ShouldBeNull();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.MappingLimit, Expression)]);
        source.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenABundleOfTenTwentyFourEntries_WhenRead_ThenEachEntryIsFoundWithoutRewrappingTheEntryList()
    {
        var json = SourceFixture.Parse(Bundle(1_024));
        _ = SourceFixture.Read(Bundle(2)); // Warm up outside the measured interval.

        var start = GC.GetAllocatedBytesForCurrentThread();
        var source = SourceFixture.Read(json);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - start;

        output.WriteLine($"bytes={bytes}");
        source.Entries.Count.ShouldBe(1_024);
        source.Entries[1_023].Element.Element.Location.ShouldBe("Bundle.entry[1023].resource");
        bytes.ShouldBeLessThan(32L * 1024 * 1024);
    }

    private static string GivenNames(int count) =>
        """{"resourceType":"Patient","name":[{"given":[""" + string.Join(",", Enumerable.Repeat("\"a\"", count)) + "]}]}";

    private static string Bundle(int entries) =>
        """{"resourceType":"Bundle","type":"collection","entry":["""
        + string.Join(",", Enumerable.Range(0, entries).Select(_ => """{"resource":{"resourceType":"Observation","status":"final"}}""")) + "]}";
}
