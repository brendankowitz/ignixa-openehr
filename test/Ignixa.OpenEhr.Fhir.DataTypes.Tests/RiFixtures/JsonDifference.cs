// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests.RiFixtures;

/// <summary>One place where a produced value differs from its expected fixture.</summary>
/// <param name="Path">The JSON location, <c>$</c> for the root, <c>.name</c> for a member and <c>[i]</c> for an array item.</param>
/// <param name="Kind">Whether the fixture's member is missing from the output, the output adds one, or the values differ.</param>
/// <param name="Expected">The fixture's value; <see langword="null"/> for <see cref="JsonDifferenceKind.Added"/>.</param>
/// <param name="Actual">The produced value; <see langword="null"/> for <see cref="JsonDifferenceKind.Missing"/>.</param>
internal sealed record JsonDifference(string Path, JsonDifferenceKind Kind, JsonNode? Expected, JsonNode? Actual)
{
    public override string ToString() => Kind switch
    {
        JsonDifferenceKind.Missing => $"{Path} missing (fixture {RiJson.Show(Expected)})",
        JsonDifferenceKind.Added => $"{Path} added ({RiJson.Show(Actual)})",
        _ => $"{Path} changed (fixture {RiJson.Show(Expected)}, produced {RiJson.Show(Actual)})",
    };
}
