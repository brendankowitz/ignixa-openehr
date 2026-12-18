// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>
/// One captured wire document of one case read through the public format, beside EHRbase's canonical readback of the
/// case, both as typed canonical JSON; <see cref="Differences"/> is the aligned diff of the two.
/// </summary>
internal sealed class CompositionComparison
{
    public CompositionComparison(CompositionOracleCase oracleCase, CompositionOracleFormat format, JsonNode wire, JsonObject ours, JsonObject oracle, IReadOnlyList<string> warnings)
    {
        Case = oracleCase;
        Format = format;
        Wire = wire;
        WireFields = CompositionWireField.Of(wire, format);
        Ours = ours;
        Oracle = oracle;
        Warnings = warnings;
        Differences = CompositionOracleComparer.Diff(this);
    }

    public CompositionOracleCase Case { get; }

    public CompositionOracleFormat Format { get; }

    /// <summary>Gets the wire document that was read.</summary>
    public JsonNode Wire { get; }

    public IReadOnlyList<CompositionWireField> WireFields { get; }

    /// <summary>Gets the composition we read, as normalized typed canonical JSON.</summary>
    public JsonObject Ours { get; }

    /// <summary>Gets EHRbase's canonical readback, deserialized as an RM composition and serialized the same way.</summary>
    public JsonObject Oracle { get; }

    /// <summary>Gets the warnings of our read, each as <c>code path</c>.</summary>
    public IReadOnlyList<string> Warnings { get; }

    public IReadOnlyList<CompositionDifference> Differences { get; }

    /// <summary>Returns <see langword="true"/> when no wire field's string value is <paramref name="text"/>.</summary>
    public bool WireLacksText(string text) => !WireFields.Any(field => field.Text == text);

    /// <summary>Returns <see langword="true"/> when no wire key contains the segment or suffix <paramref name="part"/>.</summary>
    public bool WireLacksKeyPart(string part) => !WireFields.Any(field => field.Key.Contains(part, StringComparison.Ordinal));

    public override string ToString() => $"{Case} {Format}";
}
