// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>One difference between an expected and an actual JSON document.</summary>
/// <param name="Pointer">The JSON Pointer (RFC 6901) of the differing node.</param>
/// <param name="Expected">The expected node as compact JSON; null when the actual document has an extra node.</param>
/// <param name="Actual">The actual node as compact JSON; null when it is missing.</param>
internal sealed record JsonDifference(string Pointer, string? Expected, string? Actual)
{
    public override string ToString() => $"{Pointer}: expected {Expected ?? "(absent)"}, actual {Actual ?? "(absent)"}";
}
