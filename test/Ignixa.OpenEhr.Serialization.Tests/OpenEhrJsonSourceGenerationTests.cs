// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Serialization;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// Embedding RM objects in a model serialized through a source-generated <see cref="JsonSerializerContext"/>
/// (the trimming- and AOT-safe path): the public converter replaces the generated metadata for RM types.
/// </summary>
public partial class OpenEhrJsonSourceGenerationTests
{
    private const string EnvelopeJson =
        """{"Id":"e1","Composition":{"_type":"COMPOSITION","archetype_node_id":"openEHR-EHR-COMPOSITION.encounter.v1","content":[{"_type":"OBSERVATION","archetype_node_id":"openEHR-EHR-OBSERVATION.x.v1"}]}}""";

    [Fact]
    public void GivenCreateOptionsOverASourceGeneratedContext_WhenRoundTripped_ThenTheCompositionIsCanonicalJson()
    {
        var options = OpenEhrJson.CreateOptions(SourceGeneratedEnvelopeContext.Default);

        var read = JsonSerializer.Deserialize<SourceGeneratedEnvelope>(EnvelopeJson, options)!;

        read.Composition.Content.ShouldHaveSingleItem().ShouldBeOfType<Observation>();
        JsonSerializer.Serialize(read, options).ShouldBe(EnvelopeJson);
        options.IsReadOnly.ShouldBeTrue();
        options.MaxDepth.ShouldBe(256);
    }

    [Fact]
    public void GivenTheConverterAddedToOptionsWithASourceGeneratedContext_WhenRoundTripped_ThenTheCompositionIsCanonicalJson()
    {
        var options = new JsonSerializerOptions { TypeInfoResolver = SourceGeneratedEnvelopeContext.Default, Converters = { OpenEhrJson.Converter } };

        var read = JsonSerializer.Deserialize(EnvelopeJson, options.GetTypeInfo(typeof(SourceGeneratedEnvelope)))!;

        JsonSerializer.Serialize(read, options.GetTypeInfo(typeof(SourceGeneratedEnvelope))).ShouldBe(EnvelopeJson);
    }

    [Fact]
    public void GivenSourceGeneratedOptions_WhenAnEmbeddedRmObjectIsInvalid_ThenTheRmPathIsReported()
    {
        var options = OpenEhrJson.CreateOptions(SourceGeneratedEnvelopeContext.Default);

        var error = Should.Throw<OpenEhrJsonException>(
            () => JsonSerializer.Deserialize<SourceGeneratedEnvelope>("""{"Id":"e1","Composition":{"_type":"COMPOSITION","bogus":1}}""", options));

        error.JsonPath.ShouldBe("$.bogus");
        error.Path.ShouldBe("$.Composition");
    }

    public sealed record SourceGeneratedEnvelope(string Id, Composition Composition);

    [JsonSerializable(typeof(SourceGeneratedEnvelope))]
    internal sealed partial class SourceGeneratedEnvelopeContext : JsonSerializerContext;
}
