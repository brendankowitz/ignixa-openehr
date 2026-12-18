// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>
/// A node of one side of a comparison (this generator's web template or the EHRbase capture), with its parent, children
/// and, once the trees are aligned, the node it was aligned with on the other side (<see cref="Partner"/>).
/// </summary>
internal sealed class OracleTreeNode
{
    private readonly List<OracleTreeNode> _children = [];

    private OracleTreeNode(JsonObject json, OracleTreeNode? parent)
    {
        Json = json;
        Parent = parent;
        AqlPath = json["aqlPath"]?.GetValue<string>() ?? string.Empty;
        Path = OraclePath.Parse(AqlPath);
        RmType = json["rmType"]?.GetValue<string>() ?? string.Empty;
    }

    public JsonObject Json { get; }

    public OracleTreeNode? Parent { get; }

    public IReadOnlyList<OracleTreeNode> Children => _children;

    /// <summary>Gets the written <c>aqlPath</c>; <c>""</c> for a root that has none.</summary>
    public string AqlPath { get; }

    public OraclePath Path { get; }

    public string RmType { get; }

    public string? Id => Json["id"]?.GetValue<string>();

    /// <summary>Gets the written <c>nodeId</c>, or <see langword="null"/> when the node has none (a synthetic node).</summary>
    public string? NodeId => Json["nodeId"]?.GetValue<string>();

    /// <summary>Gets the node of the other side this node is aligned with; <see langword="null"/> when it has none.</summary>
    public OracleTreeNode? Partner { get; set; }

    /// <summary>Returns the nodes of the tree under <paramref name="tree"/>, depth first in document order.</summary>
    public static IReadOnlyList<OracleTreeNode> Flatten(JsonObject tree)
    {
        var nodes = new List<OracleTreeNode>();
        Add(tree, null, nodes);
        return nodes;
    }

    private static void Add(JsonObject json, OracleTreeNode? parent, List<OracleTreeNode> nodes)
    {
        var node = new OracleTreeNode(json, parent);
        parent?._children.Add(node);
        nodes.Add(node);
        foreach (var child in json["children"]?.AsArray() ?? [])
        {
            Add(child!.AsObject(), node, nodes);
        }
    }
}
