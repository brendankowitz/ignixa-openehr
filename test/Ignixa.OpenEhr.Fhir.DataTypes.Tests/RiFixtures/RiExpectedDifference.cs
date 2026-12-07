// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests.RiFixtures;

/// <summary>
/// One difference a single fixture case is expected to show between its produced value and the fixture, and the
/// ledger row that explains it. The runner accepts a difference only when one of these matches it exactly
/// (path, kind and both values), and fails when a declared difference does not occur, so a declaration can
/// neither hide a second difference at the same place nor outlive the behaviour it describes.
/// </summary>
/// <remarks>
/// A <see cref="JsonDifferenceKind.Missing"/> member is one of two things. Either the conversion drops a source
/// value, and the declaration names the <see cref="IssuePath"/> the conversion reports for it, which the runner
/// requires; or the partner fixture holds a member the source fixture has no field for, because the RI wrote the
/// pair for the other direction, and the <see cref="Basis"/> cites the IG row that leaves it unproduced and the
/// RI pair-gate drop under which the RI's own output omits it too. On a direction its pairing sidecar leaves
/// unclaimed, the <see cref="Basis"/> instead cites the IG row and the sidecar's account of what the direction
/// reads back. Every declaration is keyed to one case and matched exactly, so no kind hides the same member
/// elsewhere.
/// </remarks>
internal sealed record RiExpectedDifference
{
    public RiExpectedDifference(string path, JsonDifferenceKind kind, string? expected, string? actual, string? issuePath, string basis)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(basis);

        if (kind == JsonDifferenceKind.Missing && (actual is not null || expected is null))
        {
            throw new ArgumentException($"A missing member at {path} has a fixture value and no produced value.", nameof(expected));
        }

        if (kind == JsonDifferenceKind.Added && (expected is not null || actual is null))
        {
            throw new ArgumentException($"An added member at {path} has a produced value and no fixture value.", nameof(actual));
        }

        if (kind == JsonDifferenceKind.Changed && (expected is null || actual is null))
        {
            throw new ArgumentException($"A changed value at {path} needs both the fixture and the produced value.", nameof(expected));
        }

        Path = path;
        Kind = kind;
        Expected = expected;
        Actual = actual;
        IssuePath = issuePath;
        Basis = basis;
    }

    /// <summary>The <see cref="JsonDifference.Path"/> this declaration matches.</summary>
    public string Path { get; }

    public JsonDifferenceKind Kind { get; }

    /// <summary>The fixture's value as JSON text, compared semantically.</summary>
    public string? Expected { get; }

    /// <summary>The produced value as JSON text, compared semantically.</summary>
    public string? Actual { get; }

    /// <summary>The issue path the conversion must report alongside this difference, when it reports a drop.</summary>
    public string? IssuePath { get; }

    /// <summary>The IG or RI ledger row, and why the fixture and the output legitimately differ here.</summary>
    public string Basis { get; }

    public bool Matches(JsonDifference difference) =>
        difference.Path == Path
        && difference.Kind == Kind
        && RiJson.SemanticEquals(difference.Expected, Expected is null ? null : JsonNode.Parse(Expected))
        && RiJson.SemanticEquals(difference.Actual, Actual is null ? null : JsonNode.Parse(Actual));

    public override string ToString() => $"{Path} {Kind} (fixture {Expected ?? "-"}, produced {Actual ?? "-"}; issue {IssuePath ?? "-"}): {Basis}";
}
