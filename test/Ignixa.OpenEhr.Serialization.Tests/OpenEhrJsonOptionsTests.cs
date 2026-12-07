// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization.Tests;

public class OpenEhrJsonOptionsTests
{
    [Fact]
    public void GivenDtoWithComposition_WhenRoundTrippedThroughJsonSerializer_ThenTheCompositionIsCanonicalJson()
    {
        var envelope = new CompositionEnvelope(
            "e1",
            new Composition
            {
                ArchetypeNodeId = "openEHR-EHR-COMPOSITION.encounter.v1",
                Content = [new Observation { ArchetypeNodeId = "openEHR-EHR-OBSERVATION.x.v1" }],
            },
            null);

        var json = JsonSerializer.Serialize(envelope, OpenEhrJson.Options);
        var read = JsonSerializer.Deserialize<CompositionEnvelope>(json, OpenEhrJson.Options)!;

        json.ShouldBe(
            """{"Id":"e1","Composition":{"_type":"COMPOSITION","archetype_node_id":"openEHR-EHR-COMPOSITION.encounter.v1","content":[{"_type":"OBSERVATION","archetype_node_id":"openEHR-EHR-OBSERVATION.x.v1"}]},"Note":null}""");
        read.Id.ShouldBe("e1");
        read.Note.ShouldBeNull();
        read.Composition.ArchetypeNodeId.ShouldBe("openEHR-EHR-COMPOSITION.encounter.v1");
        read.Composition.Content.ShouldHaveSingleItem().ShouldBeOfType<Observation>().ArchetypeNodeId.ShouldBe("openEHR-EHR-OBSERVATION.x.v1");
    }

    [Fact]
    public void GivenDtoWithAbstractAndGenericRmProperties_WhenDeserialized_ThenTypeSelectsTheRuntimeType()
    {
        var json = """{"Values":[{"_type":"DV_COUNT","magnitude":2},{"value":"x","_type":"DV_TEXT"}],"Range":{"_type":"DV_INTERVAL","lower":{"_type":"DV_COUNT","magnitude":1},"lower_unbounded":false,"upper_unbounded":false,"lower_included":false,"upper_included":false},"Status":"inactive"}""";

        var read = JsonSerializer.Deserialize<ValuesEnvelope>(json, OpenEhrJson.Options)!;

        read.Values[0].ShouldBeOfType<DvCount>().Magnitude.ShouldBe(2L);
        read.Values[1].ShouldBeOfType<DvText>().Value.ShouldBe("x");
        read.Range!.Lower.ShouldBeOfType<DvCount>().Magnitude.ShouldBe(1L);
        read.Status.ShouldBe(ViewStatus.Inactive);
        JsonSerializer.Serialize(read, OpenEhrJson.Options).ShouldBe(
            """{"Values":[{"_type":"DV_COUNT","magnitude":2},{"_type":"DV_TEXT","value":"x"}],"Range":{"_type":"DV_INTERVAL","lower":{"_type":"DV_COUNT","magnitude":1},"lower_unbounded":false,"upper_unbounded":false,"lower_included":false,"upper_included":false},"Status":"inactive"}""");
    }

    [Fact]
    public void GivenInvalidEmbeddedRmObject_WhenDeserialized_ThenBothTheRmPathAndTheDocumentPathAreReported()
    {
        var json = """{"Id":"e1","Composition":{"_type":"COMPOSITION","content":[{"archetype_node_id":"x"}]},"Note":null}""";

        var error = Should.Throw<OpenEhrJsonException>(() => JsonSerializer.Deserialize<CompositionEnvelope>(json, OpenEhrJson.Options));

        error.JsonPath.ShouldBe("$.content[0]");
        error.Path.ShouldBe("$.Composition");
    }

    [Fact]
    public void GivenTheOptions_WhenInspected_ThenTheyAreReadOnlyAndUseTheRelaxedEncoder()
    {
        OpenEhrJson.Options.IsReadOnly.ShouldBeTrue();
        Should.Throw<InvalidOperationException>(() => OpenEhrJson.Options.WriteIndented = true);
        JsonSerializer.Serialize(new DvText { Value = "é+<" }, OpenEhrJson.Options).ShouldBe("""{"_type":"DV_TEXT","value":"é+<"}""");
    }

    public sealed record CompositionEnvelope(string Id, Composition Composition, DvText? Note);

    public sealed record ValuesEnvelope(IReadOnlyList<DataValue> Values, DvInterval<DvOrdered>? Range, ViewStatus Status);
}
