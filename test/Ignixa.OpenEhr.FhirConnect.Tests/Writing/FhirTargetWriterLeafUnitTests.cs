// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>A leaf unit keeps the resolves inside it only when a write populates its target.</summary>
public class FhirTargetWriterLeafUnitTests
{
    private readonly WriterSession _session = new();

    [Fact]
    public void GivenAnEmptyComplexValueAcceptedAsANoOp_WhenTheLeafUnitEnds_ThenTheCastIsNotKept()
    {
        var writer = _session.Create("Observation");

        writer.WriteLeaf(() => writer.SetValue(_session.Resolve(writer, writer.Root, "value.ofType(Quantity)"), "Quantity", new JsonObject(), null).ShouldBeTrue());
        writer.SetValue(_session.Resolve(writer, writer.Root, "value"), "string", JsonValue.Create("text"), null).ShouldBeTrue();

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","valueString":"text"}""");
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAPopulatingWrite_WhenTheLeafUnitEnds_ThenTheCastIsKept()
    {
        var writer = _session.Create("Observation");

        writer.WriteLeaf(() => writer.SetValue(_session.Resolve(writer, writer.Root, "value.ofType(Quantity)"), "Quantity", new JsonObject { ["unit"] = "mg" }, null).ShouldBeTrue());
        writer.SetValue(_session.Resolve(writer, writer.Root, "value"), "string", JsonValue.Create("text"), null).ShouldBeFalse();

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","valueQuantity":{"unit":"mg"}}""");
    }
}
