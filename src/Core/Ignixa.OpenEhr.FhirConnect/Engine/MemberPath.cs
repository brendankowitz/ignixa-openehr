// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// The path of a member inside one value, relative to its leaf (for example <c>mappings[2]/target/preferred_term</c>),
/// kept as a chain of nodes: each holds its parent, the RM attribute name (the registry's own string, so it is shared,
/// not copied) and a 1-based list position (0 when the member is not a list item, as Paths writes positions). Nodes are
/// immutable and shared by the members below them, so a path costs one node; text is built only by <see cref="ToString"/>.
/// </summary>
internal sealed class MemberPath
{
    public MemberPath(MemberPath? parent, string name, int position)
    {
        Parent = parent;
        Name = name;
        Position = position;
        Depth = (parent?.Depth ?? 0) + 1;
    }

    public MemberPath? Parent { get; }

    public string Name { get; }

    public int Position { get; }

    /// <summary>The number of nodes from the leaf to this member, itself included.</summary>
    public int Depth { get; }

    /// <summary>The same member as the <paramref name="position"/>-th item of its list.</summary>
    public MemberPath At(int position) => new(Parent, Name, position);

    public override string ToString()
    {
        var nodes = new MemberPath[Depth];
        for (var (node, i) = (this, Depth - 1); node is not null; node = node.Parent, i--)
        {
            nodes[i] = node;
        }

        var text = new StringBuilder();
        foreach (var node in nodes)
        {
            if (text.Length > 0)
            {
                text.Append('/');
            }

            text.Append(node.Name);
            if (node.Position > 0)
            {
                text.Append(CultureInfo.InvariantCulture, $"[{node.Position}]");
            }
        }

        return text.ToString();
    }
}
