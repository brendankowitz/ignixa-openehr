// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;
using Xunit.Abstractions;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// Reference integrity keeps one identity index for the outer Bundle and every nested one. Their entries share an
/// aggregate budget: past it the Bundle is withheld rather than pruned against a partial index. Within it, omitted
/// wrappers are removed from a nested Bundle in one pass.
/// </summary>
public class EntryBudgetTests(ITestOutputHelper output)
{
    private const int Budget = 10_000;

    // Registering and admitting 100,000 wrappers allocated about 160 MB; stopping at the budget, a small multiple of it.
    private const long BytesBound = 40_000_000L;

    private readonly WriterSession _session = new();

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 5)]
    public void GivenABudgetReachedInAMemberCallback_WhenAdmitting_ThenNoSiblingIssueFollowsTheError(bool inResponse, int slotsLeft)
    {
        var owner = OwnerWithRemainingSlots(slotsLeft);
        var nested = Nested(2, bad: i => i == 1);
        var deeper = Nested(1, bad: _ => false);
        if (inResponse)
        {
            var outcome = Nested(1, bad: _ => false);
            outcome["entry"]![0]!["resource"] = deeper;
            nested["entry"]![0] = new JsonObject { ["response"] = new JsonObject { ["status"] = "200", ["outcome"] = outcome } };
        }
        else
        {
            nested["entry"]![0]!["resource"] = deeper;
        }

        var keep = LocalReferenceIntegrity.CheckSupplied(nested, "Bundle", WriterSession.Origin, _session.Issues, owner);

        keep.ShouldBeFalse();
        var issue = _session.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.Severity, issue.FhirPath, issue.Line)
            .ShouldBe((FhirConnectIssueCodes.ResourceWithheld, FhirConnectIssueSeverity.Error, "Bundle.entry", 3));
        nested["entry"]!.AsArray().Count.ShouldBe(2); // No compaction against a partial index.
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAnAmbiguousWrapperAtTheBoundary_WhenBuilding_ThenWrapperAndCleanupClaimCostSeparateSlots(bool hasClaim)
    {
        var nested = Nested(0, bad: _ => false);
        var entries = nested["entry"]!.AsArray();
        // The outer member and nested header cost two slots. Leave exactly enough room to inspect the last
        // wrapper only in the case where it will need a separate cleanup claim.
        for (var i = 0; i < Budget - 2 - (hasClaim ? 1 : 0); i++)
        {
            entries.Add(new JsonObject());
        }

        entries.Add(JsonNode.Parse(hasClaim
            ? """{"_fullUrl":{"id":"a"},"_fullUrl":{"id":"b"},"resource":{"resourceType":"Patient","id":"p"}}"""
            : """{"_fullUrl":{"id":"a"},"_fullUrl":{"id":"b"},"response":{"status":"200"}}"""));
        var builder = new FhirBundleBuilder(_session.Issues);
        builder.AddEntry(nested, WriterSession.Origin);

        var built = builder.Build();

        var issue = _session.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.Severity, issue.FhirPath, issue.Line)
            .ShouldBe((FhirConnectIssueCodes.ResourceWithheld, FhirConnectIssueSeverity.Error, "Bundle.entry", 3));
        built.ShouldBeJson("""{"resourceType":"Bundle","type":"collection"}""");
    }

    [Fact]
    public void GivenANestedBundleWithMoreWrappersThanTheBudget_WhenBuilding_ThenRegistrationAndAdmissionStopAtTheBudget()
    {
        // 100,000 small wrappers fit in 16 MiB. Past the budget nothing more is registered or admitted: no admission
        // issue is reported for the bad members, and the work stays a small multiple of the budget.
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Nested(100_000, bad: _ => true), WriterSession.Origin);
        _ = new FhirBundleBuilder([]).Build(); // Warm up outside the measured interval.

        var start = GC.GetAllocatedBytesForCurrentThread();
        var built = bundle.Build();
        var bytes = GC.GetAllocatedBytesForCurrentThread() - start;

        output.WriteLine($"bytes={bytes}");
        built.ShouldBeJson("""{"resourceType":"Bundle","type":"collection"}""");
        var issue = _session.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.Severity, issue.FhirPath, issue.File, issue.Line, issue.Column)
            .ShouldBe((FhirConnectIssueCodes.ResourceWithheld, FhirConnectIssueSeverity.Error, "Bundle.entry", "test.yml", 3, 5));
        bytes.ShouldBeLessThan(BytesBound);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void GivenTwoWrapperSlots_WhenRegisteringMembers_ThenAdmissionStartsOnlyIfAllWrappersFit(int count, bool fits)
    {
        var owner = OwnerWithRemainingSlots(3); // One header, two wrappers.
        var nested = Nested(count, bad: _ => true);
        foreach (var wrapper in nested["entry"]!.AsArray())
        {
            wrapper!["fullUrl"] = 1; // One diagnostic per registration. Invalid meta gives one per admission.
        }

        var keep = LocalReferenceIntegrity.CheckSupplied(nested, "Bundle", WriterSession.Origin, _session.Issues, owner);

        keep.ShouldBe(fits);
        _session.Issues.Select(i => i.FhirPath).ShouldBe(fits
            ? ["Bundle.entry.fullUrl", "Bundle.entry.fullUrl", "Bundle.entry.resource.meta", "Bundle.entry.resource.meta"]
            : ["Bundle.entry.fullUrl", "Bundle.entry.fullUrl", "Bundle.entry"]);
    }

    [Fact]
    public void GivenNamespacesThatTogetherExceedTheBudget_WhenBuilding_ThenTheBundleIsWithheld()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Nested((Budget / 2) + 1, bad: _ => false), WriterSession.Origin);
        bundle.AddEntry(Nested((Budget / 2) + 1, bad: _ => false), WriterSession.Origin);

        bundle.Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection"}""");
        _session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.ResourceWithheld && i.Severity == FhirConnectIssueSeverity.Error);
    }

    [Fact]
    public void GivenANestedBundleWithinTheBudget_WhenHalfItsMembersAreOmitted_ThenTheRestArePublishedInOrder()
    {
        const int Count = Budget - 10;
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Nested(Count, bad: i => i % 2 == 0), WriterSession.Origin);

        var members = bundle.Build()["entry"]![0]!["resource"]!["entry"]!.AsArray();

        members.Count.ShouldBe(Count / 2);
        members.Select(m => (string)m!["resource"]!["id"]!).ShouldBe(Enumerable.Range(0, Count).Where(i => i % 2 != 0).Select(i => "p" + i));
        _session.Issues.ShouldNotContain(i => i.Severity == FhirConnectIssueSeverity.Error);
    }

    private BundleReferenceIntegrity.Entry OwnerWithRemainingSlots(int remaining)
    {
        var graph = new BundleReferenceIntegrity(_session.Issues);
        for (var i = 0; i < Budget - remaining; i++)
        {
            graph.TryCharge(WriterSession.Origin).ShouldBeTrue();
        }

        return graph.Register("Bundle", null, null);
    }

    // Wrappers holding Patients; a bad one has an invalid meta.versionId and is omitted at admission.
    private static JsonObject Nested(int count, Func<int, bool> bad)
    {
        var entries = new JsonArray();
        for (var i = 0; i < count; i++)
        {
            var patient = new JsonObject { ["resourceType"] = "Patient", ["id"] = "p" + i };
            if (bad(i))
            {
                patient["meta"] = new JsonObject { ["versionId"] = "bad id" };
            }

            entries.Add(new JsonObject { ["resource"] = patient });
        }

        return new JsonObject { ["resourceType"] = "Bundle", ["type"] = "collection", ["entry"] = entries };
    }
}
