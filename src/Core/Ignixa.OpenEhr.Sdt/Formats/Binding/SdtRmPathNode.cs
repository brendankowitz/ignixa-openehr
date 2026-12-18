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
    private readonly string? _prefix;
    private readonly int _depth;

    private SdtRmPathNode(SdtRmPathNode? parent, string? attribute, int? index, string? prefix)
    {
        _parent = parent;
        _attribute = attribute;
        _index = index;
        _prefix = prefix;
        _depth = parent is null ? 0 : parent._depth + 1;
    }

    /// <summary>Gets the path of the composition, <c>/</c>.</summary>
    public static SdtRmPathNode Root { get; } = new(null, null, null, null);

    /// <summary>Returns a path that starts at the already rendered path <paramref name="rendered"/> (<c>/</c> for the composition).</summary>
    public static SdtRmPathNode Under(string rendered) => new(null, null, null, rendered);

    /// <summary>Returns this path followed by <c>/attribute</c> and, for a list position, <c>[index]</c>.</summary>
    public SdtRmPathNode Then(string attribute, int? index = null) => new(this, attribute, index, prefix: null);

    /// <summary>Renders the path, <c>/</c> for the root; linear in its depth.</summary>
    public override string ToString()
    {
        SdtRmPathNode start = this;
        var chain = new SdtRmPathNode[_depth];
        for (int position = _depth - 1; position >= 0; position--)
        {
            chain[position] = start;
            start = start._parent!;
        }

        string prefix = start._prefix ?? SdtIssueCodes.RootPath;
        if (chain.Length == 0)
        {
            return prefix;
        }

        var builder = new StringBuilder(prefix == SdtIssueCodes.RootPath ? string.Empty : prefix);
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
