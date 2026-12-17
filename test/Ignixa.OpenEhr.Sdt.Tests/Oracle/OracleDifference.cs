// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>
/// One difference between this generator's web template and the EHRbase capture of the same OPT. A node-level
/// difference names the aligned nodes (one of them is <see langword="null"/> for a node only one side has); a document
/// member (outside <c>tree</c>) has neither.
/// </summary>
internal sealed record OracleDifference(
    OracleCase Case,
    OracleTreeNode? OurNode,
    OracleTreeNode? OracleNode,
    OracleMember Member,
    OracleChange Change,
    JsonNode? Ours,
    JsonNode? Oracle)
{
    private const int MaxShown = 240;

    /// <summary>Gets the aqlPath of the node, ours when both sides have it; <see langword="null"/> for a document member.</summary>
    public string? AqlPath => (OurNode ?? OracleNode)?.AqlPath;

    public string? RmType => (OurNode ?? OracleNode)?.RmType;

    public string Describe() =>
        $"{Case.Name} {(AqlPath is null ? "(document)" : $"'{AqlPath}' ({RmType})")} {Member}: {Change}; ours {Show(Ours)}, EHRbase {Show(Oracle)}";

    public override string ToString() => Describe();

    private static string Show(JsonNode? node)
    {
        var text = node?.ToJsonString() ?? "(absent)";
        return text.Length <= MaxShown ? text : text[..MaxShown] + "...";
    }
}
