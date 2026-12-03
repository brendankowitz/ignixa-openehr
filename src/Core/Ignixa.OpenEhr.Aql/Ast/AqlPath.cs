// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>A relative object path of one or more segments; renders without a leading slash (<c>data[at0001]/value</c>).</summary>
public sealed class AqlPath : AqlNode
{
    public AqlPath(ImmutableArray<AqlPathSegment> segments, AqlPosition position)
        : base(position)
    {
        if (segments.IsDefaultOrEmpty)
        {
            throw new ArgumentException("A path has at least one segment.", nameof(segments));
        }

        Segments = segments;
    }

    public ImmutableArray<AqlPathSegment> Segments { get; }

    public override string ToString() => string.Join("/", Segments);
}
