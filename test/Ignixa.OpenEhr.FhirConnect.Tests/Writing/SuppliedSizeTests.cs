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

    // A refused entry whose claims cannot be established withholds the Bundle.
    private static readonly (string, string?)[] Withheld =
        [(FhirConnectIssueCodes.FhirSchema, "Bundle.entry.resource"), (FhirConnectIssueCodes.ResourceWithheld, "Bundle.entry")];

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

        var built = bundle.Build();

        // Past the limit, reading its id would mean reading past the limit: its claims are not established, so the
        // Bundle is withheld rather than pruned with a partial claim set.
        built.ContainsKey("entry").ShouldBe(!larger);
        _session.Issues.Select(i => (i.Code, i.FhirPath)).ShouldBe(larger ? Withheld : []);
    }

    [Fact]
    public void GivenTextWhoseUtf8FormExceedsTheLimit_WhenBuilding_ThenItIsMeasuredInWrittenBytesNotCharacters()
    {
        // 6 Mi characters, but 18 MiB in UTF-8 (and more once escaped): the limit is on the bytes written.
        var text = new string('\u0800', 6 * 1024 * 1024);
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(new JsonObject { ["resourceType"] = "Patient", ["id"] = "p", ["name"] = new JsonArray(new JsonObject { ["text"] = text }) }, WriterSession.Origin);

        bundle.Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection"}""");
        _session.Issues.Select(i => (i.Code, i.FhirPath)).ShouldBe(Withheld);
    }

    [Fact]
    public void GivenAParsedEntryWithMillionsOfRootMembers_WhenRefused_ThenItsClaimsAreNotRecoveredByExpandingItsRoot()
    {
        // Two million distinct root members (about 24 MB): looking up its id would materialize them all.
        var json = new StringBuilder("{\"resourceType\":\"Patient\",\"id\":\"p\"");
        for (var i = 0; i < 2_000_000; i++)
        {
            json.Append(",\"a").Append(i).Append("\":0");
        }

        var patient = JsonNode.Parse(json.Append('}').ToString())!.AsObject();
        json.Clear();
        var bundle = new FhirBundleBuilder(_session.Issues);
        _ = new FhirBundleBuilder([]).Build(); // Warm up outside the measured interval.

        var start = GC.GetAllocatedBytesForCurrentThread();
        bundle.AddEntry(patient, WriterSession.Origin);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - start;

        output.WriteLine($"bytes={bytes}");
        bytes.ShouldBeLessThan(4_000_000L);
        bundle.Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection"}""");
        _session.Issues.Select(i => (i.Code, i.FhirPath)).ShouldBe(Withheld);
    }

    [Fact]
    public void GivenAParsedEntryWithAHugeUnknownArray_WhenAdding_ThenItIsRefusedBeforeItsArrayIsMaterialized()
    {
        // 9 million numbers (18 MB of text) in a property R4 does not know: written from the parsed form, not expanded.
        var json = new StringBuilder("{\"resourceType\":\"Patient\",\"id\":\"p\",\"unknown\":[0");
        json.Insert(json.Length, ",0", 9_000_000);
        var patient = JsonNode.Parse(json.Append("]}").ToString())!.AsObject();
        json.Clear();
        var bundle = new FhirBundleBuilder(_session.Issues);
        _ = new FhirBundleBuilder([]).Build(); // Warm up outside the measured interval.

        var start = GC.GetAllocatedBytesForCurrentThread();
        bundle.AddEntry(patient, WriterSession.Origin);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - start;

        output.WriteLine($"bytes={bytes}");
        bytes.ShouldBeLessThan(4_000_000L);
        bundle.Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection"}""");
        _session.Issues.Select(i => (i.Code, i.FhirPath)).ShouldBe(Withheld);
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
