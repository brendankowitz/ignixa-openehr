// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;
using Xunit.Abstractions;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

public class ClaimBudgetTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenTooManyCleanupClaims_WhenBuilding_ThenAllocationIsBoundedAndNoEntriesArePublished(bool nested)
    {
        JsonObject Build(int count)
        {
            var ids = string.Join(',', Enumerable.Range(1, count).Select(i => $"\"id\":\"p{i}\""));
            var member = JsonNode.Parse("{\"resourceType\":\"Patient\"," + ids + "}")!.AsObject();
            var builder = new FhirBundleBuilder([]);
            builder.AddEntry(new JsonObject { ["resourceType"] = "Observation", ["status"] = "final" }, WriterSession.Origin);
            builder.AddEntry(nested ? new JsonObject
            {
                ["resourceType"] = "Bundle", ["type"] = "collection",
                ["entry"] = new JsonArray(new JsonObject { ["resource"] = member }),
            } : member, WriterSession.Origin);
            return builder.Build();
        }

        Build(2); // Warm the schema and serializer outside the measured interval.
        var start = GC.GetAllocatedBytesForCurrentThread();
        var result = Build(80);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        output.WriteLine($"nested={nested}, bytes={bytes}");
        bytes.ShouldBeLessThan(2_000_000L);
        result.ContainsKey("entry").ShouldBeFalse();
    }
}
