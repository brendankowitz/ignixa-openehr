// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;
using Xunit.Abstractions;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// A supplied entry may hold at most 16 MiB of JSON text (Limit), charged before
/// projection or claim decoding, so repeated members or wide containers cannot drive any later pass past that bound.
/// </summary>
public class SuppliedSizeTests(ITestOutputHelper output)
{
    private const int Limit = 16 * 1024 * 1024;

    private readonly WriterSession _session = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAnEntryAroundTheSizeLimit_WhenBuilding_ThenOnlyALargerOneIsRefusedAndItsIdentityRetired(bool larger)
    {
        var text = new string('a', larger ? Limit : 1024 * 1024);
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(new JsonObject { ["resourceType"] = "Patient", ["id"] = "p", ["name"] = new JsonArray(new JsonObject { ["text"] = text }) }, WriterSession.Origin);
        bundle.AddEntry(JsonNode.Parse("""{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/p"}}""")!.AsObject(), WriterSession.Origin);

        var entries = bundle.Build()["entry"]!.AsArray();

        entries.Count.ShouldBe(larger ? 1 : 2);
        entries[^1]!["resource"]!.AsObject().ContainsKey("subject").ShouldBe(!larger);
        _session.Issues.Select(i => (i.Code, i.FhirPath)).ShouldBe(larger
            ? [(FhirConnectIssueCodes.FhirSchema, "Bundle.entry.resource"), (FhirConnectIssueCodes.UnresolvedReference, "Observation.subject.reference")]
            : []);
    }

    [Fact]
    public void GivenAShallowEntryRepeatingItsIdPastTheLimit_WhenAdding_ThenTheCheckStopsAtTheLimitAndTheBundleIsWithheld()
    {
        // About 2.1 million "id" members: a claim scan before Take(65) would read every one of them.
        var json = new StringBuilder("{\"resourceType\":\"Patient\"");
        for (var i = 0; i < (Limit / 8) + 1; i++)
        {
            json.Append(",\"id\":\"p\"");
        }

        var patient = JsonNode.Parse(json.Append('}').ToString())!.AsObject();
        json.Clear();
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(JsonNode.Parse("""{"resourceType":"Observation","status":"final"}""")!.AsObject(), WriterSession.Origin);
        _ = new FhirBundleBuilder([]).Build(); // Warm up outside the measured interval.

        var start = GC.GetAllocatedBytesForCurrentThread();
        bundle.AddEntry(patient, WriterSession.Origin);
        var built = bundle.Build();
        var bytes = GC.GetAllocatedBytesForCurrentThread() - start;

        output.WriteLine($"bytes={bytes}");
        bytes.ShouldBeLessThan(4_000_000L);
        built.ShouldBeJson("""{"resourceType":"Bundle","type":"collection"}""");
        _session.Issues.Select(i => (i.Code, i.FhirPath)).ShouldBe([
            (FhirConnectIssueCodes.FhirSchema, "Bundle.entry.resource"),
            (FhirConnectIssueCodes.ResourceWithheld, "Bundle.entry"),
        ]);
    }
}
