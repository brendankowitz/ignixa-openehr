// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// The 256-level nesting limit, standalone and through <see cref="OpenEhrJson.Options"/>, where the
/// envelope's levels count toward it.
/// </summary>
/// <remarks>
/// Depth: 2 per nested cluster (object and <c>items</c> array) plus the leaf: a bare CLUSTER is 1 level,
/// an ELEMENT with a DV_TEXT value 2; an envelope object adds 1.
/// </remarks>
public class OpenEhrJsonDepthLimitTests
{
    private const string ClusterLeaf = """{"_type":"CLUSTER"}""";
    private const string ElementLeaf = """{"_type":"ELEMENT","value":{"_type":"DV_TEXT"}}""";

    [Fact]
    public void GivenDocumentNestedExactlyAtTheLimit_WhenRoundTripped_ThenItSucceeds()
    {
        var json = NestedClusters(127, ElementLeaf);

        OpenEhrJson.Serialize(OpenEhrJson.Deserialize<Cluster>(json)).ShouldBe(json);
    }

    [Fact]
    public void GivenDocumentNestedOneLevelBeyondTheLimit_WhenRead_ThenItIsRejected()
    {
        var json = NestedClusters(128, ClusterLeaf);

        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize<Cluster>(json));

        error.JsonPath.ShouldBe("$");
        error.LineNumber.ShouldBe(0);
    }

    [Fact]
    public void GivenEnvelopeNestedExactlyAtTheLimit_WhenRoundTrippedThroughOptions_ThenItSucceeds()
    {
        var json = $$"""{"Item":{{NestedClusters(127, ClusterLeaf)}}}""";

        var read = JsonSerializer.Deserialize<ClusterEnvelope>(json, OpenEhrJson.Options)!;

        JsonSerializer.Serialize(read, OpenEhrJson.Options).ShouldBe(json);
    }

    [Fact]
    public void GivenEnvelopeNestedOneLevelBeyondTheLimit_WhenReadThroughOptions_ThenItIsRejected()
    {
        var json = $$"""{"Item":{{NestedClusters(127, ElementLeaf)}}}""";

        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<ClusterEnvelope>(json, OpenEhrJson.Options));
    }

    [Fact]
    public void GivenGraphNestedOneLevelBeyondTheLimitInAnEnvelope_WhenWrittenThroughOptions_ThenTheRmPathIsReported()
    {
        var item = new Cluster { Items = [new Element { Value = new DvText() }] };
        for (var i = 1; i < 127; i++)
        {
            item = new Cluster { Items = [item] };
        }

        var error = Should.Throw<OpenEhrJsonException>(() => JsonSerializer.Serialize(new ClusterEnvelope(item), OpenEhrJson.Options));

        error.JsonPath.ShouldBe("$" + string.Concat(Enumerable.Repeat(".items[0]", 127)) + ".value");
    }

    private static string NestedClusters(int count, string leaf) =>
        string.Concat(Enumerable.Repeat("""{"_type":"CLUSTER","items":[""", count)) + leaf + string.Concat(Enumerable.Repeat("]}", count));

    public sealed record ClusterEnvelope(Cluster Item);
}
