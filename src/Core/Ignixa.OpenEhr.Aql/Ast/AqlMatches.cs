// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary><c>path MATCHES {v1, v2}</c>: true when the value equals any listed literal or parameter.</summary>
public sealed class AqlMatches : AqlCondition
{
    public AqlMatches(AqlIdentifiedPath left, ImmutableArray<AqlOperand> values, AqlPosition position)
        : base(position)
    {
        ArgumentNullException.ThrowIfNull(left);
        if (values.IsDefaultOrEmpty)
        {
            throw new ArgumentException("MATCHES has at least one value.", nameof(values));
        }

        if (values.Any(value => value is not (AqlLiteral or AqlParameter)))
        {
            throw new ArgumentException("MATCHES values are literals or parameters.", nameof(values));
        }

        Left = left;
        Values = values;
    }

    public AqlIdentifiedPath Left { get; }

    public ImmutableArray<AqlOperand> Values { get; }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitMatches(this, context);

    internal override string Render() => $"{Left} MATCHES {{{string.Join(", ", Values)}}}";
}
