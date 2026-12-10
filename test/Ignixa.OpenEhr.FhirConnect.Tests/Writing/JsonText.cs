// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>Order-sensitive JSON comparison: the expected text is compacted, so key order and values must match exactly.</summary>
internal static class JsonText
{
    public static void ShouldBeJson(this JsonNode? actual, string expected) =>
        actual.ShouldNotBeNull().ToJsonString().ShouldBe(JsonNode.Parse(expected)!.ToJsonString());
}
