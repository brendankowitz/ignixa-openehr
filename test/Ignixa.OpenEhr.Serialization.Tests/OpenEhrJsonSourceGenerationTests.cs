// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// Embedding RM objects in a model serialized through a source-generated <see cref="JsonSerializerContext"/>
/// (the trimming- and AOT-safe path): the public converter replaces the generated metadata for RM types.
/// </summary>
/// <remarks>
/// Every call uses the <see cref="JsonTypeInfo{T}"/> overloads with the type info resolved from the configured
/// options, as the README shows: the <c>(value, JsonSerializerOptions)</c> overloads are themselves annotated
/// <c>[RequiresUnreferencedCode]</c>/<c>[RequiresDynamicCode]</c>, so they are not the AOT-safe usage.
/// </remarks>
public partial class OpenEhrJsonSourceGenerationTests
{
    private const string EnvelopeJson =
        """{"Id":"e1","Composition":{"_type":"COMPOSITION","archetype_node_id":"openEHR-EHR-COMPOSITION.encounter.v1","content":[{"_type":"OBSERVATION","archetype_node_id":"openEHR-EHR-OBSERVATION.x.v1"}]}}""";

    [Fact]
    public void GivenCreateOptionsOverASourceGeneratedContext_WhenRoundTripped_ThenTheCompositionIsCanonicalJson()
    {
        var options = OpenEhrJson.CreateOptions(SourceGeneratedEnvelopeContext.Default);
        var typeInfo = EnvelopeTypeInfo(options);

        var read = JsonSerializer.Deserialize(EnvelopeJson, typeInfo)!;

        read.Composition.Content.ShouldHaveSingleItem().ShouldBeOfType<Observation>();
        JsonSerializer.Serialize(read, typeInfo).ShouldBe(EnvelopeJson);
        options.IsReadOnly.ShouldBeTrue();
        options.MaxDepth.ShouldBe(256);
    }

    [Fact]
    public void GivenTheConverterAddedToOptionsWithASourceGeneratedContext_WhenRoundTripped_ThenTheCompositionIsCanonicalJson()
    {
        var options = new JsonSerializerOptions { TypeInfoResolver = SourceGeneratedEnvelopeContext.Default, Converters = { OpenEhrJson.Converter } };

        var typeInfo = EnvelopeTypeInfo(options);

        var read = JsonSerializer.Deserialize(EnvelopeJson, typeInfo)!;

        JsonSerializer.Serialize(read, typeInfo).ShouldBe(EnvelopeJson);
    }

    [Fact]
    public void GivenSourceGeneratedOptions_WhenAnEmbeddedRmObjectIsInvalid_ThenTheRmPathIsReported()
    {
        var options = OpenEhrJson.CreateOptions(SourceGeneratedEnvelopeContext.Default);

        var error = Should.Throw<OpenEhrJsonException>(
            () => JsonSerializer.Deserialize("""{"Id":"e1","Composition":{"_type":"COMPOSITION","bogus":1}}""", EnvelopeTypeInfo(options)));

        error.JsonPath.ShouldBe("$.bogus");
        error.Path.ShouldBe("$.Composition");
    }

    private static JsonTypeInfo<SourceGeneratedEnvelope> EnvelopeTypeInfo(JsonSerializerOptions options) =>
        (JsonTypeInfo<SourceGeneratedEnvelope>)options.GetTypeInfo(typeof(SourceGeneratedEnvelope));

    public sealed record SourceGeneratedEnvelope(string Id, Composition Composition);

    [JsonSerializable(typeof(SourceGeneratedEnvelope))]
    internal sealed partial class SourceGeneratedEnvelopeContext : JsonSerializerContext;
}
