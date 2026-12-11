// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// Reference integrity keeps one identity index for the outer Bundle and every nested one. Their entries share an
/// aggregate budget: past it the Bundle is withheld rather than pruned against a partial index. Within it, omitted
/// wrappers are removed from a nested Bundle in one pass.
/// </summary>
public class EntryBudgetTests
{
    private const int Budget = 10_000;

    private readonly WriterSession _session = new();

    [Fact]
    public void GivenANestedBundleWithMoreWrappersThanTheBudget_WhenBuilding_ThenTheBundleIsWithheldQuickly()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Nested(100_000, bad: _ => true), WriterSession.Origin);
        var clock = Stopwatch.StartNew();

        var built = bundle.Build();

        clock.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(5));
        built.ShouldBeJson("""{"resourceType":"Bundle","type":"collection"}""");
        var withheld = _session.Issues.Where(i => i.Severity == FhirConnectIssueSeverity.Error).ShouldHaveSingleItem();
        (withheld.Code, withheld.FhirPath, withheld.Line).ShouldBe((FhirConnectIssueCodes.ResourceWithheld, "Bundle.entry", 3));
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
