// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// An RM path of a walk over a typed graph, kept as a chain of appended attributes so that extending it costs one small
/// object whatever its depth; the text (<see cref="SdtRmPath"/> spelling) is built only when a refusal reports it.
/// Immutable; the walk's own depth bound bounds the chain.
/// </summary>
internal sealed class SdtRmPathNode
{
    private readonly SdtRmPathNode? _parent;
    private readonly string? _attribute;
    private readonly int? _index;
    private readonly int _depth;

    private SdtRmPathNode(SdtRmPathNode? parent, string? attribute, int? index)
    {
        _parent = parent;
        _attribute = attribute;
        _index = index;
        _depth = parent is null ? 0 : parent._depth + 1;
    }

    /// <summary>Gets the path of the composition, <c>/</c>.</summary>
    public static SdtRmPathNode Root { get; } = new(null, null, null);

    /// <summary>Returns this path followed by <c>/attribute</c> and, for a list position, <c>[index]</c>.</summary>
    public SdtRmPathNode Then(string attribute, int? index = null) => new(this, attribute, index);

    /// <summary>Renders the path, <c>/</c> for the root; linear in its depth.</summary>
    public override string ToString()
    {
        if (_parent is null)
        {
            return SdtIssueCodes.RootPath;
        }

        var chain = new SdtRmPathNode[_depth];
        SdtRmPathNode current = this;
        for (int position = _depth - 1; position >= 0; position--)
        {
            chain[position] = current;
            current = current._parent!;
        }

        var builder = new StringBuilder();
        foreach (SdtRmPathNode node in chain)
        {
            if (builder.Length > SdtIssue.MaxPathLength)
            {
                break;
            }

            SdtRmPath.Append(builder, node._attribute!, node._index);
        }

        return builder.ToString();
    }
}
