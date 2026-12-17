// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Aql.Visitors;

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

        if (segments.Any(segment => segment is null))
        {
            throw new ArgumentException("A path segment must not be null.", nameof(segments));
        }

        Segments = segments;
    }

    public ImmutableArray<AqlPathSegment> Segments { get; }

    /// <summary>
    /// True when the path is exactly <paramref name="attributes"/>, in order and case-sensitively, with no segment
    /// predicate. Decides on the segments themselves, not on the rendered text.
    /// </summary>
    internal bool IsPlainPath(params ReadOnlySpan<string> attributes)
    {
        if (Segments.Length != attributes.Length)
        {
            return false;
        }

        for (int i = 0; i < attributes.Length; i++)
        {
            if (Segments[i].Predicate is not null || !string.Equals(Segments[i].Attribute, attributes[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitPath(this, context);

    public override string ToString() => string.Join("/", Segments);
}
